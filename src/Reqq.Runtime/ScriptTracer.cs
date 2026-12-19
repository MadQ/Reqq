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
	/// The setting, whether the run pauses, and whether a <c>trace</c> ran, of one flow of control (language design §7, <i>Whose
	/// setting</i>): the main body's, or that of a body which sets the setting (<see cref="Keep"/>) or of an <c>async</c> call
	/// (<see cref="Fork"/>), each of which gets its own, a copy of its starter's. Only code of that flow writes it, so code
	/// running at the same time on another thread never changes it.
	/// </summary>
	sealed class Flow(TraceSetting setting, bool pauses, bool set, Flow? outer)
	{
		public TraceSetting Setting = setting;
		public bool Pauses = pauses;
		public bool Set = set;

		/// <summary>The flow this one was made from, which <see cref="Set(int)"/> gives back: null for the main body's.</summary>
		public readonly Flow? Outer = outer;
	}

	/// <summary>The main body's flow, which a thread whose execution context holds none of this tracer's uses, once one was made (<see cref="unforked"/>).</summary>
	Flow main = null!;

	/// <summary>
	/// The flow of the code running: an <see cref="AsyncLocal{T}"/>, as the execution context is what both tiers carry through an
	/// async call's waits, and what a lambda .NET runs on another thread starts with. Null for the main body's (<see cref="main"/>).
	/// Read only once a flow was made (<see cref="unforked"/>).
	/// </summary>
	readonly AsyncLocal<Flow?> flows = new();

	/// <summary>
	/// The main body's flow until a flow other than it is first made (<see cref="Keep"/>, <see cref="Fork"/>), then null. Until then
	/// every thread's flow is the main one, so the setting is read without the <see cref="AsyncLocal{T}"/>, whose read cost a traced
	/// program's calls some 18% compiled (TraceBenchmarks, Calls). A thread whose flow is another's made one itself or started from
	/// one that did, so it sees this cleared.
	/// </summary>
	Flow? unforked = new(setting, false, false, null);

	Flow Current => unforked ?? flows.Value ?? main;

	/// <summary>Called as a flow other than the main body's is made: from then on the main body's is <see cref="main"/>, read through the flow of the code running.</summary>
	void Forked()
	{
		if (unforked is { } first)
		{
			main = first;
			// After main: a thread that finds it cleared finds main set.
			Volatile.Write(ref unforked, null);
		}
	}

	/// <summary>
	/// The setting now, of the code running (<see cref="Flow"/>): <c>trace</c> sets it, a procedure call gives its caller's back
	/// when it returns. Read by the check before every traced clause.
	/// </summary>
	public TraceSetting Setting
	{
		get => Current.Setting;
		set => Current.Setting = value;
	}

	/// <summary>
	/// Whether the run pauses after each clause it shows (<c>trace ?results</c>): read by the trace points, as <see cref="Setting"/>
	/// is, and of a flow, as it is, so a procedure gives its caller's back.
	/// </summary>
	public bool Pauses
	{
		get => Current.Pauses;
		set => Current.Pauses = value;
	}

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

	/// <summary>The bit of <see cref="Keep"/>'s number that says the run pauses.</summary>
	const int PausesBit = 0x100;

	/// <summary>The bit of <see cref="Keep"/>'s number that says a <c>trace</c> ran (<see cref="set"/>).</summary>
	const int SetBit = 0x200;

	/// <summary>
	/// Whether a <c>trace</c> ran since <see cref="Pause"/> cleared it, other than in a procedure or block lambda that has
	/// returned, which gives back its caller's with <see cref="Set(int)"/>: whether a line typed at a pause set the setting
	/// itself, which it then keeps, rather than the one the pause suspended. Of a flow, as <see cref="Setting"/> is.
	/// </summary>
	bool set
	{
		get => Current.Set;
		set => Current.Set = value;
	}

	/// <summary>The setting a pause suspended while a line typed at it runs (<see cref="Pause"/>), which a bare <c>trace ?</c> in the line toggles.</summary>
	(TraceSetting Setting, bool Pauses)? suspended;

	/// <summary>The prefix of a line a pause writes: what the keys do, or the error of a line typed at it.</summary>
	const string PausePrefix = "       +++ ";

	/// <summary>Where the lines go.</summary>
	public TextWriter Output { get; } = output;

	/// <summary>
	/// Called as a procedure or block lambda that may change the setting starts: gives it a flow of its own, a copy of its
	/// caller's, which it gives back with <see cref="Set(int)"/> when it returns, so its <c>trace</c>s never touch its caller's,
	/// whichever thread it runs on (a lambda .NET runs on several at once). Returns the setting, whether the run pauses and
	/// whether a <c>trace</c> ran, as one number, for <see cref="Set(int)"/>.
	/// </summary>
	public int Keep()
	{
		Forked();
		var outer = flows.Value;
		var current = outer ?? main;
		flows.Value = new Flow(current.Setting, current.Pauses, current.Set, outer);
		return (int)current.Setting | (current.Pauses ? PausesBit : 0) | (current.Set ? SetBit : 0);
	}

	/// <summary>
	/// Called as the body of an <c>async</c> call starts: gives it a flow of its own, a copy of its starter's, so the call starts
	/// with its starter's setting and keeps what it sets (language design §7, <i>Whose setting</i>). Returns what <see cref="Join"/>
	/// puts back, for a body run on its caller's thread, whose execution context is its caller's.
	/// </summary>
	public object? Fork()
	{
		Forked();
		var outer = flows.Value;
		var current = outer ?? main;
		flows.Value = new Flow(current.Setting, current.Pauses, current.Set, outer);
		return outer;
	}

	/// <summary>Puts back the flow <see cref="Fork"/> returned, as the body of an <c>async</c> call has finished or first waits.</summary>
	public void Join(object? outer) => flows.Value = (Flow?)outer;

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

	/// <summary>
	/// Gives back the caller's flow when a procedure that kept it (<see cref="Keep"/>) returns. The caller's is as the body found it,
	/// as only the caller's own code writes it, and that waits for the body: so <paramref name="kept"/>, what <see cref="Keep"/>
	/// returned, is what it holds again.
	/// </summary>
	public void Set(int kept)
	{
		if (flows.Value is { } top)
			flows.Value = top.Outer;
		var current = Current;
		System.Diagnostics.Debug.Assert(kept == ((int)current.Setting | (current.Pauses ? PausesBit : 0) | (current.Set ? SetBit : 0)),
			"A caller's trace flow changed while a body it called had one of its own.");
		PauseDue &= current.Pauses;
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
