using System.Globalization;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ReqqEngine.Address{TResult}(string, Func{FormattableString, TResult})"/> and its other overloads (language design §8),
/// where the hosting API's contract goes beyond what a conformance case can show: the exact
/// <see cref="FormattableString"/> a handler receives (a case sees it only through the suite's own
/// handlers, as text), which names a host may register, that registering again changes what a
/// script compiles to, and that a failed command is the handler's own exception.
/// </summary>
public class AddressTests
{
	/// <summary>
	/// The handler gets the command's format and its values unconverted, on both tiers. The format
	/// has a hole per value, numbered in order, with the alignment and format the script wrote, and
	/// the script's literal braces doubled, so <see cref="string.Format(string, object[])"/> reads them
	/// back as braces. The values are boxed as their own types, an <c>int</c> and a <c>double</c>
	/// rather than their text: that is what lets a handler pass them on as parameters. The double is
	/// declared as one, so the test does not depend on the type of a bare <c>1.5</c>.
	/// </summary>
	[Test]
	public async Task The_handler_gets_the_format_and_the_values_unconverted_on_both_tiers()
	{
		const string script = """
			n = 5
			d as double = 1.5
			s = "x"
			address db $"a {n} b {d,6:F2} c {{x}} {s}"
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			FormattableString? received = null;
			var engine = Engine(tier, out _);
			engine.Address("db", (FormattableString command) => received = command);
			engine.Run(script);

			await Assert.That(received).IsNotNull().Because(tier.ToString());
			await Assert.That(received!.Format).IsEqualTo("a {0} b {1,6:F2} c {{x}} {2}").Because(tier.ToString());
			await Assert.That(received.GetArguments()).IsEquivalentTo(new object?[] { 5, 1.5, "x" }).Because(tier.ToString());
			await Assert.That(received.GetArgument(0)!.GetType()).IsEqualTo(typeof(int)).Because(tier.ToString());
			await Assert.That(received.GetArgument(1)!.GetType()).IsEqualTo(typeof(double)).Because(tier.ToString());
			await Assert.That(received.ToString(CultureInfo.InvariantCulture)).IsEqualTo("a 5 b   1.50 c {x} x").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A negative alignment reaches the handler as <c>{0,-4}</c> with an ASCII minus sign whatever
	/// culture the script is compiled in. The format is made when the script is compiled, and is
	/// read back by <see cref="string.Format(IFormatProvider, string, object[])"/>'s parser, which
	/// takes only <c>-</c>; a culture whose negative sign is U+2212, as some are, made the format
	/// unreadable when the number was written with the current culture. The test makes such a
	/// culture current (and the default for new threads, in case the engine compiles on its own),
	/// so it does not run in parallel with other tests.
	/// </summary>
	[Test]
	[NotInParallel]
	public async Task A_negative_alignment_is_written_the_same_in_every_culture_on_both_tiers()
	{
		var minus = (CultureInfo)CultureInfo.InvariantCulture.Clone();
		minus.NumberFormat.NegativeSign = "−";
		var (current, threads) = (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture);
		try
		{
			CultureInfo.CurrentCulture = minus;
			CultureInfo.DefaultThreadCurrentCulture = minus;
			foreach (var tier in Enum.GetValues<ExecutionTier>())
			{
				string? format = null;
				var engine = Engine(tier, out _);
				engine.Address("db", (FormattableString command) => format = command.Format);
				engine.Run("n = 5\naddress db $\"[{n,-4}]\"");

				await Assert.That(format).IsEqualTo("[{0,-4}]").Because(tier.ToString());
			}
		}
		finally
		{
			CultureInfo.CurrentCulture = current;
			CultureInfo.DefaultThreadCurrentCulture = threads;
		}
	}

	/// <summary>
	/// A handler's result may be of a type the host does not make public, or did not grant: a script
	/// sees it as its nearest granted base class, here <see cref="object"/>, as it sees a dynamic
	/// value, and can pass it on (to <c>say</c>, which calls its <c>ToString</c>) on both tiers. The
	/// IL tier loads the handler from its own assembly, which a delegate type naming a type it cannot
	/// see would break when the method is compiled. Three cases, each handled another way: a private
	/// class (the handler seen as a <c>Func</c> of <see cref="object"/>, by covariance), a private
	/// struct (boxed when it is registered, as covariance does not reach value types) and a public
	/// struct not granted (boxed by the script). Private types nested in the tests are the least
	/// visible types a host can have.
	/// </summary>
	[Test]
	public async Task A_handler_may_return_a_type_the_host_keeps_private_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Address("hidden", command => new Hidden(command.ArgumentCount));
			engine.Address("hiddenValue", command => new HiddenValue(command.ArgumentCount));
			engine.Address("shownValue", command => new ShownValue(command.ArgumentCount));
			var result = engine.Run("""
				say address hidden $"{1} {2}"
				say address hiddenValue $"{1}"
				say address shownValue "x"
				""");

			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("Hidden { Count = 2 }\nHiddenValue { Count = 1 }\nShownValue { Count = 0 }\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A private result type is seen as <see cref="object"/> also when it counts as granted: the host
	/// grants the class it is nested in, and a nested type of a granted type is granted too. Granting
	/// does not make it public, so the IL tier still could not name it, and the interpreter would run
	/// what the IL tier fails to compile.
	/// </summary>
	[Test]
	public async Task A_private_result_nested_in_a_granted_type_is_seen_as_object_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Allow(typeof(AddressTests));
			engine.Address("hidden", command => new Hidden(command.ArgumentCount));
			var result = engine.Run("say address hidden \"x\"");

			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("Hidden { Count = 0 }\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A name is what the lexer reads as a name, Unicode letters included, so a host can register
	/// every environment a script can name: <c>données</c> registers, and a script sends it a command
	/// on both tiers.
	/// </summary>
	[Test]
	public async Task A_name_with_unicode_letters_is_registered_and_used_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Address("données", command => command.Format);
			engine.Run("say address données \"select 1\"");

			await Assert.That(output.ToString()).IsEqualTo("select 1\n").Because(tier.ToString());
		}
	}

	sealed record Hidden(int Count);

	readonly record struct HiddenValue(int Count);

	/// <summary>A value type the script can see but was not granted, so it is boxed to <see cref="object"/>.</summary>
	public readonly record struct ShownValue(int Count);

	/// <summary>
	/// A command's value is what the handler returns, as its own type: an <c>int</c> the script then
	/// adds to, on both tiers. The handler returns the number of arguments, so a command that lost
	/// or gained one would print another number.
	/// </summary>
	[Test]
	public async Task A_command_is_the_value_the_handler_returns_on_both_tiers()
	{
		const string script = """
			a = 1
			b = 2
			say (address db $"{a} {b}") * 10
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Address("db", command => command.ArgumentCount);
			engine.Run(script);

			await Assert.That(output.ToString()).IsEqualTo("20\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A failed command is the handler's own exception, the same object, not a wrapper, so a host's
	/// catch sees what its handler threw, and it carries the place of the command, line 2 column 1, on
	/// both tiers. The IL tier calls the handler through a delegate it loads from the run, and the
	/// interpreter through reflection, which would wrap the exception if nothing unwrapped it.
	/// </summary>
	[Test]
	public async Task A_failed_command_is_the_handlers_exception_at_the_commands_place_on_both_tiers()
	{
		const string script = """
			say "before"
			address db "drop table x"
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var thrown = new InvalidOperationException("no table x");
			var engine = Engine(tier, out _);
			engine.Address<int>("db", _ => throw thrown);

			var caught = await Assert.That(() => engine.Run(script)).Throws<InvalidOperationException>().Because(tier.ToString());
			await Assert.That(caught).IsSameReferenceAs(thrown).Because(tier.ToString());
			await Assert.That(ScriptPlace.Of(caught!) is { Line: 2, Column: 1 }).IsTrue().Because(tier.ToString());
		}
	}

	/// <summary>
	/// Registering a name again replaces its environment, and a script compiled with the old one is
	/// compiled again: the engine caches compiled programs, and a command's type comes from the
	/// handler's, so a cached program would otherwise still treat the command as an <c>int</c>. After
	/// the second registration the same source gives RQ0118 (an <c>Action</c>'s command has no value)
	/// and does not run.
	/// </summary>
	[Test]
	public async Task Registering_again_replaces_the_environment_and_compiles_the_script_again()
	{
		const string script = "say address db \"select 1\"";
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.Address("db", _ => 1);
		var first = engine.Run(script);
		engine.Address("db", (FormattableString _) => { });
		var second = engine.Run(script);

		await Assert.That(first.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("1\n");
		await Assert.That(string.Join(" ", second.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0118");
	}

	/// <summary>
	/// A name is refused when a script could not write it after <c>address</c>: empty, starting with
	/// a digit or a combining mark (which the lexer takes only after a letter), holding a hyphen or a
	/// blank. A host learns of the mistake when it registers the name,
	/// not from a script's RQ0175 that says the environment does not exist. Null name or handler are
	/// refused as null.
	/// </summary>
	[Test]
	[Arguments("")]
	[Arguments("1db")]
	[Arguments("my-db")]
	[Arguments("my db")]
	[Arguments("́a")]
	public async Task A_name_a_script_cannot_write_is_refused(string name) =>
		await Assert.That(() => new ReqqEngine().Address(name, _ => 1)).Throws<ArgumentException>();

	/// <summary>A null name or handler is an <see cref="ArgumentNullException"/>, the overload's contract.</summary>
	[Test]
	public async Task A_null_name_or_handler_is_refused()
	{
		await Assert.That(() => new ReqqEngine().Address(null!, _ => 1)).Throws<ArgumentNullException>();
		await Assert.That(() => new ReqqEngine().Address("db", (Func<FormattableString, int>)null!)).Throws<ArgumentNullException>();
		await Assert.That(() => new ReqqEngine().Address("db", (Action<FormattableString>)null!)).Throws<ArgumentNullException>();
	}

	/// <summary>
	/// A command whose handler returns a task that is not done is a place where an <c>async</c> procedure hands back to its
	/// caller, as an <c>await</c> is (language design §8), on both tiers: the command is lowered to the same wait, so the
	/// interpreter's script thread and the compiled tier's state machine each treat it as theirs.
	/// </summary>
	/// <remarks>
	/// <c>gate</c>'s handler returns the task of a <see cref="TaskCompletionSource{TResult}"/> that only <c>open</c>'s handler
	/// completes, and only the main body sends <c>open</c>, after the call. So the order is fixed: the body waits in its
	/// command, the caller goes on, says "caller" and opens the gate, and its <c>await</c> of the call waits until the body
	/// has gone on with 41 and returned 42. A command that did not hand back would hold the caller in the call for ever, and
	/// the bound would fail the test. The source runs its continuations asynchronously so that <c>SetResult</c> does not
	/// run the body's rest inside <c>open</c>'s handler, which a host's real task would not do either.
	/// </remarks>
	[Test]
	public async Task A_command_in_an_async_procedure_hands_back_to_its_caller_on_both_tiers()
	{
		const string script = """
			async procedure work()
				v = address gate "select v"
				say "work" v
				return v + 1
			end

			t = work()
			say "caller"
			address open "go"
			say await t
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
			var engine = Engine(tier, out var output);
			engine.Address("gate", _ => gate.Task);
			engine.Address("open", (FormattableString _) => gate.SetResult(41));
			var result = await Task.Run(() => engine.Run(script)).WaitAsync(TimeSpan.FromSeconds(10));

			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("caller\nwork 41\n42\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A task whose result type the host keeps private is waited for too, and its result is seen as its nearest granted base
	/// class, <see cref="object"/>, as a private result is when no task carries it; a <see cref="ValueTask{TResult}"/> of a
	/// public type is waited for as a <see cref="Task{TResult}"/> is, and its <c>int</c> is one the script computes with.
	/// </summary>
	/// <remarks>
	/// The IL tier cannot name <c>Task&lt;Hidden&gt;</c>, so the binder sees the handler as one that gives an
	/// <see cref="object"/> and waits for its task as it waits for a <c>dynamic</c> value: this checks that path gives the
	/// task's own result on both tiers, not the task, and that <c>say</c> gets the record's text. Both tasks are done a
	/// millisecond after the handler returns, so the script really waits; the value task's 10 times 3 arguments is 30.
	/// </remarks>
	[Test]
	public async Task A_task_of_a_private_type_and_a_value_task_are_waited_for_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Address("hidden", async command =>
			{
				await Task.Delay(1);
				return new Hidden(command.ArgumentCount);
			});
			engine.Address("count", command => new ValueTask<int>(Task.Delay(1).ContinueWith(_ => command.ArgumentCount, TaskScheduler.Default)));
			var result = await Task.Run(() => engine.Run("""
				say address hidden $"{1} {2}"
				say (address count $"{1} {2} {3}") * 10
				""")).WaitAsync(TimeSpan.FromSeconds(10));

			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("Hidden { Count = 2 }\n30\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A task-like value type that is not public, a <see cref="ValueTask{TResult}"/> of a private struct, is refused when it
	/// is registered, with either overload: compiled code cannot name it, so it would be boxed to <see cref="object"/>, and a
	/// script that is given an <see cref="object"/> does not wait for it. A host learns of that at once, not from a script
	/// whose command silently gives a box instead of a result.
	/// </summary>
	[Test]
	public async Task A_task_like_value_type_the_script_cannot_name_is_refused()
	{
		await Assert.That(() => new ReqqEngine().Address("v", _ => new ValueTask<HiddenValue>(new HiddenValue(1)))).Throws<ArgumentException>();
		await Assert.That(() => new ReqqEngine().Address("v", (FormattableString _, CancellationToken _) => new ValueTask<HiddenValue>(new HiddenValue(1)))).Throws<ArgumentException>();
	}

	/// <summary>
	/// A handler that takes a <see cref="CancellationToken"/>, called from a lambda its host kept past its run, gets the token
	/// of the host's scope for the call (<see cref="ReqqEngine.CancelKeptCalls"/>), on both tiers: that is what stops the
	/// lambda once its run has ended, so it is what should stop the work its command starts (language design §8).
	/// </summary>
	/// <remarks>
	/// The run's own token, which a case's run gets, is no longer watched once the run has ended; a handler given it would
	/// never see the host cancel the call. The script hands the lambda out by <c>exit</c>; the host calls it inside a scope
	/// and compares the token the handler got with the scope's.
	/// </remarks>
	[Test]
	public async Task A_kept_lambdas_command_gets_the_token_of_its_hosts_scope_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			CancellationToken? seen = null;
			var engine = Engine(tier, out _);
			engine.Address("db", (FormattableString _, CancellationToken token) =>
			{
				seen = token;
				return 1;
			});
			var result = engine.Run("exit lam () to address db \"select 1\"");
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());

			using var scope = new CancellationTokenSource();
			using (ReqqEngine.CancelKeptCalls(scope.Token))
				((Delegate)result.ExitValue!).DynamicInvoke();

			await Assert.That(seen).IsEqualTo(scope.Token).Because(tier.ToString());
		}
	}

	/// <summary>
	/// A run cancelled while a command waits for its handler's task ends at the command, with the host's token, and the
	/// handler's token is cancelled with it, so the work the command started can stop too, on both tiers.
	/// </summary>
	/// <remarks>
	/// The handler's task is a <see cref="TaskCompletionSource{TResult}"/>'s that nothing completes, so only a wait that
	/// watches the run's token ends; the handler does not stop its task when its token is cancelled, so the command's wait
	/// ends for the run's sake and not the task's. The handler starts the 50 ms that cancel the token, so the run is surely in
	/// the command, and almost always in its wait by then; cancelled earlier, the wait ends at once, at the same place, line 2.
	/// A timer started with the run instead could fire before a slow compile (the suite's load) let the run reach the command,
	/// which stops the run with no place and never calls the handler.
	/// </remarks>
	[Test]
	public async Task A_cancelled_run_ends_a_commands_wait_and_cancels_its_token_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			CancellationToken handed = default;
			using var cancel = new CancellationTokenSource();
			var engine = Engine(tier, out _);
			engine.Address("db", (FormattableString _, CancellationToken token) =>
			{
				handed = token;
				cancel.CancelAfter(50);
				return new TaskCompletionSource<int>().Task;
			});

			ReqqCanceledException? stopped = null;
			try
			{
				await Task.Run(() => engine.Run("say \"waiting\"\nx = address db \"select 1\"\nsay \"not reached\"", cancellationToken: cancel.Token)).WaitAsync(TimeSpan.FromSeconds(10));
			}
			catch (ReqqCanceledException e)
			{
				stopped = e;
			}

			await Assert.That(stopped).IsNotNull().Because(tier.ToString());
			await Assert.That(stopped!.CancellationToken).IsEqualTo(cancel.Token).Because($"{tier}: the host's own token");
			await Assert.That(stopped.Line).IsEqualTo(2).Because($"{tier}: placed at the command");
			await Assert.That(handed.IsCancellationRequested).IsTrue().Because($"{tier}: the handler's token is the run's");
		}
	}

