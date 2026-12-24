using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Reqq.Hosting;

/// <summary>
/// The files of a script an elevated run was told about, each with its fingerprint: the script and the modules it loads
/// through a <see cref="Resolver"/>. Once an answer is given for them, the run gets no other text (language design §12).
/// </summary>
/// <remarks>
/// Any program of the user's can edit a script, so "always" for its path alone would hand the next one to do so an
/// administrator's rights. The fingerprint is of the text the engine is given, not of a file read again beside it, so there
/// is no moment between the check and the run in which a file could be put in its place.
/// </remarks>
sealed class ApprovedFiles
{
	const string Prefix = "sha256 ";

	readonly ConcurrentDictionary<string, string> seen = new(RememberedGrants.PathComparer);
	Dictionary<string, string>? approved;
	bool strict;

	/// <summary>The full paths of the files loaded so far.</summary>
	public IEnumerable<string> Paths => seen.Keys;

	/// <summary>The lines <see cref="RememberedGrants"/> keeps for the files loaded so far.</summary>
	public IEnumerable<string> Lines => seen.Select(file => $"{Prefix}{file.Value} {file.Key}").Order(StringComparer.Ordinal);

	/// <summary>Whether <paramref name="line"/> of a script's remembered ones is a file's, not a grant.</summary>
	public static bool IsFile(string line) => line.StartsWith(Prefix, StringComparison.Ordinal);

	/// <summary>Counts <paramref name="text"/> as what the file at <paramref name="path"/> holds: the script's, which no resolver loads.</summary>
	public void Add(string path, string text) => seen[path] = Fingerprint(text);

	/// <summary>
	/// Holds the run to the files loaded so far, as an answer was given for them. Another module is refused when
	/// <paramref name="strict"/>, as "always" is for what was there to be seen; for this run only, it may load.
	/// </summary>
	public void Approve(bool strict)
	{
		approved = new(seen, RememberedGrants.PathComparer);
		this.strict = strict;
	}

	/// <summary>
	/// Holds the run to the files of <paramref name="lines"/>, a script's remembered ones, and gives none; or gives the
	/// files that are no longer what they were, and holds it to nothing. The script itself, at the full path
	/// <paramref name="script"/>, must be among them, or nothing says what the answer was for.
	/// </summary>
	public IReadOnlyList<string> Approve(IEnumerable<string> lines, string script)
	{
		var files = new Dictionary<string, string>(RememberedGrants.PathComparer);
		foreach (var line in lines.Where(IsFile))
		{
			var rest = line.AsSpan(Prefix.Length);
			if (rest.IndexOf(' ') is > 0 and var blank)
				files[rest[(blank + 1)..].ToString()] = rest[..blank].ToString();
		}

		string[] changed = [.. files.Where(file => Now(file.Key) != file.Value).Select(file => file.Key)];
		if (!files.ContainsKey(script))
			changed = [script, .. changed];
		if (changed.Length == 0)
		{
			approved = files;
			strict = true;
		}

		return changed;

		// The script as it was read for the run; a module as it is now, which Resolve checks again when it is loaded.
		string? Now(string path)
		{
			if (seen.TryGetValue(path, out var known))
				return known;
			try
			{
				return Fingerprint(File.ReadAllText(path));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
			{
				return null;
			}
		}
	}

	/// <summary>A resolver for the engine that finds what <paramref name="modules"/> does, and keeps count of it.</summary>
	/// <exception cref="UnapprovedModuleException">Thrown by the resolver: the module is not what the answer was given for.</exception>
	public ModuleResolver Resolver(ModuleResolver modules) => (name, requiredBy) => Resolve(modules, name, requiredBy);

	ScriptModule? Resolve(ModuleResolver modules, string name, string requiredBy)
	{
		var module = modules(name, requiredBy);
		// A file that names itself is the engine asking where it is (ModuleResolver): no text comes of it.
		if (module is null or { Refused: not null } || requiredBy.Length > 0 && name == requiredBy && module.Source.Length == 0)
			return module;

		var fingerprint = Fingerprint(module.Source);
		if (approved is not null && (approved.TryGetValue(module.Path, out var known) ? known != fingerprint : strict))
			throw new UnapprovedModuleException(known is null
				? $"'{module.Path}' was not among the script's modules when it was always allowed what it uses, so this run cannot load it: --forget the script, then allow it once, or run it with --allow"
				: $"'{module.Path}' changed after the script was allowed what it uses");
		seen[module.Path] = fingerprint;
		return module;
	}

	static string Fingerprint(string text) => Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan())));
}

/// <summary>RQ9006: a module an elevated run may not load, as the user's answer was not for it.</summary>
sealed class UnapprovedModuleException(string message) : Exception(message);
