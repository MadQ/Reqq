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
	/// answer cannot be remembered, when it cannot: "always" is then not offered, nor taken.
	/// </summary>
	public static Answer Ask(TextReader input, TextWriter output, string script, IReadOnlyCollection<string> names, bool shell, string? onlyOnce)
	{
		output.WriteLine($"reqq: {Printable(script)} asks for more than a script may use by default:");
		foreach (var name in names)
			output.WriteLine($"  {name}");
		// Said in full, as it is worth more than any type: a program can do whatever its user can.
		if (shell)
			output.WriteLine("  to run programs (--address shell), which can do anything you can");
		// Said for every type and namespace: which of .NET's reach a file, straight or through another, is no list to keep right.
		if (names.Count > 0)
			output.WriteLine("Say yes only to a script you trust: with access to files, it can do anything you can.");
		if (onlyOnce is not null)
			output.WriteLine($"The answer is for this run only: {onlyOnce}.");

		while (true)
		{
			output.Write(onlyOnce is null ? "Allow it? [o]nce, [a]lways for this script, [N]o: " : "Allow it? [o]nce, [N]o: ");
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
	static string Printable(string path)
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
