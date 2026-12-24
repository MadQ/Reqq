using System.Globalization;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Lambdas and nested procedures in a tiered run that moves to the IL tier (language design §11, <i>Tiering</i>,
/// <see href="https://github.com/MadQ/Reqq/issues/36">#36</see>): a loop in one moves at a pass, and one the interpreter made
/// before the move runs compiled from its next call on. <see cref="MovedConformanceTests"/> checks that the language's cases give
/// the same results across such a move, <c>cases/tiering/lambda-*.reqq</c> among them; those would pass just as well if the lambdas
/// never moved. These check that they do, and what a program's output cannot show or a conformance case cannot set up.
/// </summary>
public class LambdaTieringTests
{
	/// <summary>
	/// The code of a lambda is compiled in the end, whoever calls it: the lambda asks the host whether it is running as compiled
	/// code, and the script exits with the first pass or call that was.
	/// </summary>
	/// <remarks>
	/// The host looks for the script's own methods for lambdas (<c>ReqqScript.&lt;lambda&gt;</c>) and for the entries of loops
	/// (<c>ReqqScript.&lt;loop&gt;</c>) as the innermost of the script's methods on the stack, so a compiled caller around an interpreted lambda does not count:
	/// that is what every such run was before #36. The loop at the top level that makes the calls is in a <c>try</c>, where it cannot move, so the
	/// lambda is called from the interpreter; in the case of LINQ, .NET calls it. A run that never moves gives 0 after 300,000
	/// passes, seconds more than any compile takes.
	/// </remarks>
	[Test]
	[Arguments("a loop in a lambda", "<loop>", """
		work = lam () do
			do i = 1 to 300000
				if address where "<loop>" then return i
			end
			return 0
		end
		exit work()
		""")]
	[Arguments("a loop in a nested procedure", "<loop>", """
		exit outer()
		procedure outer() as int
			return work()
			procedure work() as int
				do i = 1 to 300000
					if address where "<loop>" then return i
				end
				return 0
			end
		end
		""")]
	[Arguments("a loop in an async lambda", "<loop>", """
		work = lam async () do
			do i = 1 to 300000
				if address where "<loop>" then return i
			end
			return 0
		end
		exit await work()
		""")]
	[Arguments("calls of a lambda", "<lambda>", """
		test = lam () to address where "<lambda>"
		try
			do i = 1 to 300000
				if test() then exit i
			end
		finally
			nop
		end
		exit 0
		""")]
	[Arguments("calls of a nested procedure", "<lambda>", """
		exit outer()
		procedure outer() as int
			try
				do i = 1 to 300000
					if test() then return i
				end
			finally
				nop
			end
			return 0
			procedure test() as bool
				return address where "<lambda>"
			end
		end
		""")]
	[Arguments("calls by LINQ", "<lambda>", """
		exit Enumerable.Range(1, 300000).FirstOrDefault(lam (n) to address where "<lambda>")
		""")]
	public async Task A_lambdas_code_is_compiled_in_the_end(string what, string method, string script)
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };
		engine.Allow(typeof(Task));
		engine.Address("where", (FormattableString _) => Innermost().StartsWith(method, StringComparison.Ordinal));

		var result = engine.Run(script);

		await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
		await Assert.That((int)result.ExitValue!).IsGreaterThan(0).Because(what);
	}

	/// <summary>
	/// The limit on calls comes at the same call however deep a recursion through a nested procedure was when the run moved: the
	/// interpreter counts the calls before the move and compiled code those after it, in one count. Each run goes down until
	/// RQ1003 and says how far it came and where the error was placed.
	/// </summary>
	/// <remarks>The heats move the run before the recursion's first call, some way down, and never, which is the interpreter's own answer.</remarks>
	[Test]
	public async Task The_call_limit_is_the_same_however_deep_a_lambda_moved()
	{
		const string script = """
			exit outer()
			procedure outer() as string
				reached = 0
				try
					call down
				catch e as ReqqException
					return $"{reached} {e.Line} {e.Code}"
				end
				return "no limit"
				procedure down() expose reached
					reached += 1
					call down
				end
			end
			""";
		var results = new List<string>();
		foreach (var heat in new[] { int.MaxValue, 1, 3, 500, 998 })
		{
			var (result, given) = RunMoved(script, heat);
			await Assert.That(given).IsEqualTo(heat < int.MaxValue).Because($"heat {heat}");
			results.Add((string)result.ExitValue!);
		}

		await Assert.That(results.Distinct()).HasSingleItem().Because(string.Join(" | ", results));
		await Assert.That(results[0]).StartsWith("9").Because("it is the limit of a thousand calls that ended it");
	}

	/// <summary>
	/// A lambda a host keeps and calls after its run has ended moves as well, with the variables it shares as they were: here the
	/// run itself never gets hot, and the host's calls do. Its count goes on from the run's, across the move, and an <c>exit</c> in it is
	/// RQ1008, as on either tier alone.
	/// </summary>
	[Test]
	public async Task A_kept_lambda_moves_after_its_run_and_cannot_exit()
	{
		var (result, given) = RunMoved("""
			count = 5
			exit lam (n as int) do
				if n < 0 then exit 1
				count += n
				return count
			end
			""", heat: 10);
		var kept = (Func<int, int>)result.ExitValue!;
		await Assert.That(given).IsFalse().Because("the run was too short to get hot");

		var sum = 0;
		for (var i = 0; i < 100; i++)
			sum = kept(1);

		await Assert.That(sum).IsEqualTo(105);
		var error = await Assert.That(() => kept(-1)).Throws<ReqqException>();
		await Assert.That(error!.Code).IsEqualTo(1008);
		await Assert.That(error.StackTrace!).Contains("ReqqScript.<lambda>").Because("the kept lambda had moved");
	}

	/// <summary>
	/// Cancelling a run reaches a lambda's endless loop that has moved, which only the token the compiled script took over with the
	/// run can stop. The host cancels when the loop says that it is compiled.
	/// </summary>
	[Test]
	public async Task Cancelling_stops_a_lambdas_loop_that_has_moved()
	{
		using var cancel = new CancellationTokenSource();
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };
		engine.Address("where", (FormattableString _) =>
		{
			if (Innermost().StartsWith("<loop>", StringComparison.Ordinal))
				cancel.Cancel();
			return 0;
		});

		var run = engine.RunAsync("""
			work = lam () do
				do forever
					address where "?"
				end
			end
			call work()
			""", cancellationToken: cancel.Token);

		await Assert.That(async () => await run.WaitAsync(TimeSpan.FromSeconds(60))).Throws<ReqqCanceledException>();
	}

	/// <summary>
	/// One lambda that many threads call at once moves on each of them, and every call gives its own result: <c>Parallel.For</c> over
	/// a lambda the interpreter made, which adds up in a loop of its own, twenty runs, as the threads meet differently each time.
	/// </summary>
	/// <remarks>
	/// Two threads may ask for the lambda's compiled delegate at the same time, and the frames of a loop that moves are per thread; a
	/// frame that ended in another's would change a sum. The expected sums are made by C#.
	/// </remarks>
	[Test]
	public async Task A_lambda_called_on_many_threads_moves_with_the_right_results()
	{
		const string script = """
			sums = Enumerable.Repeat(0, 5001).ToArray() -- an array to write to by index
			Parallel.For(1, 5001, lam (n) do
				sum = 0
				do i = 1 to 50
					sum += i % 7 * n
				end
				sums[n] = sum
			end)
			exit string.Join(" ", sums)
			""";
		var one = Enumerable.Range(1, 50).Sum(i => i % 7);
		var expected = string.Join(' ', Enumerable.Range(0, 5001).Select(n => n * one));
		for (var run = 0; run < 20; run++)
		{
			var (result, given) = RunMoved(script, heat: 100);
			await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
			await Assert.That((string)result.ExitValue!).IsEqualTo(expected);
			await Assert.That(given).IsTrue();
		}
	}

	/// <summary>
	/// Tracing turned on after the run has moved traces the clauses of a lambda made before the move, as the interpreter does: the
	/// compiled lambda has its two copies, with tracing and without, and each call picks one by the setting. The whole trace
	/// is compared with the interpreter's.
	/// </summary>
	[Test]
	public async Task A_moved_lambda_traces_as_the_interpreter_does()
	{
		const string script = """
			add = lam (n as int) do
				sum = 0
				do i = 1 to n
					sum += i
				end
				return sum
			end
			say add(3)
			say add(2)
			trace all
			say add(2)
			trace off
			say add(4)
			""";
		var expected = new StringWriter();
		new ReqqEngine { Output = expected, Culture = CultureInfo.InvariantCulture, Tier = ExecutionTier.Interpreter }.Run(script);
		await Assert.That(expected.ToString()).Contains("sum += i").Because("the lambda's clauses are traced");

		foreach (var heat in new[] { 1, 3, 6 })
		{
			var output = new StringWriter();
			var (_, given) = RunMoved(script, heat, output);
			await Assert.That(given).IsTrue();
			await Assert.That(output.ToString()).IsEqualTo(expected.ToString()).Because($"moved at safe point {heat}");
		}
	}

	/// <summary>The innermost method of a compiled script on the stack, without the type's name; empty for none.</summary>
	static string Innermost()
	{
		const string type = "ReqqScript.";
		var stack = Environment.StackTrace;
		var at = stack.IndexOf(type, StringComparison.Ordinal);
		return at < 0 ? "" : stack[(at + type.Length)..];
	}

	/// <summary>Runs <paramref name="script"/> tiered so that it moves at its safe point number <paramref name="heat"/>, for whose compile it waits; and whether it did by its end.</summary>
	static (RunResult Result, bool Moved) RunMoved(string script, int heat, TextWriter? output = null)
	{
		Waiting? waiting = null;
		var engine = new ReqqEngine
		{
			Output = output ?? TextWriter.Null, Culture = CultureInfo.InvariantCulture, Tier = ExecutionTier.Tiered, TieredHeat = heat,
			TierUpProbe = program => waiting = new Waiting(program),
		};
		engine.Allow(typeof(Parallel));
		var result = engine.Run(script);
		return (result, waiting is { Given: true });
	}

	/// <summary>The program's own <see cref="TierUp"/>, whose compile is waited for, so the run moves at the safe point that was hot, every time.</summary>
	sealed class Waiting(TierUp program) : TierUp
	{
		public bool Given;

		public override void Start() => ((CachedProgram)program).CompileInBackground()?.GetAwaiter().GetResult();

		public override CompiledScript? Script(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, InterpretCode? interpret)
		{
			var script = program.Script(output, culture, arguments, environments, interpret);
			Given |= script is not null;
			return script;
		}
	}
}
