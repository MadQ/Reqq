namespace Reqq.Runtime;

/// <summary>
/// What <c>trace</c> shows (language design §7, <i>Tracing</i>), from least to most: each shows what the
/// ones before it do, so a tier compares a trace point's level with the setting.
/// </summary>
public enum TraceSetting : byte
{
	/// <summary>Nothing: <c>trace off</c>, and where a run starts unless its host says otherwise.</summary>
	Off,

	/// <summary><c>trace labels</c>: each label passed or jumped to, and each procedure entered.</summary>
	Labels,

	/// <summary><c>trace all</c>: each clause, before it runs.</summary>
	All,

	/// <summary><c>trace results</c>: each clause, and what it computed.</summary>
	Results,
}

/// <summary>What a <c>trace</c> does to pausing (language design §7, <i>Tracing</i>, interactive tracing).</summary>
public enum TracePause : byte
{
	/// <summary>A setting without <c>?</c>: no pauses.</summary>
	Off,

	/// <summary><c>trace ?setting</c>: a pause after each clause shown.</summary>
	On,

	/// <summary>A bare <c>trace ?</c>: pausing on if it was off, off if it was on.</summary>
	Toggle,

	/// <summary>
	/// A bare <c>trace ?</c> in a line typed at a pause, which runs with tracing suspended: it toggles the pausing the line was
	/// suspended from, so that typed at a pause it turns pausing off, as in Rexx. The line's own code is what it says, the code
	/// of an <c>interpret</c> in it and a lambda written in it included; one in a procedure or lambda of the script's that the
	/// line calls is <see cref="Toggle"/>, the binder alone knowing which code is the line's own.
	/// </summary>
	ToggleTyped,
}

/// <summary>The lines a run writes with <c>say</c>, which both tiers write through.</summary>
public static class ScriptOutput
{
	/// <summary>
	/// Writes <paramref name="text"/> and a line break to <paramref name="output"/>, under the writer's lock: the body of an
	/// <c>async</c> call says on a thread of its own (.NET interop §3, 5b), and a host's writer (a <see cref="StringWriter"/>)
	/// is not made for two at once. A trace takes the same lock (<see cref="ScriptTracer.Clause"/>), so no line is mixed with another.
	/// </summary>
	public static void Say(TextWriter output, string text)
	{
		lock (output)
			output.WriteLine(text);
	}
}

/// <summary>
/// Where a run's trace goes, and its setting (language design §7, <i>Tracing</i>). Both tiers write the
/// same lines through it: the clause texts come from the binder, made once, and the values are formatted
/// here, so a traced run reads the same on either.
/// </summary>
/// <param name="output">Where the lines go.</param>
/// <param name="culture">The culture values are formatted in, as <c>say</c> formats them.</param>
/// <param name="setting">The setting the run starts with.</param>
public sealed class ScriptTracer(TextWriter output, IFormatProvider? culture, TraceSetting setting = TraceSetting.Off)
{
	/// <summary>The prefix of a result line, under its clause's text, as Rexx writes it.</summary>
	const string ResultPrefix = "       >>>   ";

	/// <summary>
	/// The setting now: <c>trace</c> sets it, a procedure call gives its caller's back when it returns.
	/// A field, as the check before every traced clause reads it.
	/// </summary>
	public TraceSetting Setting = setting;

	/// <summary>
	/// Whether the run pauses after each clause it shows (<c>trace ?results</c>): a field the trace points read, as
	/// <see cref="Setting"/> is. Kept with the setting (<see cref="Kept"/>), so a procedure gives its caller's back.
	/// </summary>
	public bool Pauses;

	/// <summary>
	/// Whether a pause is due: a clause was shown while <see cref="Pauses"/>, and the run pauses before it shows the
	/// next, so the clause's results come before the pause, as in Rexx. A field the trace points of a program that
	/// can pause read (<see cref="Pause"/>).
	/// </summary>
	public bool PauseDue;

	/// <summary>
	/// Whether a pause has said what the keys do, which the first pause of a run does once. A REPL session, whose entries
	/// each have a tracer of their own, carries it from entry to entry, so it is said once a session.
	/// </summary>
	public bool Introduced { get; set; }

