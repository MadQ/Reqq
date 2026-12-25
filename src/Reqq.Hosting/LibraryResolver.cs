using System.Collections.Concurrent;
using System.Reflection;

namespace Reqq.Hosting;

/// <summary>
/// Finds the .NET library a script's <c>requires library</c> names (.NET interop §1, <i>Libraries of a script's own</i>):
/// <paramref name="name"/> is the text of the clause, and <paramref name="requiredBy"/> the path of the file it is in, as for a
/// <see cref="ModuleResolver"/>. Returns null when there is no such library, which is the error RQ0054, or
/// <see cref="ScriptLibrary.Refuse"/>, with the reason, for one the script may not load, which is RQ0055.
/// </summary>
/// <remarks>
/// It is asked when the script is compiled, and again each time it is run again; the script is compiled again when an answer
/// changed. An exception it throws is thrown to the caller of <see cref="ReqqEngine.Run"/>, or of the session's run.
/// </remarks>
public delegate ScriptLibrary? LibraryResolver(string name, string requiredBy);

/// <summary>A .NET library a <see cref="LibraryResolver"/> found.</summary>
public sealed class ScriptLibrary
{
	/// <summary>The library in <paramref name="assembly"/>, whose public types a script may name in a <c>use</c>.</summary>
	/// <param name="assembly">The assembly, which may be one the host has loaded already.</param>
	public ScriptLibrary(Assembly assembly) => Assembly = assembly ?? throw new ArgumentNullException(nameof(assembly));

	ScriptLibrary(string refused) => Refused = refused;

	/// <summary>The library's assembly; null for one of <see cref="Refuse"/>.</summary>
	public Assembly? Assembly { get; }

	/// <summary>
	/// The library's file, for <see cref="ReqqEngine.Build"/>, which copies it: only where <see cref="Assembly"/> does not know it, as one
	/// loaded from its bytes doesn't.
	/// </summary>
	public string? File { get; init; }

	/// <summary>Why the library is not loaded, for one of <see cref="Refuse"/>; null for a library.</summary>
	public string? Refused { get; }

	/// <summary>The answer that a script may not load the library it names: the error RQ0055, whose message ends in <paramref name="reason"/>.</summary>
	/// <param name="reason">Why, as the end of a sentence, without a period: <c>it was not allowed</c>.</param>
	public static ScriptLibrary Refuse(string reason)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(reason);
		return new(reason);
	}
}

/// <summary>Ready-made <see cref="LibraryResolver"/>s.</summary>
public static class LibraryResolvers
{
	/// <summary>
	/// A resolver that loads libraries from disk: a name is a file's path, relative to the directory of the file that requires
	/// it, and a relative path of that file is relative to <paramref name="directory"/> (the current directory, unless given).
	/// </summary>
	/// <param name="directory">What a script's relative path counts from.</param>
	/// <param name="shares">Whether a file on a network share may be loaded for a file that is not on that share.</param>
	/// <param name="refuse">
	/// Asked for the full path of each library there is, before it is loaded and again each time the script runs: why the script may
	/// not load it, as <see cref="ScriptLibrary.Refuse"/> takes it, or null when it may. Null, the default, allows every one.
	/// </param>
	/// <param name="load">
	/// Loads the library at a full path, into a load context of the host's, say. It is asked each time the script runs, and a script is
	/// compiled again when it gives another assembly than before. Null, the default, for <see cref="Assembly.LoadFrom(string)"/>.
	/// </param>
	/// <remarks>
	/// <para>
	/// A library's code is not in the sandbox. It can do whatever the process can, so a script that may load one of its choice
	/// may do so too: use this for scripts you trust, or decide with <paramref name="refuse"/>.
	/// </para>
	/// <para>
	/// The library, and those beside it that it needs, load as <see cref="Assembly.LoadFrom(string)"/> loads them: for as long as
	/// the process lives. A file that changes after that is not loaded again, unless <paramref name="load"/> does so.
	/// </para>
	/// </remarks>
	public static LibraryResolver Files(string? directory = null, bool shares = false, Func<string, string?>? refuse = null, Func<string, Assembly>? load = null)
	{
		var root = Path.GetFullPath(directory ?? Directory.GetCurrentDirectory());
		var comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
		var loaded = new ConcurrentDictionary<string, ScriptLibrary>(comparer);
		return (name, requiredBy) =>
		{
			ArgumentNullException.ThrowIfNull(name);
			ArgumentNullException.ThrowIfNull(requiredBy);
			try
			{
				var from = requiredBy.Length == 0 ? root : Path.GetDirectoryName(Path.GetFullPath(requiredBy, root)) ?? root;
				var path = Path.GetFullPath(name, from);
				// Before the disk is asked anything, as for a module.
				if (!shares && ModuleResolvers.OnShare(path) && !comparer.Equals(Path.GetPathRoot(path), Path.GetPathRoot(from)))
					return ScriptLibrary.Refuse("it is on a network share, and the file that requires it is not");
				if (!loaded.ContainsKey(path) && !File.Exists(path))
					return null;
				if (refuse?.Invoke(path) is { } reason)
					return ScriptLibrary.Refuse(reason);
				return load is not null ? new(load(path)) { File = path } : loaded.GetOrAdd(path, static path => new(Assembly.LoadFrom(path)));
			}
			catch (BadImageFormatException)
			{
				return ScriptLibrary.Refuse("it is not a .NET library this process can load");
			}
			catch (FileLoadException e)
			{
				// Another version of it is loaded, say.
				return ScriptLibrary.Refuse($".NET cannot load it ({e.Message.TrimEnd('.')})");
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
			{
				return null;
			}
		};
	}
}
