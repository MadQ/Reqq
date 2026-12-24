using System.Globalization;
using BenchmarkDotNet.Attributes;
using Reqq.Hosting;

namespace Reqq.Benchmarks;

/// <summary>
/// The first run of a script whose work is in lambdas or nested procedures, by a new engine each time, so nothing is compiled when
/// it starts: whether such a run moves to the IL tier while it runs (language design §11, <i>Tiering</i>,
/// <see href="https://github.com/MadQ/Reqq/issues/36">#36</see>), as one whose loop is at the top level does.
/// </summary>
/// <remarks>
/// <see cref="ExecutionTier.Tiered"/> is to come close to <see cref="ExecutionTier.Compiled"/>, which pays for the compile
/// too, before it starts. <see cref="Workload.Shared"/> is also the price of a lambda's own shared variables being in the IL tier's
/// cells before the move; <see cref="Workload.Short"/> is a script that never gets hot.
/// </remarks>
[MemoryDiagnoser]
public class LambdaTieringBenchmarks
{
	public enum Workload
	{
		/// <summary>Three million passes of a loop in a lambda called once.</summary>
		LambdaLoop,
		/// <summary>The same in a nested procedure.</summary>
		NestedLoop,
		/// <summary>A million calls of a lambda from a loop at the top level.</summary>
		LambdaCalls,
		/// <summary>A million calls of a nested procedure.</summary>
		NestedCalls,
		/// <summary>Two lambdas that .NET calls, for a million numbers.</summary>
		Linq,
		/// <summary>100,000 numbers sorted by a lambda.</summary>
		Sort,
		/// <summary>300,000 passes in a lambda over a variable it shares with a lambda inside it.</summary>
		Shared,
		/// <summary>Twenty passes with such a variable: too short to move.</summary>
		Short,
	}

	static readonly Dictionary<Workload, string> sources = new()
	{
		[Workload.LambdaLoop] = """
			work = lam (n as int) do
				total = 0
				do i = 1 to n
					total += i % 7
				end
				return total
			end
			exit work(3000000)
			""",
		[Workload.NestedLoop] = """
			exit outer(3000000)
			procedure outer(n as int) as int
				return inner()
				procedure inner() as int expose n
					total = 0
					do i = 1 to n
						total += i % 7
					end
					return total
				end
			end
			""",
		[Workload.LambdaCalls] = """
			f = lam (n as int) to n % 7 * 3 + 1
			total = 0
			do i = 1 to 1000000
				total += f(i)
			end
			exit total
			""",
		[Workload.NestedCalls] = """
			exit outer(1000000)
			procedure outer(n as int) as int
				total = 0
				do i = 1 to n
					total += inner(i)
				end
				return total
				procedure inner(x as int) as int
					return x % 7 * 3 + 1
				end
			end
			""",
		[Workload.Linq] = """
			exit Enumerable.Range(1, 1000000).Where(lam (n) to n % 7 = 3).Sum(lam (n) to n % 11 * 2)
			""",
		[Workload.Sort] = """
			numbers = List of int()
			r = 12345
			do i = 1 to 100000
				r = (r * 1103 + 12345) % 1000003
				numbers.Add(r)
			end
			numbers.Sort(lam (x, y) to x.CompareTo(y))
			exit numbers[0]
			""",
		[Workload.Shared] = Sharing(300_000),
		[Workload.Short] = Sharing(20),
	};

	static string Sharing(int passes) => $"""
		work = lam (n as int) do
			total = 0
			read = lam () to total
			do i = 1 to n
				total += i % 7
			end
			return read()
		end
		exit work({passes})
		""";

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