	/// <summary>The bit of <see cref="Kept"/> that says the run pauses.</summary>
	const int PausesBit = 0x100;

	/// <summary>The bit of <see cref="Kept"/> that says a <c>trace</c> ran (<see cref="set"/>).</summary>
	const int SetBit = 0x200;

	/// <summary>
	/// Whether a <c>trace</c> ran since <see cref="Pause"/> cleared it, other than in a procedure or block lambda that has
	/// returned, which gives back its caller's with <see cref="Set(int)"/>: whether a line typed at a pause set the setting
	/// itself, which it then keeps, rather than the one the pause suspended.
	/// </summary>
	bool set;

	/// <summary>The setting a pause suspended while a line typed at it runs (<see cref="Pause"/>), which a bare <c>trace ?</c> in the line toggles.</summary>
	(TraceSetting Setting, bool Pauses)? suspended;

	/// <summary>The prefix of a line a pause writes: what the keys do, or the error of a line typed at it.</summary>
	const string PausePrefix = "       +++ ";

	/// <summary>Where the lines go.</summary>
	public TextWriter Output { get; } = output;

	/// <summary>
	/// The setting and whether the run pauses, as one number: what a procedure or block lambda that may change them keeps,
	/// and gives back with <see cref="Set(int)"/> when it returns. It keeps whether a <c>trace</c> ran too, so one in a procedure
	/// a line typed at a pause calls is not taken for the line's own.
	/// </summary>
	public int Kept => (int)Setting | (Pauses ? PausesBit : 0) | (set ? SetBit : 0);

	/// <summary>
	/// Writes a clause's text, as the binder made it: its line number, <c>*-*</c> and the clause. While the run pauses,
	/// a pause is then due (<see cref="PauseDue"/>), on a thread that pauses (<see cref="ScriptRun.MainBodyHere"/>).
	/// </summary>
	public void Clause(string text)
	{
		// A clause on several lines has them separated by \n, each written with the writer's own line break; under the
		// writer's lock, so a clause traced on another thread (an async call's body) is never mixed with this one.
		lock (Output)
			foreach (var line in text.AsSpan().EnumerateLines())
				Output.WriteLine(line);
		// Only a pause of a thread that pauses (ScriptRun.MainBodyHere): another's clause must not make one due there.
		if (Pauses && ScriptRun.MainBodyHere)
			PauseDue = true;
	}

	/// <summary>Writes what a clause computed: <c>>>></c> and the value, as the REPL echoes it, null as <c>null</c>.</summary>
	public void Result(ReqqValue value)
	{
		var text = string.Concat(ResultPrefix, value.IsNull ? "null" : ReqqText.Format(value, culture));
		// As a clause is: whole, whichever thread writes it.
		lock (Output)
			Output.WriteLine(text);
	}

	/// <summary>
	/// <c>trace value text</c>: RQ1013 when <paramref name="text"/> names no setting; empty, or null, is <c>off</c>, as a bare
	/// <c>trace</c> is. It takes no <c>?</c>, so it turns pausing off, as a setting without one does.
	/// </summary>
	public void Set(string? text)
	{
		Setting = Parse(text) ?? throw ReqqErrors.UnknownTraceSetting(text!);
		Pauses = PauseDue = false;
		set = true;
	}

	/// <summary>Gives back a setting kept as a number (<see cref="Kept"/>): a procedure's caller's, when the procedure returns.</summary>
	public void Set(int kept)
	{
		Setting = (TraceSetting)(kept & 0xFF);
		Pauses = (kept & PausesBit) != 0;
		set = (kept & SetBit) != 0;
		PauseDue &= Pauses;
	}

