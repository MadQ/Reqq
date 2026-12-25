using System.Globalization;
using System.Text;

/// <summary>
/// The question the <c>reqq</c> command asks at a console when a script needs more than it was granted (language design
/// §12, the <c>reqq</c> command): this once, always, or no.
/// </summary>
static class GrantPrompt
{
	/// <summary>What the user answered. No is the default: Enter alone, the end of the input, anything but a clear yes.</summary>
	public enum Answer { No, Once, Always }

	/// <summary>
	/// Asks on <paramref name="output"/> whether <paramref name="script"/> may use <paramref name="names"/>, .NET types and
	/// namespaces as <c>--allow</c> takes them, and run programs when <paramref name="shell"/>, and reads the answer from
	/// <paramref name="input"/>, asking again for one that is none of its words. <paramref name="onlyOnce"/> is why the
	/// answer cannot be remembered, when it cannot: "always" is then not offered, nor taken. <paramref name="untilChanged"/> is
	/// whether "always" lasts only until one of the script's files changes, and <paramref name="changed"/> those that did
	/// since it was last given. <paramref name="libraries"/> are the full paths of the .NET libraries it asks to load.
	/// </summary>
	public static Answer Ask(TextReader input, TextWriter output, string script, IReadOnlyCollection<string> names, bool shell, string? onlyOnce,
		bool untilChanged = false, IReadOnlyCollection<string>? changed = null, IReadOnlyCollection<string>? libraries = null)
	{
		output.WriteLine($"reqq: {Printable(script)} asks for more than a script may use by default:");
		foreach (var name in names)
			output.WriteLine($"  {name}");
		// Said in full, as it is worth more than any type: a program can do whatever its user can.
		if (shell)
			output.WriteLine("  to run programs (--address shell), which can do anything you can");
		foreach (var path in libraries ?? [])
			output.WriteLine($"  to load the library {Printable(path)}, whose code can do anything you can");
		// Said for every type and namespace: which of .NET's reach a file, straight or through another, is no list to keep right.
		if (names.Count > 0)
			output.WriteLine("Say yes only to a script you trust: with access to files, it can do anything you can.");
		foreach (var path in changed ?? [])
			output.WriteLine($"Changed since it was always allowed: {Printable(path)}");
		if (onlyOnce is not null)
			output.WriteLine($"The answer is for this run only: {onlyOnce}.");

		while (true)
		{
			output.Write(onlyOnce is not null ? "Allow it? [o]nce, [N]o: "
				: untilChanged ? "Allow it? [o]nce, [a]lways until it or its modules change, [N]o: "
				: libraries is { Count: > 0 } ? $"Allow it? [o]nce, [a]lways for this script, until {(libraries.Count == 1 ? "the library changes" : "a library changes")}, [N]o: "
				: "Allow it? [o]nce, [a]lways for this script, [N]o: ");
			output.Flush();
			switch (input.ReadLine()?.Trim().ToLowerInvariant())
			{
				case null:
					// The end of the input leaves the cursor on the question's line.
					output.WriteLine();
					return Answer.No;
				case "" or "n" or "no":
					return Answer.No;
				case "o" or "once":
					return Answer.Once;
				case "a" or "always" when onlyOnce is null:
					return Answer.Always;
			}
		}
	}

	/// <summary>
	/// <paramref name="path"/> with a <c>?</c> for each character that shows as none: an escape sequence in a file's name,
	/// which it may hold outside Windows, could rewrite the question it is part of, and a mark that turns the direction of
	/// text, which it may hold anywhere, could make it read as another script's.
	/// </summary>
	public static string Printable(string path)
	{
		var text = new StringBuilder(path.Length);
		foreach (var rune in path.EnumerateRunes())
		{
			if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
				text.Append('?');
			else
				text.Append(rune);
		}

		return text.ToString();
	}
}
