namespace Reqq.Hosting;

/// <summary>
/// A change to a script that takes away what a diagnostic is about (<see cref="ScriptDiagnostic.Fixes"/>), such as <c>default</c> in place of
/// <c>otherwise</c>. An editor shows it as a quick fix. Nothing makes the change but the host.
/// </summary>
public sealed class ScriptFix
{
	internal ScriptFix(string title, IReadOnlyList<ScriptEdit> edits)
	{
		Title = title;
		Edits = edits;
	}

	/// <summary>What it does, in a few words for a menu: <c>Change 'otherwise' to 'default'</c>.</summary>
	public string Title { get; }

	/// <summary>The changes, all in the file the diagnostic is in, in the order of its text. Each has its place as it is before any of them.</summary>
	public IReadOnlyList<ScriptEdit> Edits { get; }
}
