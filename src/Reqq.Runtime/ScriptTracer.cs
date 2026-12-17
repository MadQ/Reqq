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

	/// <summary>Where the lines go.</summary>
	public TextWriter Output { get; } = output;

	/// <summary>Writes a clause's text, as the binder made it: its line number, <c>*-*</c> and the clause.</summary>
	public void Clause(string text)
	{
		// A clause on several lines has them separated by \n, each written with the writer's own line break.
		foreach (var line in text.AsSpan().EnumerateLines())
			Output.WriteLine(line);
	}

	/// <summary>Writes what a clause computed: <c>>>></c> and the value, as the REPL echoes it, null as <c>null</c>.</summary>
	public void Result(ReqqValue value) => Output.WriteLine(string.Concat(ResultPrefix, value.IsNull ? "null" : ReqqText.Format(value, culture)));

	/// <summary><c>trace value text</c>: RQ1013 when <paramref name="text"/> names no setting; empty, or null, is <c>off</c>, as a bare <c>trace</c> is.</summary>
	public void Set(string? text) => Setting = Parse(text) ?? throw ReqqErrors.UnknownTraceSetting(text!);

	/// <summary>Gives back a setting kept as a number: a procedure's caller's, when the procedure returns.</summary>
	public void Set(int setting) => Setting = (TraceSetting)setting;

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
