using System.Text.Json.Nodes;

namespace Reqq.LanguageServer;

/// <summary>The folders the editor has open, whose scripts are looked through for a name (language design §13, <i>Find references and rename</i>).</summary>
sealed class OpenFolders
{
	/// <summary>What a build makes or somebody else wrote, by the folder's name at any depth.</summary>
	static readonly string[] skipped = ["bin", "obj", ".git", "node_modules"];

	/// <summary>Hidden ones too. What can't be read throws, as somebody has to know of it.</summary>
	static readonly EnumerationOptions all = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

	/// <summary>Not through a link, which may lead back to where it is.</summary>
	static readonly EnumerationOptions unlinked = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };

	/// <summary>Their full paths, without a separator at the end.</summary>
	readonly List<string> folders = [];

	/// <summary>Takes the folders from what an editor says as it starts: a list, or the one folder that older editors know.</summary>
	public void Start(JsonObject parameters)
	{
		if (parameters["workspaceFolders"] is JsonArray several)
			Change(several, null);
		else if (parameters["rootUri"] is JsonValue one)
			Add(FileUris.ToPath(one.ToString()));
		else if (parameters["rootPath"] is JsonValue path)
			Add(path.ToString());
	}

	public void Change(JsonArray? added, JsonArray? removed)
	{
		foreach (var folder in removed ?? [])
			folders.RemoveAll(known => FileUris.Paths.Equals(known, Full(PathOf(folder))));
		foreach (var folder in added ?? [])
			Add(PathOf(folder));

		static string PathOf(JsonNode? folder) => FileUris.ToPath(folder?["uri"]?.ToString() ?? "");
	}

	void Add(string path)
	{
		if (Full(path) is { } full && !folders.Contains(full, FileUris.Paths))
			folders.Add(full);
	}

	static string? Full(string path) => path.Length > 0 && Path.IsPathFullyQualified(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : null;

	public bool Any => folders.Count > 0;

	/// <summary>Whether <see cref="Scripts"/> comes to the file at <paramref name="path"/>, a full path, if it is a script.</summary>
	public bool Hold(string path)
	{
		for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
		{
			if (folders.Contains(Path.TrimEndingDirectorySeparator(folder), FileUris.Paths))
				return true;
			if (IsSkipped(folder))
				return false;
		}

		return false;
	}

	static bool IsSkipped(string folder) => skipped.Contains(Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase);

	/// <summary>The full paths of all scripts in them, each once. A folder that can't be read goes to <paramref name="unread"/>, with why.</summary>
	public IEnumerable<string> Scripts(Action<string, Exception> unread) => folders.SelectMany(folder => ScriptsIn(folder, unread)).Distinct(FileUris.Paths);

	static IEnumerable<string> ScriptsIn(string folder, Action<string, Exception> unread)
	{
		var waiting = new Stack<string>([folder]);
		while (waiting.TryPop(out var next))
		{
			string[] scripts, inside;
			try
			{
				scripts = Directory.GetFiles(next, "*.reqq", all);
				inside = Directory.GetDirectories(next, "*", unlinked);
			}
			catch (DirectoryNotFoundException)
			{
				continue; // deleted a moment ago
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				unread(next, e);
				continue;
			}

			foreach (var script in scripts)
				yield return script;
			foreach (var more in inside)
				if (!IsSkipped(more))
					waiting.Push(more);
		}
	}
}