	/// <summary>
	/// An <c>exit</c> asked on another thread ends a main body waiting in a command, as it ends one waiting in an
	/// <c>await</c> (language design §7), but does not cancel the handler's token: an <c>exit</c> ends the script, and is
	/// no failure of the command, which a host may still want finished (language design §8). On both tiers.
	/// </summary>
	/// <remarks>
	/// The handler's task never completes, so only the exit's ask ends the wait. The lambda that asks it first waits for
	/// <c>entered</c>, which only the handler completes, so the main body is surely in the command when the ask comes:
	/// before its wait, which then ends at once, or in it, which the ask wakes. A lambda that only waited a while could ask
	/// before a slow compile (the suite's load) let the main body reach the command, which would never call the handler.
	/// <c>gate</c>'s handler hands the script the <see cref="TaskCompletionSource{TResult}"/> as a value (it is no task, so
	/// the command does not wait for it). The run is given a token of the host's that nothing cancels, so the handler gets
	/// that token, and the test can see the exit left it alone; with no token the handler would get one that can never be
	/// cancelled, and the check would prove nothing. Granted: <see cref="Task"/>, to run the lambda on another thread, and
	/// the source and its task, to wait in it. The run's value is the exit's, 4.
	/// </remarks>
	[Test]
	public async Task An_exit_ends_a_commands_wait_without_cancelling_its_token_on_both_tiers()
	{
		const string script = """
			entered = address gate "entered"
			leaves = lam () do
				await entered.Task
				exit 4
			end
			call Task.Run(leaves)
			x = address db "select 1"
			say "not reached"
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			CancellationToken handed = default;
			var engine = Engine(tier, out var output);
			var entered = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
			engine.Allow(typeof(Task), typeof(Task<>), typeof(TaskCompletionSource<>));
			engine.Address("gate", _ => entered);
			engine.Address("db", (FormattableString _, CancellationToken token) =>
			{
				handed = token;
				entered.SetResult(1);
				return new TaskCompletionSource<int>().Task;
			});
			using var host = new CancellationTokenSource();
			var result = await Task.Run(() => engine.Run(script, cancellationToken: host.Token)).WaitAsync(TimeSpan.FromSeconds(10));

			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(result.ExitValue).IsEqualTo((object)4).Because(tier.ToString());
			await Assert.That(output.ToString()).IsEmpty().Because(tier.ToString());
			await Assert.That(handed).IsEqualTo(host.Token).Because($"{tier}: the handler got the run's token");
			await Assert.That(handed.IsCancellationRequested).IsFalse().Because($"{tier}: an exit does not cancel the command");
		}
	}

	/// <summary>
	/// A command whose handler's task gives nothing has no value (language design §8): used as one it is RQ0118, which names
	/// the command as <c>address env</c>, as it does for a handler that returns nothing, both for a <see cref="Task"/> and for
	/// a task of a type the host keeps private; and as a clause, the private one is waited for and the script goes on.
	/// </summary>
	/// <remarks>
	/// The two take different paths: a <see cref="Task"/> is waited for as the script can name it, and <c>HiddenTask</c>, a
	/// private subclass compiled code cannot name, as a <c>dynamic</c> value, whose wait gives a null that must not become
	/// a value. Both lower the command to more than the handler's call, so the RQ0118 message must find the command by its
	/// syntax: it once quoted the whole command text for a waited one. In brackets the node is the brackets', and an
	/// <c>Action</c> handler's command there was once named <c>Invoke</c>; <c>z</c> and <c>w</c> try that. <c>HiddenTask</c> runs its empty body when it is made,
	/// so it is done; the clause run shows that path still runs, on both tiers.
	/// </remarks>
	[Test]
	public async Task A_command_whose_task_gives_nothing_has_no_value_named_as_its_command_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Address("plain", _ => Task.Delay(1));
			engine.Address("hidden", _ => new HiddenTask());

			engine.Address("none", (FormattableString _) => { });
			var misused = engine.Run("x = address plain \"a\"\ny = address hidden \"b\"\nz = (address plain \"c\")\nw = (address none \"d\")");
			await Assert.That(misused.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0118", "RQ0118", "RQ0118", "RQ0118"]).Because(tier.ToString());
			await Assert.That(misused.Diagnostics[0].Message).Contains("'address plain'").Because(tier.ToString());
			await Assert.That(misused.Diagnostics[1].Message).Contains("'address hidden'").Because(tier.ToString());
			await Assert.That(misused.Diagnostics[2].Message).Contains("'address plain'").Because($"{tier}: in brackets");
			await Assert.That(misused.Diagnostics[3].Message).Contains("'address none'").Because($"{tier}: an Action handler's, in brackets");

			var clause = engine.Run("address hidden \"c\"\nsay \"went on\"");
			await Assert.That(clause.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("went on\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// The element names of a handler's tuple, and the <c>dynamic</c> it returns, reach the script on both tiers (language
	/// design §8, issue #28), though the delegate's type says neither: they are read from the method behind it.
	/// </summary>
	/// <remarks>
	/// Each handler has its names in another place: <c>local</c> is a method with a declared return type, <c>later</c> a
	/// lambda whose task's result type is written out, <c>literal</c> a lambda whose names only its tuple literal says, and
	/// <c>loose</c> gives a <c>dynamic</c>, whose <c>Length</c> is looked up when the line runs. <c>made</c> is a compiled
	/// expression, a method with no attributes to read, which must still give its tuple, by <c>Item1</c>. <c>wider</c> is a
	/// method that returns a <c>string</c>, registered as a handler of <c>object</c>: the command is what was registered,
	/// so <c>Length</c> on it does not compile (RQ0129).
	/// </remarks>
	[Test]
	public async Task A_handlers_element_names_and_dynamic_reach_the_script_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Address<(int code, string text)>("local", Local);
			engine.Address("later", async Task<(int code, (int x, int y) at)> (FormattableString _) =>
			{
				await Task.Delay(1);
				return (4, (5, 6));
			});
			engine.Address("literal", (FormattableString command) => (count: command.ArgumentCount, 1));
			engine.Address("loose", dynamic (FormattableString command) => command.Format);
			System.Linq.Expressions.Expression<Func<FormattableString, ValueTuple<int, int>>> made = command => new ValueTuple<int, int>(7, 8);
			engine.Address("made", made.Compile());
			engine.Address<object>("wider", Text);

			var result = engine.Run("""
				r = address local "c"
				say r.code r.text
				say (address later "c").at.y
				say (address literal "c").count
				say (address loose "four").Length
				say (address made "c").Item1
				""");
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("3 c\n6\n0\n4\n7\n").Because(tier.ToString());

			var wider = engine.Run("say (address wider \"c\").Length");
			await Assert.That(wider.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0129"]).Because(tier.ToString());
		}

		static (int code, string text) Local(FormattableString command) => (3, command.Format);
		static string Text(FormattableString command) => command.Format;
	}

	/// <summary>A task of a type the host keeps private, done when it is made, whose result is nothing.</summary>
	sealed class HiddenTask : Task
	{
		public HiddenTask() : base(static () => { }) => RunSynchronously();
	}

	static ReqqEngine Engine(ExecutionTier tier, out StringWriter output)
	{
		output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		return new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
	}

	/// <summary>
	/// A handler's result of a public type the host did not grant is that type, as an exposed value is, so using its member is
	/// RQ0133 and the host reads in <see cref="RunResult.MissingGrants"/> what to grant; once granted, the script runs. The
	/// same for the result of a task. A result with a granted base class is still seen as that, and its members work.
	/// </summary>
	[Test]
	public async Task A_result_of_a_type_not_granted_is_a_missing_grant()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			foreach (var command in new[] { "now", "later" })
			{
				var engine = Engine(tier, out var output);
				engine.Address("now", _ => new Ungranted());
				engine.Address("later", async Task<Ungranted> (_) => { await Task.Yield(); return new Ungranted(); });
				engine.Address("list", _ => new Names { "Ada" });
				var script = $"p = address {command} \"x\"\nsay p.Name\nsay (address list \"x\").Count";

				var refused = engine.Run(script);
				await Assert.That(refused.Diagnostics.Single().Id).IsEqualTo("RQ0133").Because($"{tier} {command}");
				await Assert.That(refused.MissingGrants).IsEquivalentTo([typeof(Ungranted)]).Because($"{tier} {command}");

				engine.Allow(typeof(Ungranted));
				await Assert.That(engine.Run(script).Diagnostics).IsEmpty().Because($"{tier} {command}");
				await Assert.That(output.ToString()).IsEqualTo("a name\n1\n").Because($"{tier} {command}");
			}
		}
	}

	/// <summary>A public class with one property, which <see cref="A_result_of_a_type_not_granted_is_a_missing_grant"/> grants late.</summary>
	public sealed class Ungranted
	{
		/// <summary>The property the script reads.</summary>
		public string Name => "a name";
	}

	/// <summary>A public class nobody grants, with a granted base class.</summary>
	public sealed class Names : List<string>;
}
