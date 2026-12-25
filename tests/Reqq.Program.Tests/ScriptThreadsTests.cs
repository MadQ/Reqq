using System.Runtime.CompilerServices;

namespace Reqq.Programs.Tests;

/// <summary>
/// The script threads <see cref="ReqqEngine.Run"/> runs scripts on (language design §12,
/// <see href="https://github.com/MadQ/Reqq/issues/4">#4</see>). Reusing threads is what makes a run
/// cheap; these tests check that reuse changes nothing else a host can see: a run still gets its
/// caller's context and only that, runs still never wait for one another, and an exception still
/// comes back as it was thrown.
/// </summary>
/// <remarks>
/// The tests call <see cref="ScriptThreads.Run"/> directly with plain delegates, not scripts: a
/// script cannot see the thread it runs on or the host's <see cref="AsyncLocal{T}"/> values, and
/// these properties belong to the threads, whatever runs on them.
/// </remarks>
public class ScriptThreadsTests
{
	static readonly AsyncLocal<string?> Ambient = new();

	/// <summary>
	/// Two runs one after the other run on the same thread: the second takes the thread the first
	/// left idle, rather than starting one (which costs about 0.75 ms).
	/// </summary>
	/// <remarks>
	/// The point of #4. A thread goes back to the idle list before its caller wakes, so a caller that
	/// runs again at once always finds it; the test runs alone, so no other test takes it meanwhile.
	/// Fails if every run starts a thread, as runs did before.
	/// </remarks>
	[Test]
	[NotInParallel]
	public async Task Runs_one_after_another_reuse_one_thread()
	{
		var first = 0;
		var second = 0;
		ScriptThreads.Run(() => first = Environment.CurrentManagedThreadId);
		ScriptThreads.Run(() => second = Environment.CurrentManagedThreadId);

		await Assert.That(second).IsEqualTo(first);
		await Assert.That(first).IsNotEqualTo(Environment.CurrentManagedThreadId).Because("a run never uses the caller's thread");
	}

	/// <summary>
	/// A run sees its caller's <see cref="AsyncLocal{T}"/> values, and nothing a run before it set on
	/// the same thread: the first run sets a value, and the second, on the reused thread, from a
	/// caller whose value is another, sees its own caller's value.
	/// </summary>
	/// <remarks>
	/// A new thread used to give a run its creator's context and nothing else; a reused thread must
	/// do the same, or one host's ambient data (a request's identity, a logging scope) would reach the
	/// next host's script. Fails if a run does not carry its caller's context (the second run would
	/// see null), or if the thread keeps a run's changes (it would see the first run's value).
	/// </remarks>
	[Test]
	[NotInParallel]
	public async Task A_run_sees_its_callers_context_and_nothing_left_by_an_earlier_run()
	{
		string? seen = "not run";
		ScriptThreads.Run(() => Ambient.Value = "left by the first run");
		Ambient.Value = "the second caller's";
		ScriptThreads.Run(() => seen = Ambient.Value);

		await Assert.That(seen).IsEqualTo("the second caller's");
	}

	/// <summary>
	/// A run started from inside a run finishes: it gets a thread of its own rather than waiting for
	/// the one its caller is using.
	/// </summary>
	/// <remarks>
	/// Once scripts can call the host, a host callback may run a script; a pool that capped its
	/// threads, or a single thread per engine, would make that inner run wait forever for the thread
	/// the outer one holds. The test nests three deep and checks that every level ran, on a different
	/// thread each. A deadlock would hang the test, so it has a timeout.
	/// </remarks>
	[Test]
	[NotInParallel]
	[Timeout(30_000)]
	public async Task A_run_inside_a_run_gets_its_own_thread(CancellationToken cancellation)
	{
		List<int> threads = [];
		ScriptThreads.Run(() =>
		{
			threads.Add(Environment.CurrentManagedThreadId);
			ScriptThreads.Run(() =>
			{
				threads.Add(Environment.CurrentManagedThreadId);
				ScriptThreads.Run(() => threads.Add(Environment.CurrentManagedThreadId));
			});
		});

		await Assert.That(threads).Count().IsEqualTo(3);
		await Assert.That(threads.Distinct()).Count().IsEqualTo(3);
	}

	/// <summary>
	/// An exception thrown on a script thread reaches the caller as the same exception, with a stack
	/// trace that still starts where it was thrown; and the thread stays usable for the next run.
	/// </summary>
	/// <remarks>
	/// A run-time error is thrown to the host as it is (language design §7), so the host must see the
	/// script's own exception, not a wrapper, and its trace must lead into the code that failed. The
	/// throw happens in a method that is not inlined, so its name is in the trace. A worker that died
	/// with the exception would fail the second half: the next run would still work, but on a new
	/// thread, so the test checks the thread too.
	/// </remarks>
	[Test]
	[NotInParallel]
	public async Task An_exception_comes_back_as_thrown_and_the_thread_lives_on()
	{
		var failing = 0;
		var caught = Assert.Throws<InvalidOperationException>(() => ScriptThreads.Run(() =>
		{
			failing = Environment.CurrentManagedThreadId;
			Fail();
		}));
		var next = 0;
		ScriptThreads.Run(() => next = Environment.CurrentManagedThreadId);

		await Assert.That(caught.Message).IsEqualTo("from the script thread");
		await Assert.That(caught.StackTrace).Contains(nameof(Fail));
		await Assert.That(next).IsEqualTo(failing);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	static void Fail() => throw new InvalidOperationException("from the script thread");
}
