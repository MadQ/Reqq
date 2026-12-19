using System.Runtime.CompilerServices;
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

	/// <summary>
	/// How many <c>async</c> calls of a run may be unfinished at once: past it, RQ1016 (.NET interop §3, slice 5b). The host's
	/// (<c>ReqqEngine.AsyncCallLimit</c>), <see cref="AsyncCalls.Limit"/> by default; the same on both tiers, whether a call holds a
	/// thread or not. A run without script threads has none to carry its host's limit, so <see cref="AsyncCalls.Limit"/> applies:
	/// its bodies run to their end on their caller's thread, so its calls are unfinished only while one calls another, and the
	/// default bounds how deep those calls go.
	/// </summary>
	public int CallLimit { get; init; } = AsyncCalls.Limit;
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
/// WASI, or a tier run without a host) the body runs to its end on the caller's thread, on both tiers: an <c>await</c> there of
/// a task that is not done is RQ1017 (<see cref="Awaiting.Wait{TAwaiter}"/>, <see cref="Machine{T}.Await{TAwaiter}"/>), as
/// nothing else runs to complete it (.NET interop §3, slice 5c, <i>Without script threads</i>).
/// </remarks>
public static class AsyncCalls
{
	/// <summary>
	/// How many calls of a run may be unfinished at once unless its host says otherwise (<see cref="ScriptThreadSource.CallLimit"/>):
	/// past it, RQ1016. An interpreted call holds a thread while it waits; a compiled one, suspended, holds none, and counts all
	/// the same, so the tiers agree.
	/// </summary>
	public const int Limit = 10_000;

	/// <summary>The call whose body runs on this thread, which its first real wait hands back to its caller (<see cref="Suspending"/>).</summary>
	[ThreadStatic]
	static AsyncCall? current;

	/// <summary>
	/// Starts <paramref name="body"/>, the body of an async call of <paramref name="run"/>, and returns its task once the body
	/// has finished or first waits. RQ1016 past the run's limit of unfinished calls (<see cref="ScriptThreadSource.CallLimit"/>). A cancellation of the run while the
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

	/// <summary>
	/// One async call: its body, the event its caller waits on, and how it ended. Public only as the base of
	/// <see cref="Machine{T}"/>, which compiled code derives from; nothing of it is public.
	/// </summary>
	public abstract class AsyncCall
	{
		readonly ManualResetEventSlim handedBack = new();

		private protected AsyncCall(ScriptRun run) => Run = run;

		/// <summary>The run the call is of, which waits for it.</summary>
		internal ScriptRun Run { get; }

		/// <summary>The call's task, which a script <c>await</c> marks as seen (<see cref="ScriptRun.Observe"/>).</summary>
		internal abstract Task Task { get; }

		/// <summary>The body's error or <c>exit</c>, once it has ended with one.</summary>
		internal ExceptionDispatchInfo? Failure { get; private protected set; }

		/// <summary>Registers the call with its run, then runs the body on a script thread and waits for it to hand back, or here.</summary>
		internal void Begin()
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
						throw ReqqErrors.NoThreadForCall(unfinished, threads.CallLimit);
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
		internal void HandBack()
		{
			if (!handedBack.IsSet)
				handedBack.Set();
		}

		/// <summary>Runs the body as the thread's current call, so a wait in it hands back to this call's caller and not another's.</summary>
		private protected virtual void Execute()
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
		private protected abstract void Body();
	}

	/// <summary>An async call whose body gives a <typeparamref name="T"/>.</summary>
	sealed class AsyncCall<T>(ScriptRun run, Func<T> body) : AsyncCall(run)
	{
		// Continuations not on the body's thread: an awaiting C# method goes on elsewhere, not inside the body's finally.
		readonly TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

		internal override Task Task => completion.Task;

		/// <summary><see cref="AsyncCall.Task"/>, as the call gives it.</summary>
		public Task<T> Typed => completion.Task;

		private protected override void Body()
		{
			T result;
			// The body's own trace flow, a copy of its starter's (language design §7, Whose setting): put back after, for a body run
			// on its caller's thread, in its caller's execution context.
			var tracer = Run.Tracer;
			var flow = tracer?.Fork();
			// The run's code runs here, so an exit in the body unwinds into the run, through the call (ScriptRun.Exiting).
			Run.Arrive(main: false);
			try
			{
				result = body();
			}
			catch (Exception error)
			{
				Run.Depart();
				tracer?.Join(flow);
				// Recorded with the run before the task fails, so the run's end sees it whatever it races with.
				Failure = ExceptionDispatchInfo.Capture(error);
				Run.Failed(this);
				completion.SetException(error);
				return;
			}

			Run.Depart();
			tracer?.Join(flow);
			completion.SetResult(result);
		}
	}

