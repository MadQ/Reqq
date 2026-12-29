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
	/// <summary>Only a hang takes this long. Ten seconds was not enough on a computer that runs every test project at once.</summary>
	static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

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
	/// Waiting calls of an <c>async</c> nested procedure (language design §7, <i>Nested procedures</i>) hold no thread on the
	/// compiled tier either, though the procedure around it has returned, and go on with what they expose once the task completes.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A nested procedure is called through a delegate, whose body the IL tier does not know at the call. Had the binder wrapped
	/// each call, as it does a call of a script's async procedure, the state machine would be the wrapper, blocked in a delegate
	/// call for the whole wait: every result would be right, and each call would hold a thread. So only this count shows that the
	/// procedure's own body became the machine.
	/// </para>
	/// <para>
	/// The set-up is <see cref="Waiting_compiled_calls_hold_no_thread_and_all_go_on_once_the_task_completes"/>'s, twenty calls
	/// counted by a <see cref="CountingThreads"/>, with the calls made by <c>outer</c>, which returns before the gate opens. Each
	/// call uses its parameter and the exposed <c>offset</c> after its wait, so that a machine that lost them would fail there;
	/// that their values are right is <c>cases/nested/async-outlives</c>'s to show. <see cref="Gate.Finished"/> at 20 says every
	/// one went on.
	/// </para>
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task Waiting_compiled_calls_of_a_nested_procedure_hold_no_thread()
	{
		const string source = """
			outer()
			say Gate.Settle()
			Gate.Open()

			procedure outer
				offset = 100
				do i = 1 to 20
					call waits(i)
				end

				async procedure waits(n as int) expose offset
					await Gate.Task()
					Gate.Finish(offset + n)
				end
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
	/// Compiled calls that wait deep in an expression, in a <c>try</c>, in a <c>finally</c>, and in a <c>do over</c> in a
	/// <c>try</c> hold no thread while they wait either (slice 5c2), where interpreted ones hold one each; once the task
	/// completes, every one goes on and finishes, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Until slice 5c2 the IL tier gave up the thread only at an await that was a whole statement outside every protected
	/// block: these four places blocked, as the interpreter does. The conformance suite shows that what a script sees there is
	/// the same on both tiers (<c>cases/async/expressions</c>, <c>cases/async/protected</c>, <c>cases/async/finally</c>); only the thread count shows that
	/// the compiled step really stopped, and so only a host can check it.
	/// </para>
	/// <para>
	/// The set-up is <see cref="Waiting_compiled_calls_hold_no_thread_and_all_go_on_once_the_task_completes"/>'s: a
	/// <see cref="CountingThreads"/> source counts the work running on it, the main body starts the calls, asks
	/// <see cref="Gate.Settle"/> how many still run, and opens the gate. Twenty-four calls, six at each place, chosen by
	/// <c>n % 4</c>, so that a place that still blocks shows as a multiple of 6 rather than hiding in a total. Each waits for
	/// <see cref="Gate.Value"/>, a task with a result, as an await deep in an expression needs a value: in an addition that is
	/// an argument; in a <c>try</c> whose <c>finally</c> must run once, after the wait; in a <c>finally</c>, which then runs
	/// after its block (<see cref="Reqq.Semantics.Binding.BoundTryFinally.Awaits"/>); and in a walk over a one-element list,
	/// whose enumerator is a disposable struct and so sits in a protected block of its own. A call counts itself with
	/// <see cref="Gate.Finish"/> only after its wait, so <see cref="Gate.Finished"/> at 24 says that every one went on.
	/// </para>
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task Compiled_calls_waiting_in_an_expression_a_try_a_finally_or_a_walk_hold_no_thread()
	{
		const string source = """
			do i = 1 to 24
				call waits(i)
			end
			say Gate.Settle()
			Gate.Open()

			async procedure waits(n as int)
				select
					when n % 4 = 0 then Gate.Finish(n + await Gate.Value(1))
					when n % 4 = 1 then
						try
							await Gate.Value(1)
						finally
							Gate.Finish(n)
						end
					when n % 4 = 2 then
						try
							n = n + 1
						finally
							Gate.Finish(n + await Gate.Value(1))
						end
					default
						items = List of int()
						items.Add(n)
						try
							do k over items
								Gate.Finish(k + await Gate.Value(1))
							end
						finally
						end
				end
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

			var holding = tier == ExecutionTier.Compiled ? "0" : "24";
			await Assert.That(output.ToString()).IsEqualTo(holding + "\n").Because($"{tier}: the threads the waiting calls hold");
			await Assert.That(Gate.Finished).IsEqualTo(24).Because($"{tier}: every call went on and finished");
		}
	}

	/// <summary>
	/// With no script threads (a browser, WASI), a body that awaits what its caller does after the call ends with RQ1017 at
	/// its <c>await</c>, on both tiers, rather than waiting for ever (the interpreter) or suspending (the IL tier's machine).
	/// </summary>
	/// <remarks>
	/// <para>
	/// The body awaits <see cref="Gate.Task"/>, which only the main body completes, after the call. Without threads the body
	/// runs on its caller's thread, so nothing could open the gate while it waits: the interpreter used to block there for ever,
	/// and the compiled machine gave the thread back and went on later, so the tiers disagreed (.NET interop §3, slice 5c,
	/// <i>Without script threads</i>). Before this rule, this test expected the compiled tier's "body done".
	/// </para>
	/// <para>
	/// Now the body's <c>await</c> is RQ1017 at once, which ends the call: the caller goes on ("the caller goes on" is said),
	/// opens the gate, and its own <c>await t</c> throws the call's error, with the place it was made, line 7. The output and
	/// the error are the same on both tiers, which is the point. The bound fails the test if either tier waits instead.
	/// </para>
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task Without_script_threads_a_body_that_awaits_its_caller_ends_with_RQ1017_on_both_tiers()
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
		var program = Bind(source);
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Compiled, ExecutionTier.Interpreter])
		{
			Gate.Reset(null);
			var (output, error) = await RunWithoutThreads(program, tier);

			await Assert.That(output).IsEqualTo("the caller goes on\n").Because($"{tier}: the caller went on past the failed call");
			await Assert.That(error?.Code).IsEqualTo(1017).Because($"{tier}: the body's await of a task that is not done");
			await Assert.That(error!.Line).IsEqualTo(7).Because($"{tier}: placed at the body's await");
		}
	}

	/// <summary>
	/// With no script threads, the main body's own <c>await</c> of a task that is not done is RQ1017 at that <c>await</c>, on
	/// both tiers, rather than a wait that could never end.
	/// </summary>
	/// <remarks>
	/// The main body is no async body: on both tiers its <c>await</c> blocks in <see cref="Awaiting.Wait{TAwaiter}"/>, which is
	/// where the rule is checked for it (and for the interpreter's bodies, and the compiled ones' awaits that do not suspend).
	/// <see cref="Gate.Later"/> gives a task done after 5 seconds, long after the <c>await</c> on a slow machine too: on another thread, as the test host has a thread pool, so before
	/// this rule the run waited and said "done". A browser or WASI runtime has nobody to complete it; Reqq does not try to tell
	/// the two apart, so the rule is the same whatever completes the task, and line 2's <c>say</c> is never reached.
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task Without_script_threads_the_main_body_awaiting_a_task_not_done_is_RQ1017_on_both_tiers()
	{
		const string source = """
			await Gate.Later(5000)
			say "done"
			""";
		var program = Bind(source);
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Compiled, ExecutionTier.Interpreter])
		{
			var (output, error) = await RunWithoutThreads(program, tier);

			await Assert.That(output).IsEqualTo("").Because($"{tier}: nothing runs after the failed await");
			await Assert.That(error?.Code).IsEqualTo(1017).Because($"{tier}: the main body's await of a task that is not done");
			await Assert.That(error!.Line).IsEqualTo(1).Because($"{tier}: placed at the await");
		}
	}

	/// <summary>
	/// With no script threads, async calls whose awaits all find their tasks done still work, on both tiers: the rule is only
	/// for a real wait, so async code that never needs one runs as it does with threads.
	/// </summary>
	/// <remarks>
	/// <c>outer</c> awaits <c>inner</c>, which awaits <see cref="Gate.Later"/> of 0 ms, a task done at once
	/// (<see cref="Task.Delay(int)"/> gives a completed task for 0). Without threads <c>inner</c> runs to its end on its caller's
	/// thread, so its task is done by the time <c>outer</c> awaits it, and <c>outer</c>'s is done when the main body awaits it.
	/// "42" shows each body ran to its end and handed its value on; an over-eager rule (one that refused any <c>await</c> in
	/// an async body, or any async call, without threads: the alternatives the design note dropped) would give RQ1017 instead.
	/// </remarks>
	[Test, NotInParallel(nameof(Gate))]
	public async Task Without_script_threads_async_calls_whose_tasks_are_done_run_to_their_end_on_both_tiers()
	{
		const string source = """
			say await outer()

			async procedure outer()
				x = await inner()
				return x + 1
			end

			async procedure inner()
				await Gate.Later(0)
				return 41
			end
			""";
		var program = Bind(source);
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Compiled, ExecutionTier.Interpreter])
		{
			var (output, error) = await RunWithoutThreads(program, tier);

			await Assert.That(error).IsNull().Because($"{tier}: no await had to wait");
			await Assert.That(output).IsEqualTo("42\n").Because($"{tier}: each body ran to its end and gave its value");
		}
	}

	/// <summary>
	/// Runs <paramref name="program"/> on <paramref name="tier"/> with no script threads, from a pool thread and within
	/// <see cref="Bound"/>: what it said, and the Reqq error it ended with, if any.
	/// </summary>
	static async Task<(string Output, ReqqException? Error)> RunWithoutThreads(BoundProgram program, ExecutionTier tier)
	{
		var output = new StringWriter { NewLine = "\n" };
		ReqqException? error = null;
		await Task.Run(() =>
		{
			try
			{
				if (tier == ExecutionTier.Compiled)
					ScriptCompiler.Run(program, output, CultureInfo.InvariantCulture, threads: null);
				else
					ScriptInterpreter.Run(program, output, CultureInfo.InvariantCulture, threads: null);
			}
			catch (ReqqException caught)
			{
				error = caught;
			}
		}).WaitAsync(Bound);
		return (output.ToString(), error);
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
	/// when the wait for <see cref="Gate.Left"/> ends. (Not a wait of some milliseconds: on a slow machine it was over
	/// before the body had given up its thread, so the body went on there and reached its end.) That request is made in the awaiter's continuation, on the thread pool,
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
				await Gate.Left()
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

	/// <summary><paramref name="n"/>, once <see cref="Open"/> is called: a task with a result, for an await in an expression.</summary>
	public static async Task<int> Value(int n)
	{
		await gate.Task;
		return n;
	}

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

	/// <summary>As <see cref="Unflowed"/>, but done once the thread that awaits it has ended: for a body that gives up a thread nothing else runs on.</summary>
	public static NoFlow Left() => new(-1);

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

		/// <summary>Runs <paramref name="continuation"/> on the pool after the delay, or once this thread has ended when that is negative, in the pool's own empty context.</summary>
		public void OnCompleted(Action continuation)
		{
			var wait = delay;
			var awaiting = Thread.CurrentThread;
			ThreadPool.UnsafeQueueUserWorkItem(_ =>
			{
				if (wait < 0)
					awaiting.Join();
				else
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
