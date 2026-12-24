using System.Globalization;
using BenchmarkDotNet.Attributes;
using Reqq.Hosting;

namespace Reqq.Benchmarks;

/// <summary>
/// The first run of a script whose work is in <c>async</c> calls, by a new engine each time, so nothing is compiled when it
/// starts: whether such a run moves to the IL tier while it runs (language design §11, <i>Tiering</i>), as one without
/// <c>async</c> does.
/// </summary>
/// <remarks>
/// <see cref="ExecutionTier.Tiered"/> is to come close to <see cref="ExecutionTier.Compiled"/>, which pays for the compile
/// too, before it starts.
/// </remarks>
[MemoryDiagnoser]
public class AsyncTieringBenchmarks
{
	public enum Workload
	{
		/// <summary>Three million passes of a loop in the body of an awaited call, while the main body waits.</summary>
		Loop,
		/// <summary>300,000 calls of a procedure, from the body of an awaited call.</summary>
		Calls,
		/// <summary>Four calls at once, of 750,000 passes each, in a procedure each one calls.</summary>
		Four,
	}

	static readonly Dictionary<Workload, string> sources = new()
	{
		[Workload.Loop] = """
			exit await work()
			async procedure work() as int
				total = 0
				do i = 1 to 3000000
					total = (total + i) % 1000003
				end
				return total
			end
			""",
		[Workload.Calls] = """
			exit await work()
			async procedure work() as int
				total = 0
				do i = 1 to 300000
					total = step(total, i)
				end
				return total
			end
			procedure step(total as int, i as int) as int
				return (total + i) % 1000003
			end
			""",
		[Workload.Four] = """
			a = work(1)
			b = work(2)
			c = work(3)
			d = work(4)
			exit await a + await b + await c + await d
			async procedure work(start as int) as int
				return sum(start)
			end
			procedure sum(start as int) as int
				total = start
				do i = 1 to 750000
					total = (total + i) % 1000003
				end
				return total
			end
			""",
	};

	[ParamsAllValues]
	public Workload Script { get; set; }

	[Params(ExecutionTier.Interpreter, ExecutionTier.Compiled, ExecutionTier.Tiered)]
	public ExecutionTier Tier { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		if (FirstRun() is not int)
			throw new InvalidOperationException($"The {Script} program gives no number.");
	}

	[Benchmark]
	public object? FirstRun() =>
		new ReqqEngine { Output = TextWriter.Null, Culture = CultureInfo.InvariantCulture, Tier = Tier }.Run(sources[Script]).ExitValue;
}
