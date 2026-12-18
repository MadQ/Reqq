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
/// Deep recursion on each tier (#2): 200 recursions 500 calls deep, where the other call benchmarks
/// go a few calls deep (<see cref="TierBenchmarks"/>' <c>Calls</c> is fib 24). What one call costs
/// on the stack is <see cref="StackProbe"/>'s to measure; this is what a deep stack costs in time.
/// Like <see cref="TierBenchmarks.Execute"/>, each runs a program already bound, and the setup
/// checks that both tiers return the same value.
/// </summary>
/// <remarks>
/// 500 calls, not near the limit of 1000: the benchmark runs on BenchmarkDotNet's own thread, whose
/// stack is the default 1 MB, and code at tier 0 takes up to some 2.3 KB of stack per lambda level
/// (two calls) on the interpreter.
/// </remarks>
[MemoryDiagnoser]
public class RecursionBenchmarks
{
	public enum Workload
	{
		/// <summary>A procedure calling itself, 500 deep, 200 times.</summary>
		Procedure,
		/// <summary>A procedure calling itself through a lambda it makes, 250 levels (500 calls) deep, 200 times.</summary>
		Lambda,
	}

	static readonly Dictionary<Workload, string> sources = new()
	{
		[Workload.Procedure] = """
			total as long = 0
			do i = 1 to 200
				total += depth(500)
			end
			exit total

			procedure depth(n as int) as int
				if n = 1 then return 1
				return 1 + depth(n - 1)
			end
			""",
		[Workload.Lambda] = """
			total as long = 0
			do i = 1 to 200
				total += depth(250)
			end
			exit total

			procedure depth(n as int) as int
				if n = 1 then return 1
				next = lam (k as int) to depth(k)
				return 1 + next(n - 1)
			end
			""",
	};

	static readonly CultureInfo culture = CultureInfo.InvariantCulture;

	[ParamsAllValues]
	public Workload Script { get; set; }

	// The two tiers that run a whole program: Tiered is one of them for each run, which the engine picks.
	[Params(ExecutionTier.Interpreter, ExecutionTier.Compiled)]
	public ExecutionTier Tier { get; set; }

	BoundProgram program = null!;

	[GlobalSetup]
	public void Setup()
	{
		program = Binder.Bind(Parser.Parse(SourceText.From(sources[Script])));
		if (program.HasErrors)
			throw new InvalidOperationException($"The {Script} program does not compile: {program.Diagnostics[0]}");

		var interpreted = ScriptInterpreter.Run(program, TextWriter.Null, culture).ToObject();
		var compiled = ScriptCompiler.Run(program, TextWriter.Null, culture).ToObject();
		if (!Equals(interpreted, compiled))
			throw new InvalidOperationException($"The tiers disagree on {Script}: {interpreted} and {compiled}.");
	}

	[Benchmark]
	public ReqqValue Execute() => Tier switch
	{
		ExecutionTier.Interpreter => ScriptInterpreter.Run(program, TextWriter.Null, culture),
		ExecutionTier.Compiled => ScriptCompiler.Run(program, TextWriter.Null, culture),
		_ => throw new ArgumentOutOfRangeException(nameof(Tier), Tier, null),
	};
}
