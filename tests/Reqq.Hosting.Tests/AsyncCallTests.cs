using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Async slice 5b (.NET interop §3): <c>async procedure</c> and <c>lam async</c>, as a host sees them. The conformance
/// suite (<c>cases/async/</c>) shows what a script sees on every tier; these show what only a host can: a run cancelled
/// while it waits for its calls at its end, and the thread and <see cref="ExecutionContext"/> a body runs with.
/// </summary>
/// <remarks>
/// Every wait here has a bound (<see cref="Bound"/>), so a test whose behaviour is broken fails after ten seconds instead of
/// hanging the test run: a call that never finishes would otherwise keep its run waiting for ever.
/// </remarks>
public class AsyncCallTests
{
	static readonly ExecutionTier[] Tiers = [ExecutionTier.Interpreter, ExecutionTier.Compiled];

	/// <summary>How long a test waits for what it expects before it fails.</summary>
	static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

	/// <summary>
	/// A run waits for its async calls nobody awaited before it ends, and a cancellation stops that wait as it stops an
	/// <c>await</c>: the run ends with <see cref="ReqqCanceledException"/> carrying the host's token, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The body awaits <see cref="Waiting.Forever"/>, a task nobody completes, so it hands back to the main body and never
	/// finishes; the main body says "main done" and ends, and the run then waits for the call. Only the cancellation can end
	/// that wait: without it (a wait that ignored the token) the bound fails the test with a <see cref="TimeoutException"/>,
	/// and a run that did not wait for its calls at all would end with no exception, which the not-null assertion catches.
	/// </para>
	/// <para>
	/// The token is cancelled 50 ms after <c>address started</c>, the main body's last clause, so the run is at its end or
	/// about to be, waiting for the call, when it is cancelled: never still in the call, whose body's thread may be slow to
	/// start on a loaded machine. "main done" shows the main body ran to its end: the call handed back at its first wait, as
	/// the slice says, rather than blocking its caller.
	/// </para>
	/// <para>
	/// The error's place is the main body's last statement, <c>address started "go"</c> on line 3, on both tiers: no statement
	/// runs during the wait, and the review of slice 5b found the interpreter placed it at the last one it ran while the IL
	/// tier gave none. Line 3 rather than the procedure's lines shows the place is the main body's, not the waiting body's.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_cancelled_run_stops_waiting_for_the_calls_nobody_awaited_on_both_tiers()
	{
		const string script = """
			call waits
			say "main done"
			address started "go"

			async procedure waits()
				await Waiting.Forever()
				say "not said"
			end
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow(typeof(Waiting));
			using var cancel = new CancellationTokenSource();
			engine.Address("started", (FormattableString _) => cancel.CancelAfter(50));

			ReqqCanceledException? stopped = null;
			try
			{
				await Task.Run(() => engine.Run(script, "waits.reqq", cancellationToken: cancel.Token)).WaitAsync(Bound);
			}
			catch (ReqqCanceledException e)
			{
				stopped = e;
			}

			await Assert.That(stopped).IsNotNull().Because($"{tier}: the run was cancelled while it waited for its call");
			await Assert.That(stopped!.CancellationToken).IsEqualTo(cancel.Token).Because($"{tier}: the host's own token");
			await Assert.That(output.ToString()).IsEqualTo("main done\n").Because($"{tier}: the main body ran to its end, and the body never went on");
			await Assert.That((stopped.SourcePath, stopped.Line, stopped.Column)).IsEqualTo(("waits.reqq", 3, 1)).Because($"{tier}: placed at the main body's last statement");
		}
	}

	/// <summary>
	/// A cancelled run stops its async calls too, before it ends: a body in a loop that never awaits stops at its loop's
	/// next check, and does not go on running on its script thread once <see cref="ReqqEngine.Run"/> has returned, on both
	/// tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The body spins in <c>do forever</c>, calling <see cref="Ticks.Tick"/> each pass, and never waits, so its caller waits
	/// in the call for it to hand back, and the cancellation ends that wait with RQ1010. The run then waits for its calls. A
	/// run that ended without waiting would stop watching its token (<see cref="RunCancellation.Stop"/> clears the flag a
	/// check reads), and the body would spin for ever: the count would go on rising after the run returned, which is what the
	/// test measures, 200 ms apart. Each pass sleeps 30 ms in the .NET call, so the body is almost always inside it when the
	/// token fires, and its next check comes after a run that does not wait has already ended. Without the sleep the check
	/// comes a microsecond after the token, before the run gets that far, and the test passes either way: so it did, until
	/// the sleep was added. A run that waited for its calls ignoring the cancellation would never end, which the bound
	/// catches.
	/// </para>
	/// <para>
	/// The count is a static the tiers share, read as a difference, so the order of the two runs does not matter. The token is
	/// cancelled 50 ms after <c>address started</c>, as in <see cref="RunAsyncTests"/>; the body is spinning by then or soon
	/// after, and stops at whichever check comes first. Where the main body stops depends on which sees the cancellation
	/// first: its wait in the call, or the body, whose task then fails with RQ1010 and hands back, so the call returns and
	/// the run stops at its end. Either way the run ends with RQ1010, so the main body says nothing that could tell them
	/// apart (a <c>say</c> after the call, which makes no check, would say its line in the second case only).
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_cancelled_run_stops_its_async_calls_before_it_ends_on_both_tiers()
	{
		const string script = """
			address started "go"
			call spins

			async procedure spins()
				do forever
					Ticks.Tick(30)
				end
			end
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow(typeof(Ticks));
			using var cancel = new CancellationTokenSource();
			engine.Address("started", (FormattableString _) => cancel.CancelAfter(50));

			ReqqCanceledException? stopped = null;
			try
			{
				await Task.Run(() => engine.Run(script, "spins.reqq", cancellationToken: cancel.Token)).WaitAsync(Bound);
			}
			catch (ReqqCanceledException e)
			{
				stopped = e;
			}

			var ended = Ticks.Count;
			await Task.Delay(200);

			await Assert.That(stopped).IsNotNull().Because($"{tier}: the run was cancelled");
			await Assert.That(Ticks.Count - ended).IsEqualTo(0L).Because($"{tier}: the body stopped before the run ended");
		}
	}

	/// <summary>
	/// The body of an async call runs on a script thread of its own, not its caller's, and with its caller's
	/// <see cref="ExecutionContext"/>, as a C# <c>async</c> method keeps it: a host's <see cref="AsyncLocal{T}"/> value reaches
	/// the body, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script notes its main thread's ID, then calls an async procedure that asks <see cref="Ambient"/>, a host class
	/// granted for the test, whether it runs on that thread and what the host's <see cref="AsyncLocal{T}"/> holds. "other"
	/// shows the body did not run inline on the caller's thread (which it does only for a run with no script threads, as in
	/// a browser); "host value" shows the context flowed: a body started on a thread without its caller's context would see
	/// null, which <see cref="Ambient.Read"/> gives as "none".
	/// </para>
	/// <para>
	/// The host sets the value before the run, on the test's thread, so it reaches the run's own script thread through the
	/// context <see cref="ReqqEngine.Run"/> carries, and the body's thread only through the one the call carries.
	/// </para>
	/// </remarks>
	[Test]
	public async Task An_async_body_runs_on_a_thread_of_its_own_with_its_callers_context_on_both_tiers()
	{
		const string script = """
			main = Ambient.Thread()
			say await inside()

			async procedure inside() expose main
				return Ambient.Where(main) Ambient.Read()
			end
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow(typeof(Ambient));
			Ambient.Value.Value = "host value";
			try
			{
				await Task.Run(() => engine.Run(script, "context.reqq")).WaitAsync(Bound);
			}
			finally
			{
				Ambient.Value.Value = null;
			}

			await Assert.That(output.ToString()).IsEqualTo("other host value\n").Because($"{tier}: another thread, the caller's context");
		}
	}

	/// <summary>
	/// <see cref="ReqqEngine.AsyncCallLimit"/> is the host's limit on a run's unfinished async calls (.NET interop §3, slice 5b),
	/// and a <see cref="ReqqSession"/>'s entries take it from their engine as each starts, as they take
	/// <see cref="ReqqEngine.ScriptThreads"/>. The conformance suite shows a run past the limit on every tier
	/// (<c>cases/async/call-limit</c>, through the runner's <c>-- call-limit:</c> line); what only a host can see is the
	/// session's entry using it, and the property refusing a limit no call could stay under.
	/// </summary>
	/// <remarks>
	/// The script starts three calls that each wait for one gate, which a <c>finally</c> opens however the calls end, so the
	/// calls finish and the run never waits for ever. They are kept in variables, not a list: a session's variables are
	/// <c>dynamic</c>, which would type the calls' tasks as <c>Task of object</c>, beside the point here. With the limit at 2, the third call is RQ1016 on both tiers, with
	/// the limit in its message; raised to 3, the same entry runs to its end and says the three results, which shows that the
	/// entry reads the engine's limit when it starts rather than once for the session. 0 and a negative number throw
	/// <see cref="ArgumentOutOfRangeException"/> and leave the limit as it was.
	/// </remarks>
	[Test]
	public async Task A_hosts_limit_on_unfinished_calls_holds_for_a_sessions_entries_on_both_tiers()
	{
		const string script = """
			gate = TaskCompletionSource of int()

			async procedure waits(i as int) expose gate
				return i + await gate.Task
			end

			try
				a = waits(1)
				b = waits(2)
				c = waits(3)
			finally
				gate.SetResult(10)
			end
			say await a
			say await b
			say await c
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier, AsyncCallLimit = 2 };
			engine.Allow(typeof(TaskCompletionSource<>));
			var session = new ReqqSession(engine);

			var error = await Assert.ThrowsAsync<ReqqException>(() => Task.Run(() => session.RunScript(script, "limit.reqq")).WaitAsync(Bound));
			await Assert.That(error!.Id).IsEqualTo("RQ1016").Because($"{tier}: the third call, past the engine's 2: {error.Message}");
			await Assert.That(error.Message).Contains("More than 2 async calls").Because($"{tier}: the message says the host's limit");

			engine.AsyncCallLimit = 3;
			output.GetStringBuilder().Clear();
			await Task.Run(() => session.RunScript(script, "limit.reqq")).WaitAsync(Bound);
			await Assert.That(output.ToString()).IsEqualTo("11\n12\n13\n").Because($"{tier}: the next entry reads the engine's new limit");
		}

		var refusing = new ReqqEngine { AsyncCallLimit = 5 };
		await Assert.That(() => refusing.AsyncCallLimit = 0).Throws<ArgumentOutOfRangeException>();
		await Assert.That(() => refusing.AsyncCallLimit = -1).Throws<ArgumentOutOfRangeException>();
		await Assert.That(refusing.AsyncCallLimit).IsEqualTo(5).Because("a refused limit leaves the one before it");
	}

	/// <summary>
	/// With <see cref="ReqqEngine.ScriptThreads"/> false, a run and its async bodies stay on the thread that called
	/// <see cref="ReqqEngine.Run"/>, as in a browser, and so does a session's entry, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The switch is what lets a desktop host, and the conformance suite (<c>-- threads: off</c>), run a script as a browser or
	/// WASI does. The script says the ID of the thread its main body runs on, then awaits a body that says "same" when it runs on
	/// that thread: the main body's ID equal to the test's calling thread shows <see cref="ReqqEngine.Run"/> did not hand the
	/// run to a script thread, and "same" shows the body ran inline on its caller's, given no thread source. With the default,
	/// the first would be a script thread's ID and the second "other", which
	/// <see cref="An_async_body_runs_on_a_thread_of_its_own_with_its_callers_context_on_both_tiers"/> shows.
	/// </para>
	/// <para>
	/// The same entry run in a <see cref="ReqqSession"/> of the engine gives the same, as the session reads the engine's
	/// setting when the entry starts.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Without_script_threads_a_run_and_its_bodies_stay_on_the_callers_thread_on_both_tiers()
	{
		const string script = """
			main = Ambient.Thread()
			say main
			say await inside()

			async procedure inside() expose main
				return Ambient.Where(main)
			end
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier, ScriptThreads = false };
			engine.Allow(typeof(Ambient));
			var caller = await Task.Run(() =>
			{
				engine.Run(script, "here.reqq");
				return Environment.CurrentManagedThreadId;
			}).WaitAsync(Bound);
			await Assert.That(output.ToString()).IsEqualTo($"{caller}\nsame\n").Because($"{tier}: the caller's thread, for the run and its body");

			output.GetStringBuilder().Clear();
			var entryCaller = await Task.Run(() =>
			{
				new ReqqSession(engine).RunScript(script, "here.reqq");
				return Environment.CurrentManagedThreadId;
			}).WaitAsync(Bound);
			await Assert.That(output.ToString()).IsEqualTo($"{entryCaller}\nsame\n").Because($"{tier}: a session's entry too");
		}
	}

	/// <summary>
	/// In a REPL session, an <c>exit</c> that asks the running entry to end wakes its main body while it waits in an <c>await</c>
	/// of a lambda an earlier entry made (language design §7, <i>A lambda kept past its run</i>), on both tiers: the entry ends
	/// there with the <c>exit</c>'s value.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The first entry makes the lambda and the task source, and ends. The lambda runs in the first entry's run, which has
	/// ended, so its <c>await</c> is that run's wait; but it waits on the second entry's main body's thread, and is that entry's
	/// main body's wait. The second entry starts a .NET thread whose lambda exits with 4, then calls the waiting lambda. The
	/// task never completes, so only the ask can end the wait: the entry must report the exit with 4 within the bound. The
	/// exiting lambda first awaits a 50 ms delay, so the entry is almost always waiting by then: an exit before the call would
	/// end the entry at the call's own check, and the test would pass without the wait it is about. A slow start can only do
	/// that, a false pass now and then, never a failure.
	/// </para>
	/// <para>
	/// Before the review of this change the wait looked only at whether the first entry's main body ran on the thread, found
	/// it did not, and watched the session's token alone: the entry waited for ever (the bound fails the test then).
	/// </para>
	/// </remarks>
	[Test]
	public async Task An_exit_wakes_an_await_of_an_earlier_entrys_lambda_in_a_session_on_both_tiers()
	{
		foreach (var tier in Tiers)
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			engine.Allow(typeof(TaskCompletionSource<>), typeof(Task<>), typeof(Task));
			var session = new ReqqSession(engine);

			await Task.Run(() => session.Run("gate = TaskCompletionSource of int()\nwaiter = lam () do\n\tv = await gate.Task\nend")).WaitAsync(Bound);
			var result = await Task.Run(() => session.Run("leaves = lam () do\n\tawait Task.Delay(50)\n\texit 4\nend\ncall Task.Run(leaves)\ncall waiter()\nsay \"not reached\"")).WaitAsync(Bound);

			await Assert.That(result.Diagnostics).IsEmpty().Because($"{tier}: the entry binds");
			await Assert.That(result.ExitValue).IsEqualTo((object)4).Because($"{tier}: the entry ended with the lambda's exit");
		}
	}

	/// <summary>
	/// In a REPL session, a call that a lambda of an earlier entry starts is the calling entry's: the entry waits for it before
	/// it ends, and an error in it that nothing awaited ends the entry, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The first entry only makes the lambda, so its run ends with nothing to wait for. The second calls it and keeps the task
	/// without awaiting it; the body awaits <see cref="Failing.Later"/>, which hands back to the entry at once, so the entry's
	/// main body says "entry done" and ends before the body, 100 ms on, throws through <see cref="Failing.Now"/>. A
	/// <c>Thread.Sleep</c> would not do: it is no <c>await</c>, so the caller would wait for the body to throw first. The entry must end with that <see cref="InvalidOperationException"/>, as a script's
	/// run ends with an error nobody awaited (<c>cases/async/unawaited-error.reqq</c>).
	/// </para>
	/// <para>
	/// Before the review of slice 5b a lambda's call was counted with the run that made the lambda: the first entry's, long
	/// ended, so the second entry returned at once and the error was lost. The third entry shows the failure was taken, not
	/// left for a later entry to report again.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_session_entry_waits_for_a_call_an_earlier_entrys_lambda_starts_and_reports_its_error_on_both_tiers()
	{
		foreach (var tier in Tiers)
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow(typeof(Failing));
			var session = new ReqqSession(engine);

			await Task.Run(() => session.Run("f = lam async () do\n\tawait Failing.Later(100)\n\tFailing.Now(\"nobody awaited this\")\nend")).WaitAsync(Bound);
			InvalidOperationException? failed = null;
			try
			{
				await Task.Run(() => session.Run("t = f()\nsay \"entry done\"")).WaitAsync(Bound);
			}
			catch (InvalidOperationException e)
			{
				failed = e;
			}

			await Task.Run(() => session.Run("say \"next entry\"")).WaitAsync(Bound);

			await Assert.That(failed?.Message).IsEqualTo("nobody awaited this").Because($"{tier}: the second entry ended with its call's error");
			await Assert.That(output.ToString()).IsEqualTo("entry done\nnext entry\n").Because($"{tier}: the entry's main body ran to its end first, and the next entry ran cleanly");
		}
	}
}

/// <summary>A .NET method that fails, for <see cref="AsyncCallTests"/>: an error in a call's body with no grant beyond this class.</summary>
public static class Failing
{
	/// <summary>A task done after <paramref name="delay"/> milliseconds: what a body awaits to hand back to its caller first.</summary>
	public static Task Later(int delay) => Task.Delay(delay);

	/// <summary>Throws <see cref="InvalidOperationException"/> with <paramref name="message"/>.</summary>
	public static void Now(string message) => throw new InvalidOperationException(message);
}

/// <summary>A count a script's loop raises, for <see cref="AsyncCallTests"/>: whether a loop still runs.</summary>
public static class Ticks
{
	static long count;

	/// <summary>How many times <see cref="Tick"/> was called.</summary>
	public static long Count => Interlocked.Read(ref count);

	/// <summary>Counts one, after <paramref name="sleep"/> milliseconds: a .NET call that takes a while, as a script's often do.</summary>
	public static void Tick(int sleep)
	{
		Thread.Sleep(sleep);
		Interlocked.Increment(ref count);
	}
}

/// <summary>What a script asks of its host in <see cref="AsyncCallTests"/>: which thread it runs on, and an <see cref="AsyncLocal{T}"/> value.</summary>
public static class Ambient
{
	/// <summary>The value the host sets before a run, which flows with the <see cref="ExecutionContext"/>.</summary>
	public static readonly AsyncLocal<string?> Value = new();

	/// <summary>The current thread's managed ID.</summary>
	public static int Thread() => Environment.CurrentManagedThreadId;

	/// <summary>"same" on the thread <paramref name="main"/> names, "other" elsewhere.</summary>
	public static string Where(int main) => main == Environment.CurrentManagedThreadId ? "same" : "other";

	/// <summary><see cref="Value"/>, or "none".</summary>
	public static string Read() => Value.Value ?? "none";
}
