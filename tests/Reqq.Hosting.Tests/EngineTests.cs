using System.Runtime.CompilerServices;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// What <see cref="ReqqEngine"/> does around a script that the conformance suite cannot see: which
/// scripts' code it keeps loaded, and the threads it runs them on. Both give the same output either
/// way; what goes wrong without them is time (a script loaded and JIT-compiled on every run, a thread
/// started for every run) or memory (code that is never unloaded).
/// </summary>
public class EngineTests
{
	/// <summary>
	/// On the IL tier, an engine keeps the code of the last 16 programs it ran loaded, and no more:
	/// after 20 different scripts, 16 script assemblies are loaded; running those 16 again loads
	/// nothing new; and once the engine is gone, nothing of it stays loaded.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is language design §11 and §12 (<see href="https://github.com/MadQ/Reqq/issues/3">#3</see>):
	/// loading and JIT-compiling a script costs about 0.9 ms, so a script run again must reuse its
	/// loaded code; and the cache is bounded, so a host that runs many scripts keeps only its recent
	/// ones. Each half fails on its own, as tried by breaking the engine on purpose: an engine that
	/// loads per run (as it did before) has 0 loaded once the collector has run; one that holds on to
	/// a script after its program has left the cache (a stray reference, such as a list of every
	/// script loaded) keeps 20. It cannot tell an engine that unloads explicitly from one that leaves
	/// it to the collector: an evicted script nobody refers to is unloaded either way.
	/// </para>
	/// <para>
	/// The scripts are <c>exit 0</c> to <c>exit 19</c>: distinct sources, so distinct programs, each
	/// checked to return its own number. Counting uses the assemblies' name, <c>ReqqScript</c>, which
	/// every compiled script has. A context unloads only after the collector has run and its loader
	/// has been finalized, so the count is taken after collecting and waiting for finalizers a few
	/// times, as the .NET documentation on unloadability does. The engine lives in a method that is
	/// not inlined, so nothing on this method's stack keeps it alive afterwards. The test runs alone,
	/// and counts only the scripts loaded while it runs, which it records as they load, weakly, so the
	/// record keeps none of them loaded: a script another test left loaded is not this engine's (one
	/// whose run was stopped in a wait stays loaded, <see href="https://github.com/MadQ/Reqq/issues/15">#15</see>),
	/// and the count would otherwise depend on which tests ran first.
	/// </para>
	/// </remarks>
	[Test]
	[NotInParallel]
	public async Task An_engine_keeps_the_code_of_its_last_16_programs_loaded_and_no_more()
	{
		AppDomain.CurrentDomain.AssemblyLoad += Record;
		(int, int) rounds;
		try
		{
			rounds = RunTwentyScriptsTwice();
		}
		finally
		{
			AppDomain.CurrentDomain.AssemblyLoad -= Record;
		}

		var (afterFirstRound, afterSecondRound) = rounds;
		await Assert.That(afterFirstRound).IsEqualTo(16).Because("the 4 oldest programs left the cache and were unloaded");
		await Assert.That(afterSecondRound).IsEqualTo(16).Because("running a cached program again loads nothing new");

		CollectUntil(() => LoadedScripts() == 0);
		await Assert.That(LoadedScripts()).IsEqualTo(0).Because("an engine that is gone keeps nothing loaded");
	}

	/// <summary>
	/// Runs <c>exit 0</c> to <c>exit 19</c> on a new engine and counts the scripts loaded once the
	/// collector has run; then runs the last 16 again and counts, without collecting, what is loaded.
	/// </summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	static (int AfterFirstRound, int AfterSecondRound) RunTwentyScriptsTwice()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Compiled };
		for (var i = 0; i < 20; i++)
			ExitWith(engine, i);
		CollectUntil(() => LoadedScripts() <= 16);
		var first = LoadedScripts();

		for (var i = 4; i < 20; i++)
			ExitWith(engine, i);
		var second = LoadedScripts();

