using System.Collections.Concurrent;

namespace Reqq.Hosting;

/// <summary>
/// Finds the module a script's <c>requires</c> names (language design §7, <i>Modules</i>): <paramref name="name"/> is the
/// text of the <c>requires</c>, and <paramref name="requiredBy"/> the path of the file it is in, the script's or another
/// module's, so a name can be found relative to it: for an <c>interpret</c>'s code, the file the <c>interpret</c> is in,
/// and empty for a REPL entry, which has no file. Returns null when there is no such module, which is the error RQ0047.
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
	/// It reads any file the process can: for a host whose scripts are not its user's own, write a resolver that allows
	/// only what they may load. The <c>reqq</c> command uses this one.
	/// </para>
	/// </remarks>
	public static ModuleResolver Files(string? directory = null)
	{
		var root = Path.GetFullPath(directory ?? Directory.GetCurrentDirectory());
		var comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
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

				var from = requiredBy.Length == 0 ? root : Path.GetDirectoryName(Path.GetFullPath(requiredBy, root)) ?? root;
				var path = Path.GetFullPath(name, from);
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
}