	/// <summary>
	/// An async call whose body the IL tier compiled to a state machine (.NET interop §3, slice 5c), which gives up its thread
	/// at every real wait: the body runs in steps (<see cref="Step"/>), each from where the last stopped (<see cref="State"/>), on
	/// a script thread, as a 5b body does. Compiled code derives a class from it for each async body, whose fields hold the
	/// body's variables while it waits.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A step that stops at an <c>await</c> gives its awaiter the continuation (<see cref="Await{TAwaiter}"/>) before it stores
	/// its variables and returns, so the continuation may run first: the next step starts only once both have happened, the
	/// step's return and the wake, whichever is last. A cancellation of the run wakes it too, and the step throws RQ1010 at
	/// the <c>await</c> (<see cref="Resumed"/>), as a blocking wait does; the task awaited goes on.
	/// </para>
	/// <para>
	/// Each step after the first runs in the <see cref="ExecutionContext"/> the await had, as a C# <c>async</c> method's does, so
	/// an <see cref="AsyncLocal{T}"/> the body set is still set. With no <see cref="ScriptRun.Threads"/>, the one step runs on
	/// the caller's thread to the body's end, as there is no real wait: an <c>await</c> of a task that is not done is RQ1017.
	/// </para>
	/// </remarks>
	public abstract class Machine<T> : AsyncCall
	{
		// As AsyncCall<T>'s: continuations not on the body's thread.
		readonly TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>Where the next step starts: 0 at the body's start; at an <c>await</c>, its number, which the compiled step stores.</summary>
		public int State;

		/// <summary>What the body returned, which the compiled step stores as it ends.</summary>
		public T Result = default!;

		/// <summary>
		/// For a body compiled with and without tracing: whether the call runs the copy with it, which its first step picks by the
		/// setting and every later step keeps, as the interpreter keeps the copy a call picked through its waits.
		/// </summary>
		public bool Traced;

		/// <summary>The awaiter's continuation, made once.</summary>
		Action? wake;

		/// <summary>What a script thread runs for the next step, made once.</summary>
		Action? execute;

		/// <summary>At a wait: 2, for the step's return and the wake; the one that takes it to 0 runs the next step.</summary>
		int gate;

		/// <summary>At a wait: 0 until woken, then <see cref="Completed"/> or <see cref="Canceled"/>, whichever came first.</summary>
		int woken;

		const int Completed = 1, Canceled = 2;

		/// <summary>The token of the cancellation that woke it.</summary>
		CancellationToken canceledBy;

		CancellationTokenRegistration registration;

		/// <summary>The context the wait had, which the next step runs in; null when its flow was suppressed.</summary>
		ExecutionContext? context;

		/// <summary>The last step's answer, out of <see cref="ExecutionContext.Run"/>.</summary>
		bool finished;

		/// <summary>A call of <paramref name="run"/>, not started yet: the compiled code stores its arguments, then calls <see cref="Start"/>.</summary>
		protected Machine(ScriptRun run) : base(run) { }

		internal override Task Task => completion.Task;

		/// <summary>
		/// Starts the body, as <see cref="AsyncCalls.Start{T}"/> starts a 5b one, and returns its task once the body has finished or
		/// first waits. RQ1016 past the run's limit of unfinished calls (<see cref="ScriptThreadSource.CallLimit"/>).
		/// </summary>
		public Task<T> Start()
		{
			Begin();
			return completion.Task;
		}

		/// <summary>
		/// Runs the body from <see cref="State"/> to its end or its next real wait: true when it ended, with <see cref="Result"/>
		/// stored; false when it waits, its variables stored and <see cref="Await{TAwaiter}"/> called. Its errors are thrown.
		/// </summary>
		protected abstract bool Step();

