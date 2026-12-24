using System.Globalization;
using BenchmarkDotNet.Attributes;
using Reqq.Emit;
using Reqq.Hosting;
using Reqq.Interpreter;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Benchmarks;

/// <summary>
/// The interpreter against the IL tier (language design §11), on the same programs, three ways:
/// <list type="bullet">
/// <item><see cref="Execute"/>: running a program already bound, on this thread. On the IL tier the
/// image is already emitted, so this is loading it into a fresh collectible context, running it and
/// unloading the context, which every run pays.</item>
/// <item><see cref="Engine"/>: what a host pays for a script it ran before: <see cref="ReqqEngine.Run"/>,
/// with its own thread and its cached program.</item>
/// <item><see cref="FirstRun"/>: parsing, binding and running new source, and on the IL tier emitting
/// the assembly too: what a script run once costs.</item>
/// </list>
/// </summary>
/// <remarks>
/// <see cref="Workload.Empty"/> does next to nothing, so it measures each tier's fixed cost per run;
/// the others each stress one part of the runtime. Every program ends with <c>exit</c>, and the setup
/// checks that both tiers return the same value, so a benchmark never measures a broken program.
/// </remarks>
[MemoryDiagnoser]
public class TierBenchmarks
{
	public enum Workload
	{
		/// <summary>One statement: the fixed cost of a run.</summary>
		Empty,
		/// <summary>A million iterations of typed integer arithmetic.</summary>
		Arithmetic,
		/// <summary>A million passes that do next to nothing, half to a constant limit and half to one known at run time: what a counted loop itself costs.</summary>
		Counting,
		/// <summary>Recursive Fibonacci: some 75,000 procedure calls.</summary>
		Calls,
		/// <summary>100,000 calls of a procedure with locals of value types, an <c>int</c> and a struct among them: what a frame costs to set up.</summary>
		Frames,
		/// <summary>200,000 operations on a <c>dynamic</c> variable.</summary>
		Dynamic,
		/// <summary>100,000 interpolations and concatenations.</summary>
		Text,
		/// <summary>100,000 <c>Add</c> calls and 100,000 indexer reads on a <c>List of int</c> whose type is static: the baseline for <see cref="DynamicMembers"/>.</summary>
		StaticMembers,
		/// <summary>The work of <see cref="StaticMembers"/> on a <c>dynamic</c> list: every call and read goes through a call site, found in its cache after the first.</summary>
		DynamicMembers,
		/// <summary>100,000 additions and comparisons of <c>TimeSpan</c>s whose type is static, by TimeSpan's own operators: the baseline for <see cref="DynamicOperators"/>.</summary>
		StaticOperators,
		/// <summary>The work of <see cref="StaticOperators"/> on <c>dynamic</c> TimeSpans: every operator goes through its site, found in its cache after the first.</summary>
		DynamicOperators,
		/// <summary>100,000 calls of a procedure that adds to a variable the top level exposes to it, and reads of it at the top level: what a shared variable costs, in a cell or not (<see cref="MayMove"/>).</summary>
		Shared,
		/// <summary>
		/// Five loops nested in each other, of 1,024 passes in all: little to run, much to compile when bound to move (<see cref="MayMove"/>),
		/// as every loop that can move has a compiled entry holding its body, the loops inside it included, so the innermost is
		/// emitted six times. <see cref="FirstRun"/> on the IL tier shows what that costs a compile.
		/// </summary>
		Nested,
		/// <summary>
		/// 500,000 passes of <c>do over</c> an <c>int</c> array: a walk by index, which a run bound to move (<see cref="MayMove"/>)
		/// keeps in the loop's variables on the IL tier, so it can take a walk over at a pass (slice 3b).
		/// </summary>
		Over,
		/// <summary>
		/// 100,000 passes of a loop in a procedure that read and write a variable a lambda shares: what that variable's cell costs
		/// the interpreter, its own when not bound to move, the IL tier's, read through a virtual call, when it is (<see cref="MayMove"/>).
		/// </summary>
		Captured,
	}

