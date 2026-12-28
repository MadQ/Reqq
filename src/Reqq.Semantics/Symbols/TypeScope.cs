using System.Collections;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using Reqq.Syntax.Lexing;

namespace Reqq.Semantics.Symbols;

/// <summary>
/// The .NET types a script may use: the ones its host granted (.NET interop §1). Every granted
/// type is in scope by its simple name, like a C# global using, and by its qualified name. Also the
/// <c>address</c> environments the host registered (language design §8), granted the same way: a
/// script may use only those.
/// </summary>
/// <remarks>
/// <para>
/// A generic type is granted as its definition (<c>typeof(List&lt;&gt;)</c>); a constructed type is
/// granted when its definition and every type argument are. A nested type is granted with the type
/// it is declared in, an array with its element type. C#'s keyword types are always granted.
/// </para>
/// <para>
/// A nested type granted on its own is named through the types it is in, which that does not grant: they are its path
/// (<see cref="FindOuter(string)"/>), and nothing else of them is reached.
/// </para>
/// <para>
/// A denied type (<see cref="WithDenied"/>) is never granted, whatever granted it and in whichever
/// order: it is left out of every lookup, as a type nobody granted, and so are the types nested in it.
/// </para>
/// <para>
/// Immutable: <see cref="With"/> makes a new scope, so a program bound with one scope keeps it.
/// </para>
/// </remarks>
public sealed class TypeScope
{
	/// <summary>
	/// The safe core: what a script may use when its host grants nothing more. Nothing in it reaches
	/// outside the script: no file system, processes, network, environment, reflection or threads.
	/// </summary>
	public static TypeScope SafeCore { get; } = new(SafeCoreTypes());

	// Everything granted, denied or not, so that a later grant or denial starts from what the host said.
	readonly FrozenSet<Type> all;
	readonly FrozenSet<Type> denied;
	readonly FrozenSet<string> grantedNamespaces;
	// What a script may use: 'all' less what is denied.
	readonly FrozenSet<Type> granted;
	readonly FrozenDictionary<string, Type[]> byName;
	readonly FrozenDictionary<string, Type> byFullName;
	// The types of one full name in several assemblies, which no name tells apart: two libraries may have them. Nearly always none.
	readonly FrozenDictionary<string, Type[]> namesakes;
	readonly FrozenSet<string> namespaces;
	// The types that are not granted but have a granted type nested in them: names on the way to it, no more. Nearly always none.
	readonly Type[] outers;
	readonly FrozenDictionary<string, (Delegate Handler, Type Type)> environments;
	// The names exposed among the environments (WithExposed), by name, so that the binder's look-up of every name it meets builds no key.
	readonly FrozenDictionary<string, (Type Type, bool Settable)> exposed;

	TypeScope(IEnumerable<Type> types, FrozenDictionary<string, (Delegate Handler, Type Type)>? environments = null, FrozenSet<Type>? denied = null, FrozenSet<string>? grantedNamespaces = null)
	{
		this.environments = environments ?? FrozenDictionary<string, (Delegate Handler, Type Type)>.Empty;
		exposed = Exposed(this.environments);
		this.denied = denied ?? FrozenSet<Type>.Empty;
		this.grantedNamespaces = grantedNamespaces ?? FrozenSet<string>.Empty;
		all = types.ToFrozenSet();
		granted = this.denied.Count == 0 ? all : all.Where(t => !IsDenied(t)).ToFrozenSet();
		byName = granted.Where(t => !t.IsNested)
			.GroupBy(t => t.Name, StringComparer.Ordinal)
			.ToFrozenDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
		var full = new Dictionary<string, Type>(StringComparer.Ordinal);
		Dictionary<string, Type[]>? twice = null;
		foreach (var type in granted)
			if (!type.IsNested && type.FullName is { } fullName && !full.TryAdd(fullName, type))
				(twice ??= new(StringComparer.Ordinal))[fullName] = [.. twice.GetValueOrDefault(fullName, [full[fullName]]), type];
		byFullName = full.ToFrozenDictionary(StringComparer.Ordinal);
		namesakes = twice?.ToFrozenDictionary(StringComparer.Ordinal) ?? FrozenDictionary<string, Type[]>.Empty;
		var names = new HashSet<string>(StringComparer.Ordinal);
		foreach (var type in granted)
		{
			for (var ns = type.Namespace; !string.IsNullOrEmpty(ns); ns = ns.LastIndexOf('.') is var dot and > 0 ? ns[..dot] : null)
				if (!names.Add(ns))
					break;
		}

		namespaces = names.ToFrozenSet(StringComparer.Ordinal);

		var paths = new HashSet<Type>();
		foreach (var type in granted)
			if (type is { IsNested: true, IsVisible: true })
				for (var outer = type.DeclaringType; outer is not null && !IsGranted(outer); outer = outer.DeclaringType)
					paths.Add(outer);
		outers = [.. paths];
	}

	/// <summary>A copy of <paramref name="from"/> with other environments: its types are the same, so nothing about them is worked out again.</summary>
	TypeScope(TypeScope from, FrozenDictionary<string, (Delegate Handler, Type Type)> environments)
	{
		all = from.all;
		denied = from.denied;
		grantedNamespaces = from.grantedNamespaces;
		granted = from.granted;
		byName = from.byName;
		byFullName = from.byFullName;
		namesakes = from.namesakes;
		namespaces = from.namespaces;
		outers = from.outers;
		extensions = Volatile.Read(ref from.extensions);
		this.environments = environments;
		exposed = Exposed(environments);
		AllowsInterpret = from.AllowsInterpret;
		RegexTimeout = from.RegexTimeout;
		AllowsEverything = from.AllowsEverything;
		SeesOwnLibrariesOnly = from.SeesOwnLibrariesOnly;
		LibraryLookup = from.LibraryLookup;
		Libraries = from.Libraries;
		Packages = from.Packages;
	}

	/// <summary>The exposed names among <paramref name="environments"/>: those with a getter, and whether each has a setter.</summary>
	static FrozenDictionary<string, (Type Type, bool Settable)> Exposed(FrozenDictionary<string, (Delegate Handler, Type Type)> environments)
	{
		var exposed = new Dictionary<string, (Type Type, bool Settable)>(StringComparer.Ordinal);
		foreach (var (key, (_, type)) in environments)
			if (key.StartsWith("get ", StringComparison.Ordinal))
				exposed[key[4..]] = (type.GetGenericArguments()[0], environments.ContainsKey(SetterKey(key[4..])));
		return exposed.ToFrozenDictionary(StringComparer.Ordinal);
	}

