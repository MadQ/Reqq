namespace Reqq.Hosting;

/// <summary>How serious a <see cref="ScriptDiagnostic"/> is.</summary>
/// <remarks>
/// The hosting API's own, rather than the compiler's: a host sees what the engine reports, and the
/// compiler stays free to change how it keeps its diagnostics.
/// </remarks>
public enum ScriptSeverity
{
	/// <summary>The script cannot run.</summary>
	Error,

	/// <summary>The script runs, but probably not as intended.</summary>
	Warning,

	/// <summary>A hint.</summary>
	Info,
}
