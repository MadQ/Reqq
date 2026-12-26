using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;

namespace Reqq.Semantics.Symbols;

/// <summary>
/// Finds all the NuGet packages that a program's <c>requires package</c> clauses name (docs/design/packages.md), <paramref name="packages"/>, at
/// once, as one version of what they need has to suit all of them.
/// </summary>
public delegate PackageAnswer PackageLookup(ImmutableArray<PackageRequest> packages);

/// <summary>One <c>requires package</c>. Each package is asked for once, however many files require it.</summary>
/// <param name="Id">The package's name, as the script has it: NuGet does not tell capitals apart.</param>
/// <param name="Version">Its version, an exact one.</param>
/// <param name="RequiredBy">The path of the first file it is in, as for a <see cref="LibraryLookup"/>.</param>
public readonly record struct PackageRequest(string Id, string Version, string RequiredBy)
{
	/// <summary>Whether <paramref name="id"/> is this package's name.</summary>
	public bool Is(string id) => Id.Equals(id, StringComparison.OrdinalIgnoreCase);

	/// <summary><paramref name="version"/> as NuGet writes it: at least three numbers, a fourth only when it is not 0, and nothing from a <c>+</c> on, which tells no versions apart.</summary>
	public static string NormalVersion(string version)
	{
		var text = version.Split('+')[0];
		var dash = text.IndexOf('-') is >= 0 and var at ? at : text.Length;
		List<string> numbers = [.. text[..dash].Split('.').Select(number => number.TrimStart('0') is { Length: > 0 } digits ? digits : "0")];
		while (numbers.Count < 3)
			numbers.Add("0");
		if (numbers is [_, _, _, "0"])
			numbers.RemoveAt(3);
		return string.Join('.', numbers) + text[dash..];
	}
}

/// <summary>Why a package is not loaded.</summary>
/// <param name="Id">Which: one of those asked for.</param>
/// <param name="Reason">Why, as the end of a sentence without its period.</param>
/// <param name="Refused">Whether the host refuses it (RQ0058); else it can't be had (RQ0057).</param>
public readonly record struct PackageProblem(string Id, string Reason, bool Refused);

/// <summary>What a <see cref="PackageLookup"/> found.</summary>
/// <param name="Source">What the answer was made of: the same object is the same answer, by which a cache sees whether it changed.</param>
/// <param name="Problems">Why packages are not loaded; none when all are.</param>
/// <param name="Libraries">The libraries of the packages asked for, loaded, without those of the packages they need.</param>
/// <param name="Owners">By a library's name, the package it is in: of those asked for, and of those they need.</param>
public sealed record PackageAnswer(object Source, ImmutableArray<PackageProblem> Problems, ImmutableArray<Assembly> Libraries, IReadOnlyDictionary<string, (string Id, string Version)> Owners);

/// <summary>What a scope knows of packages.</summary>
/// <param name="Lookup">Finds them; null where the host loads none.</param>
/// <param name="Required">Those that the program required, once they are loaded.</param>
/// <param name="Owners">Theirs (<see cref="PackageAnswer"/>).</param>
public sealed record ScopePackages(PackageLookup? Lookup, ImmutableArray<PackageRequest> Required, IReadOnlyDictionary<string, (string Id, string Version)> Owners)
{
	/// <summary>A scope's that loads no packages.</summary>
	public static ScopePackages None { get; } = new(null, [], ImmutableDictionary<string, (string, string)>.Empty);
}

/// <summary>
/// Where the libraries of a program's packages are loaded, apart from the host's own: the two may have other versions of one library.
/// </summary>
/// <param name="files">The full paths of all the packages' libraries, those they need among them.</param>
/// <param name="natives">The full paths of their files of native code, for this system; null for none.</param>
/// <param name="before">Where the packages of a session's earlier entries are loaded, for a later entry's: what is there is not loaded again, or its types would be others. Null for none.</param>
/// <remarks>
/// What .NET itself has is not loaded again where it is as new, as in every .NET program: a package made for an older .NET brings a copy.
/// Reqq's own libraries are the host's too, or a value of one would not be a value to the other.
/// </remarks>
public sealed class PackageContext(IEnumerable<string> files, IEnumerable<string>? natives = null, PackageContext? before = null) : AssemblyLoadContext("Reqq packages")
{
	readonly Dictionary<string, string> files = files.DistinctBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
		.ToDictionary(file => Path.GetFileNameWithoutExtension(file)!, StringComparer.OrdinalIgnoreCase);