	/// <summary>Whether a script may <c>interpret</c> code (language design §9): it may unless its host says otherwise.</summary>
	public bool AllowsInterpret { get; private init; } = true;

	/// <summary>This scope with <c>interpret</c> allowed or not.</summary>
	public TypeScope WithInterpret(bool allow) =>
		allow == AllowsInterpret ? this : new TypeScope(this, environments) { AllowsInterpret = allow };

	/// <summary>
	/// Whether a script may use every public .NET type (.NET interop §1, <i>Granting everything</i>), less the denied ones. It
	/// changes only what would be a missing grant: a name a grant or the safe core gives means what it means without.
	/// </summary>
	public bool AllowsEverything { get; private init; }

	/// <summary>This scope with every public type allowed (<see cref="AllowsEverything"/>).</summary>
	public TypeScope WithEverything() => AllowsEverything ? this : new TypeScope(this, environments) { AllowsEverything = true };

	/// <summary>
	/// Whether <see cref="AllowsEverything"/> stops at a collectible assembly that is neither one of the <see cref="Libraries"/> nor loaded beside one. An
	/// editor's check has the libraries of every open script in one process, each script's in a load context of its own: another script's are not this one's.
	/// </summary>
	public bool SeesOwnLibrariesOnly { get; private init; }

	/// <summary>This scope for a check that takes each <c>use</c> for a grant: see <see cref="SeesOwnLibrariesOnly"/>.</summary>
	public TypeScope ForCheck() => SeesOwnLibrariesOnly ? this : new TypeScope(this, environments) { SeesOwnLibrariesOnly = true };

	/// <summary>
	/// Whether a type of <paramref name="assembly"/> may be found by its full name alone, as far as <see cref="SeesOwnLibrariesOnly"/> goes. One of another
	/// program's packages never may: it can be another version of one of this program's.
	/// </summary>
	bool Sees(Assembly assembly) => (!SeesOwnLibrariesOnly || !AllowsEverything || !assembly.IsCollectible) && AssemblyLoadContext.GetLoadContext(assembly) is not PackageContext
		|| Libraries.Any(library => AssemblyLoadContext.GetLoadContext(library) == AssemblyLoadContext.GetLoadContext(assembly));

	/// <summary>
	/// Loads the libraries a <c>requires library</c> names (.NET interop §1, <i>Libraries of a script's own</i>); null, unless its
	/// host says otherwise, for none.
	/// </summary>
	public LibraryLookup? LibraryLookup { get; private init; }

	/// <summary>This scope with <paramref name="lookup"/> as its <see cref="LibraryLookup"/>.</summary>
	public TypeScope WithLibraryLookup(LibraryLookup? lookup) =>
		lookup == LibraryLookup ? this : new TypeScope(this, environments) { LibraryLookup = lookup };

	/// <summary>The libraries the program required, whose types a <c>use</c> brings into scope without a grant of the host's.</summary>
	public ImmutableArray<Assembly> Libraries { get; private init; } = [];

	/// <summary>
	/// This scope with <paramref name="library"/> among its <see cref="Libraries"/>. Its types are not in scope yet, but for
	/// those in no namespace, which a <c>use</c> cannot name.
	/// </summary>
	public TypeScope WithLibrary(Assembly library) => Libraries.Contains(library) ? this
		: new TypeScope(this, environments) { Libraries = Libraries.Add(library) }.With(PublicTypes(library).Where(t => string.IsNullOrEmpty(t.Namespace)));

	/// <summary>The NuGet packages (docs/design/packages.md): what finds them, and those of the program, whose own libraries are among the <see cref="Libraries"/>.</summary>
	public ScopePackages Packages { get; private init; } = ScopePackages.None;

	/// <summary>This scope with <paramref name="lookup"/> to find packages; null for none.</summary>
	public TypeScope WithPackageLookup(PackageLookup? lookup) =>
		lookup == Packages.Lookup ? this : new TypeScope(this, environments) { Packages = Packages with { Lookup = lookup } };

	/// <summary>This scope of a program that required <paramref name="packages"/>, with what was found.</summary>
	public TypeScope WithPackages(ImmutableArray<PackageRequest> packages, ImmutableArray<Assembly> libraries, IReadOnlyDictionary<string, (string Id, string Version)> owners) =>
		libraries.Aggregate(new TypeScope(this, environments) { Packages = Packages with { Required = packages, Owners = owners } }, (scope, library) => scope.WithLibrary(library));

	/// <summary>What an error calls <paramref name="library"/>, which one of the <see cref="Libraries"/> needs: its name, or its package and version as a <c>requires package</c> has them.</summary>
	public string NeededName(Assembly library) =>
		Packages.Owners.TryGetValue(library.GetName().Name!, out var package) ? $"\"{package.Id}\" \"{package.Version}\"" : library.GetName().Name!;

	/// <summary>This scope with the public types that its <see cref="Libraries"/> have in namespace <paramref name="ns"/>, exactly; null when they have none.</summary>
	public TypeScope? WithLibraryNamespace(string ns)
	{
		if (Libraries.IsEmpty)
			return null;
		Type[] types = [.. Libraries.SelectMany(PublicTypes).Where(t => t.Namespace == ns)];
		return types.Length == 0 ? null : With(types);
	}

	/// <summary>This scope with the <see cref="Libraries"/> of <paramref name="other"/>, and the types of theirs in scope there: for a REPL entry, what those before it required and named.</summary>
	public TypeScope WithLibrariesOf(TypeScope other) => other.Libraries.IsEmpty ? this
		: other.Libraries.Aggregate(other.Packages.Required.IsEmpty ? this : WithPackages(other.Packages.Required, [], other.Packages.Owners), (scope, library) => scope.WithLibrary(library))
			.With(other.granted.Where(other.IsFromLibrary));

	/// <summary>Whether <paramref name="type"/> is one of the <see cref="Libraries"/>' own.</summary>
	public bool IsFromLibrary(Type type) => !Libraries.IsEmpty && Libraries.Contains(type.Assembly);

	/// <summary>Whether <paramref name="type"/> is in a library that one of the <see cref="Libraries"/> needs, which was loaded with it.</summary>
	public bool IsNeededByLibrary(Type type) => !Libraries.IsEmpty && !Libraries.Contains(type.Assembly) && !LoadableTypes.IsPlatformAssembly(type.Assembly)
		&& Libraries.Any(library => library.GetReferencedAssemblies().Any(needed => needed.Name == type.Assembly.GetName().Name));

