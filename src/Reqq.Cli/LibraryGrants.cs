using System.Security.Cryptography;

/// <summary>
/// The .NET libraries a script run by the command may load (language design §12), and those it asked for and may not. A
/// library's code is outside the sandbox, so each is the user's to allow, as the file it is: once it changes, it is another.
/// </summary>
sealed class LibraryGrants
{
	/// <summary>Why a library is refused, at the end of RQ0055: one the user has not allowed, or not as it is now.</summary>
	public const string NotAllowed = "its code can do anything you can, and it was not allowed to run";

	const string Prefix = "library ";

	/// <summary>The fingerprint each was allowed with; null for one the command line names, which is allowed as it is.</summary>
	readonly Dictionary<string, string?> allowed = new(RememberedGrants.PathComparer);
	readonly Dictionary<string, string> missing = new(RememberedGrants.PathComparer);

	// An interpret may ask on a thread of its script's own.
	readonly Lock gate = new();

	/// <summary>The full paths of the libraries refused since <see cref="Clear"/>.</summary>
	public string[] Missing
	{
		get
		{
			lock (gate)
				return [.. missing.Keys];
		}
	}

	/// <summary>Those of <see cref="Missing"/> that were allowed as they were once.</summary>
	public string[] Changed
	{
		get
		{
			lock (gate)
				return [.. missing.Keys.Where(allowed.ContainsKey)];
		}
	}

	/// <summary>Whether <paramref name="line"/> of a script's remembered ones is a library's.</summary>
	public static bool IsLine(string line) => line.StartsWith(Prefix, StringComparison.Ordinal);

	/// <summary>Whether <c>--allow</c> means a library by <paramref name="name"/>, not a type or a namespace.</summary>
	public static bool IsName(string name) => name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

	/// <summary>Allows the library at the full path <paramref name="path"/>, whatever is in it.</summary>
	public void Allow(string path)
	{
		lock (gate)
			allowed[path] = null;
	}

	/// <summary>Allows the library at <paramref name="path"/>, relative to the current folder, as <c>--allow</c> and <c>#allow</c> do: null, or why not.</summary>
	public string? AllowFile(string path)
	{
		if (!File.Exists(path))
			return $"no library '{path}'";
		Allow(Path.GetFullPath(path));
		return null;
	}

	/// <summary>Allows the library of <paramref name="line"/>, a remembered one, while it is what it was.</summary>
	public void AllowLine(string line)
	{
		var rest = line.AsSpan(Prefix.Length);
		if (rest.IndexOf(' ') is > 0 and var blank)
			allowed.TryAdd(rest[(blank + 1)..].ToString(), rest[..blank].ToString());
	}

	/// <summary>Allows the <see cref="Missing"/> ones, as they were when they were refused, and gives the lines that remember them.</summary>
	public string[] AllowMissing()
	{
		lock (gate)
		{
			foreach (var (path, fingerprint) in missing)
				allowed[path] = fingerprint;
			string[] lines = [.. missing.Select(library => $"{Prefix}{library.Value} {library.Key}")];
			missing.Clear();
			return lines;
		}
	}

	/// <summary>The lines of <paramref name="lines"/> but for those of the libraries that <paramref name="newer"/> has a line for.</summary>
	public static IEnumerable<string> Without(IEnumerable<string> lines, string[] newer) =>
		lines.Where(line => !IsLine(line) || !newer.Any(n => RememberedGrants.PathComparer.Equals(PathOf(n), PathOf(line))));

	static string PathOf(string line) => line[(line.IndexOf(' ', Prefix.Length) + 1)..];

	/// <summary>Forgets which were refused, before another run.</summary>
	public void Clear()
	{
		lock (gate)
			missing.Clear();
	}

	/// <summary>Why the library at the full path <paramref name="path"/> may not be loaded, null when it may: for <see cref="Reqq.Hosting.LibraryResolvers.Files"/>.</summary>
	public string? Refuse(string path)
	{
		lock (gate)
		{
			if (allowed.TryGetValue(path, out var known) && known is null)
				return null;
			using var stream = File.OpenRead(path);
			var fingerprint = Convert.ToHexStringLower(SHA256.HashData(stream));
			if (known == fingerprint)
				return null;
			missing[path] = fingerprint;
			return NotAllowed;
		}
	}
}
