using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Reqq.Programs;

/// <summary>
/// The threads scripts run on (language design §12): each has a 16 MB stack, room for
/// <see cref="Runtime.ReqqException.MaxCallDepth"/> calls on either tier some ten times over (the
/// interpreter takes up to some 1.4 KB of stack a call; the system commits only the pages a run
/// touches, so the size costs address space, not memory). A thread that finishes a run waits for the next,
/// and ends after <see cref="IdleTimeout"/> without one: a host that runs scripts often starts a
/// thread rarely, and starting one costs about 0.75 ms (<see href="https://github.com/MadQ/Reqq/issues/4">#4</see>).
/// </summary>
/// <remarks>
/// <para>
/// There is no limit on the number of threads: a run that finds no idle thread starts a new one, as
/// every run once did. So runs from several host threads at once never wait for one another, and a
/// run started from inside another (a host callback that runs a script) cannot deadlock waiting for
/// a thread its own caller holds.
/// </para>
/// <para>
/// Shared by every engine in the process. The threads are background threads, so they never keep
/// the process alive. Each run carries its caller's <see cref="ExecutionContext"/>, as a new thread
/// would, so a host's <see cref="AsyncLocal{T}"/> values reach the script; a thread itself is
/// started without one, so nothing of the host that started it stays with it.
/// </para>
/// <para>
/// Lock order: a worker's own lock, then <see cref="gate"/>, never the other way.
/// </para>
/// </remarks>
public static class ScriptThreads
{
	const int StackSize = 16 * 1024 * 1024;

	/// <summary>How long a thread waits for another run before it ends.</summary>
	static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

	static readonly Lock gate = new();

	/// <summary>The idle threads, the most recently idle last: busy threads stay warm, and rarely used ones time out.</summary>
	static readonly List<Worker> idle = [];

	/// <summary>Runs <paramref name="work"/> on a script thread and waits for it; rethrows what it threw, with its stack trace.</summary>
	public static void Run(Action work)
	{
		var job = new Job(work, ExecutionContext.Capture(), completion: null);
		Start(job);
		job.Wait();
		job.Error?.Throw();
	}

	/// <summary>
	/// Runs <paramref name="work"/> on a script thread without waiting for it: the task completes when it is done, or
	/// with what it threw (<c>ReqqEngine.RunAsync</c>, language design §12).
	/// </summary>
	/// <remarks>
	/// The task's continuations run asynchronously, so none runs on the script thread: the host's code that awaits the
	/// task goes on where it chose to, and the thread is free for the next run.
	/// </remarks>
	public static Task RunAsync(Action work)
	{
		var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		Start(new Job(work, ExecutionContext.Capture(), completion));
		return completion.Task;
	}

	/// <summary>
	/// Where the bodies of a run's <c>async</c> calls start (.NET interop §3, 5b): these threads, each body with its caller's
	/// <see cref="ExecutionContext"/>, as a C# <c>async</c> method keeps it; none in a browser or under WASI, which run scripts on
	/// the caller's thread, and so each body to its end on its caller's.
	/// </summary>
	public static Runtime.ScriptThreadSource? ForAsyncCalls { get; } = OperatingSystem.IsBrowser() || OperatingSystem.IsWasi() ? null : new AsyncCallThreads();

	/// <summary><see cref="ForAsyncCalls"/> with a host's limit on unfinished calls (<c>ReqqEngine.AsyncCallLimit</c>), made for a run whose host set one.</summary>
	public static Runtime.ScriptThreadSource? ForAsyncCallsWith(int limit) =>
		limit == Runtime.AsyncCalls.Limit || ForAsyncCalls is null ? ForAsyncCalls : new AsyncCallThreads { CallLimit = limit };

	/// <summary>The script threads, as the run gives them to its async calls.</summary>
	sealed class AsyncCallThreads : Runtime.ScriptThreadSource
	{
		// Nobody waits for the job: the body tells its caller and its task itself (AsyncCalls).
		public override void Start(Action work) => ScriptThreads.Start(new Job(work, ExecutionContext.Capture(), completion: null));
	}

	/// <summary>Hands <paramref name="job"/> to an idle script thread, or to a new one when none is idle.</summary>
	static void Start(Job job)
	{
		Worker? worker = null;
		lock (gate)
		{
			if (idle.Count > 0)
			{
				worker = idle[^1];
				idle.RemoveAt(idle.Count - 1);
			}
		}

		if (worker is null)
			Worker.Start(job);
		else
			worker.Hand(job);
	}

