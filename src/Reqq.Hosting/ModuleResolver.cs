using System.Collections.Concurrent;

namespace Reqq.Hosting;

/// <summary>
/// Finds the module a script's <c>requires</c> names (language design §7, <i>Modules</i>): <paramref name="name"/> is the
/// text of the <c>requires</c>, and <paramref name="requiredBy"/> the path of the file it is in, the script's or another
/// module's, so a name can be found relative to it: for an <c>interpret</c>'s code, the file the <c>interpret</c> is in,
/// and empty for a REPL entry, which has no file, or its folder (<see cref="ReqqSession.Folder"/>). Returns null when there is no such module, which is the error RQ0047,
/// or <see cref="ScriptModule.Refuse"/>, with the reason, for one the script may not load, which is RQ0051.
/// </summary>
/// <remarks>
/// <para>
/// A module is loaded once per <see cref="ScriptModule.Path"/>, however many files require it. To know the script by the
/// same paths, the engine also asks for the script's own path as required by itself (<paramref name="name"/> and
/// <paramref name="requiredBy"/> both the script's path): a module the script requires that requires the script back is
/// then the script, and loads nothing more. Only the answer's path is used, as that file is loaded already, so its
/// source may be empty; a resolver that does not know the script answers null. That question is asked when the script is
/// compiled.
/// </para>
/// <para>
/// The other questions are asked again each time a script the engine has compiled is run again, and the script is
/// compiled again when an answer changed, so an edited module is not run from an old program; so are an
/// <c>interpret</c>'s each time it runs code it ran before. A <see cref="ReqqSession"/> asks again for the modules of its
/// earlier entries with each entry, and leaves one the resolver does not find out of that entry only. An exception the resolver throws is
/// thrown to the caller of <see cref="ReqqEngine.Run"/>, or of the session's run.
/// </para>
/// </remarks>
public delegate ScriptModule? ModuleResolver(string name, string requiredBy);

/// <summary>A module a <see cref="ModuleResolver"/> found.</summary>
/// <param name="path">
/// Where the module is: its diagnostics and run-time errors name it, and it is loaded once per path, the script's own
/// included, so a module that requires the script back loads nothing more when it names it as the script's path does.
/// Not empty: that is a script's with no path.
/// </param>
/// <param name="source">The module's text.</param>
public sealed class ScriptModule(string path, string source)
{
	/// <summary>Where the module is: its diagnostics and run-time errors name it, and it is loaded once per path.</summary>
	public string Path { get; } = path is null ? throw new ArgumentNullException(nameof(path))
		: path.Length == 0 ? throw new ArgumentException("A module's path is not empty: that is a script's with no path.", nameof(path))
		: path;

	/// <summary>The module's text.</summary>
	public string Source { get; } = source ?? throw new ArgumentNullException(nameof(source));

	/// <summary>Why the module is not loaded, for one of <see cref="Refuse"/>; null for a module.</summary>
	public string? Refused { get; private init; }

	/// <summary>
	/// The answer that a script may not load the module it names: the error RQ0051, whose message ends in
	/// <paramref name="reason"/>. Give the same reason whether the module exists or not, or the script learns which it is.
	/// </summary>
	/// <param name="reason">Why, as the end of a sentence, without a period: <c>it is outside the script's folder</c>.</param>
	public static ScriptModule Refuse(string reason)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(reason);
		return new("(refused)", "") { Refused = reason };
	}
}

/// <summary>Ready-made <see cref="ModuleResolver"/>s.</summary>
public static class ModuleResolvers
{
	/// <summary>
	/// A resolver that reads modules from disk: a name is a file's path, relative to the directory of the file that requires
	/// it, and a relative path of that file is relative to <paramref name="directory"/> (the current directory, unless given).
	/// A file that does not exist, or that cannot be read, is no module.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A module's path is its full path, spelled as the resolver first found the file: on Windows and macOS, whose file
	/// names ignore case, <c>Lib/Text.reqq</c> is then the same module as <c>lib/text.reqq</c>, and the script, which the
	/// engine asks for by its own path (see <see cref="ModuleResolver"/>), is the same file as a module that names it.
	/// </para>
	/// <para>
	/// It keeps each module's text while the file's time and length stay the same, so a script run again from the engine's
	/// cache, which asks for every module again, costs a look at each file rather than a read.
	/// </para>
	/// <para>
	/// It reads any file the process can, but one on a network share only for a file on that share, unless
	/// <paramref name="shares"/> is true: opening a file there tells another computer who the user is. For a host whose
	/// scripts are not its user's own, <see cref="FilesWithin"/> reads one folder. The <c>reqq</c> command uses this one, and
	/// that for the code of an <c>interpret</c> (<see cref="ReqqEngine.InterpretModules"/>).
	/// </para>
	/// </remarks>
	public static ModuleResolver Files(string? directory = null, bool shares = false) => Reader(directory, shares, null);

