using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// A host's <see cref="CancellationToken"/> on <see cref="ReqqEngine.Run"/> (language design §7,
/// <i>Cancellation</i>): what the conformance cases cannot show, as a case cancels its own run from
/// inside it. Here the token is cancelled before the run starts, or from another thread while it
/// runs, as a host's timeout does, or after the run has ended, for a lambda the host kept.
/// </summary>
/// <remarks>
/// Each test runs on both tiers: cancellation is checked by the same call on each
/// (<see cref="ScriptRun.Check"/>), and the tiers must stop at the same places.
/// </remarks>
public class CancellationTests
{
	static readonly ExecutionTier[] Tiers = [ExecutionTier.Interpreter, ExecutionTier.Compiled];

	/// <summary>
	/// A token already cancelled stops the run before its first statement: nothing is said, and the
	/// host gets <see cref="ReqqCanceledException"/>, an <see cref="OperationCanceledException"/> that
	/// carries the host's own token, with no place, as the run never got to a statement.
	/// </summary>
	/// <remarks>
	/// The script is one <c>say</c>, which makes no check of its own (no loop, <c>jump</c>, call or
	/// <c>interpret</c>): only the check before the run starts can stop it, so "ran" in the output
	/// would mean that check is missing. The token comparison is what lets a host write
	/// <c>catch (OperationCanceledException e) when (e.CancellationToken == token)</c>, the usual .NET
	/// way to tell its own cancellation from another's.
	/// </remarks>
	[Test]
	public async Task A_token_cancelled_before_the_run_stops_it_before_its_first_statement()
	{
		foreach (var tier in Tiers)
		{
			var output = new StringWriter();
			var engine = new ReqqEngine { Output = output, Tier = tier };
			using var cancel = new CancellationTokenSource();
			cancel.Cancel();

			ReqqCanceledException? stopped = null;
			try
			{
				engine.Run("say \"ran\"", "early.reqq", cancellationToken: cancel.Token);
			}
			catch (ReqqCanceledException e)
			{
				stopped = e;
			}

			await Assert.That(stopped).IsNotNull().Because($"{tier}: the run was cancelled before it started");
			await Assert.That(stopped!.CancellationToken).IsEqualTo(cancel.Token).Because($"{tier}: the host's own token");
			await Assert.That(stopped.Id).IsEqualTo("RQ1010");
			await Assert.That(stopped.Line).IsEqualTo(0).Because($"{tier}: no statement had run");
			await Assert.That(output.ToString()).IsEqualTo("").Because($"{tier}: nothing ran");
		}
	}

