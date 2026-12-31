using System.Collections.Frozen;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Reqq.Semantics.Symbols;

/// <summary>
/// Every public type .NET can load without being told where it is: those of the loaded assemblies, and those of the
/// assemblies the process was started with that nothing has loaded yet. For a scope that allows everything
/// (<see cref="TypeScope.WithEverything"/>), whose scripts find a type wherever it is, and for the diagnostics of every other,
/// which say that a type is not granted rather than that there is none.
/// </summary>
/// <remarks>
/// The names in assemblies not loaded are read from their metadata, once per process: about 55 ms (measured 2026-12-23, 182
/// files), paid only by a script that names a type neither loaded nor in the core library, or that has a name wrong. Finding
/// a type loads its assembly, which runs none of its code. A host published as one file has
/// no such files, so there it is the loaded assemblies alone.
/// </remarks>
static class LoadableTypes
{
	/// <summary>The files with a public type of each metadata name (<c>List`1</c>), with the type's namespace; and each namespace's files.</summary>
	sealed record Index(FrozenDictionary<string, (string Namespace, string Assembly)[]> Types, FrozenDictionary<string, string[]> Namespaces);

	static readonly Lazy<Index> index = new(Read);

	/// <summary>The core library's public types in <c>System</c> and below, by their metadata names. Most of what a script names is here, so most need no <see cref="index"/>.</summary>
	static readonly Lazy<FrozenDictionary<string, Type[]>> core = new(static () => typeof(object).Assembly.GetExportedTypes()
		.Where(t => !t.IsNested && IsSystem(t.Namespace))
		.GroupBy(t => t.Name, StringComparer.Ordinal)
		.ToFrozenDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal));

	/// <summary>The public type <paramref name="name"/>, a metadata name, in namespace <paramref name="ns"/>. Of the loaded ones only those <paramref name="scope"/> sees; null for any.</summary>
	public static Type? Find(string ns, string name, TypeScope? scope = null)
	{
		if (TypeScope.FindLoaded($"{ns}.{name}", 0, scope) is { } loaded)
			return loaded;
		foreach (var (at, assembly) in index.Value.Types.GetValueOrDefault(name) ?? [])
			if (at == ns && Load(assembly)?.GetType($"{ns}.{name}") is { IsPublic: true } type)
				return type;
		return null;
	}

	/// <summary>
	/// .NET's own public types called <paramref name="name"/>, a metadata name, in <c>System</c> and the namespaces below it:
	/// the core library's when it has one, else those of every other assembly. The type a missing grant's diagnostic would
	/// have named (<see cref="TypeScope.FindNotGranted"/>), but for a name several namespaces have, which gives them all
	/// rather than whichever was loaded first.
	/// </summary>
	public static Type[] FindByName(string name)
	{
		if (core.Value.TryGetValue(name, out var types))
			return types;
		return [.. (index.Value.Types.GetValueOrDefault(name) ?? [])
			.Where(t => IsSystem(t.Namespace))
			.Select(t => Load(t.Assembly)?.GetType($"{t.Namespace}.{name}"))
			.OfType<Type>()
			.Distinct()];
	}

	/// <summary>The core library's public type called <paramref name="name"/>, a metadata name, in <c>System</c> or below; the first, when several namespaces have one.</summary>
	public static Type? FindInCore(string name) => core.Value.TryGetValue(name, out var types) ? types[0] : null;

	/// <summary>
	/// A public type called <paramref name="name"/> with <paramref name="arity"/> type parameters that is not granted, for a
	/// diagnostic: a loaded one (<see cref="TypeScope.FindNotGranted"/>), else .NET's own in an assembly nothing has loaded.
	/// </summary>
	public static Type? FindNotGranted(string name, int arity) =>
		TypeScope.FindNotGranted(name, arity) ?? FindByName(arity == 0 ? name : $"{name}`{arity}").FirstOrDefault();

	/// <summary>
	/// Whether .NET has a public type called <paramref name="name"/>, a metadata name, in another namespace than <paramref name="ns"/>: <c>System.Timers.Timer</c> beside <c>System.Threading.Timer</c>.
	/// <see cref="FindNotGranted"/> gives one of them, which is enough for a message, but not to change a script by. Reads the <see cref="index"/>, which a run that only shows errors shouldn't wait for.
	/// </summary>
	public static bool IsElsewhere(string ns, string name) =>
		Array.Exists(index.Value.Types.GetValueOrDefault(name) ?? [], t => IsSystem(t.Namespace) && t.Namespace != ns);
	/// <summary>
	/// The names, as a script writes them, of the public types in namespace <paramref name="ns"/>, and of the namespaces right
	/// below it, in the assemblies the process was started with. Nothing is loaded.
	/// </summary>
	public static (SortedSet<string> Types, SortedSet<string> Namespaces) NamesIn(string ns)
	{
		var (types, below) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
		foreach (var (name, places) in index.Value.Types)
			if (Array.Exists(places, p => p.Namespace == ns))
				types.Add(name.IndexOf('`') is var tick and > 0 ? name[..tick] : name);
		foreach (var known in index.Value.Namespaces.Keys)
			AddBelow(known);
		return (types, below);

		void AddBelow(string known)
		{
			if (ns.Length > 0 && !(known.StartsWith(ns, StringComparison.Ordinal) && known.Length > ns.Length && known[ns.Length] == '.'))
				return;
			var rest = ns.Length == 0 ? known : known[(ns.Length + 1)..];
			if ((rest.IndexOf('.') is var dot and > 0 ? rest[..dot] : rest) is { Length: > 0 } next)
				below.Add(next);
		}
	}

	static bool IsSystem(string? ns) => ns is not null && (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal));

	/// <summary>
	/// Whether <paramref name="assembly"/> is one the process started with, .NET's or the host's own, and not one it loaded from a file later.
	/// </summary>
	public static bool IsPlatformAssembly(Assembly assembly) => platform.Value.Contains(assembly.GetName().Name ?? "");

	static readonly Lazy<FrozenSet<string>> platform = new(static () => Files().Select(file => Path.GetFileNameWithoutExtension(file)).ToFrozenSet(StringComparer.OrdinalIgnoreCase));

	static string[] Files() => (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string)?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [];

	/// <summary>
	/// Whether .NET itself has a public type in namespace <paramref name="ns"/>, exactly. The <see cref="index"/>, which takes time to
	/// read, is asked only for a name .NET could have.
	/// </summary>
	public static bool IsPlatformNamespace(string ns) =>
		(IsSystem(ns) || ns.StartsWith("Microsoft.", StringComparison.Ordinal)) && index.Value.Namespaces.ContainsKey(ns);
	/// <summary>Whether a public type is in namespace <paramref name="ns"/>, exactly. Loads the assemblies that have one, for a grant of the namespace to find them.</summary>
	public static bool LoadNamespace(string ns)
	{
		foreach (var assembly in index.Value.Namespaces.GetValueOrDefault(ns) ?? [])
			Load(assembly);
		return TypeScope.IsLoadedNamespace(ns, grantable: true);
	}

	/// <summary>Whether a public type is in namespace <paramref name="root"/> or below it. Asked only of a name that is nothing else.</summary>
	public static bool HasNamespacesUnder(string root)
	{
		if (index.Value.Namespaces.Keys.Any(IsUnder))
			return true;
		// One loaded since, from elsewhere: a plug-in's.
		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
			if (!assembly.IsDynamic && AssemblyTypes.Namespaces(assembly).Any(IsUnder))
				return true;

		return false;

		bool IsUnder(string ns) => ns.StartsWith(root, StringComparison.Ordinal) && (ns.Length == root.Length || ns[root.Length] == '.');
	}

	static Assembly? Load(string name)
	{
		try
		{
			return Assembly.Load(new AssemblyName(name));
		}
		catch (Exception e) when (e is IOException or BadImageFormatException)
		{
			return null;
		}
	}

	static Index Read()
	{
		var types = new Dictionary<string, List<(string Namespace, string Assembly)>>(StringComparer.Ordinal);
		var namespaces = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		foreach (var file in Files())
		{
			try
			{
				using var image = new PEReader(File.OpenRead(file));
				if (!image.HasMetadata)
					continue;
				var metadata = image.GetMetadataReader();
				if (!metadata.IsAssembly)
					continue;
				var assembly = metadata.GetString(metadata.GetAssemblyDefinition().Name);
				foreach (var handle in metadata.TypeDefinitions)
				{
					var type = metadata.GetTypeDefinition(handle);
					if ((type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public)
						continue;
					var ns = metadata.GetString(type.Namespace);
					Add(types, metadata.GetString(type.Name), (ns, assembly));
					if (!namespaces.TryGetValue(ns, out var known) || known[^1] != assembly)
						Add(namespaces, ns, assembly);
				}
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
			{
				// A file that cannot be read has no types to offer: a name only it has is unknown.
			}
		}

		return new(types.ToFrozenDictionary(t => t.Key, t => t.Value.ToArray(), StringComparer.Ordinal), namespaces.ToFrozenDictionary(n => n.Key, n => n.Value.ToArray(), StringComparer.Ordinal));

		static void Add<T>(Dictionary<string, List<T>> to, string key, T value)
		{
			if (!to.TryGetValue(key, out var values))
				to[key] = values = [];
			values.Add(value);
		}
	}
}
