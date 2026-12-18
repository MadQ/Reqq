using System.Globalization;
using Reqq.Emit;
using Reqq.Interpreter;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Async slice 5c (.NET interop §3): the IL tier compiles an async body to a state machine, which gives up its thread at a
/// real wait and goes on later in a step of its own. What a script sees is the same on both tiers, which the conformance
/// suite shows (<c>cases/async/</c>); these show what only a host can see: how many threads the waiting bodies hold, a run
/// with no script threads at all, and the <see cref="ExecutionContext"/> a body goes on with.
/// </summary>
/// <remarks>
/// The scripts run through <see cref="ScriptCompiler"/> and <see cref="ScriptInterpreter"/> directly, not
/// <see cref="ReqqEngine"/>, so that a test can give the run a thread source of its own (<see cref="CountingThreads"/>) or none.
/// Every wait has a bound, so a broken behaviour fails a test instead of hanging the run.
/// </remarks>
public class AsyncMachineTests
{
	static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

	static BoundProgram Bind(string source) =>
		Binder.Bind(Parser.Parse(SourceText.From(source)), TypeScope.SafeCore.With([typeof(Gate), typeof(Gate.NoFlow), typeof(Gate.NoFlowAwaiter)]));

	/// <summary>
	/// Twenty compiled calls that wait for a task nobody has completed hold no thread while they wait, where twenty
	/// interpreted ones hold twenty; once the task completes, every one goes on and finishes, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is what slice 5c is for: a 5b body blocks its script thread in the wait, so a program with many calls waiting at
	/// once holds as many threads (and stacks). The run's thread source is a <see cref="CountingThreads"/>, which counts the
	/// work it runs while it runs. The main body starts the twenty calls in a loop; each says nothing and awaits
	/// <see cref="Gate.Task"/>, which hands back at once. The main body then asks <see cref="Gate.Settle"/> how many are
	/// still running: it waits up to two seconds for the count to reach 0, as a thread that handed back may still be on its
	/// way out of the step. The compiled tier's must reach 0: every body has stored its variables and returned its thread.
	/// The interpreter's stays at 20, every body blocked in its wait, which is the 5b behaviour the IL tier keeps only where
	/// an await is not at the top of a statement.
	/// </para>
	/// <para>
	/// The main body then opens the gate and ends; the run waits for its calls before it returns (slice 5b), so
	/// <see cref="Gate.Finished"/> is 20 once it has: each body went on after its wait (in a new step on the compiled tier),
	/// incremented it, and finished. A machine that never went on would keep the run waiting, and the bound would fail the test.
	/// </para>
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task Waiting_compiled_calls_hold_no_thread_and_all_go_on_once_the_task_completes()
	{
		const string source = """
			do i = 1 to 20
				call waits(i)
			end
			say Gate.Settle()
			Gate.Open()

			async procedure waits(n as int)
				await Gate.Task()
				Gate.Finish(n)
			end
			""";
		var program = Bind(source);
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Compiled, ExecutionTier.Interpreter])
		{
			var threads = new CountingThreads();
			Gate.Reset(threads);
			var output = new StringWriter { NewLine = "\n" };
			await Task.Run(() =>
			{
				if (tier == ExecutionTier.Compiled)
					ScriptCompiler.Run(program, output, CultureInfo.InvariantCulture, threads: threads);
				else
					ScriptInterpreter.Run(program, output, CultureInfo.InvariantCulture, threads: threads);
			}).WaitAsync(Bound);

			var holding = tier == ExecutionTier.Compiled ? "0" : "20";
			await Assert.That(output.ToString()).IsEqualTo(holding + "\n").Because($"{tier}: the threads the waiting calls hold");
			await Assert.That(Gate.Finished).IsEqualTo(20).Because($"{tier}: every call went on and finished");
		}
	}

	/// <summary>
	/// With no script threads (a browser, WASI), a compiled body that awaits what its caller does after the call still goes
	/// on: its first step runs on the caller's thread, gives it back at the wait, and the next runs where the task completes.
	/// </summary>
	/// <remarks>
	/// The body awaits <see cref="Gate.Task"/>, which only the main body completes, after the call. A 5b body run inline
	/// (what the interpreter still does without threads, .NET interop §4) waits for ever there, as its caller never goes on to
	/// open the gate; so the test runs the compiled tier only. "the caller goes on" before "body done" shows the body gave
	/// the thread back at its wait; "body done" at all shows it went on, here inside <see cref="Gate.Open"/>, on the main
	/// body's thread, where completing the task runs its continuation.
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task Without_script_threads_a_compiled_body_that_awaits_its_caller_goes_on()
	{
		const string source = """
			t = waits()
			say "the caller goes on"
			Gate.Open()
			say await t

			async procedure waits()
				await Gate.Task()
				return "body done"
			end
			""";
		Gate.Reset(null);
		var output = new StringWriter { NewLine = "\n" };
		await Task.Run(() => ScriptCompiler.Run(Bind(source), output, CultureInfo.InvariantCulture, threads: null)).WaitAsync(Bound);

		await Assert.That(output.ToString()).IsEqualTo("the caller goes on\nbody done\n");
	}

	/// <summary>
	/// An <see cref="AsyncLocal{T}"/> a body sets before a real wait is still set after it, and its caller never sees it, as
	/// with a C# <c>async</c> method, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The body sets <see cref="Gate.Local"/> through <see cref="Gate.SetLocal"/>, waits for <see cref="Gate.Unflowed"/> (a
	/// real wait of 20 ms), and reads it back. The caller reads it after the call has handed back, before the body ends, and
	/// must see its own "host": a context the body changed is the body's, not shared with its caller. The interpreter's body
	/// blocks on its own thread, in the context its call carried, and gives the same.
	/// </para>
	/// <para>
	/// What it awaits is <see cref="Gate.NoFlow"/>, whose <c>OnCompleted</c> runs the continuation on the thread pool without
	/// the context, as an awaiter written that way may. So on the compiled tier the step after the wait starts in the
	/// pool's empty context, and only the context the machine captured at the <c>await</c> gives it "body": a machine that
	/// did not run the step in it would read "none". A <see cref="Task"/> would not show that, as its awaiter carries the
	/// context to the continuation itself (the review of slice 5c1 found the test passed without the machine's capture).
	/// </para>
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task A_body_keeps_its_async_local_across_a_real_wait_and_its_caller_does_not_see_it_on_both_tiers()
	{
		const string source = """
			t = sets()
			say "caller" Gate.GetLocal()
			say await t

			async procedure sets()
				Gate.SetLocal("body")
				await Gate.Unflowed(20)
				return "body" Gate.GetLocal()
			end
			""";
		var program = Bind(source);
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Compiled, ExecutionTier.Interpreter])
		{
			var threads = new CountingThreads();
			Gate.Reset(threads);
			var output = new StringWriter { NewLine = "\n" };
			await Task.Run(() =>
			{
				Gate.Local.Value = "host";
				if (tier == ExecutionTier.Compiled)
					ScriptCompiler.Run(program, output, CultureInfo.InvariantCulture, threads: threads);
				else
					ScriptInterpreter.Run(program, output, CultureInfo.InvariantCulture, threads: threads);
			}).WaitAsync(Bound);

			await Assert.That(output.ToString()).IsEqualTo("caller host\nbody body\n").Because($"{tier}: each sees its own value");
		}
	}

	/// <summary>
	/// A compiled body whose host's thread source fails when the body should go on after a wait ends with that error, which
	/// its caller's <c>await</c> then throws, rather than never ending and keeping the run waiting for it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="ClosingThreads"/> gives the call its first thread and throws for the next, which the state machine asks for
	/// when the wait for <see cref="Gate.Later"/> ends. That request is made in the awaiter's continuation, on the thread pool,
	/// where nothing would catch the error: before the review of slice 5c1 only <see cref="OutOfMemoryException"/> and
	/// <see cref="ThreadStartException"/> were handled there, and anything else escaped and left the call unfinished, so the run
	/// waited for it until the bound failed the test.
	/// </para>
	/// <para>
	/// The <c>catch</c> in the script takes the error at the <c>await</c>, which shows it went into the call's task, as a body's
	/// own error does. The compiled tier only: the interpreter's body waits on its thread and never asks for another.
	/// </para>
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task A_compiled_body_whose_thread_source_fails_on_going_on_ends_with_that_error()
	{
		const string source = """
			try
				say await waits()
			catch e as InvalidOperationException
				say "caught" e.Message
			end

			async procedure waits()
				await Gate.Later(20)
				return "not reached"
			end
			""";
		var program = Binder.Bind(Parser.Parse(SourceText.From(source)), TypeScope.SafeCore.With([typeof(Gate), typeof(InvalidOperationException)]));
		var output = new StringWriter { NewLine = "\n" };
		await Task.Run(() => ScriptCompiler.Run(program, output, CultureInfo.InvariantCulture, threads: new ClosingThreads())).WaitAsync(Bound);

		await Assert.That(output.ToString()).IsEqualTo("caught the thread source is closed\n");
	}
}

