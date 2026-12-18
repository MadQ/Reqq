using System.Runtime.CompilerServices;

namespace Reqq.Runtime;

/// <summary>
/// The wait behind Reqq's <c>await</c> (.NET interop §2, <i>Awaiting</i>), which blocks the script's
/// thread until what it awaits is done. The binder lowers <c>await</c> to C#'s awaitable pattern
/// around <see cref="Wait{TAwaiter}"/>, so both tiers make the same calls.
/// </summary>
public static class Awaiting
{
	/// <summary>
	/// <paramref name="awaiter"/>, once it is complete. When <paramref name="isCompleted"/> is false
	/// the thread waits until the awaiter runs the continuation it is given; its <c>GetResult</c> may
	/// then be called, and gives the result or throws the awaited work's own exception. A wait ends early when
	/// <paramref name="run"/> is cancelled, with <see cref="ReqqCanceledException"/> (<see cref="ScriptRun.Wait"/>). A run with no
	/// <see cref="ScriptRun.Threads"/> does not wait at all: RQ1017, as nothing else runs to complete the task.
	/// <paramref name="awaited"/> is the value awaited when it is an object, so the run knows which of its async calls a script
	/// <c>await</c> saw (<see cref="ScriptRun.Observe"/>); null for a struct, which no async call gives.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The continuation only sets an event, so it needs no particular thread. A <c>Task</c>'s awaiter
	/// would post it to the waiting thread's <see cref="SynchronizationContext"/>, if it had one (a
	/// script lambda the host calls on its UI thread), and the thread blocked here could never run
	/// it; so the awaiter is given it with no context current. With no context it would queue it to
	/// the current <see cref="TaskScheduler"/> instead, which inside a task on a scheduler of the host's
	/// may again need the blocked thread; so when that scheduler is not the default one, the awaiter is
	/// given it from a task on the default one. Either way it runs on the thread pool. A script thread
	/// has neither anyway. Only a task that itself needs the blocked thread (one started on a UI thread
	/// that waits for the run) can still deadlock.
	/// </para>
	/// <para>
	/// The event is not disposed: the continuation may still be inside <see cref="ManualResetEventSlim.Set()"/>
	/// when the wait returns, and an event whose wait handle was never asked for holds nothing to free.
	/// </para>
	/// </remarks>
	public static TAwaiter Wait<TAwaiter>(TAwaiter awaiter, bool isCompleted, ScriptRun run, object? awaited) where TAwaiter : INotifyCompletion
	{
		if (!isCompleted)
		{
			// Without script threads nothing else runs to complete it: RQ1017, before the body hands its caller back, as a
			// compiled body's machine says it (AsyncCalls.Machine<T>.Await), so the tiers agree.
			if (run.Threads is null)
				throw ReqqErrors.CannotWaitWithoutThreads();

			// The first real wait of an async call's body lets its caller go on (.NET interop §3, slice 5b).
			AsyncCalls.Suspending();
			var done = new ManualResetEventSlim();
			awaiter = OnCompleted(awaiter, done.Set);
			run.Wait(done);
		}

		// What the await saw: an async call's error that comes out here is the awaiting code's, not the run's.
		run.Observe(awaited);
		return awaiter;
	}

	/// <summary>
	/// Gives <paramref name="awaiter"/> <paramref name="continuation"/> so that it runs on the thread pool whatever context the
	/// caller has (see <see cref="Wait{TAwaiter}"/>), and returns it as that left it. A compiled async body's state machine
	/// gives its own the same way (<see cref="AsyncCalls.Machine{T}.Await{TAwaiter}"/>).
	/// </summary>
	internal static TAwaiter OnCompleted<TAwaiter>(TAwaiter awaiter, Action continuation) where TAwaiter : INotifyCompletion
	{
		var context = SynchronizationContext.Current;
		if (context is not null)
			SynchronizationContext.SetSynchronizationContext(null);
		try
		{
			if (TaskScheduler.Current == TaskScheduler.Default)
				awaiter.OnCompleted(continuation);
			else
				awaiter = OnCompletedFromThePool(awaiter, continuation);
		}
		finally
		{
			if (context is not null)
				SynchronizationContext.SetSynchronizationContext(context);
		}

		return awaiter;
	}

	/// <summary>
	/// Gives <paramref name="awaiter"/> its continuation from a task on the default scheduler, and
	/// returns it as that left it: a struct awaiter may keep what its <c>OnCompleted</c> set up.
	/// </summary>
	/// <remarks>
	/// With no <see cref="SynchronizationContext"/>, a <c>Task</c>'s awaiter queues its continuation
	/// to <see cref="TaskScheduler.Current"/>. Inside a task on another scheduler (one that runs a
	/// task at a time, or one that posts to a UI thread) the thread blocked in the wait may be the
	/// only one that scheduler would run it on. Inside this task the current scheduler is the default
	/// one, whether it runs on the pool or inline on the waiting thread, whose context
	/// <see cref="Wait{TAwaiter}"/> has already cleared. It is a separate method so that the closure
	/// is made only on this rare path.
	/// </remarks>
	static TAwaiter OnCompletedFromThePool<TAwaiter>(TAwaiter awaiter, Action continuation) where TAwaiter : INotifyCompletion
	{
		Task.Factory.StartNew(() => awaiter.OnCompleted(continuation), CancellationToken.None,
			TaskCreationOptions.DenyChildAttach, TaskScheduler.Default).GetAwaiter().GetResult();
		return awaiter;
	}
}
