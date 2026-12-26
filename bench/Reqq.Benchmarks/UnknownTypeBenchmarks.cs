using BenchmarkDotNet.Attributes;
using Reqq.Hosting;

namespace Reqq.Benchmarks;

/// <summary>
/// Checking a script that names a type there is none of, which searches every loaded assembly for one to suggest (#39), and one
/// that names a granted type, which doesn't, for comparison.
/// </summary>
/// <remarks>
/// These are later searches, with all types loaded. The first one of a process costs far more, which a benchmark that runs
/// many times in one process can't show.
/// </remarks>
[MemoryDiagnoser]
public class UnknownTypeBenchmarks
{
	readonly ReqqEngine engine = new();

	[Benchmark(Baseline = true)]
	public RunResult Granted() => engine.Check("x as StringBuilder = null");

	[Benchmark]
	public RunResult Unknown() => engine.Check("x as NoSuchType = null");
}