	/// <summary>
	/// One run: the work, the caller's context, and what it threw; and the task that says it is done, for a caller that does
	/// not wait (<see cref="RunAsync"/>), or none, for one that waits (<see cref="Wait"/>).
	/// </summary>
	sealed class Job(Action work, ExecutionContext? context, TaskCompletionSource? completion)
	{
		// Waited for on its own monitor, which nothing else locks: Monitor.Wait and Pulse need a monitor, which a
		// System.Threading.Lock does not take, and a separate object for it would cost every job an allocation (each step
		// of an async body is a job, .NET interop §3, 5c).
		bool finished;

		public ExceptionDispatchInfo? Error { get; private set; }

		public void Execute()
		{
			try
			{
				if (context is null)
					Work();
				else
					ExecutionContext.Run(context, static state => ((Job)state!).Work(), this);
			}
			catch (Exception e)
			{
				Error = ExceptionDispatchInfo.Capture(e);
			}
		}

		/// <summary>
		/// The work, whose cancellation is caught here, apart from its errors. A debugger with <i>Just My Code</i> stops at an exception that leaves
		/// the script, as if it were the script's mistake, and a Ctrl+C is none; the attribute tells it to pass over what this method catches.
		/// </summary>
		/// <remarks>
		/// Errors go on to <see cref="Execute"/>, so a debugger still stops where one was thrown, with the script's variables there to see:
		/// <see cref="Debugger.BreakForUserUnhandledException"/> in a catch of them all would stop only after the script's frames are gone. Within
		/// <see cref="ExecutionContext.Run"/>, which catches and throws again what gets to it, so the debugger would never see a catch around it.
		/// </remarks>
		[DebuggerDisableUserUnhandledExceptions]
		[MethodImpl(MethodImplOptions.NoInlining)]
		void Work()
		{
			try
			{
				work();
			}
			catch (Runtime.ReqqCanceledException e)
			{
				Error = ExceptionDispatchInfo.Capture(e);
			}
		}

		public void Complete()
		{
			if (completion is not null)
			{
				// The exception keeps the stack trace it was thrown with, as it does when Wait's caller rethrows it.
				if (Error is null)
					completion.SetResult();
				else
					completion.SetException(Error.SourceException);
				return;
			}

			lock (this)
			{
				finished = true;
				Monitor.PulseAll(this);
			}
		}

		public void Wait()
		{
			lock (this)
			{
				while (!finished)
					Monitor.Wait(this);
			}
		}
	}

	/// <summary>A script thread: runs the job it is handed, goes idle, and ends when idle too long.</summary>
	sealed class Worker
	{
		readonly object handOver = new();
		Job? next;

		Worker(Job first) => next = first;

		/// <summary>Starts a new thread on <paramref name="first"/>.</summary>
		public static void Start(Job first)
		{
			var worker = new Worker(first);
			// UnsafeStart: the thread takes no execution context of its own, each job brings one.
			new Thread(worker.Loop, StackSize) { Name = "Reqq script", IsBackground = true }.UnsafeStart();
		}

		/// <summary>Hands <paramref name="job"/> to this idle thread, which the caller has just taken off the idle list.</summary>
		public void Hand(Job job)
		{
			lock (handOver)
			{
				next = job;
				Monitor.Pulse(handOver);
			}
		}

		void Loop()
		{
			while (RunNext())
			{
			}
		}

		/// <summary>
		/// Waits for a job and runs it; false when the thread has been idle too long and is to end.
		/// </summary>
		/// <remarks>
		/// A method of its own, never inlined, so that nothing of a finished job stays on the stack of an
		/// idle thread: a job's work refers to its engine, and through it to the engine's loaded
		/// scripts, which would stay loaded for as long as the thread waits.
		/// </remarks>
		[MethodImpl(MethodImplOptions.NoInlining)]
		bool RunNext()
		{
			// A short spin before the wait: an async body that goes on a few microseconds after it gave up this thread (a
			// wait that was nearly done) is handed to the thread that went idle last, this one, which then takes it without
			// the kernel's wake-up. Stops before the spin would yield the processor.
			var spin = new SpinWait();
			while (Volatile.Read(ref next) is null && !spin.NextSpinWillYield)
				spin.SpinOnce();

			Job job;
			lock (handOver)
			{
				while (next is null)
				{
					// Timed out: end, unless a caller took this thread off the idle list meanwhile and is
					// about to hand it a job (it waits for this lock, released by the next Wait).
					if (!Monitor.Wait(handOver, IdleTimeout) && next is null && Retire())
						return false;
				}

				job = next;
				next = null;
			}

			job.Execute();
			// Idle before the caller wakes, so a host that runs scripts one after another finds this thread.
			lock (gate)
				idle.Add(this);
			job.Complete();
			return true;
		}

		/// <summary>Takes this thread off the idle list; false when a caller already took it.</summary>
		bool Retire()
		{
			lock (gate)
				return idle.Remove(this);
		}
	}
}
