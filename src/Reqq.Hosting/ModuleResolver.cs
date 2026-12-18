namespace Reqq.Hosting;

/// <summary>
/// Finds the module a script's <c>requires</c> names (language design §7, <i>Modules</i>): <paramref name="name"/> is the
/// text of the <c>requires</c>, and <paramref name="requiredBy"/> the path of the file it is in, the script's or another
/// module's, so a name can be found relative to it. Returns null when there is no such module, which is the error RQ0047.
/// </summary>
/// <remarks>
/// A module is loaded once per <see cref="ScriptModule.Path"/>, however many files require it. The engine asks again each
/// time a script it has compiled is run again, and compiles the script again when an answer changed, so an edited module
/// is not run from an old program. An exception the resolver throws is thrown to the caller of
/// <see cref="ReqqEngine.Run"/>.
/// </remarks>
public delegate ScriptModule? ModuleResolver(string name, string requiredBy);

/// <summary>A module a <see cref="ModuleResolver"/> found.</summary>
/// <param name="path">Where the module is: its diagnostics and run-time errors name it, and it is loaded once per path.</param>
/// <param name="source">The module's text.</param>
public sealed class ScriptModule(string path, string source)
{
	/// <summary>Where the module is: its diagnostics and run-time errors name it, and it is loaded once per path.</summary>
	public string Path { get; } = path ?? throw new ArgumentNullException(nameof(path));

	/// <summary>The module's text.</summary>
	public string Source { get; } = source ?? throw new ArgumentNullException(nameof(source));
}

/// <summary>Ready-made <see cref="ModuleResolver"/>s.</summary>
public static class ModuleResolvers
{
	/// <summary>
	/// A resolver that reads modules from disk: a name is a file's path, relative to the directory of the file that requires
	/// it, and a relative path of that file is relative to <paramref name="directory"/> (the current directory, unless given).
	/// A module's path is its full path. A file that does not exist, or that cannot be read, is no module.
	/// </summary>
	/// <remarks>
	/// It reads any file the process can: for a host whose scripts are not its user's own, write a resolver that allows
	/// only what they may load. The <c>reqq</c> command uses this one.
	/// </remarks>
	public static ModuleResolver Files(string? directory = null)
	{
		var root = Path.GetFullPath(directory ?? Directory.GetCurrentDirectory());
		return (name, requiredBy) =>
		{
			ArgumentNullException.ThrowIfNull(name);
			ArgumentNullException.ThrowIfNull(requiredBy);
			try
			{
				var from = requiredBy.Length == 0 ? root : Path.GetDirectoryName(Path.GetFullPath(requiredBy, root)) ?? root;
				var path = Path.GetFullPath(name, from);
				return new ScriptModule(path, File.ReadAllText(path));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
			{
				return null;
			}
		};
	}
}
