using BenchmarkDotNet.Attributes;
using Reqq.Hosting;

namespace Reqq.Benchmarks;

/// <summary>
/// What an async call's real waits cost (.NET interop §3): on the interpreter, and on the IL tier before slice 5c, a body
/// blocks its script thread in each wait (slice 5b); from 5c the IL tier's body gives the thread up and goes on in a step of
/// its own, on a script thread it is handed when the wait ends. Run through <see cref="ReqqEngine"/>, so the calls get the
/// engine's own script threads, which a body that ends gives back for the next.
/// </summary>
/// <remarks>
/// <see cref="Workload.Fan"/> is many calls waiting at once, where 5b holds a thread for each; <see cref="Workload.Yields"/>
/// is one call that waits a thousand times in a row, where 5c pays a step's start and end, and a thread's hand-over, for each.
/// </remarks>
[MemoryDiagnoser]
public class AsyncBenchmarks
{
	public enum Workload
	{
		/// <summary>200 calls that each wait for a gate the main body opens once they all wait, then awaits them all.</summary>
		Fan,
		/// <summary>One call that awaits <c>Task.Yield()</c> 1,000 times: a real wait each time, done at once.</summary>
		Yields,
	}

	static readonly Dictionary<Workload, string> sources = new()
	{
		[Workload.Fan] = """
			gate = TaskCompletionSource of int()
			tasks = List of Task of int()
			do i = 1 to 200
				tasks.Add(waits(i))
			end
			gate.SetResult(1)
			total = 0
			do t over tasks
				total += await t
			end
			exit total

			async procedure waits(n as int) expose gate
				k = await gate.Task
				return n * k
			end
			""",
		[Workload.Yields] = """
			exit await yields(1000)

			async procedure yields(n as int)
				do i = 1 to n
					await Task.Yield()
				end
				return n
			end
			""",
	};

	[ParamsAllValues]
	public Workload Script { get; set; }

	[Params(ExecutionTier.Interpreter, ExecutionTier.Compiled)]
	public ExecutionTier Tier { get; set; }

	ReqqEngine engine = null!;

	[GlobalSetup]
	public void Setup()
	{
		engine = new ReqqEngine { Output = TextWriter.Null, Tier = Tier };
		engine.Allow(typeof(Task), typeof(Task<>), typeof(TaskCompletionSource<>), typeof(List<>));
		// Compiles the program once, so the benchmark measures running it; and checks it gives what it should.
		var expected = Script == Workload.Fan ? 20100 : 1000;
		var result = engine.Run(sources[Script]);
		if (!Equals(result.ExitValue, expected))
			throw new InvalidOperationException($"The {Script} program does not give {expected} on {Tier}: {string.Join("; ", result.Diagnostics)}{result.ExitValue}.");
	}

	[Benchmark]
	public object? Run() => engine.Run(sources[Script]).ExitValue;
}
