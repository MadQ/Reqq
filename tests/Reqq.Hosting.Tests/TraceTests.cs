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

			engine.Trace = TraceSetting.Results;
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
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Trace = TraceSetting.All };
		var session = new ReqqSession(engine);

		session.Run("x = 1\ntrace off");
		engine.Trace = TraceSetting.Results;
		session.Run("y = 2");

		await Assert.That(output.ToString()).IsEqualTo("     1 *-* x = 1\n     2 *-* trace off\n");
	}

	/// <summary>
	/// <see cref="ReqqEngine.Trace"/> refuses a value that is not one of the settings, as a cast from a number can
	/// make one: 4 is past <see cref="TraceSetting.Results"/>, and a tracer compares settings by their order, so it
	/// would act as a setting no script can name.
	/// </summary>
	[Test]
	public async Task Trace_refuses_a_value_that_is_no_setting()
	{
		var engine = new ReqqEngine();
		await Assert.That(() => engine.Trace = (TraceSetting)4).Throws<ArgumentOutOfRangeException>();
	}

	static StringWriter Writer() => new(CultureInfo.InvariantCulture) { NewLine = "\n" };
}
