using System.Collections;
using System.Collections.Frozen;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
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

	readonly FrozenSet<Type> granted;
	readonly FrozenDictionary<string, Type[]> byName;
	readonly FrozenDictionary<string, Type> byFullName;
	readonly FrozenSet<string> namespaces;
	readonly FrozenDictionary<string, (Delegate Handler, Type Type)> environments;

	TypeScope(IEnumerable<Type> types, FrozenDictionary<string, (Delegate Handler, Type Type)>? environments = null)
	{
		this.environments = environments ?? FrozenDictionary<string, (Delegate Handler, Type Type)>.Empty;
		granted = types.ToFrozenSet();
		byName = granted.Where(t => !t.IsNested)
			.GroupBy(t => t.Name, StringComparer.Ordinal)
			.ToFrozenDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
		byFullName = granted.Where(t => !t.IsNested && t.FullName is not null)
			.ToFrozenDictionary(t => t.FullName!, StringComparer.Ordinal);
		var names = new HashSet<string>(StringComparer.Ordinal);
		foreach (var type in granted)
		{
			for (var ns = type.Namespace; !string.IsNullOrEmpty(ns); ns = ns.LastIndexOf('.') is var dot and > 0 ? ns[..dot] : null)
				if (!names.Add(ns))
					break;
		}

		namespaces = names.ToFrozenSet(StringComparer.Ordinal);
	}

	/// <summary>A copy of <paramref name="from"/> with other environments: its types are the same, so nothing about them is worked out again.</summary>
	TypeScope(TypeScope from, FrozenDictionary<string, (Delegate Handler, Type Type)> environments)
	{
		granted = from.granted;
		byName = from.byName;
		byFullName = from.byFullName;
		namespaces = from.namespaces;
		extensions = Volatile.Read(ref from.extensions);
		this.environments = environments;
		AllowsInterpret = from.AllowsInterpret;
	}

	/// <summary>Whether a script may <c>interpret</c> code (language design §9): it may unless its host says otherwise.</summary>
	public bool AllowsInterpret { get; private init; } = true;

	/// <summary>This scope with <c>interpret</c> allowed or not.</summary>
	public TypeScope WithInterpret(bool allow) =>
		allow == AllowsInterpret ? this : new TypeScope(this, environments) { AllowsInterpret = allow };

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

	/// <summary>The types granted by name: the non-generic types and generic type definitions, nested ones not listed.</summary>
	public IReadOnlyCollection<Type> Granted => granted;

	/// <summary>This scope with <paramref name="types"/> granted as well.</summary>
	/// <exception cref="ArgumentException">A type is a constructed generic type, an open generic parameter, a pointer, a by-ref or an array: grant its definition or element type.</exception>
	public TypeScope With(IEnumerable<Type> types)
	{
		var all = new HashSet<Type>(granted);
		foreach (var type in types)
		{
			ArgumentNullException.ThrowIfNull(type, nameof(types));
			if (type.IsConstructedGenericType || type.IsGenericParameter || type.IsPointer || type.IsByRef || type.IsArray)
				throw new ArgumentException($"Grant '{type}' by its definition or element type: a generic type as typeof(List<>), an array by its element type.", nameof(types));
			all.Add(type);
		}

		return all.Count == granted.Count ? this : new TypeScope(all, environments) { AllowsInterpret = AllowsInterpret };
	}

	/// <summary>Whether a script may use the members of <paramref name="type"/>.</summary>
	public bool IsGranted(Type type)
	{
		if (type.IsPrimitive || type == typeof(string) || type == typeof(object) || type == typeof(decimal))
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

		if (granted.Contains(type))
			return true;
		return type.DeclaringType is { } outer && IsGranted(outer.IsGenericType ? outer.GetGenericTypeDefinition() : outer);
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
	/// <see langword="null"/> when it is granted, or is nothing a host grants (a generic parameter).
	/// </summary>
	public Type? MissingGrant(Type type)
	{
		if (IsGranted(type) || type.IsGenericParameter)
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

	/// <summary>The granted types called <paramref name="name"/> with <paramref name="arity"/> type parameters: none, one, or several (an ambiguity).</summary>
	public ReadOnlySpan<Type> Find(string name, int arity) =>
		byName.TryGetValue(arity == 0 ? name : $"{name}`{arity}", out var types) ? types : [];

	/// <summary>The granted type <paramref name="name"/> in namespace <paramref name="ns"/>, with <paramref name="arity"/> type parameters.</summary>
	public Type? FindQualified(string ns, string name, int arity) =>
		byFullName.GetValueOrDefault(arity == 0 ? $"{ns}.{name}" : $"{ns}.{name}`{arity}");

	/// <summary>Whether <paramref name="name"/> is a namespace that holds a granted type, or one of its parents.</summary>
	public bool IsNamespace(string name) => namespaces.Contains(name);

	FrozenDictionary<string, MethodInfo[]>? extensions;

	/// <summary>
	/// The extension methods called <paramref name="name"/> of every granted static class, in one
	/// flat scope as the types are (.NET interop §2, <i>Extension methods</i>). Found once per scope,
	/// on first use.
	/// </summary>
	public ReadOnlySpan<MethodInfo> FindExtensions(string name)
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

		return all.TryGetValue(name, out var methods) ? methods : [];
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
			Type[] types;
			try
			{
				types = assembly.GetExportedTypes();
			}
			catch (Exception e) when (e is NotSupportedException or ReflectionTypeLoadException or FileNotFoundException)
			{
				continue;
			}

			foreach (var type in types)
				if (!type.IsNested && type.Name == metadataName && type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
					return type;
		}

		return null;
	}

	/// <summary>The loaded public type <paramref name="fullName"/> (with <paramref name="arity"/> type parameters), granted or not. Only for errors, as <see cref="FindNotGranted"/>.</summary>
	public static Type? FindLoaded(string fullName, int arity)
	{
		var metadataName = arity == 0 ? fullName : $"{fullName}`{arity}";
		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
			if (!assembly.IsDynamic && assembly.GetType(metadataName) is { IsPublic: true } type)
				return type;
		return null;
	}

	/// <summary><c>Action</c> with <paramref name="parameters"/> type parameters, 1 to 16.</summary>
	internal static Type GenericAction(int parameters) => typeof(Action).Assembly.GetType("System.Action`" + parameters, throwOnError: true)!;

	/// <summary><c>Func</c> with <paramref name="parameters"/> parameters and a result, 0 to 16 parameters.</summary>
	internal static Type GenericFunc(int parameters) => typeof(Action).Assembly.GetType("System.Func`" + (parameters + 1), throwOnError: true)!;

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
