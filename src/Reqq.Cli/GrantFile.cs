/// <summary>
/// Remembered grants in the text file <paramref name="file"/>: a line for each, the script's full path, a tab, and the
/// grant.
/// </summary>
sealed class GrantFile(string file) : RememberedGrants
{
	/// <inheritdoc/>
	public override IReadOnlyList<string> Of(string script)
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

	/// <inheritdoc/>
	public override void Set(string script, IReadOnlyCollection<string> lines)
	{
		if (!CanHold(script) || lines.Any(line => line.AsSpan().IndexOfAny("\r\n") >= 0))
			throw new IOException("no grant can be kept for this path");
		Write([.. Lines().Where(line => !IsOf(line, script)), .. lines.Select(line => $"{script}\t{line}")]);
	}

	/// <inheritdoc/>
	public override bool Forget(string script)
	{
		var lines = Lines();
		string[] kept = [.. lines.Where(line => !IsOf(line, script))];
		if (kept.Length == lines.Length)
			return false;
		Write(kept);
		return true;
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
		// For nobody else to write, whatever the umask says: root's answers are believed by root.
		var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
		var folder = Path.GetDirectoryName(file)!;
		if (OperatingSystem.IsWindows())
			Directory.CreateDirectory(folder);
		else
		{
			options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
			Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}

		// A new file, by a name nobody can know before: one that is there already may be a link to another.
		var written = $"{file}.{Path.GetRandomFileName()}";
		try
		{
			using (var writer = new StreamWriter(written, options))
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
		line.Length > script.Length + 1 && line[script.Length] == '\t' && PathComparer.Equals(line[..script.Length], script);
}
