using System.Globalization;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Tiered runs whose work is on other threads than the main body's (language design §11, <i>Tiering</i>): in <c>async</c> calls,
/// and in lambdas that .NET calls on threads of its own. Each thread of a run counts its own heat and moves to the IL tier by
/// itself, to one compiled script that the first of them asked for. <see cref="MovedConformanceTests"/> checks that the
/// language's cases give the same results across such a move; these check that the move happens, and what is
/// particular to several threads.
/// </summary>
public class AsyncTieringTests
{
	/// <summary>
	/// Work on another thread runs compiled in the end, although the main body makes no safe point of its own: it waits at the
	/// <c>await</c>. For a loop in an <c>async</c> procedure's own body, which moves at a pass; a
	/// procedure that such a body calls, which moves at a call; the same in a nested <c>async</c> procedure and in a lambda on a
	/// thread-pool thread, by the procedures it calls (its own loops: <see cref="LambdaTieringTests"/>).
	/// </summary>
	/// <remarks>
	/// As in <see cref="TieringTests"/>, the script asks the host whether the command came from compiled code
	/// (<c>ReqqScript</c> on the stack) and stops when it did, giving the pass. A run that never moves gives 0 after 300,000
	/// passes: the compile takes a millisecond or so, some thousands of passes, but far longer on a busy machine, so the passes go
	/// on for some seconds.
	/// </remarks>
	[Test]
	[Arguments("the body's loop", """
		exit await work()
		async procedure work() as int
			do i = 1 to 300000
				if address where "?" then return i
			end
			return 0
		end
		""")]
	[Arguments("a procedure it calls", """
		exit await work()
		async procedure work() as int
			do i = 1 to 300000
				if compiled() then return i
			end
			return 0
		end
		procedure compiled() as bool
			return address where "?"
		end
		""")]
	[Arguments("a nested procedure's calls", """
		exit await outer()
		procedure outer()
			return work()
			async procedure work() as int
				do i = 1 to 300000
					if compiled() then return i
				end
				return 0
			end
		end
		procedure compiled() as bool
			return address where "?"
		end
		""")]
	[Arguments("a lambda on a pool thread", """
		found = 0
		await Task.Run(lam () do
			do i = 1 to 300000 while found = 0
				if compiled() then found = i
			end
		end)
		exit found
		procedure compiled() as bool
			return address where "?"
		end
		""")]
	public async Task Work_on_another_thread_moves_to_compiled_code(string what, string script)
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };
		engine.Allow(typeof(Task));
		engine.Address("where", (FormattableString _) => Environment.StackTrace.Contains("ReqqScript", StringComparison.Ordinal));

		var result = engine.Run(script);

		await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
		await Assert.That((int)result.ExitValue!).IsGreaterThan(0).Because(what);
	}

	/// <summary>
	/// Many calls that get hot at the same time ask for one compile and share one compiled script, and each gives its right
	/// result: eight calls that start together, and the main body, which works too, each adding up its own numbers and
	/// writing the sum to its place in an array that the script shares. Forty runs, as the threads meet differently each time.
	/// </summary>
	/// <remarks>
	/// The heat is 1, so all nine ask at their first safe points. The probe counts how often a compile was started and a script
	/// was given: once each, or not given at all when the calls were done before the compile was. The sums are of
	/// <c>i % 7 * n</c>, different for each call, so a frame that ended in another thread's shows.
	/// </remarks>
	[Test]
	public async Task Calls_that_get_hot_at_once_share_one_compiled_script()
	{
		const string script = """
			sums = [0, 0, 0, 0, 0, 0, 0, 0, 0]
			calls = List of Task()
			do n = 1 to 8
				calls.Add(work(n))
			end
			sums[0] = sum(9)
			await Task.WhenAll(calls)
			exit string.Join(" ", sums)

			async procedure work(n as int) expose sums
				sums[n] = sum(n)
			end

			procedure sum(n as int) as int
				total = 0
				do i = 1 to 20000
					total = add(total, i % 7 * n)
				end
				return total
			end

			procedure add(a as int, b as int) as int
				return a + b
			end
			""";
		var one = Enumerable.Range(1, 20_000).Sum(i => i % 7);
		var expected = string.Join(" ", new[] { 9, 1, 2, 3, 4, 5, 6, 7, 8 }.Select(n => (one * n).ToString(CultureInfo.InvariantCulture)));
		var given = 0;
		for (var run = 0; run < 40; run++)
		{
			Probe? probe = null;
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 1, TierUpProbe = program => probe = new Probe(program, wait: false) };
			engine.Allow(typeof(Task));

			var result = engine.Run(script);

			await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
			await Assert.That((string)result.ExitValue!).IsEqualTo(expected);
			await Assert.That(probe!.Starts).IsEqualTo(1);
			await Assert.That(probe.Given).IsLessThanOrEqualTo(1);
			given += probe.Given;
		}

		await Assert.That(given).IsGreaterThan(0).Because("some of the runs moved");
	}

	/// <summary>
	/// The limit on calls comes at the same call on every thread of a run that an <c>async</c> call moved: the compiled script was
	/// made on that call's thread, and must still count the main body's calls as the main body's, on from the ones the interpreter
	/// counted, and the async body's as its own. Each of the two goes down until RQ1003 and says how far it came: the
	/// interpreter's numbers, exactly.
	/// </summary>
	/// <remarks>
	/// The main body waits twenty calls down. A script that took the async call's thread for the run's own would go on
	/// from those twenty when the async call moves, instead of from that call's own count, and let it go too far. The heat is more than the main body's safe points before the
	/// <c>await</c> and far less than the async call's, so the async call is the one that makes the script, waiting for the compile.
	/// </remarks>
	[Test]
	public async Task The_call_limit_is_the_same_on_each_thread_after_a_move()
	{
		const string script = """
			reached = 0
			exit within(20)

			async procedure below() as int
				return depth()
			end

			procedure within(n as int) as string
				if n > 0 then return within(n - 1)
				there = await below()
				return $"{there} {depth()}"
			end

			procedure depth() as int expose reached
				reached = 0
				try
					call down
				catch e as ReqqException
					nop
				end
				return reached
			end

			procedure down() expose reached
				reached += 1
				call down
			end
			""";
		var results = new List<string>();
		foreach (var tier in new[] { ExecutionTier.Interpreter, ExecutionTier.Compiled, ExecutionTier.Tiered })
		{
			Probe? probe = null;
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier, TieredHeat = 100, TierUpProbe = program => probe = new Probe(program, wait: true) };
			var result = engine.Run(script);
			await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
			await Assert.That(probe?.Given ?? 0).IsEqualTo(tier == ExecutionTier.Tiered ? 1 : 0);
			results.Add((string)result.ExitValue!);
		}

		await Assert.That(results[1]).IsEqualTo(results[0]).Because("compiled");
		await Assert.That(results[2]).IsEqualTo(results[0]).Because("moved by the async call");
	}

	/// <summary>
	/// Cancelling a run reaches an <c>async</c> call that has moved: its endless loop runs compiled, which only the token the script
	/// took over with the run can stop. The host cancels when the loop says that it is compiled.
	/// </summary>
	[Test]
	public async Task Cancelling_stops_an_async_call_that_has_moved()
	{
		using var cancel = new CancellationTokenSource();
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };
		engine.Address("where", (FormattableString _) =>
		{
			if (Environment.StackTrace.Contains("ReqqScript", StringComparison.Ordinal))
				cancel.Cancel();
			return 0;
		});

		var run = engine.RunAsync("""
			await work()
			async procedure work()
				do forever
					address where "?"
				end
			end
			""", cancellationToken: cancel.Token);

		await Assert.That(async () => await run.WaitAsync(TimeSpan.FromSeconds(60))).Throws<ReqqCanceledException>();
	}

	/// <summary>The program's own <see cref="TierUp"/>, which counts what the run asks of it, and waits for the compile if told to, so the run moves at the safe point that was hot.</summary>
	sealed class Probe(TierUp program, bool wait) : TierUp
	{
		public int Starts, Given;

		public override int AskEvery => 64;

		public override void Start()
		{
			Starts++;
			if (wait)
				((CachedProgram)program).CompileInBackground()?.GetAwaiter().GetResult();
			else
				program.Start();
		}

		public override CompiledScript? Script(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, InterpretCode? interpret)
		{
			var script = program.Script(output, culture, arguments, environments, interpret);
			if (script is not null)
				Given++;
			return script;
		}
	}
}
