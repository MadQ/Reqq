namespace Reqq.Hosting;

/// <summary>What gives a name of a script another one, or why nothing does (<see cref="ReqqEngine.Rename"/>).</summary>
public sealed class ScriptRename
{
	internal ScriptRename(ScriptRange? place, string? refusal, IReadOnlyList<ScriptEdit> edits, string text, IReadOnlyList<ScriptFile> files)
	{
		Place = place;
		Refusal = refusal;
		Edits = edits;
		Text = text;
		Files = files;
	}

	/// <summary>Where the word is that was pointed at; <see langword="null"/> where there is no name.</summary>
	public ScriptRange? Place { get; }

	/// <summary>Why the name can't be changed, or not to this one, in a sentence to show; <see langword="null"/> when it can.</summary>
	public string? Refusal { get; }

	/// <summary>
	/// The changes: those in the script, then those in each other file, whose path their <see cref="ScriptEdit.Place"/> has, each in the order of its text. None when
	/// there is a <see cref="Refusal"/>, or the name is the one it has.
	/// </summary>
	public IReadOnlyList<ScriptEdit> Edits { get; }

	/// <summary>The script with the changes made; as it was when there are none.</summary>
	public string Text { get; }

	/// <summary>The other files that change, a module or a script that requires one, with the changes made. Nothing writes them.</summary>
	public IReadOnlyList<ScriptFile> Files { get; }
}

/// <summary>A piece of a script to put another text in place of (<see cref="ScriptRename"/>, <see cref="ScriptFix"/>).</summary>
public sealed class ScriptEdit
{
	internal ScriptEdit(ScriptRange place, string newText)
	{
		Place = place;
		NewText = newText;
	}

	/// <summary>The piece, by the lines and columns before any change.</summary>
	public ScriptRange Place { get; }

	/// <summary>What goes there.</summary>
	public string NewText { get; }
}
