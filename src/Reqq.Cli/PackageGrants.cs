using Reqq.Hosting;
using Reqq.Packages;

/// <summary>
/// The NuGet packages a script run by the command may load (docs/design/packages.md), and those it asked for and may not. As a library's, a package's
/// code is outside the sandbox: each is the user's to allow, in one version, with what it needs.
/// </summary>
sealed class PackageGrants
{
	/// <summary>How <c>--allow</c> names a package, <c>package:Dapper@2.1.35</c>, and a source of them that is not the user's own.</summary>
	const string Package = "package:", Feed = "feed:";

	/// <summary>What a script's remembered line of one starts with; the fingerprint and <c>Dapper@2.1.35</c> follow.</summary>
	const string Prefix = "package ";

	/// <summary>The fingerprint each was allowed with, by its name and version; null for one the command line names, which is allowed as it is.</summary>
	readonly Dictionary<string, string?> allowed = new(StringComparer.OrdinalIgnoreCase);
	readonly HashSet<string> feeds = new(StringComparer.OrdinalIgnoreCase);
	readonly Dictionary<string, FetchedPackage> missing = new(StringComparer.OrdinalIgnoreCase);
	readonly HashSet<string> unasked = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The packages refused since <see cref="Clear"/> that are there.</summary>
	public FetchedPackage[] Missing => [.. missing.Values];

	/// <summary>Those of <see cref="Missing"/> that were allowed once, in the same version with other content.</summary>
	public string[] Changed => [.. missing.Keys.Where(allowed.ContainsKey).Select(name => $"the package {name}")];

	/// <summary>How <c>--allow</c> names all that was refused, those packages too that were not fetched, and sources.</summary>
	public IEnumerable<string> MissingNames => missing.Keys.Select(name => Package + name).Concat(unasked.Select(name => name.StartsWith(Feed, StringComparison.Ordinal) ? $"\"{GrantPrompt.Printable(name)}\"" : name));

	/// <summary>Whether <paramref name="line"/> of a script's remembered ones is a package's.</summary>
	public static bool IsLine(string line) => line.StartsWith(Prefix, StringComparison.Ordinal);

	/// <summary>Whether <c>--allow</c> means a package, or a source of them, by <paramref name="name"/>.</summary>
	public static bool IsName(string name) => name.StartsWith(Package, StringComparison.OrdinalIgnoreCase) || name.StartsWith(Feed, StringComparison.OrdinalIgnoreCase);

	/// <summary>Allows what <paramref name="name"/>, an option's, means: null, or why not.</summary>
	public string? Allow(string name)
	{
		if (name.StartsWith(Feed, StringComparison.OrdinalIgnoreCase))
		{
			feeds.Add(name[Feed.Length..]);
			return null;
		}

		if (name[Package.Length..].Split('@') is not [{ Length: > 0 } id, { Length: > 0 } version])
			return $"'{name}' names no package in one version, as 'package:Dapper@2.1.35' does";
		allowed[Name(id, version)] = null;
		return null;
	}

	static string Name(string id, string version) => $"{id}@{RequiredPackage.NormalVersion(version)}";

	/// <summary>Allows the package of <paramref name="line"/>, a remembered one, while it is what it was.</summary>
	public void AllowLine(string line)
	{
		if (line.Split(' ') is [_, var fingerprint, var name])
			allowed.TryAdd(name, fingerprint);
	}

	/// <summary>Allows the <see cref="Missing"/> ones, and gives the lines that remember them.</summary>
	public string[] AllowMissing()
	{
		foreach (var (name, package) in missing)
			allowed[name] = package.Fingerprint;
		string[] lines = [.. missing.Select(package => $"{Prefix}{package.Value.Fingerprint} {package.Key}")];
		missing.Clear();
		return lines;
	}

	/// <summary>The lines of <paramref name="lines"/> but for those of the packages that <paramref name="newer"/> has a line for, in another version too.</summary>
	public static IEnumerable<string> Without(IEnumerable<string> lines, string[] newer) =>
		lines.Where(line => !IsLine(line) || !newer.Any(n => IdOf(n).Equals(IdOf(line), StringComparison.OrdinalIgnoreCase)));

	static string IdOf(string line) => line[(line.LastIndexOf(' ') + 1)..].Split('@')[0];

	/// <summary>Forgets which were refused, before another run.</summary>
	public void Clear()
	{
		missing.Clear();
		unasked.Clear();
	}

	/// <summary>Why <paramref name="package"/> may not be loaded; null when it may (<see cref="PackageFetcher.Refuse"/>).</summary>
	public string? Refuse(FetchedPackage package)
	{
		var name = Name(package.Id, package.Version);
		if (allowed.TryGetValue(name, out var known) && (known is null || known == package.Fingerprint))
			return null;
		missing[name] = package;
		return LibraryGrants.NotAllowed;
	}

	/// <summary>Why <paramref name="package"/> is not fetched where nobody can be asked; null when it was allowed (<see cref="PackageFetcher.RefuseToFetch"/>).</summary>
	public string? RefuseToFetch(RequiredPackage package)
	{
		var name = Name(package.Id, package.Version);
		if (allowed.ContainsKey(name))
			return null;
		unasked.Add(Package + name);
		return LibraryGrants.NotAllowed;
	}

	/// <summary>Whether packages may come from <paramref name="sources"/>, by the command line or by the answer to <paramref name="ask"/>, null where nobody can be asked.</summary>
	public bool AllowSources(IReadOnlyList<string> sources, Func<IReadOnlyList<string>, bool>? ask)
	{
		string[] others = [.. sources.Where(source => !feeds.Contains(source))];
		if (others.Length == 0 || ask?.Invoke(others) == true)
			return true;
		unasked.UnionWith(others.Select(source => Feed + source));
		return false;
	}
}

/// <summary>Ctrl+C stopped <c>reqq</c> while it fetched packages, before the script ran.</summary>
sealed class FetchStoppedException() : Exception("stopped before the script's packages were there");
