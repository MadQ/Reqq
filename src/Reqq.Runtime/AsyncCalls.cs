using System.Runtime.ExceptionServices;

namespace Reqq.Runtime;

/// <summary>
/// Where the bodies of a run's <c>async</c> calls run (.NET interop §3, slice 5b): threads with a script thread's stack,
/// which the host gives the run (<see cref="ScriptRun.Threads"/>), as it gives it the compiler that tiering uses.
/// </summary>
public abstract class ScriptThreadSource
{
	/// <summary>
	/// Runs <paramref name="work"/> on a thread of its own, at once. <paramref name="work"/> catches its own exceptions:
	/// one that escapes is a bug of the caller's.
	/// </summary>
	public abstract void Start(Action work);
}

/// <summary>
/// The helper behind <c>async procedure</c> and <c>lam async</c> (.NET interop §3, slice 5b), which both tiers call: the
/// binder lowers a call of an async procedure, and the body of an async lambda, to <see cref="Start{T}"/> with the body as
/// a lambda of no parameters. The body runs on a script thread of its own, at once, as a C# <c>async</c> method's does; its
/// caller goes on once the body finishes or first waits for a task that is not done (<see cref="Awaiting.Wait{TAwaiter}"/>),
/// and from then on the two run at once. What the body gives, throws or <c>exit</c>s with goes into the task.
/// </summary>
/// <remarks>
/// A run waits for its calls before it ends (<see cref="ScriptRun.FinishCalls"/>). With no <see cref="ScriptRun.Threads"/> (a browser,
/// WASI, or a tier run without a host) the body runs to its end on the caller's thread, its <c>await</c>s blocking. That
/// gives the same results only while a body waits for nothing its caller does after the call: one that awaits a task its
/// caller completes later (a gate the caller opens) waits for ever, as the caller never goes on (.NET interop §4).
/// </remarks>
public static class AsyncCalls
{
	/// <summary>How many calls of a run may be unfinished at once: past it, RQ1016. Each holds a thread while it waits.</summary>
	public const int Limit = 10_000;

	/// <summary>The call whose body runs on this thread, which its first real wait hands back to its caller (<see cref="Suspending"/>).</summary>
	[ThreadStatic]
	static AsyncCall? current;

	/// <summary>
	/// Starts <paramref name="body"/>, the body of an async call of <paramref name="run"/>, and returns its task once the body
	/// has finished or first waits. RQ1016 past <see cref="Limit"/> unfinished calls. A cancellation of the run while the
	/// caller waits stops the caller (RQ1010); the body stops at its own next check.
	/// </summary>
	public static Task<T> Start<T>(ScriptRun run, Func<T> body)
	{
		var call = new AsyncCall<T>(run, body);
		call.Begin();
		return call.Typed;
	}

	/// <summary><see cref="Start{T}"/> for a body that gives nothing.</summary>
	public static Task Start(ScriptRun run, Action body) => Start<object?>(run, () =>
	{
		body();
		return null;
	});

	/// <summary>
	/// Called by an <c>await</c> about to wait for a task that is not done: when the body of an async call runs on this thread
	/// and has not handed back yet, its caller goes on from here. Costs a thread-static read otherwise.
	/// </summary>
	internal static void Suspending() => current?.HandBack();

	/// <summary>One async call: its body, the event its caller waits on, and how it ended.</summary>
	internal abstract class AsyncCall(ScriptRun run)
	{
		readonly ManualResetEventSlim handedBack = new();

		/// <summary>The run the call is of, which waits for it.</summary>
		public ScriptRun Run { get; } = run;

		/// <summary>The call's task, which a script <c>await</c> marks as seen (<see cref="ScriptRun.Observe"/>).</summary>
		public abstract Task Task { get; }

		/// <summary>The body's error or <c>exit</c>, once it has ended with one.</summary>
		public ExceptionDispatchInfo? Failure { get; protected set; }

		/// <summary>Registers the call with its run, then runs the body on a script thread and waits for it to hand back, or here.</summary>
		public void Begin()
		{
			Run.Register(this);
			if (Run.Threads is { } threads)
			{
				try
				{
					threads.Start(Execute);
				}
				catch (Exception error)
				{
					// No thread, so no body to finish it: the run must not wait for it at its end.
					var unfinished = Run.Finished(this);
					// A system's limit on threads, below Reqq's own (RQ1016): the same mistake, said as a Reqq error.
					if (error is OutOfMemoryException or ThreadStartException)
						throw ReqqErrors.NoThreadForCall(unfinished);
					throw;
				}

				// The event is not disposed: the body's thread may still be inside Set when this returns (Awaiting.Wait).
				Run.Wait(handedBack);
			}
			else
			{
				Execute();
			}
		}

		/// <summary>Lets the caller go on: once, when the body first waits; and when it ends, if it never waited.</summary>
		public void HandBack()
		{
			if (!handedBack.IsSet)
				handedBack.Set();
		}

		/// <summary>Runs the body as the thread's current call, so a wait in it hands back to this call's caller and not another's.</summary>
		void Execute()
		{
			var outer = current;
			current = this;
			try
			{
				Body();
			}
			finally
			{
				current = outer;
				Run.Finished(this);
				HandBack();
			}
		}

		/// <summary>Runs the body and completes the task with what it gave, threw or <c>exit</c>ed with, never throwing.</summary>
		protected abstract void Body();
	}

	/// <summary>An async call whose body gives a <typeparamref name="T"/>.</summary>
	sealed class AsyncCall<T>(ScriptRun run, Func<T> body) : AsyncCall(run)
	{
		// Continuations not on the body's thread: an awaiting C# method goes on elsewhere, not inside the body's finally.
		readonly TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public override Task Task => completion.Task;

		/// <summary><see cref="AsyncCall.Task"/>, as the call gives it.</summary>
		public Task<T> Typed => completion.Task;

		protected override void Body()
		{
			T result;
			try
			{
				result = body();
			}
			catch (Exception error)
			{
				// Recorded with the run before the task fails, so the run's end sees it whatever it races with.
				Failure = ExceptionDispatchInfo.Capture(error);
				Run.Failed(this);
				completion.SetException(error);
				return;
			}

			completion.SetResult(result);
		}
	}
}