		/// <summary>
		/// Called by a step about to stop at an <c>await</c> of <paramref name="awaiter"/>, which is not complete: gives it the
		/// continuation that runs the next step, with no <see cref="SynchronizationContext"/>, as <see cref="Awaiting.Wait{TAwaiter}"/>
		/// gives its own, and lets a cancellation of the run wake the body instead.
		/// </summary>
		public void Await<TAwaiter>(ref TAwaiter awaiter) where TAwaiter : INotifyCompletion
		{
			// Without script threads a body does not suspend: nothing else runs to complete what it awaits (RQ1017, as
			// Awaiting.Wait says it). Thrown before anything is set, so the step ends as at any error.
			if (Run.Threads is null)
				throw ReqqErrors.CannotWaitWithoutThreads();

			gate = 2;
			woken = 0;
			context = ExecutionContext.Capture();
			awaiter = Awaiting.OnCompleted(awaiter, wake ??= Wake);
			// After the awaiter's: a token already cancelled runs the callback here, and the awaiter's wake may come first.
			var token = Run.Cancellation.Watched;
			if (token.CanBeCanceled)
				registration = token.UnsafeRegister(static (state, token) => ((Machine<T>)state!).Cancel(token), this);
		}

		/// <summary>Called by a step as it goes on after an <c>await</c> it stopped at: RQ1010 when the run's cancellation woke it.</summary>
		public void Resumed()
		{
			if (woken == Canceled)
				throw Run.Cancellation.WaitCanceled(canceledBy);
		}

		void Wake()
		{
			if (Interlocked.CompareExchange(ref woken, Completed, 0) == 0)
				Arrive();
		}

		void Cancel(CancellationToken token)
		{
			if (Interlocked.CompareExchange(ref woken, Canceled, 0) != 0)
				return;
			canceledBy = token;
			Arrive();
		}

		/// <summary>The wake's half of <see cref="gate"/>: the next step, on a script thread, when the step has returned already.</summary>
		void Arrive()
		{
			if (Interlocked.Decrement(ref gate) != 0)
				return;
			// Only a run with script threads gets here: without them Await throws RQ1017 before it arranges a wake.
			var threads = Run.Threads;
			System.Diagnostics.Debug.Assert(threads is not null, "A machine woke in a run without script threads, where it never suspends.");

			try
			{
				threads!.Start(execute ??= Execute);
			}
			catch (Exception error) when (error is OutOfMemoryException or ThreadStartException)
			{
				// No thread for it now: it goes on here, on the thread that woke it, rather than never.
				Execute();
			}
			catch (Exception error)
			{
				// A host's own thread source that failed otherwise (one it is shutting down): the call ends with that error,
				// as a body's own would, rather than never ending and keeping its run waiting. Not thrown on: this is the
				// awaiter's continuation or the run's cancellation callback, where nothing would catch it. No step takes the
				// wait's registration back now, and a host's long-lived token would keep the call alive through it.
				registration.Dispose();
				registration = default;
				Fail(error);
			}
		}

		/// <summary>The call ended by <paramref name="error"/>: recorded with the run before the task fails, as <see cref="AsyncCall{T}"/>'s.</summary>
		void Fail(Exception error)
		{
			Failure = ExceptionDispatchInfo.Capture(error);
			Run.Failed(this);
			completion.SetException(error);
			End();
		}

		private protected override void Execute()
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
			}
		}

		/// <summary>
		/// Steps until the body ends or waits for a wake that has not come; the end completes the task, as
		/// <see cref="AsyncCall{T}"/>'s body does. A wake that came before the step returned goes on here.
		/// </summary>
		private protected override void Body()
		{
			// As AsyncCall<T>'s: the run's code runs here, for each wake's steps.
			Run.Arrive(main: false);
			try
			{
				Steps();
			}
			finally
			{
				Run.Depart();
			}
		}

		/// <summary>The steps of <see cref="Body"/>, until the body ends or waits for a wake that has not come.</summary>
		void Steps()
		{
			while (true)
			{
				try
				{
					if (State == 0)
					{
						// As AsyncCall<T>'s: a trace flow of its own, which the context a wait captures carries on to the later steps.
						var tracer = Run.Tracer;
						var flow = tracer?.Fork();
						try
						{
							finished = Step();
						}
						finally
						{
							tracer?.Join(flow);
						}
					}
					else
					{
						registration.Dispose();
						registration = default;
						if (context is null)
							finished = Step();
						else
							ExecutionContext.Run(context, static state => ((Machine<T>)state!).finished = ((Machine<T>)state!).Step(), this);
					}
				}
				catch (Exception error)
				{
					Fail(error);
					return;
				}

				if (finished)
				{
					var result = Result;
					Result = default!;
					completion.SetResult(result);
					End();
					return;
				}

				// It waits: its caller goes on, once; and the step's half of the gate.
				HandBack();
				if (Interlocked.Decrement(ref gate) != 0)
					return;
			}
		}

		void End()
		{
			context = null;
			Run.Finished(this);
			HandBack();
		}
	}
}