	// By the file's name, whose capitals count where they do for .NET, or a program built of the script would not find what the script did.
	readonly Dictionary<string, string> natives = (natives ?? []).DistinctBy(Path.GetFileName, SystemNames).ToDictionary(file => Path.GetFileName(file)!, SystemNames);

	/// <summary>The context of a later entry's packages, which can have what a library here did without so far, its native code say: .NET asks the context that the library is in. Of several, the last made one: it has the files of all.</summary>
	volatile PackageContext? after;

	/// <summary>Has the contexts before this one look here for what they lack: once the entry runs, as one that is refused adds nothing to its session.</summary>
	public void Join()
	{
		for (var earlier = before; earlier is not null; earlier = earlier.Before)
			earlier.after = this;
	}

	PackageContext? Before => before;

	static StringComparer SystemNames => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

	/// <summary>What the file of the native library that .NET code calls <paramref name="name"/> can be called, as .NET tries them on one system or another.</summary>
	public static string[] NativeSpellings(string name) => [name, name + ".dll", name + ".so", $"lib{name}.so", name + ".dylib", $"lib{name}.dylib"];

	/// <summary>Whether one of the packages has a library called <paramref name="name"/>.</summary>
	public bool Has(string? name) => name is not null && files.ContainsKey(name) || before?.Has(name) == true;

	/// <summary>Whether that library is loaded already.</summary>
	public bool HasLoaded(string? name) => Assemblies.Any(assembly => assembly.GetName().Name == name) || before?.HasLoaded(name) == true;

	/// <summary>The library in <paramref name="file"/>, one of the packages', or .NET's own of that name (see the remarks of the class).</summary>
	/// <exception cref="BadImageFormatException">It is no library of .NET code.</exception>
	public Assembly Find(string file) => LoadFromAssemblyName(new(Path.GetFileNameWithoutExtension(file)));

	/// <summary>The library called <paramref name="name"/>, when one of the packages has it: for what else is to see them.</summary>
	public Assembly? Find(AssemblyName name) => Has(name.Name) ? LoadFromAssemblyName(name) : null;

	/// <inheritdoc/>
	protected override Assembly? Load(AssemblyName assemblyName)
	{
		// A translation is beside its library, where .NET looks by itself.
		if (!string.IsNullOrEmpty(assemblyName.CultureName))
			return null;
		if (before?.Find(assemblyName) is { } there)
			return there;
		if (!files.TryGetValue(assemblyName.Name!, out var file))
			return after is { } later && later.files.ContainsKey(assemblyName.Name!) ? later.LoadFromAssemblyName(assemblyName) : null;
		return IsThereAnyway(file) ? null : LoadFromAssemblyPath(file);
	}

	/// <inheritdoc/>
	protected override nint LoadUnmanagedDll(string unmanagedDllName)
	{
		foreach (var spelling in NativeSpellings(unmanagedDllName))
			if (natives.TryGetValue(spelling, out var file) || after?.natives.TryGetValue(spelling, out file) == true)
				return LoadUnmanagedDllFromPath(file);
		return 0; // .NET looks by itself: beside the library, and in the system.
	}

	/// <summary>Whether the library in <paramref name="file"/> is not to be loaded from there, as .NET has it, as new, or Reqq does.</summary>
	public static bool IsThereAnyway(string file)
	{
		var name = Path.GetFileNameWithoutExtension(file);
		return name.StartsWith("Reqq.", StringComparison.OrdinalIgnoreCase) && Beside(typeof(PackageContext).Assembly, name) is not null
			|| Beside(typeof(object).Assembly, name) is { } own && AssemblyName.GetAssemblyName(own).Version >= AssemblyName.GetAssemblyName(file).Version;
	}

	static string? Beside(Assembly assembly, string name) =>
		assembly.Location is { Length: > 0 } location && Path.Combine(Path.GetDirectoryName(location)!, name + ".dll") is var file && File.Exists(file) ? file : null;
}
