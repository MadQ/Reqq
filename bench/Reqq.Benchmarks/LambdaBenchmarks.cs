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
/// What a lambda costs on each tier (.NET interop §2, <i>Lambdas and delegates</i>): called from
/// Reqq through its delegate, and called back from .NET, against a procedure call doing the same
/// work as the baseline. Like <see cref="TierBenchmarks.Execute"/>, each runs a program already
/// bound; the setup checks that both tiers return the same value.
/// </summary>
[MemoryDiagnoser]
public class LambdaBenchmarks
{
	public enum Workload
	{
		/// <summary>100,000 calls of a procedure: the baseline for <see cref="Lambda"/>.</summary>
		Procedure,
		/// <summary>100,000 calls of a lambda through its delegate, with a captured variable: Reqq calling a delegate.</summary>
		Lambda,
		/// <summary><c>List.ForEach</c> and <c>RemoveAll</c> over 100,000 items, each with a lambda: .NET calling a lambda back.</summary>
		Callback,
		/// <summary>100,000 calls of a procedure given a static method as a delegate, made at each call (.NET interop §2, <i>Method groups</i>).</summary>
		MethodGroup,
	}

	static readonly Dictionary<Workload, string> sources = new()
	{
		[Workload.Procedure] = """
			total as long = 0
			do i = 1 to 100000
				total += scale(i)
			end
			exit total

			procedure scale(n as int) as int
				return n * 3
			end
			""",
		[Workload.Lambda] = """
			exit run()

			procedure run() as long
				factor = 3
				scale = lam (n as int) to n * factor
				sum as long = 0
				do i = 1 to 100000
					sum += scale(i)
				end
				return sum
			end
			""",
		[Workload.Callback] = """
			items = List of int()
			do i = 1 to 100000
				items.Add(i)
			end
			total as long = 0
			items.ForEach(lam n do
				total += n
			end)
			removed = items.RemoveAll(lam n to n % 3 = 0)
			exit total + removed
			""",
		[Workload.MethodGroup] = """
			total as double = 0
			do i = 1 to 100000
				total += apply(Math.Sqrt, i)
			end
			exit total

			procedure apply(f as Func of (double, double), x as double) as double
				return f(x)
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