	/// <summary>
	/// A token cancelled from another thread while the script loops stops the loop, as a host's
	/// timeout does: the run ends with <see cref="ReqqCanceledException"/>, placed at the loop.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="CancellationTokenSource.CancelAfter(int)"/> cancels on a timer thread 50 ms later, which is
	/// the path a real host takes: the token's callback sets the run's flag from that thread, and the
	/// script's thread sees it at its next check. The test does not depend on when that happens, only
	/// that it does.
	/// </para>
	/// <para>
	/// The timer starts when the script sends <c>address started "go"</c>, just before its loop, not when
	/// the host calls <see cref="ReqqEngine.Run"/>: on the IL tier, emitting and loading the script can
	/// take longer than 50 ms, and a token cancelled by then stops the run before its first statement,
	/// with no place, which is the previous test's case, not this one.
	/// </para>
	/// <para>
	/// The loop is bounded rather than <c>do forever</c>, so that if cancellation were broken the test
	/// would fail when the loop ends, after some seconds, instead of hanging the test run. Two billion
	/// passes take far longer than 50 ms on either tier, so a run that ends normally means the
	/// cancellation was missed. Line 2 is the <c>do</c>, where a loop's check is placed.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_token_cancelled_from_another_thread_stops_a_loop_at_the_loop()
	{
		const string script = """
			address started "go"
			do i = 1 to 2000000000
				n = i
			end
			say "not said"
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter();
			var engine = new ReqqEngine { Output = output, Tier = tier };
			using var cancel = new CancellationTokenSource();
			engine.Address("started", (FormattableString _) => cancel.CancelAfter(50));

			ReqqCanceledException? stopped = null;
			try
			{
				engine.Run(script, "timeout.reqq", cancellationToken: cancel.Token);
			}
			catch (ReqqCanceledException e)
			{
				stopped = e;
			}

			await Assert.That(stopped).IsNotNull().Because($"{tier}: the timer cancelled the run while it looped");
			await Assert.That((stopped!.SourcePath, stopped.Line, stopped.Column)).IsEqualTo(("timeout.reqq", 2, 1)).Because($"{tier}: placed at the loop");
			await Assert.That(output.ToString()).IsEqualTo("");
		}
	}
	/// <summary>
	/// A run cancelled while <c>parse pull</c> waits for a line stops when the read returns, at the <c>parse</c>, before the
	/// script sees what the read gave: a null that a cancelled read returned must not read as the end of the input
	/// (language design §7, <i>Parsing text</i>).
	/// </summary>
	/// <remarks>
	/// <para>
	/// At a Windows console, Ctrl+C ends a blocked <see cref="TextReader.ReadLine"/> with null, while the <c>reqq</c>
	/// command's handler cancels the run. <see cref="CancelWhileReading"/> plays both parts on the script's thread: it cancels
	/// the host's token, then returns null, so the run is cancelled before the read returns, as it is at a console once the
	/// handler has run.
	/// </para>
	/// <para>
	/// The script's next statement is an <c>if</c> that says <c>ended</c> when the line is null; neither makes a check of
	/// its own, so a run that did not check after the read would say it and end normally. The run must instead end with
	/// RQ1010 placed at line 1, the <c>parse</c>, having said nothing.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_run_cancelled_while_parse_pull_reads_stops_at_the_parse()
	{
		const string script = """
			parse pull line
			if line is null then say "ended"
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter();
			using var cancel = new CancellationTokenSource();
			var engine = new ReqqEngine { Output = output, Tier = tier, Input = new CancelWhileReading(cancel) };

			ReqqCanceledException? stopped = null;
			try
			{
				engine.Run(script, "pull.reqq", cancellationToken: cancel.Token);
			}
			catch (ReqqCanceledException e)
			{
				stopped = e;
			}

			await Assert.That(stopped).IsNotNull().Because($"{tier}: the run was cancelled during the read");
			await Assert.That((stopped!.SourcePath, stopped.Line)).IsEqualTo(("pull.reqq", 1)).Because($"{tier}: placed at the parse");
			await Assert.That(output.ToString()).IsEqualTo("").Because($"{tier}: the null was not taken for the end of the input");
		}
	}

	/// <summary>An input whose read is ended by a cancellation, as a console's is by Ctrl+C: it cancels <c>cancel</c>, then gives null.</summary>
	sealed class CancelWhileReading(CancellationTokenSource cancel) : TextReader
	{
		public override string? ReadLine()
		{
			cancel.Cancel();
			return null;
		}
	}


	/// <summary>
	/// A lambda the host keeps is not cancelled by its run's token once that run has ended: called
	/// after the token is cancelled, it loops and returns its value. Its run is over, so there is
	/// nothing left for the token to stop, as there is nothing left for its <c>exit</c> to end (RQ1008).
	/// </summary>
	/// <remarks>
	/// The script exits with a lambda whose body is a loop, so a call of it checks for cancellation at
	/// every pass. The run ends normally with the token still live; the token is cancelled only then,
	/// and the lambda called with 4 must return 1 + 2 + 3 + 4 = 10. A run that still watched its token
	/// after it ended would make this call throw <see cref="ReqqCanceledException"/>, and a host's
	/// callback would stop working the moment the host cancelled an unrelated, finished run.
	/// </remarks>
	[Test]
	public async Task A_kept_lambda_is_not_cancelled_by_its_runs_token_once_the_run_has_ended()
	{
		const string script = """
			exit lam (n as int) do
				total = 0
				do i = 1 to n
					total += i
				end
				return total
			end
			""";
		foreach (var tier in Tiers)
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			using var cancel = new CancellationTokenSource();
			var lambda = (Delegate)engine.Run(script, "kept.reqq", cancellationToken: cancel.Token).ExitValue!;
			cancel.Cancel();

			var total = Convert.ToInt32(lambda.DynamicInvoke(4), System.Globalization.CultureInfo.InvariantCulture);
			await Assert.That(total).IsEqualTo(10).Because($"{tier}: the run had ended before its token was cancelled");
		}
	}

	/// <summary>
	/// A lambda kept past its run is stopped by the token of its host's scope for the call
	/// (<see cref="ReqqEngine.CancelKeptCalls"/>, language design §7, <i>Cancellation</i>): the host calls it on a thread of
	/// its own inside the scope, the lambda loops for ever, and once the host cancels the scope's token the lambda stops at
	/// its next loop pass with <see cref="ReqqCanceledException"/> carrying that token, which the lambda's own <c>catch</c>
	/// does not catch.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script exits with a lambda that loops without end inside a <c>try</c> whose <c>catch e as Exception</c> says
	/// "caught": a cancellation a script could catch would let it keep running, so "caught" in the output would mean the
	/// lambda's own run did not own the exception (<see cref="ScriptRun.StoppedBy"/>). The run ends first, so its own token,
	/// which the host never cancels, cannot be what stops the lambda; nothing but the scope can. Without the scope, as
	/// <see cref="A_kept_lambda_is_not_cancelled_by_its_runs_token_once_the_run_has_ended"/> shows, nothing could stop it.
	/// </para>
	/// <para>
	/// The call runs on a task, as a host's handler would on a thread of its own, and the scope is made inside that task, so
	/// it is the task's flow of control the token belongs to. The host cancels after the task has started looping, which a
	/// gate (<c>started</c>) set by the task just before the call makes sure of; the 10-second wait only bounds a failure,
	/// as a lambda that no check stops would loop for ever. <see cref="Delegate.DynamicInvoke"/> wraps what the lambda
	/// throws in a <see cref="System.Reflection.TargetInvocationException"/>, which is unwrapped to see it.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_kept_lambda_is_stopped_by_its_hosts_scope_once_its_run_has_ended_on_both_tiers()
	{
		const string script = """
			exit lam () do
				spins = 0
				try
					do forever
						spins += 1
					end
				catch e as Exception
					say "caught"
				end
				return spins
			end
			""";
		foreach (var tier in Tiers)
		{
			var output = new StringWriter();
			var engine = new ReqqEngine { Output = output, Tier = tier };
			var lambda = (Delegate)engine.Run(script, "kept.reqq").ExitValue!;
			using var cancel = new CancellationTokenSource();
			using var started = new ManualResetEventSlim();

			var call = Task.Run(() =>
			{
				using (ReqqEngine.CancelKeptCalls(cancel.Token))
				{
					started.Set();
					return lambda.DynamicInvoke();
				}
			});
			started.Wait();
			cancel.Cancel();

			Exception? thrown = null;
			try
			{
				await call.WaitAsync(TimeSpan.FromSeconds(10));
			}
			catch (System.Reflection.TargetInvocationException e)
			{
				thrown = e.InnerException;
			}

			await Assert.That(thrown).IsTypeOf<ReqqCanceledException>().Because($"{tier}: the scope's token stops the kept lambda");
			await Assert.That(((ReqqCanceledException)thrown!).CancellationToken).IsEqualTo(cancel.Token).Because($"{tier}: the scope's own token");
			await Assert.That(output.ToString()).IsEqualTo("").Because($"{tier}: the lambda's catch does not catch it");
		}
	}

	/// <summary>
	/// An <c>await</c> in a lambda kept past its run waits on the token of its host's scope for the call too: the wait ends
	/// with <see cref="ReqqCanceledException"/> carrying that token once the host cancels it, as a run's own wait ends when
	/// its run's token is cancelled (.NET interop §2, <i>Awaiting</i>).
	/// </summary>
	/// <remarks>
	/// The lambda awaits a <see cref="TaskCompletionSource{TResult}"/>'s task that nothing completes, so only a wait that
	/// watches the scope's token can end. The host cancels the token after a short delay, long enough for the call to be
	/// inside the wait in the common case; when it cancels before, the wait sees a token cancelled already and ends at
	/// once, the same outcome. Granted: the gate's type, for the script to make one.
	/// </remarks>
	[Test]
	public async Task An_await_in_a_kept_lambda_is_ended_by_its_hosts_scope_on_both_tiers()
	{
		const string script = """
			gate = TaskCompletionSource of int()
			exit lam () do
				return await gate.Task
			end
			""";
		foreach (var tier in Tiers)
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			engine.Allow(typeof(TaskCompletionSource<>), typeof(Task<>));
			var result = engine.Run(script, "kept.reqq");
			await Assert.That(result.Diagnostics).IsEmpty().Because($"{tier}");
			var lambda = (Delegate)result.ExitValue!;
			using var cancel = new CancellationTokenSource();

			var call = Task.Run(() =>
			{
				using (ReqqEngine.CancelKeptCalls(cancel.Token))
					return lambda.DynamicInvoke();
			});
			cancel.CancelAfter(50);

			Exception? thrown = null;
			try
			{
				await call.WaitAsync(TimeSpan.FromSeconds(10));
			}
			catch (System.Reflection.TargetInvocationException e)
			{
				thrown = e.InnerException;
			}

			await Assert.That(thrown).IsTypeOf<ReqqCanceledException>().Because($"{tier}: the scope's token ends the wait");
			await Assert.That(((ReqqCanceledException)thrown!).CancellationToken).IsEqualTo(cancel.Token).Because($"{tier}: the scope's own token");
		}
	}

	/// <summary>
	/// The cancellation of a nested run, which a host method lets out into the script that called it, is
	/// an exception that script may catch: its own host did not cancel it. Only a run's own cancellation
	/// passes every <c>catch</c>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The outer script calls <see cref="NestedRuns.RunCancelled"/> inside a <c>try</c> that catches
	/// <see cref="OperationCanceledException"/> (granted for the <c>catch</c>, as it is not in the safe core).
	/// That method runs a nested script with a token already cancelled, so the nested run throws
	/// <see cref="ReqqCanceledException"/> before its first statement, and the method lets it out. The outer
	/// script must say "caught RQ1010", the start of the exception's message, then "goes on", and end normally.
	/// Before the fix, every <see cref="ReqqCanceledException"/> passed every <c>catch</c>, so the outer
	/// script was torn down with RQ1010 although nothing had cancelled it.
	/// </para>
	/// <para>
	/// All four pairs of tiers run: the outer and the nested run can each be either tier, and each tier's
	/// <c>catch</c> asks the same question (<see cref="Raising.Caught"/>).
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_nested_runs_cancellation_is_caught_by_the_script_that_ran_it_on_all_tier_pairs()
	{
		foreach (var outer in Tiers)
		{
			foreach (var nested in Tiers)
			{
				var script = $"""
					try
						NestedRuns.RunCancelled("{nested}")
					catch e as OperationCanceledException
						say "caught" e.Message.Substring(0, 6)
					end
					say "goes on"
					""";
				var output = new StringWriter { NewLine = "\n" };
				var engine = new ReqqEngine { Output = output, Tier = outer };
				engine.Allow(typeof(NestedRuns), typeof(OperationCanceledException));

				var result = engine.Run(script, "outer.reqq");
				await Assert.That(result.Diagnostics).IsEmpty().Because($"{outer} over {nested}");
				await Assert.That(output.ToString()).IsEqualTo("caught RQ1010\ngoes on\n").Because($"{outer} over {nested}");
			}
		}
	}
}

/// <summary>
/// The host for <see cref="CancellationTests.A_nested_runs_cancellation_is_caught_by_the_script_that_ran_it_on_all_tier_pairs"/>:
/// a method a script calls that runs another script and does not catch its errors.
/// </summary>
public static class NestedRuns
{
	/// <summary>Runs a script that says one thing, on the tier named by <paramref name="tier"/>, with a token already cancelled, and lets its <see cref="ReqqCanceledException"/> out.</summary>
	public static void RunCancelled(string tier)
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = Enum.Parse<ExecutionTier>(tier) };
		using var cancel = new CancellationTokenSource();
		cancel.Cancel();
		engine.Run("say \"never said\"", "nested.reqq", cancellationToken: cancel.Token);
	}
}
