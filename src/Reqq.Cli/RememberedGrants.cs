using System.Text;

/// <summary>
/// The grants the user gave scripts with "always" (<see cref="GrantPrompt"/>), in the text file <paramref name="file"/>: a
/// line for each, the script's full path, a tab, and the grant as <c>--allow</c> takes it, or <see cref="Shell"/>.
/// </summary>
/// <remarks>
/// A grant is for a path, not for what the file holds: a script its author edits keeps its grants until it needs a new one
/// (language design §12). The file is as safe as the user's account, no safer, so an elevated run does not read it: any
/// program of the user's could write a line here and have an administrator's run believe it.
/// </remarks>
sealed class RememberedGrants(string file)
{
	/// <summary>The grant of running programs. A blank and no comma: no type or namespace has such a name.</summary>
	public const string Shell = "address shell";

	/// <summary>How paths compare: as the platform's file systems usually do. Where that is wrong, a script is asked about again, or a file of the same name in other case shares its grants.</summary>
	static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

	/// <summary>Whether <paramref name="script"/>'s path can be a line's: outside Windows, one may hold the characters that end its part.</summary>
	public static bool CanHold(string script) => script.AsSpan().IndexOfAny("\t\r\n") < 0;

	/// <summary>The grants of the script at the full path <paramref name="script"/>; none when the file is not there or cannot be read, as asking again does no harm.</summary>
	public IReadOnlyList<string> Of(string script)
	{
		// Most users have no such file, and every start of the command looks: no exception for that.
		if (!File.Exists(file))
			return [];
		try
		{
			return [.. File.ReadAllLines(file).Where(line => IsOf(line, script)).Select(line => line[(script.Length + 1)..])];
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return [];
		}
	}

	/// <summary>Adds <paramref name="grants"/> to those of the script at the full path <paramref name="script"/>.</summary>
	/// <exception cref="IOException">The file cannot be written.</exception>
	/// <exception cref="UnauthorizedAccessException">The file may not be written.</exception>
	public void Add(string script, IEnumerable<string> grants)
	{
		if (!CanHold(script))
			throw new IOException("the script's path has a tab or a line break in it");
		var known = Of(script);
		File.AppendAllLines(file, grants.Except(known).Select(grant => $"{script}\t{grant}"));
	}

	/// <summary>Removes every grant of the script at the full path <paramref name="script"/>, and says how many there were.</summary>
	/// <exception cref="IOException">The file cannot be read or written.</exception>
	/// <exception cref="UnauthorizedAccessException">The file may not be read or written.</exception>
	public int Forget(string script)
	{
		if (!File.Exists(file))
			return 0;
		// One open file for reading and writing, which nobody else may open: a grant added in between would be lost.
		using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
		List<string> kept = [];
		var forgotten = 0;
		using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
		while (reader.ReadLine() is { } line)
		{
			if (IsOf(line, script))
				forgotten++;
			else
				kept.Add(line);
		}

		if (forgotten == 0)
			return 0;
		stream.SetLength(0);
		using var writer = new StreamWriter(stream, leaveOpen: true);
		foreach (var line in kept)
			writer.WriteLine(line);
		return forgotten;
	}

	static bool IsOf(string line, string script) =>
		line.Length > script.Length + 1 && line[script.Length] == '\t' && line.StartsWith(script, PathComparison);
}