	/// <summary>
	/// Loads what the <see cref="Libraries"/> refer to and .NET has not loaded yet, from beside them, so that an error about it does not
	/// depend on what the process has run before; whether there was any. Only for errors: .NET loads it itself where it is used.
	/// </summary>
	public bool LoadNeeded()
	{
		if (Libraries.IsEmpty)
			return false;
		var any = false;
		// A package's is not the one that a library of the script's gets.
		var loaded = AppDomain.CurrentDomain.GetAssemblies().Where(a => AssemblyLoadContext.GetLoadContext(a) is not PackageContext).Select(a => a.GetName().Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var library in Libraries)
		{
			if (AssemblyLoadContext.GetLoadContext(library) is PackageContext packages)
			{
				foreach (var reference in library.GetReferencedAssemblies())
					if (packages.Has(reference.Name) && !packages.HasLoaded(reference.Name))
						try
						{
							// .NET's own, where that is as new, was no news.
							any |= AssemblyLoadContext.GetLoadContext(packages.LoadFromAssemblyName(reference)) is PackageContext;
						}
						catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
						{
							// As below.
						}

				continue;
			}

			// One the host made from bytes has no folder.
			if (library.IsDynamic || library.Location is not { Length: > 0 } location)
				continue;
			foreach (var reference in library.GetReferencedAssemblies())
			{
				var path = Path.Combine(Path.GetDirectoryName(location)!, $"{reference.Name}.dll");
				if (loaded.Contains(reference.Name) || !File.Exists(path))
					continue;
				try
				{
					// By its own name, which a file can differ from: such a one is new once only.
					any |= loaded.Add(Assembly.LoadFrom(path).GetName().Name);
				}
				catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
				{
					// Then its names stay unknown, as they are to the library.
				}
			}
		}

		return any;
	}

