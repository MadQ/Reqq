using System.Globalization;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Where <c>warn</c> writes (language design §7, <i>Warnings</i>): <see cref="ReqqEngine.ErrorOutput"/>. The conformance
/// suite shows what a warning says, in a host that sets no such writer; that a second writer gets the warnings and
/// only them needs a host that has one.
/// </summary>
public class WarnTests
{
	/// <summary>
	/// Every way a script can come to a <c>warn</c> writes to the host's error output, and every <c>say</c> to its output: in
	/// the main body, a procedure, a lambda, an <c>async</c> call, which runs on a thread of its own, and the code of an
	/// <c>interpret</c>, which is bound and run apart. Each says and warns the same word, so a line in the wrong writer
	/// shows as one missing and one too many. All three tiers.
	/// </summary>
	/// <remarks>The call is awaited before the next clause, so the order of the lines is fixed.</remarks>
	[Test]
	public async Task Warnings_go_to_the_error_output_and_nothing_else_does()
	{
		const string script = """
			say "main"; warn "main"
			inside()
			[1].ToList().ForEach(lam n do
				say "lambda"; warn "lambda"
			end)
			await later()
			word = "interpret"
			interpret "say word; warn word" using word
			procedure inside()
				say "procedure"; warn "procedure"
			end
			async procedure later()
				say "async"; warn "async"
			end
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var output = Writer();
			var errors = Writer();
			var result = new ReqqEngine { Output = output, ErrorOutput = errors, Tier = tier }.Run(script);

			await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Message))).IsEqualTo("");
			await Assert.That(errors.ToString()).IsEqualTo("main\nprocedure\nlambda\nasync\ninterpret\n").Because($"{tier}: warnings");
			await Assert.That(output.ToString()).IsEqualTo("main\nprocedure\nlambda\nasync\ninterpret\n").Because($"{tier}: output");
		}
	}

	/// <summary>
	/// The errors of <c>async</c> calls that nobody awaited and that do not end the run go to
	/// <see cref="ReqqEngine.AsyncErrorDropped"/>, each once, and never the one that does end it: that one is thrown, or was an
	/// <c>exit</c>'s to hide. On all three tiers, for the four ways a run can end:
	/// </summary>
	/// <remarks>
	/// An <c>exit</c> drops the one error; without one, the first of two is the run's and the second is dropped; an error of the
	/// script's own drops the call's; and after <c>await Task.WhenAll(…)</c>, where no call's own task was awaited, the run's error
	/// is the first call's, the same exception, which must not be told of a second time, but the second call's must be. The
	/// calls run one after another, as the second waits for the first, so that which is first is no accident. Last, a call that
	/// fails because it awaited another through a <c>WhenAll</c> fails with the other's exception: one error, told of once.
	/// </remarks>
	[Test]
	[Arguments("a = bad(1)\nexit 5", "", "one:(5,16)")]
	[Arguments("a = bad(1)\nb = after(a)", "one", "two:(9,2)")]
	[Arguments("a = bad(1)\nraise ArgumentException(\"own\")", "own", "one:(5,16)")]
	[Arguments("a = bad(1)\nawait Task.WhenAll(a, after(a))", "one", "two:(9,2)")]
	[Arguments("call both\nexit 5", "", "one:(5,16)")]
	public async Task A_dropped_error_of_an_async_call_goes_to_the_host(string main, string thrown, string dropped)
	{
		var script = main + "\n" + """

			async procedure bad(n as int)
				if n = 1 then raise InvalidOperationException("one")
			end
			async procedure after(other as Task)
				do while not other.IsCompleted; nop; end
				raise InvalidOperationException("two")
			end
			async procedure both()
				await Task.WhenAll(bad(1), bad(0))
			end
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var told = new List<string>();
			var engine = new ReqqEngine { Output = Writer(), Tier = tier, AsyncErrorDropped = e => told.Add($"{e.Message}:{ScriptPlace.Of(e)}") };
			engine.Allow(typeof(Task));
			var error = "";
			try
			{
				var result = engine.Run(script);
				await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.ToString()))).IsEqualTo("");
			}
			catch (Exception e) when (e is InvalidOperationException or ArgumentException)
			{
				error = e.Message;
			}

			await Assert.That((error, string.Join(" ", told))).IsEqualTo((thrown, dropped)).Because($"{tier}");
		}
	}

	/// <summary>
	/// A session's entry tells of its dropped errors as a run does, here behind the <c>exit</c> that ends the session.
	/// </summary>
	[Test]
	public async Task A_sessions_entry_tells_of_a_dropped_error_too()
	{
		var told = new List<string>();
		var session = new ReqqSession(new ReqqEngine { Output = Writer(), AsyncErrorDropped = e => told.Add(e.Message) });
		session.Run("async procedure bad()\nraise InvalidOperationException(\"lost\")\nend");
		session.Run("call bad\nexit");
		await Assert.That(string.Join(" ", told)).IsEqualTo("lost");
	}

	/// <summary>
	/// A tiered run that moves to the IL tier while it runs warns to the same writer before and after the move, since the
	/// compiled code takes over the interpreted run rather than starting one of its own. With no heat at all the
	/// loop moves as soon as its compile is done, so the two hundred thousand passes run on both tiers; a warning
	/// at the first pass and one at the last must both arrive, in order, and nothing in the output.
	/// </summary>
	[Test]
	public async Task Warnings_of_a_run_that_moves_to_the_IL_tier_stay_in_the_error_output()
	{
		var output = Writer();
		var errors = Writer();
		var engine = new ReqqEngine { Output = output, ErrorOutput = errors, Tier = ExecutionTier.Tiered, TieredHeat = 1 };

		engine.Run("do i = 1 to 200000\n\tif i = 1 or i = 200000 then warn i\nend");

		await Assert.That(errors.ToString()).IsEqualTo("1\n200000\n");
		await Assert.That(output.ToString()).IsEqualTo("");
	}

	/// <summary>
	/// A REPL session's entries warn to the engine's error output too, read when the entry starts, as its output is: the
	/// second entry goes to the writer set after the first. A <c>warn</c> is no echo, so nothing of it is in the output.
	/// </summary>
	[Test]
	public async Task Entries_of_a_session_warn_to_the_engine_s_error_output()
	{
		var (output, first, second) = (Writer(), Writer(), Writer());
		var engine = new ReqqEngine { Output = output, ErrorOutput = first };
		var session = new ReqqSession(engine);

		session.Run("warn \"one\"");
		engine.ErrorOutput = second;
		session.Run("warn \"two\"");

		await Assert.That((output.ToString(), first.ToString(), second.ToString())).IsEqualTo(("", "one\n", "two\n"));
	}

	static StringWriter Writer() => new(CultureInfo.InvariantCulture) { NewLine = "\n" };
}
