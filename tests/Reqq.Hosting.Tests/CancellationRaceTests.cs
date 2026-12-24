using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Cancellations that once did not arrive (<see href="https://github.com/MadQ/Reqq/issues/33">#33</see>): one that .NET code the
/// script called saw before the run did, which the script could then catch; one of a lambda that a host keeps from a session,
/// between two entries; and one just before the script's own <c>exit</c>. <see cref="CancellationTests"/> has the rest of the rules.
/// </summary>
public class CancellationRaceTests
{
	static readonly ExecutionTier[] Tiers = [ExecutionTier.Interpreter, ExecutionTier.Compiled, ExecutionTier.Tiered];

	/// <summary>
	/// However a command's handler answers a cancellation of the run, no <c>catch</c> of the script catches it, and the host gets
	/// <see cref="ReqqCanceledException"/> with the run's token, the script's place and, inside, what the handler threw. Each of
	/// the handlers cancels the run itself, so that it is sure to be the first to see it: the order that was wrong.
	/// </summary>
	/// <remarks>
	/// The kinds: "throws", from <c>ThrowIfCancellationRequested</c>, without a task; "task", a task that is cancelled when the
	/// run looks at it; "linked", an exception that carries another token, as a handler with a time limit of its own throws
	/// from a source linked to the run's; "wrapped", in the <see cref="AggregateException"/> that <see cref="Task.Wait()"/> throws;
	/// "nested", from another run that was given the same token, whose own cancellation a script may otherwise catch. For
	/// "async" the command is in an <c>async procedure</c>, whose task the main body awaits. The place is the command's, on line 3,
	/// but for "nested", whose exception has the place of the nested script, which is the one that got no further.
	/// </remarks>
	[Test]
	[Arguments("throws")]
	[Arguments("task")]
	[Arguments("linked")]
	[Arguments("wrapped")]
	[Arguments("nested")]
	[Arguments("async")]
	public async Task A_cancellation_that_a_handler_sees_first_is_not_caught(string kind)
	{
		var script = kind == "async"
			? """
				try
					await work()
				catch e
					say "caught" e.Message
				end
				say "went on"
				async procedure work()
					address work "x"
				end
				"""
			: """
				-- the command is on line 3
				try
					address work "x"
				catch e
					say "caught" e.Message
				finally
					say "finally"
				end
				say "went on"
				""";
		foreach (var tier in Tiers)
		{
			using var cancel = new CancellationTokenSource();
			var output = new StringWriter();
			var engine = new ReqqEngine { Output = output, Tier = tier };
			if (kind == "task")
				engine.Address("work", (FormattableString _, CancellationToken token) =>
				{
					cancel.Cancel();
					return Task.FromCanceled(token);
				});
			else
				engine.Address("work", (FormattableString _, CancellationToken token) =>
				{
					using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
					cancel.Cancel();
					if (kind == "linked")
						linked.Token.ThrowIfCancellationRequested();
					if (kind == "wrapped")
						Task.FromCanceled(token).Wait(CancellationToken.None);
					if (kind == "nested")
						new ReqqEngine().Run("say 1", cancellationToken: token);
					token.ThrowIfCancellationRequested();
					return 0;
				});

			ReqqCanceledException? thrown = null;
			try
			{
				engine.Run(script, "race.reqq", cancellationToken: cancel.Token);
			}
			catch (ReqqCanceledException e)
			{
				thrown = e;
			}

			await Assert.That(output.ToString().ReplaceLineEndings("\n")).IsEqualTo(kind == "async" ? "" : "finally\n").Because($"{tier}: no catch, and the finally");
			await Assert.That(thrown).IsNotNull().Because($"{tier}: the host gets the cancellation");
			await Assert.That(thrown!.CancellationToken).IsEqualTo(cancel.Token).Because($"{tier}: the run's token, not the handler's");
			if (kind is not ("nested" or "async"))
				await Assert.That((thrown.Line, thrown.InnerException is OperationCanceledException)).IsEqualTo((3, true)).Because($"{tier}: the command's place, and the handler's exception inside");
		}
	}

	/// <summary>
	/// The same in an <c>async</c> call that nobody awaits, whose error ends the run at the main body's end: the host gets the
	/// cancellation with the run's token, placed at that end, and what the handler threw inside.
	/// </summary>
	/// <remarks>
	/// Without script threads, so that the call runs to its end on the main body's thread, and the run's end finds its failure. With
	/// them, the main body's wait for the call may see the cancellation first and stop the run at the call, on line 1, with
	/// nothing to put inside, which is right too.
	/// </remarks>
	[Test]
	public async Task A_cancellation_that_an_unawaited_calls_handler_sees_first_ends_the_run()
	{
		foreach (var tier in Tiers)
		{
			using var cancel = new CancellationTokenSource();
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier, ScriptThreads = false };
			engine.Address("work", (FormattableString _, CancellationToken token) =>
			{
				cancel.Cancel();
				token.ThrowIfCancellationRequested();
			});

			ReqqCanceledException? thrown = null;
			try
			{
				engine.Run("""
					call work
					say "the end"
					async procedure work()
						address work "x"
					end
					""", cancellationToken: cancel.Token);
			}
			catch (ReqqCanceledException e)
			{
				thrown = e;
			}

			await Assert.That(thrown?.CancellationToken).IsEqualTo(cancel.Token).Because($"{tier}: the run's token");
			await Assert.That((thrown!.Line, thrown.InnerException is OperationCanceledException)).IsEqualTo((2, true)).Because($"{tier}: the main body's end, and the handler's exception inside");
		}
	}
	/// <summary>
	/// The same with ordinary timing: the host cancels from a timer while a handler waits in <c>Task.Delay</c> with the run's token,
	/// so the task and the run learn of it at about the same time, on different threads. Before the fix, the <c>catch</c>
	/// took it in most of the runs.
	/// </summary>
	/// <remarks>Forty runs on each tier, eight at once, for the two orders to come up; every one must end cancelled.</remarks>
	[Test]
	public async Task A_cancellation_during_a_wait_is_never_caught()
	{
		foreach (var tier in Tiers)
		{
			var caught = 0;
			Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
			{
				using var cancel = new CancellationTokenSource();
				var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
				engine.Address("work", (FormattableString _, CancellationToken token) => Task.Delay(Timeout.Infinite, token));
				cancel.CancelAfter(20);
				try
				{
					engine.Run("try\naddress work \"x\"\ncatch e\nnop\nend", cancellationToken: cancel.Token);
					Interlocked.Increment(ref caught);
				}
				catch (ReqqCanceledException)
				{
				}
			});
			await Assert.That(caught).IsEqualTo(0).Because($"{tier}");
		}
	}

	/// <summary>
	/// While the run is not cancelled, a handler's own time limit is an error like any other, which the script catches: only the
	/// host's cancellation passes a <c>catch</c>, not every <see cref="OperationCanceledException"/>.
	/// </summary>
	/// <remarks>The run has a token that could be cancelled and is not, so the rule must look at whether it is.</remarks>
	[Test]
	public async Task A_handlers_own_time_limit_is_still_caught()
	{
		foreach (var tier in Tiers)
		{
			using var cancel = new CancellationTokenSource();
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			engine.Address("work", (FormattableString _, CancellationToken token) => Task.FromCanceled(new CancellationToken(canceled: true)));

			var result = engine.Run("try\naddress work \"x\"\ncatch e\nexit \"caught\"\nend", cancellationToken: cancel.Token);

			await Assert.That(result.ExitValue).IsEqualTo("caught").Because($"{tier}");
		}
	}

	/// <summary>
	/// Every <c>exit</c> is a check (language design §7, <i>Cancellation</i>), a plain one at the top level too, which returns
	/// rather than throws: a run cancelled just before it ends as cancelled, not with the <c>exit</c>'s value.
	/// </summary>
	/// <remarks>The host's method cancels the run and returns, so the <c>exit</c> is the first check after it; its place is the exception's.</remarks>
	[Test]
	public async Task An_exit_at_the_top_level_checks()
	{
		foreach (var tier in Tiers)
		{
			using var cancel = new CancellationTokenSource();
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			engine.Address("work", (FormattableString _) => cancel.Cancel());

			ReqqCanceledException? thrown = null;
			try
			{
				engine.Run("address work \"x\"\nexit 7", cancellationToken: cancel.Token);
			}
			catch (ReqqCanceledException e)
			{
				thrown = e;
			}

			await Assert.That(thrown?.Line).IsEqualTo(2).Because($"{tier}: stopped at the exit");
		}
	}

	/// <summary>
	/// A lambda that a host keeps from a session is stopped between entries by the token of the host's scope for the call
	/// (<see cref="ReqqEngine.CancelKeptCalls"/>), as one from a script is after its run; before, nothing stopped it. It then
	/// still belongs to the session: an entry that calls it stops it with the entry's own token.
	/// </summary>
	/// <remarks>
	/// The lambda loops for ever inside a <c>try</c> whose <c>catch</c> would end it with "caught". The first call is made with no
	/// entry running and stops only by the scope. Then an entry runs with a token of its own, to see that the state between
	/// entries does not outlast them, and a scope is used once more after it. Each wait is bounded by ten seconds, which only a
	/// lambda that nothing stops would reach.
	/// </remarks>
	[Test]
	public async Task A_sessions_kept_lambda_is_stopped_between_entries()
	{
		var output = new StringWriter();
		Func<int>? kept = null;
		var engine = new ReqqEngine { Output = output };
		engine.Address("keep", (FormattableString command) => kept = (Func<int>)command.GetArgument(0)!);
		var session = new ReqqSession(engine);
		var defined = session.Run("""
			spin as Func of int = lam () do
				try
					do forever
					end
				catch e
					say "caught"
				end
				return 0
			end
			address keep $"{spin}"
			""");
		await Assert.That(string.Join("; ", defined.Diagnostics)).IsEqualTo("").Because("the entry compiles");

		await InScope("between two entries");

		using (var entry = new CancellationTokenSource(50))
		{
			var run = session.RunAsync("call spin", entry.Token);
			await Assert.That(async () => await run.WaitAsync(TimeSpan.FromSeconds(10))).Throws<ReqqCanceledException>();
		}

		await InScope("after another entry");
		await Assert.That(output.ToString()).IsEqualTo("");

		async Task InScope(string when)
		{
			using var cancel = new CancellationTokenSource();
			var call = Task.Run(() =>
			{
				using (ReqqEngine.CancelKeptCalls(cancel.Token))
					return kept!();
			});
			cancel.CancelAfter(50);
			ReqqCanceledException? thrown = null;
			try
			{
				await call.WaitAsync(TimeSpan.FromSeconds(10));
			}
			catch (ReqqCanceledException e)
			{
				thrown = e;
			}

			await Assert.That(thrown?.CancellationToken).IsEqualTo(cancel.Token).Because(when);
		}
	}
}