	static readonly Dictionary<Workload, string> sources = new()
	{
		[Workload.Empty] = """
			exit 1
			""",
		[Workload.Arithmetic] = """
			total as long = 0
			do i = 1 to 1000000
				total += i * 3 % 7
			end
			exit total
			""",
		[Workload.Counting] = """
			n = 500000
			last = 0
			do i = 1 to 500000
				last = i
			end
			do i = 1 to n
				last = i
			end
			exit last
			""",
		[Workload.Calls] = """
			exit fib(24)

			procedure fib(n as int) as int
				if n < 2 then return n
				return fib(n - 1) + fib(n - 2)
			end
			""",
		[Workload.Frames] = """
			total = 0
			do i = 1 to 100000
				total += step(i)
			end
			exit total

			procedure step(n as int) as int
				a = n * 2
				b = a + 1
				t as ValueTuple of (int, int)
				t.Item1 = b
				return t.Item1 % 7
			end
			""",
		[Workload.Dynamic] = """
			d as dynamic = 0
			do i = 1 to 200000
				d = d + i % 3
			end
			exit d
			""",
		[Workload.Text] = """
			s = ""
			do i = 1 to 100000
				s = $"item {i,6}" "of" i
			end
			exit s
			""",
		[Workload.StaticMembers] = """
			items = List of int()
			do i = 1 to 100000
				items.Add(i % 7)
			end
			n as int = items.Count
			total = 0
			do i = 0 to n - 1
				total += items[i]
			end
			exit total
			""",
		[Workload.DynamicMembers] = """
			items as dynamic = List of int()
			do i = 1 to 100000
				items.Add(i % 7)
			end
			n as int = items.Count
			total = 0
			do i = 0 to n - 1
				total += items[i]
			end
			exit total
			""",
		[Workload.StaticOperators] = """
			t = TimeSpan.Zero
			step = TimeSpan.FromSeconds(1)
			limit = TimeSpan.FromDays(1)
			do i = 1 to 100000
				t = t + step
				if t > limit then t = TimeSpan.Zero
			end
			exit t.TotalSeconds
			""",
		[Workload.DynamicOperators] = """
			t as dynamic = TimeSpan.Zero
			step as dynamic = TimeSpan.FromSeconds(1)
			limit as dynamic = TimeSpan.FromDays(1)
			do i = 1 to 100000
				t = t + step
				if t > limit then t = TimeSpan.Zero
			end
			exit t.TotalSeconds
			""",
		[Workload.Shared] = """
			total = 0
			last = 0
			do i = 1 to 100000
				call add(i)
				if total > last then last = total
			end
			exit total

			procedure add(n as int) expose total
				total += n % 7
			end
			""",
		[Workload.Nested] = """
			total = 0
			do a = 1 to 4
				do b = 1 to 4
					do c = 1 to 4
						do d = 1 to 4
							do e = 1 to 4
								total += a * b + c * d - e
							end
						end
					end
				end
			end
			exit total
			""",
		[Workload.Over] = """
			items = Enumerable.Range(1, 100000).ToArray()
			total = 0
			do round = 1 to 5
				do n over items
					total += n % 7
				end
			end
			exit total
			""",
		[Workload.Captured] = """
			exit counted(100000)

			procedure counted(limit as int)
				count = 0
				bump as Action = lam () do
					count += 1
				end
				do i = 1 to limit
					count += i % 7
					if count % 1000 = 0 then bump.Invoke()
				end
				return count
			end
			""",
	};

	static readonly CultureInfo culture = CultureInfo.InvariantCulture;

	[ParamsAllValues]
	public Workload Script { get; set; }

	// The two tiers that run a whole program: Tiered is one of them for each run, which the engine picks.
	[Params(ExecutionTier.Interpreter, ExecutionTier.Compiled)]
	public ExecutionTier Tier { get; set; }

	// Bound for a run that may move between the tiers (BoundProgram.MayMove), as a tiered engine binds: what keeping the
	// variables procedures share in cells costs each tier. Engine binds as its tier says, so it is the same either way.
	[Params(false, true)]
	public bool MayMove { get; set; }

	string source = null!;
	BoundProgram program = null!;
	readonly ReqqEngine engine = new() { Output = TextWriter.Null, Culture = culture };

	[GlobalSetup]
	public void Setup()
	{
		source = sources[Script];
		program = Bind(source);
		if (program.HasErrors)
			throw new InvalidOperationException($"The {Script} program does not compile: {program.Diagnostics[0]}");

		// Also emits the IL image once, so Execute measures running it, not emitting it.
		var interpreted = ScriptInterpreter.Run(program, TextWriter.Null, culture).ToObject();
		var compiled = ScriptCompiler.Run(program, TextWriter.Null, culture).ToObject();
		if (!Equals(interpreted, compiled))
			throw new InvalidOperationException($"The tiers disagree on {Script}: {interpreted} and {compiled}.");

		engine.Tier = Tier;
		engine.Run(source);
	}

	[Benchmark]
	public ReqqValue Execute() => Run(program);

	[Benchmark]
	public object? Engine() => engine.Run(source).ExitValue;

	[Benchmark]
	public ReqqValue FirstRun() => Run(Bind(source));

	ReqqValue Run(BoundProgram bound) => Tier switch
	{
		ExecutionTier.Interpreter => ScriptInterpreter.Run(bound, TextWriter.Null, culture),
		ExecutionTier.Compiled => ScriptCompiler.Run(bound, TextWriter.Null, culture),
		_ => throw new ArgumentOutOfRangeException(nameof(Tier), Tier, null),
	};

	BoundProgram Bind(string text) =>
		MayMove ? Binder.BindTiered(Parser.Parse(SourceText.From(text))) : Binder.Bind(Parser.Parse(SourceText.From(text)));
}