	/// <summary>
	/// A resolver as <see cref="Files(string?, bool)"/> gives, that refuses (RQ0051) every file outside <paramref name="folder"/>
	/// and the folders in it, whether there is one or not.
	/// </summary>
	/// <remarks>
	/// It goes by the paths as they are written, with <c>..</c> worked out: a link inside the folder that leads out of it is
	/// followed.
	/// </remarks>
	public static ModuleResolver FilesWithin(string folder, string? directory = null)
	{
		ArgumentException.ThrowIfNullOrEmpty(folder);
		var full = Path.GetFullPath(folder);
		return Reader(directory, shares: true, Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar);
	}

	/// <summary>How this system tells whether two paths are one file.</summary>
	internal static readonly StringComparer Paths = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

	/// <summary>The folder a <c>requires</c> in the file at the full path <paramref name="file"/> counts from. A drive's root, which only a session's folder is (<see cref="ReqqSession.Folder"/>), is its own.</summary>
	internal static string FolderOf(string file) => Path.GetDirectoryName(file) ?? file;
	/// <summary>The resolver of both; <paramref name="within"/> is the folder's full path with a separator at its end, or null for any.</summary>
	static ModuleResolver Reader(string? directory, bool shares, string? within)
	{
		var root = Path.GetFullPath(directory ?? Directory.GetCurrentDirectory());
		var comparer = Paths;
		// The spelling of each file found, by its full path: the first, so it never changes under a run.
		var spellings = new ConcurrentDictionary<string, string>(comparer);
		var texts = new ConcurrentDictionary<string, (DateTime Written, long Length, string Text)>(comparer);
		return (name, requiredBy) =>
		{
			ArgumentNullException.ThrowIfNull(name);
			ArgumentNullException.ThrowIfNull(requiredBy);
			try
			{
				// A file required by itself: the engine asking which file the script is. It is loaded already, so only the
				// path counts, and the file is not read again.
				if (requiredBy.Length > 0 && name == requiredBy)
				{
					var self = Path.GetFullPath(requiredBy, root);
					return File.Exists(self) ? new ScriptModule(spellings.GetOrAdd(self, self), "") : null;
				}

				var from = requiredBy.Length == 0 ? root : FolderOf(Path.GetFullPath(requiredBy, root));
				var path = Path.GetFullPath(name, from);
				// Before the disk is asked anything, so a refusal says nothing about what is there.
				if (within is not null && !path.StartsWith(within, comparer == StringComparer.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
					return ScriptModule.Refuse("it is outside the only folder this code may load modules from");
				if (!shares && OnShare(path) && !comparer.Equals(Path.GetPathRoot(path), Path.GetPathRoot(from)))
					return ScriptModule.Refuse("it is on a network share, and the file that requires it is not");
				var file = new FileInfo(path);
				if (!file.Exists)
					return null;
				var (written, length) = (file.LastWriteTimeUtc, file.Length);
				if (!texts.TryGetValue(path, out var known) || known.Written != written || known.Length != length)
					texts[path] = known = (written, length, File.ReadAllText(path));
				return new ScriptModule(spellings.GetOrAdd(path, path), known.Text);
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
			{
				return null;
			}
		};
	}

	/// <summary>
	/// Whether <paramref name="path"/>, a full one, is a share's or a device's: on Windows, any that doesn't start with a drive, as
	/// Windows has several spellings for them (<c>\\server</c>, <c>\\?\UNC\server</c>, <c>\??\UNC\server</c>). Elsewhere a share is
	/// a folder like any other.
	/// </summary>
	internal static bool OnShare(string path) => OperatingSystem.IsWindows() && path is not [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', '\\', ..];
}
