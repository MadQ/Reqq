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
	/// then be called, and gives the result or throws the awaited work's own exception.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The continuation only sets an event, so it needs no particular thread. A <c>Task</c>'s awaiter
	/// would post it to the waiting thread's <see cref="SynchronizationContext"/>, if it had one (a
	/// script lambda the host calls on its UI thread), and the thread blocked here could never run
	/// it; so the awaiter is given it with no context current, and it runs on the thread pool. A
	/// script thread has none anyway. Only a task that itself needs the blocked thread (one started
	/// on a UI thread that waits for the run) can still deadlock.
	/// </para>
	/// <para>
	/// The event is not disposed: the continuation may still be inside <see cref="ManualResetEventSlim.Set()"/>
	/// when the wait returns, and an event whose wait handle was never asked for holds nothing to free.
	/// </para>
	/// </remarks>
	public static TAwaiter Wait<TAwaiter>(TAwaiter awaiter, bool isCompleted) where TAwaiter : INotifyCompletion
	{
		if (!isCompleted)
		{
			var done = new ManualResetEventSlim();
			var context = SynchronizationContext.Current;
			if (context is null)
				awaiter.OnCompleted(done.Set);
			else
			{
				SynchronizationContext.SetSynchronizationContext(null);
				try
				{
					awaiter.OnCompleted(done.Set);
				}
				finally
				{
					SynchronizationContext.SetSynchronizationContext(context);
				}
			}

			done.Wait();
		}

		return awaiter;
	}
}
