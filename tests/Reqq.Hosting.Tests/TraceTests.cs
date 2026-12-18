using System.Globalization;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// What a host's trace settings do (language design §7, <i>Tracing</i>): <see cref="ReqqEngine.Trace"/>, the
/// setting a run starts with, and <see cref="ReqqEngine.TraceOutput"/>, where the lines go. The conformance suite
/// shows what a script's own <c>trace</c> writes, always to the engine's output; a setting the script never names,
/// a second writer, and a setting changed between two runs of one script need a host.
/// </summary>
public class TraceTests
{
	/// <summary>
	/// A script with no <c>trace</c> is compiled with no tracing while the engine's setting is off, and that program
	/// is cached; once the host asks for <c>results</c>, the same script must be compiled again with tracing, or the
	/// cached program would run untraced. So the script runs twice on one engine: first with the setting off, when
	/// nothing reaches the trace writer, then with <c>results</c>, when the trace writer gets the assignment and the
	/// <c>say</c> with their results (Rexx's form: the line number in six columns, <c>*-*</c>, then <c>&gt;&gt;&gt;</c>
	/// and the value). The script's own output goes to <see cref="ReqqEngine.Output"/> alone both times, so a trace
	/// written to the wrong writer, or the value 2 traced as anything else, fails. Both tiers.
	/// </summary>
	[Test]
	public async Task Host_setting_traces_a_script_without_trace_once_it_is_set_on_both_tiers()
	{
		const string script = "x = 1 + 1\nsay x";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var output = Writer();
			var trace = Writer();
			var engine = new ReqqEngine { Output = output, TraceOutput = trace, Culture = CultureInfo.InvariantCulture, Tier = tier };

			engine.Run(script);
			await Assert.That(trace.ToString()).IsEqualTo("").Because($"{tier}: off");

			engine.Trace = ScriptTrace.Results;
			engine.Run(script);
			await Assert.That(trace.ToString()).IsEqualTo("     1 *-* x = 1 + 1\n       >>>   2\n     2 *-* say x\n       >>>   2\n").Because($"{tier}: results");
			await Assert.That(output.ToString()).IsEqualTo("2\n2\n").Because($"{tier}: the script's output");
		}
	}

	/// <summary>
	/// A session starts with the engine's setting as it is when the session is made, and keeps its own from then on:
	/// an entry's <c>trace</c> carries on to the entries after it, and a change to the engine's setting after the
	/// session started does not reach it. The engine starts at <c>all</c>, so the first entry is traced with no
	/// result; it sets <c>off</c>, so the second entry is not traced, even though the engine was set to
	/// <c>results</c> between them. A session that read the engine's setting at each entry would trace the second.
	/// </summary>
	[Test]
	public async Task Session_starts_with_the_engine_s_setting_and_keeps_its_own()
	{
		var output = Writer();
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Trace = ScriptTrace.All };
		var session = new ReqqSession(engine);

		session.Run("x = 1\ntrace off");
		engine.Trace = ScriptTrace.Results;
		session.Run("y = 2");

		await Assert.That(output.ToString()).IsEqualTo("     1 *-* x = 1\n     2 *-* trace off\n");
	}

	/// <summary>
	/// The code of an <c>interpret</c> traces itself even in a script that cannot trace (one with no <c>trace</c> of its
	/// own, compiled with no tracing so that tracing costs nothing while off), and its lines must still go to the host's
	/// <see cref="ReqqEngine.TraceOutput"/>: the run makes its tracer for the interpret's code to share, on the host's
	/// writer. If it did not, the interpreted code would make one on the script's output, and the trace lines would land
	/// among what the script says. The interpreted <c>x = 2</c> is traced with its result, on line 2 of the code; the
	/// script's own <c>say x</c> after it is not, as the script cannot trace. Both tiers.
	/// </summary>
	[Test]
	public async Task Interpreted_trace_in_a_script_that_cannot_trace_goes_to_the_trace_writer_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var output = Writer();
			var trace = Writer();
			var engine = new ReqqEngine { Output = output, TraceOutput = trace, Culture = CultureInfo.InvariantCulture, Tier = tier };

			engine.Run("x = 1\ninterpret \"trace results\\nx = 2\" expose x\nsay x");

			await Assert.That(trace.ToString()).IsEqualTo("     2 *-* x = 2\n       >>>   2\n").Because($"{tier}: the trace writer");
			await Assert.That(output.ToString()).IsEqualTo("2\n").Because($"{tier}: the script's output");
		}
	}

	/// <summary>
	/// In a session, a setting made by an entry's <c>interpret</c> carries on to the entries after it, as one made by
	/// the entry's own <c>trace</c> does. The first entry has no <c>trace</c> of its own, so it cannot trace; the session
	/// must still give it a tracer to share with its interpret's code and read the setting back from it, or the
	/// <c>results</c> its code set would be lost with the run. The second entry is then traced with its result.
	/// </summary>
	[Test]
	public async Task Session_keeps_a_setting_an_entry_s_interpret_made()
	{
		var output = Writer();
		var session = new ReqqSession(new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture });

		session.Run("interpret \"trace results\"");
		session.Run("y = 2");

		await Assert.That(output.ToString()).IsEqualTo("     1 *-* y = 2\n       >>>   2\n");
	}

	/// <summary>
	/// <see cref="ReqqEngine.Trace"/> refuses a value that is not one of the settings, as a cast from a number can
	/// make one: 4 is past <see cref="ScriptTrace.Results"/>, and a tracer compares settings by their order, so it
	/// would act as a setting no script can name.
	/// </summary>
	[Test]
	public async Task Trace_refuses_a_value_that_is_no_setting()
	{
		var engine = new ReqqEngine();
		await Assert.That(() => engine.Trace = (ScriptTrace)4).Throws<ArgumentOutOfRangeException>();
	}

	/// <summary>The line the first pause of a run writes, saying what the keys do.</summary>
	const string Banner = "       +++ Interactive trace: Enter runs on; a line of Reqq runs here; 'trace off' ends the trace. +++\n";

	/// <summary>
	/// <see cref="ReqqEngine.TracePauses"/> makes a run pause though its script has no <c>trace ?</c>, and a script must be
	/// compiled again for it: one compiled without pauses has none, and nowhere for a typed line to reach its variables.
	/// So the script runs twice on one engine, first without pauses, which caches it, then with them. The setting is
	/// <see cref="ScriptTrace.Off"/>, which a pausing run starts at <c>all</c>, so <c>x = 1</c> is shown with no result;
	/// the pause after it reads <c>x = 5</c> from <see cref="ReqqEngine.Input"/>, which assigns the script's own
	/// variable, then an empty line, which runs on, and <c>say x</c> says 5. A cached program without pauses would say 1
	/// and leave the input unread; a typed line that assigned a copy would say 1 too. The pause after <c>say x</c>, the
	/// last clause, is dropped with the run, so the input's last line is left for the next reader. Both tiers.
	/// </summary>
	[Test]
	public async Task Host_pauses_a_script_without_trace_and_a_typed_line_assigns_its_variable_on_both_tiers()
	{
		const string script = "x = 1\nsay x";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var output = Writer();
			var trace = Writer();
			var engine = new ReqqEngine { Output = output, TraceOutput = trace, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Run(script);

			var input = new StringReader("x = 5\n\nleft\n");
			engine.Input = input;
			engine.TracePauses = true;
			engine.Run(script);

			await Assert.That(output.ToString()).IsEqualTo("1\n5\n").Because($"{tier}: the script's output");
			await Assert.That(trace.ToString()).IsEqualTo("     1 *-* x = 1\n" + Banner + "     2 *-* say x\n").Because($"{tier}: the trace writer");
			await Assert.That(input.ReadToEnd()).IsEqualTo("left\n").Because($"{tier}: the input after the run");
		}
	}

	/// <summary>
	/// A run the host starts pausing with no <see cref="ReqqEngine.Input"/> is RQ1015 before the script starts: its pauses
	/// would have nothing to read, and a run that went on without them would not be what the host asked for. The script
	/// says something first, so an error raised at its first pause, rather than before it starts, would leave that in the
	/// output.
	/// </summary>
	[Test]
	public async Task Host_pauses_with_no_input_is_RQ1015_before_the_script_starts()
	{
		var output = Writer();
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, TracePauses = true };

		var error = await Assert.That(() => engine.Run("say \"started\"\nx = 1")).Throws<ReqqException>();

		await Assert.That(error!.Id).IsEqualTo("RQ1015");
		await Assert.That(output.ToString()).IsEqualTo("");
	}

	/// <summary>
	/// A <c>trace ?results</c> in a REPL session whose host gives no input is RQ1015 at the <c>trace</c>, and it must change
	/// nothing: the session keeps the setting an entry leaves, so a tracer left pausing would make every later entry, a
	/// <c>trace off</c> included, fail with RQ1015 before it runs, and the session could never recover. So after the error,
	/// an entry runs untraced, as the session started: <c>say 1</c> says 1, with no trace line before it.
	/// </summary>
	[Test]
	public async Task Session_with_no_input_keeps_its_setting_after_trace_with_a_question_mark_fails()
	{
		var output = Writer();
		var session = new ReqqSession(new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture });

		var error = await Assert.That(() => session.Run("trace ?results")).Throws<ReqqException>();
		await Assert.That(error!.Id).IsEqualTo("RQ1015");

		session.Run("say 1");
		await Assert.That(output.ToString()).IsEqualTo("1\n");
	}

	/// <summary>
	/// Each line typed at a pause runs as the code of an <c>interpret</c>, so a host that does not allow <c>interpret</c>
	/// cannot have pauses either: a run it starts pausing does not compile, RQ0178, and does not run. The script has no
	/// <c>interpret</c> and no <c>trace ?</c> of its own, so the error can only come from the host's setting; it has no place
	/// in the script, as nothing there asked for it.
	/// </summary>
	[Test]
	public async Task Host_pauses_where_interpret_is_not_allowed_is_RQ0178()
	{
		var engine = new ReqqEngine { Output = Writer(), Input = new StringReader(""), TracePauses = true, AllowInterpret = false };

		var result = engine.Run("x = 1");

		await Assert.That(result.Ran).IsFalse();
		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0178");
	}

	static StringWriter Writer() => new(CultureInfo.InvariantCulture) { NewLine = "\n" };
}
