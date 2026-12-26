using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Reqq.Semantics.Symbols;

namespace Reqq.Hosting;

/// <summary>
/// Finds the NuGet packages that a script's <c>requires package</c> clauses name, its modules' among them, all in one call, as one version of
/// what they need has to suit all of them.
/// </summary>
/// <param name="packages">The packages, each once.</param>
/// <returns>The files of the packages and of those they need, or why some are not loaded.</returns>
/// <remarks>
/// <para>
/// It is asked when the script is compiled, and again each time it is run again. The same object as before is the same answer; with another one the
/// script is compiled again, and its packages are loaded again, for as long as the process lives. So a resolver keeps what it answered.
/// </para>
/// <para>
/// An exception it throws is thrown to the caller of <see cref="ReqqEngine.Run"/>.
/// </para>
/// </remarks>
public delegate ScriptPackages PackageResolver(IReadOnlyList<RequiredPackage> packages);

/// <summary>A NuGet package that a script requires.</summary>
public sealed class RequiredPackage
{
	internal RequiredPackage(PackageRequest package) => (Id, Version, RequiredBy) = package;

	/// <summary>The package's name, as the script has it. NuGet does not tell capitals apart.</summary>
	public string Id { get; }

	/// <summary>Its version: one version, never a range, written as <see cref="NormalVersion"/> does.</summary>
	public string Version { get; }

	/// <summary>
	/// <paramref name="version"/> as NuGet writes it, so that two texts for one version are the same: <c>2.1</c> and <c>2.1.0.0</c> are both <c>2.1.0</c>.
	/// </summary>
	/// <param name="version">A package's version.</param>
	public static string NormalVersion(string version)
	{
		ArgumentNullException.ThrowIfNull(version);
		return PackageRequest.NormalVersion(version);
	}

	/// <summary>The path of the file that requires it, as for a <see cref="LibraryResolver"/>; of several, the first.</summary>
	public string RequiredBy { get; }
}

/// <summary>The files of one package.</summary>
public sealed class PackageFiles
{
	/// <summary>The package <paramref name="id"/>, with the libraries in it that are for this .NET.</summary>
	/// <param name="id">The package's name.</param>
	/// <param name="version">Its version.</param>
	/// <param name="libraries">The full paths of its libraries: DLLs of .NET code, each called as its library is. A package may have none, and only need others.</param>
	/// <param name="nativeFiles">The full paths of its files of native code for this system, by whose names its libraries call them. Null, the default, for none.</param>
	public PackageFiles(string id, string version, IEnumerable<string> libraries, IEnumerable<string>? nativeFiles = null)
	{
		ArgumentException.ThrowIfNullOrEmpty(id);
		ArgumentException.ThrowIfNullOrEmpty(version);
		ArgumentNullException.ThrowIfNull(libraries);
		(Id, Version, Libraries, NativeFiles) = (id, version, [.. libraries], [.. nativeFiles ?? []]);
	}

	/// <summary>The package's name.</summary>
	public string Id { get; }

	/// <summary>Its version.</summary>
	public string Version { get; }

	/// <summary>The full paths of its libraries.</summary>
	public IReadOnlyList<string> Libraries { get; }

	/// <summary>The full paths of its files of native code.</summary>
	public IReadOnlyList<string> NativeFiles { get; }
}

/// <summary>Why a package that a script requires is not loaded.</summary>
public sealed class PackageProblem
{
	PackageProblem(string id, string reason, bool isRefused)
	{
		ArgumentException.ThrowIfNullOrEmpty(id);
		ArgumentException.ThrowIfNullOrWhiteSpace(reason);
		(Id, Reason, IsRefused) = (id, reason, isRefused);
	}

	/// <summary>The package <paramref name="id"/> can't be had: the error RQ0057, whose message ends in <paramref name="reason"/>.</summary>
	/// <param name="id">The name of a package the script requires.</param>
	/// <param name="reason">Why, as the end of a sentence, without a period.</param>
	public static PackageProblem NotFound(string id, string reason) => new(id, reason, isRefused: false);

	/// <summary>The script may not load the package <paramref name="id"/>: the error RQ0058, whose message ends in <paramref name="reason"/>.</summary>
	/// <param name="id">The name of a package the script requires.</param>
	/// <param name="reason">Why, as the end of a sentence, without a period: <c>it was not allowed</c>.</param>
	public static PackageProblem Refuse(string id, string reason) => new(id, reason, isRefused: true);

	/// <summary>The package's name.</summary>
	public string Id { get; }

	/// <summary>Why it is not loaded.</summary>
	public string Reason { get; }

	/// <summary>Whether the host refuses it, by <see cref="Refuse"/>.</summary>
	public bool IsRefused { get; }
}

/// <summary>What a <see cref="PackageResolver"/> found: the packages of one script, or why some are not loaded.</summary>
public sealed class ScriptPackages
{
	readonly Func<string, Assembly>? load;
	readonly Lazy<PackageContext> context;

	// One object, as an engine's runs may overlap.
	Tuple<ImmutableArray<PackageRequest>, PackageAnswer>? answer;

