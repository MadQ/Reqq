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

	/// <summary>
	/// Whether <paramref name="script"/>, a full path, can be a line's, and names the same script each time. Not one with the
	/// characters that end its part, which a name may hold outside Windows; nor one that is no valid UTF-16, as a name may be
	/// on Windows, which UTF-8 cannot write; nor a device or an open file by its number (<c>/dev/fd/63</c>, which is what
	/// bash passes for <c>&lt;(curl …)</c>), as the next script by that name is another.
	/// </summary>
	public static bool CanHold(string script) =>
		script.AsSpan().IndexOfAny("\t\r\n") < 0
		&& !script.EnumerateRunes().Contains(Rune.ReplacementChar)
		&& !script.StartsWith("/dev/", StringComparison.Ordinal) && !script.StartsWith("/proc/", StringComparison.Ordinal)
		&& !script.StartsWith(@"\\.\", StringComparison.Ordinal);

	/// <summary>The grants of the script at the full path <paramref name="script"/>; none when the file is not there or cannot be read, as asking again does no harm.</summary>
	public IReadOnlyList<string> Of(string script)
	{
		try
		{
			return [.. Lines().Where(line => IsOf(line, script)).Select(line => line[(script.Length + 1)..])];
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return [];
		}
	}

	/// <summary>Adds <paramref name="grants"/> to those of the script at the full path <paramref name="script"/>.</summary>
	/// <exception cref="IOException">The file cannot be read or written.</exception>
	/// <exception cref="UnauthorizedAccessException">The file may not be read or written.</exception>
	public void Add(string script, IEnumerable<string> grants)
	{
		if (!CanHold(script))
			throw new IOException("no grant can be kept for this path");
		var lines = Lines();
		var known = lines.Where(line => IsOf(line, script)).Select(line => line[(script.Length + 1)..]);
		Write([.. lines, .. grants.Except(known).Select(grant => $"{script}\t{grant}")]);
	}

	/// <summary>Removes every grant of the script at the full path <paramref name="script"/>, and says how many there were.</summary>
	/// <exception cref="IOException">The file cannot be read or written.</exception>
	/// <exception cref="UnauthorizedAccessException">The file may not be read or written.</exception>
	public int Forget(string script)
	{
		var lines = Lines();
		string[] kept = [.. lines.Where(line => !IsOf(line, script))];
		if (kept.Length < lines.Length)
			Write(kept);
		return lines.Length - kept.Length;
	}

	/// <summary>
	/// The file's lines, without a last one that has no line break: one cut short could grant more than it did whole, as
	/// <c>System.IO</c> does than <c>System.IO.File</c>.
	/// </summary>
	string[] Lines()
	{
		// Most users have no such file, and every start of the command looks: no exception for that.
		if (!File.Exists(file))
			return [];
		var text = File.ReadAllText(file);
		return text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
	}

	/// <summary>
	/// Writes the file anew, whole or not at all: to another file, then moved over it. Two commands that write at once leave
	/// the lines of one, and what the other added is asked again.
	/// </summary>
	void Write(string[] lines)
	{
		// A new file, by a name nobody can know before: one that is there already may be a link to another.
		var written = $"{file}.{Path.GetRandomFileName()}";
		try
		{
			using (var writer = new StreamWriter(new FileStream(written, FileMode.CreateNew, FileAccess.Write)))
				foreach (var line in lines)
					writer.WriteLine(line);
			File.Move(written, file, overwrite: true);
		}
		finally
		{
			// Still there only when the move failed.
			File.Delete(written);
		}
	}

	static bool IsOf(string line, string script) =>
		line.Length > script.Length + 1 && line[script.Length] == '\t' && line.StartsWith(script, PathComparison);
}
