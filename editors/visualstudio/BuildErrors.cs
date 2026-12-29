using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Reqq.VisualStudio;

/// <summary>An error or a warning that a build found. Lines and columns count from 1, as Reqq's do; 0 for none.</summary>
sealed class BuildError(string project, string target, string file, int line, int column, string code, string text, bool isWarning)
{
	/// <summary>The full path of the project.</summary>
	public string Project => project;

	/// <summary>The MSBuild target that said it.</summary>
	public string Target => target;

	/// <summary>The full path of the script.</summary>
	public string File => file;

	public int Line => line;
	public int Column => column;
	public string Code => code;
	public string Text => text;
	public bool IsWarning => isWarning;

	/// <summary>The page of an <c>RQnnnn</c>: the address that reqq itself links to (<c>ScriptDiagnostic.HelpLink</c>).</summary>
	public static string PageOf(string code) => $"https://madq.github.io/Reqq/diagnostics/{code.ToLowerInvariant()}/";
}

/// <summary>
/// Which errors of the builds the error list shows: not those that the language server says too, as it has them in the list already while their script is open.
/// </summary>
/// <remarks>
/// Knows nothing of Visual Studio, so that Reqq.LanguageServer.Tests can test it, which has this file too. Called from any thread: the project system and the server's connection each
/// have their own.
/// </remarks>
sealed class BuildErrors
{
	sealed class Row(BuildError error)
	{
		public BuildError Error => error;

		/// <summary>Whether the server says it too, so that it isn't listed.</summary>
		public bool IsLive;
	}

	readonly object gate = new();
	readonly List<Row> rows = [];

	/// <summary>What the server last said of each open script.</summary>
	readonly Dictionary<string, HashSet<(int Line, int Column, string Code)>> live = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The targets that said an error since they were last cleared.</summary>
	readonly HashSet<(string Project, string Target)> failed = [];

	/// <summary><see cref="Listed"/> may be another now.</summary>
	public event Action? Changed;

	/// <summary>The errors to list, in the order of the builds.</summary>
	public IReadOnlyList<BuildError> Listed
	{
		get
		{
			lock (gate)
				return rows.Where(row => !row.IsLive).Select(row => row.Error).ToArray(); // Not lazy: the rows are read under the lock.
		}
	}

	/// <summary>A build found <paramref name="error"/>.</summary>
	public void Add(BuildError error)
	{
		lock (gate)
		{
			rows.Add(new(error) { IsLive = live.TryGetValue(error.File, out var said) && said.Contains(PlaceOf(error)) });
			if (!error.IsWarning)
				failed.Add((error.Project, error.Target));
		}

		Changed?.Invoke();
	}

	/// <summary>Whether <paramref name="target"/> said an error of its own in the last build, listed or not. What it adds, that it failed, then says nothing new.</summary>
	public bool HasFailed(string project, string target)
	{
		lock (gate)
			return failed.Contains((project, target));
	}

	/// <summary>Forgets what the last build of <paramref name="project"/> said, or one target of it, as a new one starts.</summary>
	public void Clear(string project, string? target = null)
	{
		lock (gate)
		{
			rows.RemoveAll(row => row.Error.Project == project && (target is null || row.Error.Target == target));
			failed.RemoveWhere(said => said.Project == project && (target is null || said.Target == target));
		}

		Changed?.Invoke();
	}

	/// <summary>
	/// The server says that these are the errors of <paramref name="file"/> now, which is open. One it said before and doesn't any more was corrected, or stands elsewhere now:
	/// so the build's is of a text that is gone, and is forgotten.
	/// </summary>
	public void Live(string file, IEnumerable<(int Line, int Column, string Code)> errors)
	{
		lock (gate)
		{
			var said = live[file] = [.. errors];
			rows.RemoveAll(row => row.IsLive && IsOf(row, file) && !said.Contains(PlaceOf(row.Error)));
			foreach (var row in rows)
				if (IsOf(row, file))
					row.IsLive = said.Contains(PlaceOf(row.Error));
		}

		Changed?.Invoke();
	}

	/// <summary>The script is closed: the server's errors go from the list, though nothing was corrected, and so the build's come back. Called before the server says that it has none.</summary>
	public void Closed(string file)
	{
		lock (gate)
		{
			live.Remove(file);
			foreach (var row in rows)
				if (IsOf(row, file))
					row.IsLive = false;
		}

		Changed?.Invoke();
	}

	/// <summary>The server is gone, and with it all that it said. A new one says it again.</summary>
	public void NothingLive()
	{
		lock (gate)
		{
			live.Clear();
			foreach (var row in rows)
				row.IsLive = false;
		}

		Changed?.Invoke();
	}

	static bool IsOf(Row row, string file) => string.Equals(row.Error.File, file, StringComparison.OrdinalIgnoreCase);
	static (int, int, string) PlaceOf(BuildError error) => (error.Line, error.Column, error.Code);

	/// <summary>The path of a file whose address the protocol gives, or null for a text that is no file, such as a new one.</summary>
	public static string? PathOf(string? address)
	{
		if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || !uri.IsFile)
			return null;
		// 'file:///e%3A/a.reqq', as some write it, has a slash left before the drive.
		var path = uri.LocalPath;
		if (path.Length > 2 && path[0] is '/' or '\\' && path[2] == ':')
			path = path.Substring(1);
		return Path.GetFullPath(path);
	}
}