	/// <summary>The packages a script requires, and those they need.</summary>
	/// <param name="packages">All of them, those needed too. The script may name the types of those it requires.</param>
	/// <param name="load">
	/// Loads the library at a full path, into a load context of the host's, say. Null, the default, loads them into one of their own, apart from the
	/// host's libraries, so that a script can have another version of one that the host has; only there are the <see cref="PackageFiles.NativeFiles"/> found without the host's help. What .NET has itself in the same version or a newer one is
	/// never loaded from a package.
	/// </param>
	public ScriptPackages(IEnumerable<PackageFiles> packages, Func<string, Assembly>? load = null)
	{
		ArgumentNullException.ThrowIfNull(packages);
		Packages = [.. packages];
		this.load = load;
		context = new(() => new(Files, NativeFiles));
	}

	/// <summary>The answer that nothing is loaded, for these reasons.</summary>
	/// <param name="problems">Why: one for each package that has a reason of its own, and at least one.</param>
	public ScriptPackages(params IEnumerable<PackageProblem> problems) : this([], load: null)
	{
		ArgumentNullException.ThrowIfNull(problems);
		Problems = [.. problems];
		if (Problems.Count == 0)
			throw new ArgumentException("There is no reason among them.", nameof(problems));
	}

	/// <summary>The packages; none when there are <see cref="Problems"/>.</summary>
	public IReadOnlyList<PackageFiles> Packages { get; }

	/// <summary>Why packages are not loaded; none when all are.</summary>
	public IReadOnlyList<PackageProblem> Problems { get; } = [];

	/// <summary>Every library of the packages that a program of this .NET has to bring along.</summary>
	internal IEnumerable<string> Files => Packages.SelectMany(package => package.Libraries).Where(file => !PackageContext.IsThereAnyway(file));

	/// <summary>Every file of native code in the packages.</summary>
	internal IEnumerable<string> NativeFiles => Packages.SelectMany(package => package.NativeFiles);

	/// <summary>The answer to a program that requires <paramref name="requests"/>, with their libraries loaded.</summary>
	internal PackageAnswer Answer(ImmutableArray<PackageRequest> requests)
	{
		// Asked for at every run: with the same packages, it is what it was.
		if (answer is var (asked, known) && requests.Length == asked.Length && requests.All(request => asked.Any(other => request.Is(other.Id))))
			return known;
		if (Problems.Count > 0)
			return Failed([.. Problems.Select(p => new Semantics.Symbols.PackageProblem(p.Id, p.Reason, p.IsRefused))]);
		var made = Load(requests, this, () => context.Value);
		answer = Tuple.Create(requests, made);
		return made;
	}

	/// <summary>
	/// The answer to an entry of a session that has <paramref name="loaded"/> already, of whose packages these are a later answer: <paramref name="requests"/> are the session's, and the entry's own last. What is
	/// loaded stays, so a package that would have to be of another version now is a problem of the last one.
	/// </summary>
	internal PackageAnswer Answer(ImmutableArray<PackageRequest> requests, SessionPackages loaded)
	{
		if (Problems.Count > 0)
			return Answer(requests);
		foreach (var package in Packages)
			if (loaded.Found.Packages.FirstOrDefault(own => own.Id.Equals(package.Id, StringComparison.OrdinalIgnoreCase)) is { } own && !own.Version.Equals(package.Version, StringComparison.OrdinalIgnoreCase)
				&& own.Libraries.Any(file => !PackageContext.IsThereAnyway(file)))
				return Failed([new(requests[^1].Id, $"it needs the package '{package.Id}' in version {package.Version}, and this session has loaded {own.Version}, which stays: start a new session, and require it first", Refused: false)]);
		var next = new PackageContext(Files, NativeFiles, loaded.Context).Joined();
		return Load(requests, new SessionPackages(this, next), () => next);
	}

	/// <summary>What a session has of these packages once an entry with this answer has run.</summary>
	internal SessionPackages ForSession => new(this, context.Value);

	PackageAnswer Failed(ImmutableArray<Semantics.Symbols.PackageProblem> problems) => new(this, problems, [], ImmutableDictionary<string, (string, string)>.Empty);

	PackageAnswer Load(ImmutableArray<PackageRequest> requests, object source, Func<PackageContext> into)
	{
		List<Semantics.Symbols.PackageProblem> problems = [];
		List<Assembly> libraries = [];
		foreach (var request in requests)
		{
			if (Packages.FirstOrDefault(package => request.Is(package.Id)) is not { } package)
			{
				problems.Add(new(request.Id, "the host does not say where its files are", Refused: false));
				continue;
			}

			foreach (var file in package.Libraries)
				try
				{
					libraries.Add(PackageContext.IsThereAnyway(file) ? AssemblyLoadContext.Default.LoadFromAssemblyName(new(Path.GetFileNameWithoutExtension(file)))
						: load is not null ? load(file) : into().Find(file));
				}
				catch (Exception e) when (e is BadImageFormatException or IOException or UnauthorizedAccessException)
				{
					problems.Add(new(request.Id, $"its library '{Path.GetFileName(file)}' can't be loaded ({e.Message.TrimEnd('.')})", Refused: false));
				}
		}

		var owners = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
		foreach (var package in Packages)
			foreach (var file in package.Libraries)
				owners.TryAdd(Path.GetFileNameWithoutExtension(file), (package.Id, package.Version));
		return new(source, [.. problems], [.. libraries], owners);
	}
}

/// <summary>The packages that the entries of a session have so far.</summary>
/// <param name="Found">The last answer to them.</param>
/// <param name="Context">Where the last of them are loaded, and through which those before are found.</param>
sealed record SessionPackages(ScriptPackages Found, PackageContext Context);
