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
/// What tracing costs while it is off (language design §7, <i>Tracing</i>): the same program bound without trace
/// points, as every program with no <c>trace</c> that can turn tracing on is, and with them (<see cref="Traced"/>), as
/// a host that asks for a setting or a script with a <c>trace</c> gets, run with the setting <c>off</c>. Neither body
/// here sets the setting, so the traced program runs each body's copy without tracing: the difference is a test of
/// the setting per call (the top level's entry, and each <c>fib</c>), and should be within the noise. The untraced
/// program is the code it was before tracing existed.
/// </summary>
[MemoryDiagnoser]
public class TraceBenchmarks
{
	public enum Workload
	{
		/// <summary>A million passes of a loop of one assignment: traced, a trace point per pass for the header and one for the clause.</summary>
		Arithmetic,
		/// <summary>Recursive Fibonacci: some 75,000 procedure calls, each testing the setting to pick its body.</summary>
		Calls,
	}

	static readonly Dictionary<Workload, string> sources = new()
	{
		[Workload.Arithmetic] = """
			total as long = 0
			do i = 1 to 1000000
				total += i * 3 % 7
			end
			exit total
			""",
		[Workload.Calls] = """
			exit fib(24)

			procedure fib(n as int) as int
				if n < 2 then return n
				return fib(n - 1) + fib(n - 2)
			end
			""",
	};

	static readonly CultureInfo culture = CultureInfo.InvariantCulture;

	[ParamsAllValues]
	public Workload Script { get; set; }

	// The two tiers that run a whole program: Tiered is one of them for each run, which the engine picks.
	[Params(ExecutionTier.Interpreter, ExecutionTier.Compiled)]
	public ExecutionTier Tier { get; set; }

	[ParamsAllValues]
	public bool Traced { get; set; }

	BoundProgram program = null!;

	[GlobalSetup]
	public void Setup()
	{
		program = Binder.Bind(Parser.Parse(SourceText.From(sources[Script])), trace: Traced ? TraceBinding.Traces : TraceBinding.Default);
		if (program.HasErrors || program.Traces != Traced)
			throw new InvalidOperationException($"The {Script} program does not compile as asked.");
		// Emits the IL image once, so the benchmark measures running it.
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
