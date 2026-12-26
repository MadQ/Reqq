using System.Globalization;
using System.Text;
using Reqq.Packages;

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
	/// since it was last given. <paramref name="libraries"/> are the full paths of the .NET libraries it asks to load, and
	/// <paramref name="packages"/> the NuGet packages.
	/// </summary>
	public static Answer Ask(TextReader input, TextWriter output, string script, IReadOnlyCollection<string> names, bool shell, string? onlyOnce,
		bool untilChanged = false, IReadOnlyCollection<string>? changed = null, IReadOnlyCollection<string>? libraries = null, IReadOnlyCollection<FetchedPackage>? packages = null)
	{
		output.WriteLine($"reqq: {Printable(script)} asks for more than a script may use by default:");
		foreach (var name in names)
			output.WriteLine($"  {name}");
		// Said in full, as it is worth more than any type: a program can do whatever its user can.
		if (shell)
			output.WriteLine("  to run programs (--address shell), which can do anything you can");
		foreach (var path in libraries ?? [])
			output.WriteLine($"  to load the library {Printable(path)}, whose code can do anything you can");
		foreach (var package in packages ?? [])
			WritePackage(output, package);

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

	/// <summary>Writes what loading <paramref name="package"/> would bring: where it is from, how many others come along, and what is known to be wrong with them.</summary>
	public static void WritePackage(TextWriter output, FetchedPackage package)
	{
		var from = package.Source.Length == 0 ? "" : $" from {(Uri.TryCreate(package.Source, UriKind.Absolute, out var url) && url.Host == "api.nuget.org" ? "nuget.org" : Printable(package.Source))}";
		var needs = package.Needs.Count == 0 ? "" : $", and {package.Needs.Count} it needs";
		output.WriteLine($"  to load the package {Printable(package.Id)} {Printable(package.Version)}{from}{needs}, whose code can do anything you can");
		foreach (var vulnerability in package.Vulnerabilities)
			output.WriteLine($"    with a known vulnerability in {Printable(vulnerability)}");
	}

	/// <summary>
	/// Asks whether packages may be fetched from <paramref name="sources"/>, which the script brings and the user's own configuration has not. A question of its own, before
	/// the one for the packages, as what is fetched stays: only <c>y</c> is a yes.
	/// </summary>
	public static bool AskSources(TextReader input, TextWriter output, IEnumerable<string> sources)
	{
		output.WriteLine($"reqq: the script's packages may come from {string.Join(" and ", sources.Select(Printable))}, which only a nuget.config beside it or above it names.");
		output.WriteLine("What comes from there stays in the folder that your other .NET programs take their packages from.");
		output.Write("Fetch from there? [y]es, [N]o: ");
		output.Flush();
		var answer = input.ReadLine();
		if (answer is null)
			output.WriteLine();
		return answer?.Trim().ToLowerInvariant() is "y" or "yes";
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