	/// <summary>The loaded library that one of the <see cref="Libraries"/> needs and that has public types in namespace <paramref name="ns"/>, exactly; null for none, or where .NET has that namespace too.</summary>
	public Assembly? NeededLibraryWith(string ns) => Libraries.IsEmpty || LoadableTypes.IsPlatformNamespace(ns) ? null
		: AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => !a.IsDynamic && AssemblyTypes.Find(a, ns: ns).Any(IsNeededByLibrary));

	/// <summary>A public type of the <see cref="Libraries"/> called <paramref name="name"/> with <paramref name="arity"/> type parameters, in scope or not, for a diagnostic.</summary>
	public Type? FindInLibraries(string name, int arity)
	{
		if (Libraries.IsEmpty)
			return null;
		var metadataName = arity == 0 ? name : $"{name}`{arity}";
		return Libraries.SelectMany(PublicTypes).FirstOrDefault(t => t.Name == metadataName);
	}

	/// <summary>The public type <paramref name="fullName"/> of the <see cref="Libraries"/> with <paramref name="arity"/> type parameters, in scope or not.</summary>
	/// <remarks>To be asked before <see cref="FindLoaded"/>: a process can have several copies of a library loaded, and only this one is the script's.</remarks>
	public Type? FindQualifiedInLibraries(string fullName, int arity)
	{
		Type? denied = null;
		foreach (var library in Libraries)
			if (library.GetType(arity == 0 ? fullName : $"{fullName}`{arity}") is { IsPublic: true } type)
			{
				if (!IsDenied(type))
					return type;
				// Another library may have one of the name that the script can use.
				denied ??= type;
			}

		return denied;
	}

	/// <summary>The public types of <paramref name="library"/> that are not nested. One whose base, say, is in a library that is missing is left out.</summary>
	static IEnumerable<Type> PublicTypes(Assembly library)
	{
		Type?[] types;
		try
		{
			types = library.GetTypes();
		}
		catch (ReflectionTypeLoadException e)
		{
			types = e.Types;
		}

		return types.OfType<Type>().Where(t => t.IsPublic);
	}

	/// <summary>
	/// The match timeout a <see cref="Regex"/> made or called by a script gets when the call names none (.NET interop §1):
	/// one second unless its host says otherwise; <see cref="Timeout.InfiniteTimeSpan"/> for none.
	/// </summary>
	public TimeSpan RegexTimeout { get; private init; } = DefaultRegexTimeout;

	/// <summary>
	/// The longest match timeout a script may name itself: the <see cref="RegexTimeout"/>, or null for any, where that is
	/// none or the script may use everything.
	/// </summary>
	public TimeSpan? RegexLimit => AllowsEverything || RegexTimeout == Timeout.InfiniteTimeSpan ? null : RegexTimeout;

	/// <summary>The <see cref="RegexTimeout"/> of a scope its host did not change.</summary>
	/// <remarks>A property, not a static field: <see cref="SafeCore"/> is made in the static initialization, which would read a field declared after it as zero.</remarks>
	public static TimeSpan DefaultRegexTimeout => TimeSpan.FromSeconds(1);

	/// <summary>This scope with <paramref name="timeout"/> as its <see cref="RegexTimeout"/>.</summary>
	public TypeScope WithRegexTimeout(TimeSpan timeout) =>
		timeout == RegexTimeout ? this : new TypeScope(this, environments) { RegexTimeout = timeout };

	/// <summary>
	/// This scope with the <c>address</c> environment <paramref name="name"/> handled by
	/// <paramref name="handler"/>, in place of one of that name it had (language design §8). The
	/// binder reads only its <paramref name="type"/>: a <c>Func&lt;FormattableString, T&gt;</c> makes a
	/// command a <c>T</c>, an <c>Action&lt;FormattableString&gt;</c> a command with no value. The type
	/// is the one the host declared, the handler's own when none is given: a handler of a
	/// <c>Func</c> with a derived result, passed as one with its base, is still the base's.
	/// </summary>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not a name a script can write (<see cref="Lexer.IsName"/>).</exception>
	public TypeScope WithEnvironment(string name, Delegate handler, Type? type = null)
	{
		ArgumentNullException.ThrowIfNull(name);
		ArgumentNullException.ThrowIfNull(handler);
		if (!Lexer.IsName(name))
			throw new ArgumentException($"'{name}' is not a name a script can write after 'address': a letter or '_', then letters, digits and '_'.", nameof(name));
		var all = new Dictionary<string, (Delegate Handler, Type Type)>(environments, StringComparer.Ordinal) { [name] = (handler, type ?? handler.GetType()) };
		return new TypeScope(this, all.ToFrozenDictionary(StringComparer.Ordinal));
	}

	/// <summary>The handler of the <c>address</c> environment <paramref name="name"/> and its delegate type; <see langword="null"/> when the host registered none.</summary>
	public (Delegate Handler, Type Type)? FindEnvironment(string name) =>
		environments.TryGetValue(name, out var environment) ? environment : null;

	/// <summary>
	/// This scope with <paramref name="name"/> exposed (language design §12): read by calling <paramref name="get"/>, a
	/// <c>Func&lt;T&gt;</c> of <paramref name="type"/>, and assigned by calling <paramref name="set"/>, an <c>Action&lt;T&gt;</c>,
	/// when there is one; in place of what the host exposed by that name before.
	/// </summary>
	/// <remarks>
	/// The two are kept with the <c>address</c> handlers, under keys no script can write after <c>address</c>
	/// (<see cref="GetterKey"/>, <see cref="SetterKey"/>), so a run is given them as it is given its handlers, and neither
	/// tier knows an exposed name from a command.
	/// </remarks>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not a name a script can write (<see cref="Lexer.IsName"/>).</exception>
	public TypeScope WithExposed(string name, Type type, Delegate get, Delegate? set)
	{
		ArgumentNullException.ThrowIfNull(name);
		ArgumentNullException.ThrowIfNull(type);
		ArgumentNullException.ThrowIfNull(get);
		if (!Lexer.IsName(name))
			throw new ArgumentException($"'{name}' is not a name a script can write: a letter or '_', then letters, digits and '_'.", nameof(name));
		// The compiled code casts the handler to these delegate types: a mismatch would fail only when a script runs.
		if (!typeof(Func<>).MakeGenericType(type).IsInstanceOfType(get))
			throw new ArgumentException($"The getter is a {get.GetType()}, not a Func<{type}>.", nameof(get));
		if (set is not null && !typeof(Action<>).MakeGenericType(type).IsInstanceOfType(set))
			throw new ArgumentException($"The setter is a {set.GetType()}, not an Action<{type}>.", nameof(set));
		var all = new Dictionary<string, (Delegate Handler, Type Type)>(environments, StringComparer.Ordinal)
		{
			[GetterKey(name)] = (get, typeof(Func<>).MakeGenericType(type)),
		};
		if (set is null)
			all.Remove(SetterKey(name));
		else
			all[SetterKey(name)] = (set, typeof(Action<>).MakeGenericType(type));
		return new TypeScope(this, all.ToFrozenDictionary(StringComparer.Ordinal));
	}

	/// <summary>The type of the value the host exposed as <paramref name="name"/>, and whether it gave a setter; <see langword="null"/> when it exposed none.</summary>
	public (Type Type, bool Settable)? FindExposed(string name) =>
		exposed.TryGetValue(name, out var found) ? found : null;

	/// <summary>
	/// What compiled code sees of <paramref name="type"/>: itself, or its nearest granted public base class,
	/// <see cref="object"/> at the last. Granted is not enough: a private type nested in a granted one counts as granted, and
	/// compiled code cannot name it.
	/// </summary>
	public Type Seen(Type type)
	{
		var seen = type;
		while (seen != typeof(void) && !(seen.IsVisible && IsGranted(seen)))
			seen = seen.BaseType ?? typeof(object);
		return seen;
	}

	/// <summary>Every name the host exposed, with its type and whether it has a setter, for a REPL's completion list.</summary>
	public IEnumerable<KeyValuePair<string, (Type Type, bool Settable)>> ExposedNames => exposed;

	/// <summary>The key of an exposed name's getter among the handlers: a blank is in no name, so no environment has it.</summary>
	public static string GetterKey(string name) => "get " + name;

	/// <summary>The key of an exposed name's setter among the handlers.</summary>
	public static string SetterKey(string name) => "set " + name;

	/// <summary>The types granted by name, less the denied ones: the non-generic types and generic type definitions, nested ones not listed.</summary>
	public IReadOnlyCollection<Type> Granted => granted;

	/// <summary>The types the host denied (<see cref="WithDenied"/>).</summary>
	internal IReadOnlyCollection<Type> Denied => denied;

	/// <summary>This scope with <paramref name="types"/> granted as well.</summary>
	/// <exception cref="ArgumentException">A type is a constructed generic type, an open generic parameter, a pointer, a by-ref or an array: grant its definition or element type.</exception>
	public TypeScope With(IEnumerable<Type> types)
	{
		var more = new HashSet<Type>(all);
		foreach (var type in types)
			more.Add(Grantable(type, nameof(types), "Grant"));

		return more.Count == all.Count ? this : new TypeScope(more, environments, denied, grantedNamespaces) { AllowsInterpret = AllowsInterpret, RegexTimeout = RegexTimeout, AllowsEverything = AllowsEverything, SeesOwnLibrariesOnly = SeesOwnLibrariesOnly, LibraryLookup = LibraryLookup, Libraries = Libraries, Packages = Packages };
	}

	/// <summary>
	/// This scope with namespace <paramref name="ns"/> granted (.NET interop §1, <i>Granting a namespace</i>): its public
	/// types as they are now, in <paramref name="assembly"/>, or in every loaded assembly that is neither dynamic nor
	/// collectible (a compiled script is both, a plug-in's load context may be the latter: name its assembly). Exactly that
	/// namespace, none below it. The namespace is remembered, for a script's <c>use</c> of it (<see cref="IsNamespaceGranted"/>).
	/// </summary>
	/// <remarks>Reads the names of the types in every loaded assembly when none is named: a few milliseconds the first time, then less than one.</remarks>
	/// <exception cref="ArgumentException">No public type is in <paramref name="ns"/> where the grant looks: a misspelt name, or an assembly not loaded yet.</exception>
	public TypeScope WithNamespace(string ns, Assembly? assembly = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(ns);
		var more = new HashSet<Type>(all);
		var found = false;
		foreach (var from in assembly is not null ? [assembly] : AppDomain.CurrentDomain.GetAssemblies())
		{
			if (assembly is null && (from.IsDynamic || from.IsCollectible))
				continue;
			// A named assembly may be a facade (System.Runtime), whose types are forwarded to where they live, not exported.
			var types = assembly is null ? AssemblyTypes.Find(from, ns: ns)
				: from.IsDynamic ? from.GetExportedTypes() // which says why it can't, as a dynamic one has no metadata to search
				: AssemblyTypes.Find(from, ns: ns).Concat(Forwarded(from));
			// The nested types come with the types they are in, as with a grant by type.
			foreach (var type in types)
				if (!type.IsNested && type.Namespace == ns)
				{
					more.Add(type);
					found = true;
				}
		}

		if (!found)
			throw new ArgumentException($"No public type is in namespace '{ns}' {(assembly is null ? "in the loaded assemblies" : $"in assembly '{assembly.GetName().Name}'")}: a namespace is granted from where its types are, so name an assembly not loaded yet.", nameof(ns));
		return new TypeScope(more, environments, denied, grantedNamespaces.Contains(ns) ? grantedNamespaces : [.. grantedNamespaces, ns]) { AllowsInterpret = AllowsInterpret, RegexTimeout = RegexTimeout, AllowsEverything = AllowsEverything, SeesOwnLibrariesOnly = SeesOwnLibrariesOnly, LibraryLookup = LibraryLookup, Libraries = Libraries, Packages = Packages };

		// One forwarded to an assembly that is missing is left out, as one that can't be loaded is.
		static IEnumerable<Type> Forwarded(Assembly from)
		{
			Type?[] types;
			try
			{
				types = from.GetForwardedTypes();
			}
			catch (ReflectionTypeLoadException e)
			{
				types = e.Types;
			}

			return types.OfType<Type>().Where(t => t.IsPublic);
		}
	}

	/// <summary>
	/// This scope with every public type of <paramref name="assembly"/> granted, as if each had been passed to
	/// <see cref="With"/>, and each namespace they are in granted for a script's <c>use</c> (.NET interop §1, <i>Granting an
	/// assembly</i>). An assembly's types are fixed once it is loaded, so this binds the same whenever a script compiles.
	/// </summary>
	/// <exception cref="ArgumentException">
	/// <paramref name="assembly"/> ships with .NET (signed with the runtime's keys), is dynamic, or has no public type.
	/// </exception>
	public TypeScope WithAssembly(Assembly assembly)
	{
		ArgumentNullException.ThrowIfNull(assembly);
		var name = assembly.GetName();
		if (assembly.IsDynamic)
			throw new ArgumentException($"Assembly '{name.Name}' is dynamic, so it has no fixed set of types to grant: grant its types with Allow.", nameof(assembly));
		// An accident guard, not a security boundary: the core library alone holds File, Environment, Thread and reflection.
		if (IsRuntimeKey(name.GetPublicKeyToken()))
			throw new ArgumentException($"Assembly '{name.Name}' ships with .NET: grant its types by type (Allow) or by namespace (AllowNamespace), where what a script gets is visible.", nameof(assembly));

		var more = new HashSet<Type>(all);
		var namespaces = new HashSet<string>(grantedNamespaces);
		var found = false;
		// The nested types come with the types they are in, as with a grant by type.
		foreach (var type in assembly.GetExportedTypes())
			if (!type.IsNested)
			{
				more.Add(type);
				if (type.Namespace is { } ns)
					namespaces.Add(ns);
				found = true;
			}

		if (!found)
			throw new ArgumentException($"Assembly '{name.Name}' has no public type to grant.", nameof(assembly));
		return new TypeScope(more, environments, denied, namespaces.ToFrozenSet()) { AllowsInterpret = AllowsInterpret, RegexTimeout = RegexTimeout, AllowsEverything = AllowsEverything, SeesOwnLibrariesOnly = SeesOwnLibrariesOnly, LibraryLookup = LibraryLookup, Libraries = Libraries, Packages = Packages };

		// 7cec85d7bea7798e signs the core library, b03f5f7f11d50a3a the rest of the runtime and the System.* packages built
		// with it; the runtime's assemblies carry no metadata that says they ship with it (checked 2026-12-19).
		static bool IsRuntimeKey(byte[]? token) =>
			token is { Length: 8 } && Convert.ToHexStringLower(token) is "7cec85d7bea7798e" or "b03f5f7f11d50a3a";
	}

	/// <summary>
	/// This scope with <paramref name="types"/> denied (.NET interop §1, <i>Taking a type away</i>): never granted, whatever
	/// grants them, before or after, the safe core included, and neither are the types nested in them.
	/// </summary>
	/// <exception cref="ArgumentException">A type is one of C#'s keyword types, which a script cannot do without, or is not one a host grants (<see cref="With"/>).</exception>
	public TypeScope WithDenied(IEnumerable<Type> types)
	{
		var more = new HashSet<Type>(denied);
		foreach (var type in types)
		{
			if (IsKeyword(Grantable(type, nameof(types), "Deny")))
				throw new ArgumentException($"'{type}' is one of C#'s keyword types, which every script has: it cannot be denied.", nameof(types));
			more.Add(type);
		}

		return more.Count == denied.Count ? this : new TypeScope(all, environments, more.ToFrozenSet(), grantedNamespaces) { AllowsInterpret = AllowsInterpret, RegexTimeout = RegexTimeout, AllowsEverything = AllowsEverything, SeesOwnLibrariesOnly = SeesOwnLibrariesOnly, LibraryLookup = LibraryLookup, Libraries = Libraries, Packages = Packages };
	}

	/// <summary><paramref name="type"/>, when a host can grant or deny it: not a constructed generic, a generic parameter, a pointer, a by-ref or an array.</summary>
	static Type Grantable(Type type, string parameter, string verb)
	{
		ArgumentNullException.ThrowIfNull(type, parameter);
		if (type.IsConstructedGenericType || type.IsGenericParameter || type.IsPointer || type.IsByRef || type.IsArray)
			throw new ArgumentException($"{verb} '{type}' by its definition or element type: a generic type as typeof(List<>), an array by its element type.", parameter);
		return type;
	}

	/// <summary>Whether <paramref name="type"/> is one of C#'s keyword types, which every script has.</summary>
	static bool IsKeyword(Type type) => type.IsPrimitive || type == typeof(string) || type == typeof(object) || type == typeof(decimal);

	/// <summary>Whether the host denied <paramref name="type"/>, or a type it is nested in.</summary>
	bool IsDenied(Type type)
	{
		for (var t = type; t is not null; t = t.DeclaringType is { } outer && outer.IsGenericType ? outer.GetGenericTypeDefinition() : t.DeclaringType)
			if (denied.Contains(t))
				return true;
		return false;
	}

	/// <summary>Whether the host granted namespace <paramref name="ns"/> as a namespace (<see cref="WithNamespace"/>), which a script's <c>use</c> of it needs.</summary>
	public bool IsNamespaceGranted(string ns) => grantedNamespaces.Contains(ns);

	/// <summary>The namespaces granted as such (<see cref="IsNamespaceGranted"/>).</summary>
	internal IReadOnlyCollection<string> GrantedNamespaces => grantedNamespaces;

	/// <summary>This scope with <paramref name="names"/> granted as namespaces, whose types are granted already: for a built program, which has both written down.</summary>
	internal TypeScope WithNamespacesGranted(IEnumerable<string?> names) =>
		new(all, environments, denied, [.. grantedNamespaces, .. names.OfType<string>()]) { AllowsInterpret = AllowsInterpret, RegexTimeout = RegexTimeout, AllowsEverything = AllowsEverything, SeesOwnLibrariesOnly = SeesOwnLibrariesOnly, LibraryLookup = LibraryLookup, Libraries = Libraries, Packages = Packages };

	/// <summary>Whether <paramref name="ns"/> is a namespace a script may name in a <c>use</c> as everything is allowed. Its types are loaded then, for <see cref="WithNamespace"/>.</summary>
	public bool AllowsNamespace(string ns) => AllowsEverything && LoadableTypes.LoadNamespace(ns);

	/// <summary>Whether a script may write a full name that starts with <paramref name="root"/>, as everything is allowed and a namespace starts so: <c>Acme</c> for <c>Acme.Tools</c>.</summary>
	public bool AllowsNamespacesUnder(string root) => AllowsEverything && LoadableTypes.HasNamespacesUnder(root);

	/// <summary>Whether a script may use the members of <paramref name="type"/>.</summary>
	public bool IsGranted(Type type)
	{
		if (IsKeyword(type))
			return true;
		if (type.IsArray)
			return IsGranted(type.GetElementType()!);
		if (type.IsPointer || type.IsByRef || type.IsGenericParameter)
			return false;
		if (type.IsConstructedGenericType)
		{
			if (!IsGranted(type.GetGenericTypeDefinition()))
				return false;
			foreach (var argument in type.GenericTypeArguments)
				if (!IsGranted(argument) && !IsLanguageTask(argument))
					return false;
			return true;
		}

		// Visible: a script cannot name another type, nor can compiled code.
		if (granted.Contains(type) || AllowsEverything && type.IsVisible && !IsDenied(type))
			return true;
		return type.DeclaringType is { } outer && !denied.Contains(type) && IsGranted(outer.IsGenericType ? outer.GetGenericTypeDefinition() : outer);
	}

	/// <summary>
	/// Whether <paramref name="type"/> is <c>Task</c>, or <c>Task of T</c> of a granted T: what a call of an <c>async</c> procedure or
	/// lambda gives (.NET interop §3, slice 5b), so a delegate of one (<c>Func of (int, Task of int)</c>) can be called without a
	/// grant. Only as a type argument: the members of <c>Task</c> itself (<c>Task.Run</c>, <c>ContinueWith</c>) start work on
	/// other threads, which only the host may allow, and <c>await</c> needs none of them.
	/// </summary>
	bool IsLanguageTask(Type type) =>
		type == typeof(Task) || type.IsConstructedGenericType && type.GetGenericTypeDefinition() == typeof(Task<>) && IsGranted(type.GenericTypeArguments[0]);

	/// <summary>
	/// What to grant for a script to use <paramref name="type"/>: the first part of it that is not
	/// granted (the type, a generic's definition or one of its type arguments, an array's element type);
	/// <see langword="null"/> when it is granted, is nothing a host grants (a generic parameter), or the
	/// host denied it, and so knows.
	/// </summary>
	public Type? MissingGrant(Type type)
	{
		if (IsGranted(type) || type.IsGenericParameter || IsDenied(type))
			return null;
		if (type.HasElementType)
			return MissingGrant(type.GetElementType()!);
		if (!type.IsConstructedGenericType)
			return type;
		if (MissingGrant(type.GetGenericTypeDefinition()) is { } definition)
			return definition;
		foreach (var argument in type.GenericTypeArguments)
			if (MissingGrant(argument) is { } missing)
				return missing;
		return null;
	}

	/// <summary>
	/// The granted types called <paramref name="name"/> with <paramref name="arity"/> type parameters: none, one, or several (an
	/// ambiguity). When everything is allowed and no grant gives one, .NET's own of that name.
	/// </summary>
	public ReadOnlySpan<Type> Find(string name, int arity)
	{
		var metadataName = arity == 0 ? name : $"{name}`{arity}";
		if (byName.TryGetValue(metadataName, out var types))
			return types;
		// What a host granted comes before .NET's own here too: the type its nested type is in. Not before a namespace of the
		// name, which is what it means without everything allowed ('Acme.Acme.Mode').
		if (AllowsEverything && arity == 0 && !IsNamespace(name) && FindOuter(name) is { Length: > 0 } outer)
			return outer;
		return AllowsEverything ? Array.FindAll(LoadableTypes.FindByName(metadataName), t => !IsDenied(t)) : [];
	}

	/// <summary>The granted type <paramref name="name"/> in namespace <paramref name="ns"/>, with <paramref name="arity"/> type parameters.</summary>
	public Type? FindQualified(string ns, string name, int arity)
	{
		var metadataName = arity == 0 ? name : $"{name}`{arity}";
		if (byFullName.TryGetValue($"{ns}.{metadataName}", out var type))
			return type;
		return AllowsEverything && LoadableTypes.Find(ns, metadataName, this) is { } found && !IsDenied(found) ? found : null;
	}

	/// <summary>
	/// The types that share the full name of <paramref name="type"/>, or of the type it is nested in, with that one among them: those
	/// granted, and those of the <see cref="Libraries"/> when it is one of theirs. None when it is the only one.
	/// </summary>
	public Type[] Namesakes(Type type)
	{
		while (type.DeclaringType is { } outer)
			type = outer;
		if (type.FullName is not { } name)
			return [];
		if (namesakes.TryGetValue(name, out var types))
			return types;
		if (!IsFromLibrary(type))
			return [];
		// One that a library only forwards to another is that one's.
		types = [.. Libraries.Select(library => library.GetType(name)).OfType<Type>().Where(t => t.IsPublic && !IsDenied(t)).Distinct()];
		return types.Length > 1 ? types : [];
	}

	/// <summary>The types that are not granted, but that a type granted on its own is nested in: names on the way to it (.NET interop §1, <i>Granting a type</i>).</summary>
	public IReadOnlyCollection<Type> Outers => outers;

	/// <summary>The <see cref="Outers"/> called <paramref name="name"/> that are not nested themselves: none, one, or several (an ambiguity).</summary>
	public ReadOnlySpan<Type> FindOuter(string name) =>
		outers.Length == 0 ? [] : Array.FindAll(outers, t => !t.IsNested && t.Name == name);

	/// <summary>The one of the <see cref="Outers"/> called <paramref name="name"/> in namespace <paramref name="ns"/>.</summary>
	public Type? FindOuter(string ns, string name) =>
		outers.Length == 0 ? null : Array.Find(outers, t => !t.IsNested && t.Name == name && t.Namespace == ns);

	/// <summary>
	/// A granted type called <paramref name="name"/> that is nested in another, which its simple name alone does not reach, for
	/// a diagnostic that says how to write it. The first by full name; none nested in a generic type. Only for errors: it goes through every granted type.
	/// </summary>
	public Type? FindNestedNamed(string name)
	{
		Type? found = null;
		foreach (var type in granted)
		{
			var nested = type.IsNested && type.Name == name ? type : type.GetNestedType(name, BindingFlags.Public);
			if (nested is { IsVisible: true, IsGenericType: false } && IsGranted(nested) && (found is null || string.CompareOrdinal(nested.FullName, found.FullName) < 0))
				found = nested;
		}

		return found;
	}
	/// <summary>Whether <paramref name="name"/> is a namespace that holds a granted type, or one of its parents.</summary>
	public bool IsNamespace(string name) => namespaces.Contains(name);

	FrozenDictionary<string, MethodInfo[]>? extensions;

	/// <summary>
	/// The extension methods called <paramref name="name"/> of every granted static class, in one
	/// flat scope as the types are (.NET interop §2, <i>Extension methods</i>). Found once per scope,
	/// on first use.
	/// </summary>
	public ReadOnlySpan<MethodInfo> FindExtensions(string name) => Extensions.TryGetValue(name, out var methods) ? methods : [];

	/// <summary>The extension methods a value of <paramref name="receiver"/> may be given, by name, for completion; whether one can be called with it is overload resolution's to say.</summary>
	public IEnumerable<(string Name, MethodInfo[] Methods)> ExtensionsFor(Type receiver)
	{
		foreach (var (name, all) in Extensions)
			if (Array.FindAll(all, m => MayReceive(receiver, m.GetParameters()[0].ParameterType)) is { Length: > 0 } methods)
				yield return (name, methods);
	}

	/// <summary>Whether a value of <paramref name="receiver"/> may be given for the <c>this</c> parameter of an extension method, <paramref name="parameter"/>, before any type argument is known.</summary>
	internal static bool MayReceive(Type receiver, Type parameter)
	{
		if (!parameter.ContainsGenericParameters)
			return parameter.IsAssignableFrom(receiver);
		if (parameter.IsGenericParameter)
			return true;
		if (parameter.IsArray)
			return receiver.IsArray && receiver.GetArrayRank() == parameter.GetArrayRank();
		if (!parameter.IsGenericType)
			return true;
		// Some construction of the parameter's generic type among the receiver's type, its bases and its interfaces.
		var definition = parameter.GetGenericTypeDefinition();
		for (var type = receiver; type is not null; type = type.BaseType)
			if (type.IsGenericType && type.GetGenericTypeDefinition() == definition)
				return true;
		foreach (var face in receiver.GetInterfaces())
			if (face.IsGenericType && face.GetGenericTypeDefinition() == definition)
				return true;
		return false;
	}

	/// <summary>
	/// What a <c>use</c> could ask for in namespace <paramref name="ns"/>, granted or not, for completion: the names of its types,
	/// without what the host denied, and of the namespaces right below it. An empty <paramref name="ns"/> is above them all.
	/// </summary>
	public (IReadOnlyCollection<string> Types, IReadOnlyCollection<string> Namespaces) Usable(string ns)
	{
		var (types, below) = LoadableTypes.NamesIn(ns);
		types.ExceptWith(denied.Where(t => !t.IsNested && t.Namespace == ns).Select(t => t.Name.IndexOf('`') is var tick and > 0 ? t.Name[..tick] : t.Name));
		return (types, below);
	}

	FrozenDictionary<string, MethodInfo[]> Extensions
	{
		get
		{
			var all = Volatile.Read(ref extensions);
			if (all is null)
			{
				// Two threads may both build it; they build the same thing, and the later one wins.
				all = granted.Where(t => t is { IsAbstract: true, IsSealed: true, IsGenericType: false, IsNested: false } && t.IsDefined(typeof(ExtensionAttribute), false))
					.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
					.Where(m => m.IsDefined(typeof(ExtensionAttribute), false) && m.GetParameters().Length > 0)
					.GroupBy(m => m.Name, StringComparer.Ordinal)
					.ToFrozenDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
				Volatile.Write(ref extensions, all);
			}

			return all;
		}
	}

	/// <summary>
	/// A public type called <paramref name="name"/> that is loaded but not granted, for a diagnostic
	/// that says so rather than "unknown". Only for errors: it searches every loaded assembly.
	/// </summary>
	public static Type? FindNotGranted(string name, int arity)
	{
		var metadataName = arity == 0 ? name : $"{name}`{arity}";
		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			if (assembly.IsDynamic)
				continue;
			foreach (var type in AssemblyTypes.Find(assembly, metadataName))
				if (type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
					return type;
		}

		return null;
	}

	/// <summary>
	/// Whether a loaded assembly has a public type in namespace <paramref name="ns"/>, exactly; with <paramref name="grantable"/>,
	/// one <see cref="WithNamespace"/> finds without being told the assembly, which a collectible one is not.
	/// </summary>
	public static bool IsLoadedNamespace(string ns, bool grantable = false)
	{
		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			if (assembly.IsDynamic || grantable && assembly.IsCollectible)
				continue;
			if (AssemblyTypes.Find(assembly, ns: ns).Any())
				return true;
		}

		return false;
	}

	/// <summary>The loaded public type <paramref name="fullName"/> (with <paramref name="arity"/> type parameters), granted or not, that <paramref name="scope"/> sees (<see cref="SeesOwnLibrariesOnly"/>); null for any.</summary>
	public static Type? FindLoaded(string fullName, int arity, TypeScope? scope = null)
	{
		var metadataName = arity == 0 ? fullName : $"{fullName}`{arity}";
		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
			if (!assembly.IsDynamic && Get(assembly) is { IsPublic: true } type && scope?.Sees(assembly) != false)
				return type;
		return null;

		// One that can't be loaded is passed over, as AssemblyTypes does. GetType throws for it where its assembly's context fails to load
		// what it needs, as one does that is being unloaded, a plug-in's or a program's, whose assemblies are listed until they are collected (#41).
		Type? Get(Assembly assembly)
		{
			try
			{
				return assembly.GetType(metadataName);
			}
			catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException)
			{
				return null;
			}
		}
	}

	/// <summary><c>Action</c> with <paramref name="parameters"/> type parameters, 1 to 16.</summary>
	public static Type GenericAction(int parameters) => typeof(Action).Assembly.GetType("System.Action`" + parameters, throwOnError: true)!;

	/// <summary><c>Func</c> with <paramref name="parameters"/> parameters and a result, 0 to 16 parameters.</summary>
	public static Type GenericFunc(int parameters) => typeof(Action).Assembly.GetType("System.Func`" + (parameters + 1), throwOnError: true)!;

	static IEnumerable<Type> SafeCoreTypes()
	{
		Type[] types =
		[
			// C#'s keyword types and the numeric model's named types.
			typeof(bool), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long),
			typeof(ulong), typeof(nint), typeof(nuint), typeof(char), typeof(float), typeof(double), typeof(decimal), typeof(string),
			typeof(object), typeof(Half), typeof(Int128), typeof(UInt128), typeof(BigInteger), typeof(Complex),

			// What 'int?' means, so that 'Nullable of int' is the same type by its own name.
			typeof(Nullable<>),

			// Arithmetic, conversions and text.
			typeof(Math), typeof(MathF), typeof(MidpointRounding), typeof(Convert), typeof(BitConverter),
			typeof(StringBuilder), typeof(Encoding), typeof(Rune), typeof(StringComparer), typeof(StringComparison),
			typeof(StringSplitOptions),

			// Dates, times and identifiers.
			typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan), typeof(DayOfWeek),
			typeof(DateTimeKind), typeof(Guid),

			// Arrays, tuples, LINQ and the interfaces collections are seen through.
			typeof(Array), typeof(Enumerable), typeof(IGrouping<,>), typeof(ILookup<,>), typeof(Lookup<,>), typeof(IOrderedEnumerable<>), typeof(ValueTuple), typeof(ValueTuple<>), typeof(ValueTuple<,>), typeof(ValueTuple<,,>),
			typeof(ValueTuple<,,,>), typeof(ValueTuple<,,,,>), typeof(ValueTuple<,,,,,>), typeof(ValueTuple<,,,,,,>), typeof(ValueTuple<,,,,,,,>),
			typeof(IEnumerable), typeof(IEnumerator), typeof(ICollection), typeof(IList), typeof(IDictionary),
			typeof(IComparable), typeof(IComparable<>), typeof(IEquatable<>), typeof(IFormattable),

			// What 'Dictionary of (K, V) default v' makes (language design §4, Stems).
			typeof(Runtime.DefaultDictionary<,>),

			// The delegates lambdas are made into (.NET interop §2, Lambdas and delegates); Action and Func of every arity below.
			typeof(Action), typeof(Predicate<>), typeof(Comparison<>), typeof(Converter<,>),

			// The exceptions a script catches and raises most (language design §7, Errors): Reqq's own, and what
			// .NET's core throws. A host's areas (files, the network) bring theirs with its grants.
			typeof(Exception), typeof(Runtime.ReqqException), typeof(ArgumentException), typeof(ArgumentNullException),
			typeof(ArgumentOutOfRangeException), typeof(ArithmeticException), typeof(DivideByZeroException), typeof(OverflowException),
			typeof(FormatException), typeof(InvalidCastException), typeof(InvalidOperationException), typeof(NotSupportedException),
			typeof(NotImplementedException), typeof(NullReferenceException), typeof(IndexOutOfRangeException),
			typeof(ObjectDisposedException), typeof(TimeoutException), typeof(AggregateException), typeof(OperationCanceledException),

			// Collections, listed rather than taken by namespace: the namespace also has public plumbing nobody would grant
			// (NonRandomizedStringEqualityComparer, ObjectEqualityComparer, TreeSet), a new .NET would widen the sandbox
			// unseen, and reflecting all of CoreLib's exported types to find these cost 10 ms of every cold start.
			typeof(List<>), typeof(Dictionary<,>), typeof(HashSet<>), typeof(Queue<>), typeof(Stack<>), typeof(LinkedList<>),
			typeof(LinkedListNode<>), typeof(PriorityQueue<,>), typeof(SortedDictionary<,>), typeof(SortedList<,>),
			typeof(SortedSet<>), typeof(OrderedDictionary<,>), typeof(KeyValuePair), typeof(KeyValuePair<,>),
			typeof(CollectionExtensions), typeof(KeyNotFoundException), typeof(Comparer<>), typeof(EqualityComparer<>),
			typeof(ReferenceEqualityComparer), typeof(IEnumerable<>), typeof(IEnumerator<>), typeof(ICollection<>), typeof(IList<>),
			typeof(IDictionary<,>), typeof(ISet<>), typeof(IReadOnlyCollection<>), typeof(IReadOnlyList<>),
			typeof(IReadOnlyDictionary<,>), typeof(IReadOnlySet<>), typeof(IComparer<>), typeof(IEqualityComparer<>),
			typeof(IAlternateEqualityComparer<,>), typeof(IAsyncEnumerable<>), typeof(IAsyncEnumerator<>),

			// Regular expressions, without what only a regex compiler or source generator uses (RegexRunner,
			// RegexRunnerFactory, RegexCompilationInfo, GeneratedRegexAttribute).
			typeof(Regex), typeof(RegexOptions), typeof(Match), typeof(MatchCollection), typeof(Group), typeof(GroupCollection),
			typeof(Capture), typeof(CaptureCollection), typeof(MatchEvaluator), typeof(ValueMatch),
			typeof(RegexMatchTimeoutException), typeof(RegexParseException), typeof(RegexParseError),
		];

		return types
			.Concat(Enumerable.Range(1, 16).Select(GenericAction))
			.Concat(Enumerable.Range(0, 17).Select(GenericFunc));
	}
}