		GC.KeepAlive(engine);
		return (first, second);
	}

	static void ExitWith(ReqqEngine engine, int value)
	{
		var result = engine.Run($"exit {value}");
		if (!Equals(result.ExitValue, value))
			throw new InvalidOperationException($"exit {value} returned {result.ExitValue}.");
	}

	/// <summary>
	/// A recursion 1,001 calls deep ends with RQ1003 on both tiers, also when the host calls from a
	/// thread with a small stack, and on every run: the engine's script threads, reused from run to
	/// run, keep the stack both tiers need to reach the limit.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is language design §7 and §12 (<see href="https://github.com/MadQ/Reqq/issues/4">#4</see>):
	/// the interpreter takes some 0.4 to 1.4 KB of stack a call, so 1,000 calls need up to some
	/// 1.5 MB; a 256 KB host thread has room for a few hundred at most. If the engine ran the script
	/// on the caller's thread, or on a reused thread with a small stack, the interpreter would stop
	/// with <see cref="InsufficientExecutionStackException"/> before the limit, while the IL tier
	/// reached it: the tiers would disagree. Three runs per tier make sure that the threads it reuses
	/// still have the stack, and the scripts' result proves the first 1,000 calls succeeded.
	/// </para>
	/// <para>
	/// The procedure is the conformance suite's <c>call-depth</c> case: <c>depth(1000)</c> returns
	/// 1000, so the RQ1003 comes from <c>depth(1001)</c>, at its 1,001st call.
	/// </para>
	/// </remarks>
	[Test]
	[NotInParallel]
	public async Task Deep_recursion_is_RQ1003_on_both_tiers_from_a_small_host_stack()
	{
		const string script = """
			say depth(1000)
			say depth(1001)

			procedure depth(n as int)
				if n = 1 then return 1
				return 1 + depth(n - 1)
			end
			""";

		List<string> outcomes = [];
		var host = new Thread(() =>
		{
			foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
			{
				for (var run = 0; run < 3; run++)
				{
					var output = new StringWriter();
					var engine = new ReqqEngine { Output = output, Tier = tier };
					try
					{
						engine.Run(script);
						outcomes.Add($"{tier}: no error");
					}
					catch (ReqqException error)
					{
						outcomes.Add($"{tier}: {output.ToString().Trim()} {error.Id}");
					}
					catch (Exception error)
					{
						outcomes.Add($"{tier}: {error.GetType().Name}");
					}
				}
			}
		}, maxStackSize: 256 * 1024);
		host.Start();
		host.Join();

		await Assert.That(outcomes).IsEquivalentTo(Enumerable.Repeat("Interpreter: 1000 RQ1003", 3).Concat(Enumerable.Repeat("Compiled: 1000 RQ1003", 3)));
	}

	/// <summary>The scripts' assemblies loaded while the cache test runs, held weakly (<see cref="Record"/>).</summary>
	static readonly ConditionalWeakTable<System.Reflection.Assembly, object> recorded = new();

	/// <summary>Records a script's assembly as it loads, so <see cref="LoadedScripts"/> counts only the cache test's own.</summary>
	static void Record(object? sender, AssemblyLoadEventArgs loaded)
	{
		if (loaded.LoadedAssembly.GetName().Name == "ReqqScript")
			recorded.AddOrUpdate(loaded.LoadedAssembly, recorded);
	}

	/// <summary>The scripts' assemblies still loaded in this process that the cache test's engine loaded.</summary>
	static int LoadedScripts() => AppDomain.CurrentDomain.GetAssemblies().Count(assembly => recorded.TryGetValue(assembly, out _));

	/// <summary>Collects and waits for finalizers until <paramref name="done"/>, at most 10 times: a context unloads over several collections.</summary>
	static void CollectUntil(Func<bool> done)
	{
		for (var i = 0; i < 10 && !done(); i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}
	}
}
