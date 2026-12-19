using System.Collections.Concurrent;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Async slice 5a (.NET interop §3): the host's <see cref="ReqqEngine.RunAsync"/> and <see cref="ReqqSession.RunAsync"/>,
/// which do not block the calling thread while a script runs, and an <c>await</c> that a cancelled run is waiting in, which
/// stops the run instead of waiting for the task (.NET interop §2, <i>Awaiting</i>). The conformance suite cannot show
/// either: a case cannot cancel its own run from outside, nor be the host that awaits it.
/// </summary>
/// <remarks>
/// Every wait here has a bound (<see cref="Bound"/>), so a test whose behaviour is broken fails after ten seconds instead of
/// hanging the test run: a script that awaits a task that never ends would otherwise wait for ever.
/// </remarks>
public class RunAsyncTests
{
	static readonly ExecutionTier[] Tiers = [ExecutionTier.Interpreter, ExecutionTier.Compiled];

	/// <summary>How long a test waits for what it expects before it fails.</summary>
	static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

	/// <summary>
	/// A run cancelled while its <c>await</c> waits for a task that never ends stops at the <c>await</c>, with
	/// <see cref="ReqqCanceledException"/> carrying the host's token, on both tiers and for a <c>dynamic</c> value too.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="Waiting.Forever"/> gives a task nobody completes, so the run can only end by being stopped. Before slice 5a
	/// the wait ignored the token: the run would have waited for ever, and the bound on <see cref="Task.WaitAsync(TimeSpan)"/>
	/// would have failed the test with a <see cref="TimeoutException"/>.
	/// </para>
	/// <para>
	/// The token is cancelled 50 ms after <c>address started</c>, just before the <c>await</c>, as in
	/// <see cref="CancellationTests"/>: emitting the script on the IL tier can take longer than that, and a token cancelled
	/// before the run starts stops it with no place. Either way the cancellation reaches the <c>await</c>, whether it is
	/// waiting already (the wait ends) or not yet (it does not start): line 3 both times. "waiting" before it, and nothing
	/// after it, show the run got that far and no further. A static and a <c>dynamic</c> await are bound differently (a call
	/// of <see cref="Awaiting.Wait"/>, or a site that finds the pattern when it runs), so each is tried.
	/// </para>
	/// </remarks>
	[Test]
	[Arguments("await Waiting.Forever()")]
	[Arguments("d as dynamic = Waiting.Forever(); await d")]
	public async Task A_cancelled_run_stops_at_the_await_it_is_waiting_in_on_both_tiers(string wait)
	{
		var script = $"""
			address started "go"
			say "waiting"
			{wait}
			say "not said"
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow(typeof(Waiting), typeof(Task));
			using var cancel = new CancellationTokenSource();
			engine.Address("started", (FormattableString _) => cancel.CancelAfter(50));

			ReqqCanceledException? stopped = null;
			try
			{
				await Task.Run(() => engine.Run(script, "wait.reqq", cancellationToken: cancel.Token)).WaitAsync(Bound);
			}
			catch (ReqqCanceledException e)
			{
				stopped = e;
			}

			await Assert.That(stopped).IsNotNull().Because($"{tier}: the run was cancelled while it waited");
			await Assert.That(stopped!.CancellationToken).IsEqualTo(cancel.Token).Because($"{tier}: the host's own token");
			await Assert.That((stopped.SourcePath, stopped.Line)).IsEqualTo(("wait.reqq", 3)).Because($"{tier}: placed at the await");
			await Assert.That(output.ToString()).IsEqualTo("waiting\n").Because($"{tier}: stopped at the await, not before or after");
		}
	}

	/// <summary>
	/// A host on a UI thread can await <see cref="ReqqEngine.RunAsync"/> there while the script awaits a task that needs that
	/// thread: the case <see cref="ReqqEngine.Run"/>'s docs warn deadlocks, as it blocks the thread the task needs.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="UiThread"/> is a thread with a <see cref="SynchronizationContext"/> that runs what is posted to it one at a
	/// time, as a UI thread's message loop does. On it, the host starts <see cref="UiWorkAsync"/>, whose <c>await</c> captures
	/// that context, so its second half can only run on that thread; then it awaits <c>RunAsync</c> of a script that waits for
	/// the same task (the one <c>address ui</c>'s handler returns, which the command waits for as <c>await</c> does, language
	/// design §8). With <see cref="ReqqEngine.Run"/> in its place the UI thread would be
	/// blocked in <c>Run</c>, the task's second half could never run, and the bound would fail the test. With
	/// <c>RunAsync</c> the UI thread is free: the task finishes on it, the script says its result, and the host's code goes on
	/// on the UI thread, as an <c>await</c> there expects.
	/// </para>
	/// <para>
	/// 41 + 1 shows the script got the task's own result. The thread ID checks show the task's second half and the host's
	/// code after the <c>await</c> both ran on the UI thread, which is what makes this the UI case and not a plain one.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_host_on_a_UI_thread_awaits_RunAsync_while_the_script_awaits_a_task_that_needs_that_thread()
	{
		foreach (var tier in Tiers)
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier };
			using var ui = new UiThread();
			int? taskThread = null;

			var (resumedOn, result) = await ui.Run(async () =>
			{
				var needsUi = UiWorkAsync(() => taskThread = Environment.CurrentManagedThreadId);
				engine.Address("ui", (FormattableString _) => needsUi);
				var result = await engine.RunAsync("say (address ui \"value\") + 1");
				return (Environment.CurrentManagedThreadId, result);
			}).WaitAsync(Bound);

			await Assert.That(result.Ran).IsTrue();
			await Assert.That(output.ToString()).IsEqualTo("42\n").Because($"{tier}: the script got the UI task's result");
			await Assert.That(taskThread).IsEqualTo(ui.ThreadId).Because($"{tier}: the task finished on the UI thread");
			await Assert.That(resumedOn).IsEqualTo(ui.ThreadId).Because($"{tier}: the host went on on the UI thread");
		}
	}

	/// <summary>Work started on a UI thread, whose <c>await</c> comes back to that thread to finish: 41, and where it finished.</summary>
	static async Task<int> UiWorkAsync(Action finishedHere)
	{
		await Task.Delay(20);
		finishedHere();
		return 41;
	}

	/// <summary>
	/// <see cref="ReqqEngine.RunAsync"/> returns before the script has run, and its task holds what <see cref="ReqqEngine.Run"/>
	/// would throw: a script's error with its place, and a cancellation as a cancelled task.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The first script divides by a variable that is zero (a constant would be a compile-time error), at line 2, so the task
	/// faults with <see cref="DivideByZeroException"/>, which <see cref="ScriptPlace.Of"/> places there: the place is recorded
	/// on the script thread, and must survive the hand-over to the task.
	/// </para>
	/// <para>
	/// The second awaits <see cref="Waiting.Forever"/> with a token cancelled once the script has started, so its task can
	/// only end cancelled. A cancelled task, not a faulted one, is what .NET code expects of a cancelled operation (an
	/// <c>async</c> method gives one), and awaiting it must still throw the run's own <see cref="ReqqCanceledException"/>, place
	/// and all, not a bare <see cref="TaskCanceledException"/>, which is what <see cref="ReqqEngine.RunAsync"/> being an
	/// <c>async</c> method gives.
	/// </para>
	/// </remarks>
	[Test]
	public async Task RunAsync_holds_a_scripts_error_and_a_cancellation_with_their_places()
	{
		foreach (var tier in Tiers)
		{
			var engine = new ReqqEngine { Output = new StringWriter(), Tier = tier };
			engine.Allow(typeof(Waiting), typeof(Task));

			var failing = engine.RunAsync("x = 0\nsay 1 / x", "divide.reqq");
			DivideByZeroException? error = null;
			try
			{
				await failing.WaitAsync(Bound);
			}
			catch (DivideByZeroException e)
			{
				error = e;
			}

			await Assert.That(failing.IsFaulted).IsTrue().Because($"{tier}: an error faults the task");
			await Assert.That(error).IsNotNull();
			await Assert.That(ScriptPlace.Of(error!)?.ToString()).IsEqualTo("divide.reqq(2,1)").Because($"{tier}: placed at the division's statement");

			using var cancel = new CancellationTokenSource();
			engine.Address("started", (FormattableString _) => cancel.CancelAfter(50));
			var waiting = engine.RunAsync("address started \"go\"\nawait Waiting.Forever()", "wait.reqq", cancellationToken: cancel.Token);
			ReqqCanceledException? stopped = null;
			try
			{
				await waiting.WaitAsync(Bound);
			}
			catch (ReqqCanceledException e)
			{
				stopped = e;
			}

			await Assert.That(waiting.IsCanceled).IsTrue().Because($"{tier}: a cancelled run gives a cancelled task");
			await Assert.That(stopped).IsNotNull().Because($"{tier}: awaiting it throws the run's own exception");
			await Assert.That((stopped!.SourcePath, stopped.Line)).IsEqualTo(("wait.reqq", 2)).Because($"{tier}: placed at the await");
		}
	}

	/// <summary>
	/// <see cref="ReqqSession.RunAsync"/> runs an entry without blocking, and a second entry started before the first is
	/// done is refused with <see cref="InvalidOperationException"/>, at once, rather than running beside it; once the first is
	/// done, the session goes on with its variables.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Entries share their variables and what stops them (a session's <see cref="RunCancellation"/> watches one token at a
	/// time), so two at once would corrupt both. With <see cref="ReqqSession.Run"/> only a second host thread could do that;
	/// with <c>RunAsync</c> a host that forgets an <c>await</c> does it from one thread.
	/// </para>
	/// <para>
	/// The second entry waits on a task (its command's handler returns it, and the command waits for it, language design §8)
	/// the test completes only after trying the third, so the third surely comes while
	/// the second runs. <c>n</c> is 1 from the first entry; 41 + 1 from the second shows it read the session's variable
	/// and the task's result; the last entry, after the refusal, shows the refusal changed nothing and released nothing
	/// it should not have.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Session_RunAsync_refuses_an_entry_while_another_runs_and_then_goes_on()
	{
		var output = new StringWriter { NewLine = "\n" };
		var engine = new ReqqEngine { Output = output };
		var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
		engine.Address("gate", (FormattableString _) => gate.Task);
		var session = new ReqqSession(engine);

		await session.RunAsync("n = 1").WaitAsync(Bound);
		var second = session.RunAsync("say (address gate \"v\") + n");
		InvalidOperationException? refused = null;
		try
		{
			_ = session.RunAsync("say \"third\"");
		}
		catch (InvalidOperationException e)
		{
			refused = e;
		}

		gate.SetResult(41);
		await second.WaitAsync(Bound);
		await session.RunAsync("say n").WaitAsync(Bound);

		await Assert.That(refused).IsNotNull().Because("the second entry was still running");
		await Assert.That(output.ToString()).IsEqualTo("42\n1\n");
	}

	/// <summary>
	/// An entry whose binding fails, as when the host's module resolver throws, gives a faulted task from the session's
	/// <c>RunAsync</c> instead of throwing at the call, and leaves the session free for the next entry.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The design note (language design § 12, <c>RunAsync</c>) throws only a null argument, an ended session or a running entry
	/// at once; everything else is in the task. The engine's <c>RunAsync</c> binds on the script thread, so a resolver's
	/// exception lands in its task by construction; the session binds on the caller's thread, which is where this could slip
	/// out of the call. A host that handles errors where it awaits the task would then miss it.
	/// </para>
	/// <para>
	/// The resolver throws an <see cref="IOException"/>, standing for a module file it cannot read. The call must return a
	/// task (no exception at the call), the task must fault with that same exception, and a following entry must run: the
	/// session's one-entry guard was released on that path. Its output "1" shows it ran.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Session_RunAsync_holds_a_binding_failure_in_the_task_and_goes_on()
	{
		var output = new StringWriter { NewLine = "\n" };
		var unreadable = new IOException("the module could not be read");
		var engine = new ReqqEngine { Output = output, Modules = (_, _) => throw unreadable };
		var session = new ReqqSession(engine);

		var failing = session.RunAsync("requires \"lost.reqq\"\nsay 0");
		Exception? held = null;
		try
		{
			await failing.WaitAsync(Bound);
		}
		catch (IOException e)
		{
			held = e;
		}

		await session.RunAsync("say 1").WaitAsync(Bound);

		await Assert.That(held).IsSameReferenceAs(unreadable);
		await Assert.That(output.ToString()).IsEqualTo("1\n");
	}

	/// <summary>
	/// A binding failure that is a cancellation, as from a module resolver that honours a token of its own, gives a
	/// cancelled task from the session's <c>RunAsync</c>, as the engine's gives, keeping the exception the resolver threw.
	/// </summary>
	/// <remarks>
	/// The engine's <c>RunAsync</c> binds inside an <c>async</c> method, whose builder turns an
	/// <see cref="OperationCanceledException"/> into a cancelled task rather than a faulted one; a host tells a stopped run
	/// from a failed one by that state. The session binds before its task exists, so it must give the failure the same
	/// treatment. The resolver throws one particular <see cref="OperationCanceledException"/>: the task must be
	/// <see cref="Task.IsCanceled"/> (not <see cref="Task.IsFaulted"/>), and awaiting it must throw that very instance, so
	/// nothing about the cancellation (its token, its message) is lost.
	/// </remarks>
	[Test]
	public async Task Session_RunAsync_gives_a_cancelled_task_for_a_binding_cancellation_as_the_engine_does()
	{
		var stopped = new OperationCanceledException("the host stopped looking for the module");
		var engine = new ReqqEngine { Output = TextWriter.Null, Modules = (_, _) => throw stopped };
		var session = new ReqqSession(engine);

		var failing = session.RunAsync("requires \"slow.reqq\"\nsay 0");
		Exception? held = null;
		try
		{
			await failing.WaitAsync(Bound);
		}
		catch (OperationCanceledException e)
		{
			held = e;
		}

		await Assert.That(failing.IsCanceled).IsTrue();
		await Assert.That(held).IsSameReferenceAs(stopped);
	}

	/// <summary>
	/// <c>Complete</c> may be called from the host's thread while an entry runs on its script thread, as a REPL on a UI
	/// thread does when it awaits <c>RunAsync</c>: what the entry keeps when it ends does not disturb the completions.
	/// </summary>
	/// <remarks>
	/// <para>
	/// An entry keeps what it defined (its variables, constants and procedures) on the script thread as it ends, by
	/// changing the lists that <c>Complete</c> enumerates. Without a lock between the two, a completion made at that moment
	/// throws <see cref="InvalidOperationException"/> ("Collection was modified") or reads past the end of a list.
	/// </para>
	/// <para>
	/// A race cannot be forced, only made likely: 300 entries each define a new variable and a new procedure, so every
	/// entry's end changes the lists, while a second thread asks for completions of the empty word (all the session's
	/// names, so every list is walked) as fast as it can until they are done. Any exception from <c>Complete</c> fails the
	/// test. With the lock removed it failed this way ("Collection was modified") in three of five runs, so it catches a
	/// race more often than not, without ever failing when the lock is there; with it, the last completion offers the last
	/// variable, showing the reader saw what the entries kept.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Session_completion_while_entries_run_sees_a_consistent_session()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		var session = new ReqqSession(engine);
		using var done = new CancellationTokenSource();
		Exception? failure = null;
		var completing = Task.Run(() =>
		{
			try
			{
				while (!done.IsCancellationRequested)
					session.Complete("", 0);
			}
			catch (Exception e)
			{
				failure = e;
			}
		});

		for (var i = 0; i < 300; i++)
			await session.RunAsync($"v{i} = {i}\nprocedure p{i}() as int\n\treturn {i}\nend p{i}\n").WaitAsync(Bound);
		done.Cancel();
		await completing.WaitAsync(Bound);

		await Assert.That(failure).IsNull();
		await Assert.That(session.Complete("v29", 3).Items.Select(c => c.Text)).Contains("v299");
	}

	/// <summary>
	/// A thread with a <see cref="SynchronizationContext"/> that runs what is posted to it one at a time, in order, as a UI
	/// thread's message loop does: an <c>await</c> on it comes back to it.
	/// </summary>
	sealed class UiThread : IDisposable
	{
		readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> queue = [];
		readonly Thread thread;

		public UiThread()
		{
			thread = new Thread(() =>
			{
				SynchronizationContext.SetSynchronizationContext(new Context(this));
				foreach (var (callback, state) in queue.GetConsumingEnumerable())
					callback(state);
			}) { IsBackground = true, Name = "UI" };
			thread.Start();
		}

		public int ThreadId => thread.ManagedThreadId;

		/// <summary>Runs <paramref name="work"/> on the thread, from its context, and gives its result.</summary>
		public Task<T> Run<T>(Func<Task<T>> work)
		{
			var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
			queue.Add((async _ =>
			{
				try
				{
					done.SetResult(await work());
				}
				catch (Exception e)
				{
					done.SetException(e);
				}
			}, null));
			return done.Task;
		}

		public void Dispose() => queue.CompleteAdding();

		sealed class Context(UiThread owner) : SynchronizationContext
		{
			public override void Post(SendOrPostCallback d, object? state) => owner.queue.Add((d, state));

			public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

			public override SynchronizationContext CreateCopy() => this;
		}
	}
}

/// <summary>
/// A granted type whose task never ends, so a script awaiting it waits until it is stopped (<see cref="RunAsyncTests"/>).
/// <see cref="Task"/> is granted beside it, so the script holds the task as a <c>Task</c>, and its <c>await</c> is bound
/// statically. Top-level, as a script finds a granted type by its simple name.
/// </summary>
public static class Waiting
{
	/// <summary>A task nobody completes.</summary>
	public static Task Forever() => new TaskCompletionSource().Task;
}
