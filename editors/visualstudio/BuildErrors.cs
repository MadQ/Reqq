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

		/// <summary>When the script it is about was written, which tells whether it still is about what is on the disk.</summary>
		public DateTime Written { get; } = File.GetLastWriteTimeUtc(error.File);

		/// <summary>Whether the server has said it too since the script was opened. It isn't listed then: either the server's is, or it is corrected in the editor.</summary>
		public bool IsLive;
	}

	readonly object gate = new();
	readonly List<Row> rows = [];

	/// <summary>The open scripts, with what the server last said of each.</summary>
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

	/// <summary>Forgets what the last build of <paramref name="project"/> said, or one target of it, as a new one starts or the project is closed.</summary>
	public void Clear(string project, string? target = null)
	{
		lock (gate)
		{
			rows.RemoveAll(row => row.Error.Project == project && (target is null || row.Error.Target == target));
			failed.RemoveWhere(said => said.Project == project && (target is null || said.Target == target));
		}

		Changed?.Invoke();
	}

	/// <summary>The script is opened, and the server will say what is wrong in it.</summary>
	public void Opened(string file)
	{
		lock (gate)
			live[file] = [];
	}

	/// <summary>
	/// The server says that these are the errors of <paramref name="file"/> now. Of a script that is closed it says that it has none, and may have been about to say something else before:
	/// neither counts.
	/// </summary>
	public void Live(string file, IEnumerable<(int Line, int Column, string Code)> errors)
	{
		lock (gate)
		{
			if (!live.ContainsKey(file))
				return;
			var said = live[file] = [.. errors];
			foreach (var row in rows)
				if (IsOf(row, file) && said.Contains(PlaceOf(row.Error)))
					row.IsLive = true;
		}

		Changed?.Invoke();
	}

	/// <summary>The script is closed, and the server's errors go from the list. So the build's come back.</summary>
	public void Closed(string file)
	{
		lock (gate)
			Close(file);
		Changed?.Invoke();
	}

	/// <summary>The server is gone, and with it all that it said. A new one is told anew which scripts are open.</summary>
	public void NothingLive()
	{
		lock (gate)
			foreach (var file in live.Keys.ToArray()) // Close takes them away.
				Close(file);
		Changed?.Invoke();
	}

	/// <summary>Lists the build's errors of the script again, but for those that were corrected, or moved, and saved: those are about a text that is gone.</summary>
	void Close(string file)
	{
		if (!live.TryGetValue(file, out var said))
			return;
		live.Remove(file);
		var written = File.GetLastWriteTimeUtc(file);
		rows.RemoveAll(row => row.IsLive && IsOf(row, file) && !said.Contains(PlaceOf(row.Error)) && row.Written != written);
		foreach (var row in rows)
			if (IsOf(row, file))
				row.IsLive = false;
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
