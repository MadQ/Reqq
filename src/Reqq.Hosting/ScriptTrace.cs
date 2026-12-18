using Reqq.Runtime;

namespace Reqq.Hosting;

/// <summary>
/// What a script's run traces before its own <c>trace</c> says otherwise (language design §7, <i>Tracing</i>),
/// from least to most: each shows what the ones before it do. See <see cref="ReqqEngine.Trace"/>.
/// </summary>
/// <remarks>
/// The hosting API's own, rather than the runtime's: an embedder depends on this enum alone, and the runtime
/// stays free to change how it keeps the setting.
/// </remarks>
public enum ScriptTrace
{
	/// <summary>Nothing, as after <c>trace off</c>.</summary>
	Off,

	/// <summary>Each label passed or jumped to, and each procedure entered, as after <c>trace labels</c>.</summary>
	Labels,

	/// <summary>Each clause, before it runs, as after <c>trace all</c>.</summary>
	All,

	/// <summary>Each clause, and what it computed, as after <c>trace results</c>.</summary>
	Results,
}

static class ScriptTraces
{
	/// <summary>The runtime's setting for <paramref name="trace"/>, which <see cref="ReqqEngine.Trace"/> has checked.</summary>
	public static TraceSetting ToSetting(this ScriptTrace trace) => trace switch
	{
		ScriptTrace.Off => TraceSetting.Off,
		ScriptTrace.Labels => TraceSetting.Labels,
		ScriptTrace.All => TraceSetting.All,
		ScriptTrace.Results => TraceSetting.Results,
		_ => throw new ArgumentOutOfRangeException(nameof(trace), trace, "Not a trace setting."),
	};

	/// <summary>What a script or entry is bound for, for a run that starts with <paramref name="setting"/>, pausing or not.</summary>
	public static Semantics.Binding.TraceBinding Binding(TraceSetting setting, bool pauses) =>
		pauses ? Semantics.Binding.TraceBinding.Pauses : setting != TraceSetting.Off ? Semantics.Binding.TraceBinding.Traces : Semantics.Binding.TraceBinding.Default;

	/// <summary>
	/// The tracer of a run of <paramref name="program"/> that starts with <paramref name="setting"/>, pausing or not; null for a
	/// program that needs none. A run that starts pausing at <c>off</c> starts at <c>all</c>, as a bare <c>trace ?</c> does.
	/// </summary>
	/// <exception cref="ReqqException">RQ1015: the run starts pausing, and <paramref name="input"/> is null, so a pause has nothing to read.</exception>
	public static ScriptTracer? Tracer(Semantics.Binding.BoundProgram program, TextWriter output, System.Globalization.CultureInfo culture, TraceSetting setting, bool pauses, TextReader? input)
	{
		if (!program.NeedsTracer)
			return null;
		if (pauses && input is null)
			throw ReqqErrors.NoPauseInput();
		return new ScriptTracer(output, program.Culture ?? culture, pauses && setting == TraceSetting.Off ? TraceSetting.All : setting) { Pauses = pauses };
	}
}
