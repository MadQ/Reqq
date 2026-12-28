using System.Text.Json.Nodes;

namespace Reqq.LanguageServer;

/// <summary>The folders the editor has open, whose scripts are looked through for a name (language design §13, <i>Find references and rename</i>).</summary>
sealed class OpenFolders
{
	/// <summary>What a build makes or somebody else wrote, by the folder's name at any depth.</summary>
	static readonly string[] skipped = ["bin", "obj", ".git", "node_modules"];

	/// <summary>Not through a link, which may lead back to where it is.</summary>
	static readonly EnumerationOptions options = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };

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

	/// <summary>The full paths of all scripts in them, each once. A folder that can't be read has none.</summary>
	public IEnumerable<string> Scripts() => folders.SelectMany(ScriptsIn).Distinct(FileUris.Paths);

	static IEnumerable<string> ScriptsIn(string folder)
	{
		var waiting = new Stack<string>([folder]);
		while (waiting.TryPop(out var next))
		{
			string[] scripts, inside;
			try
			{
				scripts = Directory.GetFiles(next, "*.reqq", options);
				inside = Directory.GetDirectories(next, "*", options);
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				continue; // it was there a moment ago, or it is on a drive that isn't
			}

			foreach (var script in scripts)
				yield return script;
			foreach (var more in inside)
				if (!IsSkipped(more))
					waiting.Push(more);
		}
	}
}
