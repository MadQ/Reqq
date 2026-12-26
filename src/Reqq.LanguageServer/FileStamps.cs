namespace Reqq.LanguageServer;

/// <summary>What files were when they were read, those that were not there too: whether one has changed since is known without the editor saying so.</summary>
/// <remarks>
/// Looked at now and then, and not watched by the system: they are few, lie in many folders, some of which are not there yet, and what Windows says about a
/// folder can get lost while a build writes to it.
/// </remarks>
sealed class FileStamps
{
	readonly Dictionary<string, (DateTime Written, long Length)> files = new(FileUris.Paths);

	/// <summary>Remembers what the file at <paramref name="path"/> is now, unless it is remembered already. To be called before it is read: a change after that then counts.</summary>
	public void Note(string path)
	{
		if (!files.ContainsKey(path))
			files[path] = Of(path);
	}

	/// <summary>Has the file at <paramref name="path"/> count as changed: it is there and could not be read, as somebody is writing it.</summary>
	public void Retry(string path) => files[path] = (DateTime.MaxValue, -1);

	/// <summary>Whether a file is another now. What each is now is taken from <paramref name="now"/>, and put there, so that many can ask for the same file.</summary>
	public bool HaveChanged(Dictionary<string, (DateTime Written, long Length)> now)
	{
		foreach (var (path, known) in files)
		{
			if (!now.TryGetValue(path, out var stamp))
				now[path] = stamp = Of(path);
			if (stamp != known)
				return true;
		}

		return false;
	}

	public void Clear() => files.Clear();

	/// <summary>When the file at <paramref name="path"/> was written, and its length: nothing for one that is not there. For a folder, when a file came into it or left it.</summary>
	static (DateTime, long) Of(string path)
	{
		try
		{
			return new FileInfo(path) is { Exists: true } file ? (file.LastWriteTimeUtc, file.Length)
				: new DirectoryInfo(path) is { Exists: true } folder ? (folder.LastWriteTimeUtc, -2) : default;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return default; // it went meanwhile, or it is a name only the host's resolver understands
		}
	}
}