/// <summary>
/// A thread source for <see cref="AsyncMachineTests"/> that runs its first piece of work, a call's first step, and throws
/// <see cref="InvalidOperationException"/> for any after it, as a host's source being shut down might.
/// </summary>
sealed class ClosingThreads : ScriptThreadSource
{
	int started;

	public override void Start(Action work)
	{
		if (Interlocked.Increment(ref started) > 1)
			throw new InvalidOperationException("the thread source is closed");
		var context = ExecutionContext.Capture();
		new Thread(() =>
		{
			if (context is null)
				work();
			else
				ExecutionContext.Run(context, static state => ((Action)state!)(), work);
		}, 16 * 1024 * 1024) { IsBackground = true }.UnsafeStart();
	}
}

/// <summary>
/// A thread source for <see cref="AsyncMachineTests"/> that counts the work running on it: a new thread for each piece of
/// work, as a host with no idle threads starts one, counted from the start of the work to its end.
/// </summary>
sealed class CountingThreads : ScriptThreadSource
{
	int running;

	/// <summary>How many pieces of work are running now.</summary>
	public int Running => Volatile.Read(ref running);

	public override void Start(Action work)
	{
		// Counted before the thread starts, so a caller that asks at once sees the work it just handed over.
		Interlocked.Increment(ref running);
		var context = ExecutionContext.Capture();
		new Thread(() =>
		{
			try
			{
				if (context is null)
					work();
				else
					ExecutionContext.Run(context, static state => ((Action)state!)(), work);
			}
			finally
			{
				Interlocked.Decrement(ref running);
			}
		}, 16 * 1024 * 1024) { IsBackground = true }.UnsafeStart();
	}
}

