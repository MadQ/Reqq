using Reqq.Hosting;

namespace Reqq.Repl;

/// <summary>What Tab puts on the empty prompt after an entry that did not run: the entry put right, or the <c>#allow</c> it needs (language design §13).</summary>
sealed class Suggestions
{
	readonly List<(string Title, string Entry)> all = [];

	/// <summary>Whether there is none.</summary>
	public bool IsEmpty => all.Count == 0;

	/// <summary>For the next entry.</summary>
	public void Clear() => all.Clear();

	/// <summary>Adds <paramref name="entry"/>, unless it is there.</summary>
	public void Add(string title, string entry)
	{
		if (!all.Exists(s => s.Entry == entry))
			all.Add((title, entry));
	}

	/// <summary>Adds what <paramref name="entry"/> becomes with each fix of <paramref name="diagnostics"/>, those of the entry that it did not run for.</summary>
	public void AddFixes(string entry, IReadOnlyList<ScriptDiagnostic> diagnostics)
	{
		// In a session a 'use' is no grant, so it doesn't help a type that is not granted (RQ0133): the '#allow' does, which the host suggests.
		var lacksGrant = diagnostics.Any(d => d.Id == "RQ0133");
		foreach (var diagnostic in diagnostics)
		{
			// A warning alone doesn't stop an entry, and a place with a path is in a module or in a procedure of an earlier entry.
			if (diagnostic is not { Severity: ScriptSeverity.Error, Path: "" } || diagnostic.Id == "RQ0133")
				continue;
			// The fix for every missing 'use' has those of the ungranted types too.
			foreach (var fix in lacksGrant && diagnostic.Id == "RQ0225" ? diagnostic.Fixes.Take(1) : diagnostic.Fixes)
				Add(fix.Title, Apply(entry, fix));
		}
	}

	/// <summary>The line that says what Tab does; the user sees the others by pressing it again.</summary>
	public override string ToString() => $"Tab: {all[0].Title}{(all.Count > 1 ? $" (Tab again: {all.Count - 1} more)" : "")}";

	/// <summary>What Tab makes of <paramref name="text"/>: the first on an empty prompt, the next one of one that was not changed. Null for anything else, where Tab does what it always does.</summary>
	public string? Next(string text)
	{
		if (all.Count == 0)
			return null;
		if (text.Length == 0)
			return all[0].Entry;
		var shown = all.FindIndex(s => s.Entry == text);
		return shown < 0 || all.Count == 1 ? null : all[(shown + 1) % all.Count].Entry;
	}

	static string Apply(string text, ScriptFix fix)
	{
		// From the last on, as each place is that of the text before any of them.
		foreach (var edit in fix.Edits.Reverse())
			text = text[..OffsetOf(text, edit.Place.Line, edit.Place.Column)] + edit.NewText + text[OffsetOf(text, edit.Place.EndLine, edit.Place.EndColumn)..];
		return text;
	}

	static int OffsetOf(string text, int line, int column)
	{
		var start = 0;
		for (; line > 1; line--)
			start = text.IndexOf('\n', start) + 1;
		return start + column - 1;
	}
}