	/// <summary>
	/// <c>trace setting</c>, <c>trace ?setting</c> or a bare <c>trace ?</c>, which toggles pausing and keeps the setting,
	/// or makes it <c>all</c> when it turns pausing on at <c>off</c>. RQ1015 when it turns pausing on in a run whose host
	/// gives no input (<see cref="ScriptRun.Input"/>), where a pause would have nothing to read; it then changes nothing, so
	/// a script that catches it, or a REPL session that keeps the setting an entry left, goes on as before.
	/// </summary>
	public void Set(TraceSetting setting, TracePause pause, ScriptRun run)
	{
		// Typed at a pause, a bare 'trace ?' turns off the pausing the line was suspended from, unless the line set another.
		var toggle = pause is TracePause.Toggle or TracePause.ToggleTyped;
		var (current, currentPauses) = pause == TracePause.ToggleTyped && !set && suspended is { } outer ? outer : (Setting, Pauses);
		var pauses = toggle ? !currentPauses : pause == TracePause.On;
		if (toggle)
			setting = pauses && current == TraceSetting.Off ? TraceSetting.All : current;
		if (pauses && run.Input is null)
			throw ReqqErrors.NoPauseInput();

		(Setting, Pauses) = (setting, pauses);
		PauseDue &= pauses;
		set = true;
	}

	/// <summary>
	/// The pause due after a clause (<see cref="PauseDue"/>, language design §7, <i>Tracing</i>): reads lines from the
	/// run's input and runs each with <paramref name="line"/>, as the code of an <c>interpret</c> that lists the variables
	/// in reach, until an empty one, which runs on. The end of the input turns pausing off. An error in a line is written
	/// as <c>+++ ID: message</c>, and the run pauses again; an <c>exit</c> in it ends the run, and so does a cancellation
	/// while it waits (as in <see cref="ScriptRun.Pull"/>). A line that turns pausing off (<c>trace off</c>, <c>trace
	/// results</c>) runs on.
	/// </summary>
	public void Pause(ScriptRun run, Action<string> line)
	{
		// Only a thread a main body runs on pauses (language design §7, Tracing): another (an async call's body, a lambda .NET
		// runs elsewhere) would read the input the run's thread may be reading, and the lines typed would go to either. It
		// leaves the flag alone, which is the pausing thread's.
		if (!ScriptRun.MainBodyHere)
			return;
		PauseDue = false;
		if (!Introduced)
		{
			Introduced = true;
			Output.WriteLine(PausePrefix + "Interactive trace: Enter runs on; a line of Reqq runs here; 'trace off' ends the trace. +++");
		}

		var input = run.Input ?? throw ReqqErrors.NoPauseInput();
		while (true)
		{
			var text = input.ReadLine();
			// As after parse pull's read: a Ctrl+C that ended the read stops the run here, not as the end of the input.
			run.Check();
			if (text is null)
			{
				Pauses = false;
				return;
			}

			if (string.IsNullOrWhiteSpace(text))
				return;

			// The line runs with tracing suspended, as Rexx's debug input does: a lambda or procedure of the script's it calls is
			// not traced and does not pause in turn. A trace the line runs itself sticks; otherwise the setting comes back.
			var (setting, pauses) = (Setting, Pauses);
			// A line that turns pausing on and calls a lambda pauses in it, with its own suspension.
			var (outer, outerSet) = (suspended, set);
			suspended = (setting, pauses);
			(Setting, Pauses, set) = (TraceSetting.Off, false, false);
			try
			{
				line(text);
			}
			catch (Exception error) when (Raising.Caught(error, run) is { } caught)
			{
				// What a catch of the run would see: an exit, or the run's own cancellation, goes on and ends the run.
				Output.WriteLine(PausePrefix + (caught is ReqqException reqq ? $"{reqq.Id}: {reqq.Description}" : $"{caught.GetType().Name}: {caught.Message}"));
			}
			finally
			{
				// After an exit or a cancellation too: a REPL session keeps what the run left.
				// A line that set nothing leaves all as it found it: in a pause inside a pause (a typed line that turned pausing on,
				// then called a lambda), whether the outer line set a trace too, which it then keeps.
				if (!set)
					(Setting, Pauses, set) = (setting, pauses, outerSet);
				suspended = outer;
			}

			PauseDue = false;
			if (!Pauses)
				return;
		}
	}

	/// <summary>The setting <paramref name="text"/> names: lowercase words, as keywords are; null for none.</summary>
	public static TraceSetting? Parse(string? text) => text switch
	{
		null or "" or "off" => TraceSetting.Off,
		"labels" => TraceSetting.Labels,
		"all" => TraceSetting.All,
		"results" => TraceSetting.Results,
		_ => null,
	};
}
