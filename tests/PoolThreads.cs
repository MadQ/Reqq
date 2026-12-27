using System.Runtime.CompilerServices;

/// <summary>Gives every test project's thread pool room for tests that block its threads.</summary>
/// <remarks>
/// Many tests wait for a program they started, or for a run of a script, and hold a pool thread meanwhile. The pool starts with one thread for each
/// processor and then adds them slowly, so whatever goes on after an <c>await</c>, in a test or in what it tests, waited seconds for one, and a
/// time limit that is there for a hang ran out: more often on a computer with few processors, as GitHub's.
/// </remarks>
static class PoolThreads
{
	[ModuleInitializer]
	internal static void Raise()
	{
		ThreadPool.GetMinThreads(out var workers, out var ports);
		ThreadPool.SetMinThreads(Math.Max(workers, 256), ports);
	}
}
