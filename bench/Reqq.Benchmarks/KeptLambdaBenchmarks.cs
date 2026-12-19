using System.Globalization;
using BenchmarkDotNet.Attributes;
using Reqq.Hosting;

namespace Reqq.Benchmarks;

/// <summary>
/// What a lambda kept past its run pays at each check (language design §7, <i>Cancellation</i>): once its run has ended,
/// a check takes the slow path, which reads the token of the host's scope (<see cref="ReqqEngine.CancelKeptCalls"/>). A
/// loop of 100,000 passes in the kept lambda, called without a scope and within one, against the same loop in a lambda
/// whose run is going, whose checks take the fast path, as a kept lambda's did before.
/// </summary>
[MemoryDiagnoser]
public class KeptLambdaBenchmarks
{
	public enum Call
	{
		/// <summary>The lambda called by its own run, which is going: the fast path.</summary>
		Running,
		/// <summary>The lambda called after its run has ended, outside any scope.</summary>
		Kept,
		/// <summary>The lambda called after its run has ended, within a scope whose token is never cancelled.</summary>
		KeptScoped,
	}

	/// <summary>The lambda, which the script hands its host: <see cref="Running"/> calls it in its own run instead.</summary>
	const string Lambda = """
		sum = lam (n as int) do
			total as long = 0
			do i = 1 to n
				total += i
			end
			return total
		end

		""";

	/// <summary>The same lambda called while its run is going; the run's parse and bind are a few microseconds of the milliseconds measured.</summary>
	const string Running = Lambda + "exit sum(100000)\n";

	[ParamsAllValues]
	public Call Way { get; set; }

	[Params(ExecutionTier.Interpreter, ExecutionTier.Compiled)]
	public ExecutionTier Tier { get; set; }

	ReqqEngine engine = null!;
	Func<int, long> kept = null!;
	readonly CancellationTokenSource scope = new();

	[GlobalSetup]
	public void Setup()
	{
		engine = new ReqqEngine { Output = TextWriter.Null, Culture = CultureInfo.InvariantCulture, Tier = Tier };
		kept = (Func<int, long>)engine.Run(Lambda + "exit sum\n", "kept.reqq").ExitValue!;
		if (Execute() != 5_000_050_000)
			throw new InvalidOperationException($"{Way} on {Tier} does not sum to 5,000,050,000.");
	}

	[Benchmark]
	public long Execute()
	{
		switch (Way)
		{
			case Call.Running:
				return Convert.ToInt64(engine.Run(Running, "running.reqq").ExitValue, CultureInfo.InvariantCulture);
			case Call.Kept:
				return kept(100_000);
			default:
				using (ReqqEngine.CancelKeptCalls(scope.Token))
					return kept(100_000);
		}
	}
}
