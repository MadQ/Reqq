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
}