/// <summary>What the scripts of <see cref="AsyncMachineTests"/> ask of their host: a task only they complete, and counts.</summary>
public static class Gate
{
	static TaskCompletionSource gate = new();
	static CountingThreads? threads;
	static int finished;

	/// <summary>A value that flows with the <see cref="ExecutionContext"/>, which a body sets.</summary>
	public static readonly AsyncLocal<string?> Local = new();

	/// <summary>A new gate, and the thread source whose work <see cref="Settle"/> counts.</summary>
	internal static void Reset(CountingThreads? source)
	{
		gate = new TaskCompletionSource();
		threads = source;
		finished = 0;
	}

	/// <summary>How many calls have called <see cref="Finish"/>.</summary>
	internal static int Finished => Volatile.Read(ref finished);

	/// <summary>The task that is done once <see cref="Open"/> is called.</summary>
	public static Task Task() => gate.Task;

	/// <summary>Completes <see cref="Task"/>.</summary>
	public static void Open() => gate.TrySetResult();

	/// <summary>Counts a call that went on after the gate opened.</summary>
	public static void Finish(int n) => Interlocked.Increment(ref finished);

	/// <summary>
	/// The work still running on the thread source: once it reaches 0, or after two seconds of not reaching it, which is what
	/// work blocked in a wait gives.
	/// </summary>
	public static int Settle()
	{
		var until = DateTime.UtcNow.AddSeconds(2);
		while (threads!.Running > 0 && DateTime.UtcNow < until)
			Thread.Sleep(10);
		return threads.Running;
	}

	/// <summary>A task done after <paramref name="delay"/> milliseconds.</summary>
	public static Task Later(int delay) => System.Threading.Tasks.Task.Delay(delay);

	/// <summary>Something to await that is done after <paramref name="delay"/> milliseconds, and that does not flow the context.</summary>
	public static NoFlow Unflowed(int delay) => new(delay);

	/// <summary>
	/// An awaitable whose continuation runs on the thread pool without the <see cref="ExecutionContext"/> of whoever awaited
	/// it (<see cref="ThreadPool.UnsafeQueueUserWorkItem(WaitCallback, object?)"/>): what a state machine must make up for by
	/// running its next step in the context it captured itself.
	/// </summary>
	public readonly struct NoFlow(int delay)
	{
		/// <summary>The awaiter, never complete until its continuation has run.</summary>
		public NoFlowAwaiter GetAwaiter() => new(delay);
	}

	/// <summary>The awaiter of <see cref="NoFlow"/>.</summary>
	public readonly struct NoFlowAwaiter(int delay) : System.Runtime.CompilerServices.INotifyCompletion
	{
		/// <summary>Never: every await of it is a real wait.</summary>
		public bool IsCompleted => false;

		/// <summary>Runs <paramref name="continuation"/> on the pool after the delay, in the pool's own empty context.</summary>
		public void OnCompleted(Action continuation)
		{
			var wait = delay;
			ThreadPool.UnsafeQueueUserWorkItem(_ =>
			{
				Thread.Sleep(wait);
				continuation();
			}, null);
		}

		/// <summary>Nothing.</summary>
		public void GetResult() { }
	}

	/// <summary>Sets <see cref="Local"/>.</summary>
	public static void SetLocal(string value) => Local.Value = value;

	/// <summary><see cref="Local"/>, or "none".</summary>
	public static string GetLocal() => Local.Value ?? "none";
}
