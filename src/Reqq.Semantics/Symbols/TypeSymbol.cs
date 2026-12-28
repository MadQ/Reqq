using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Reqq.Semantics.Symbols;

/// <summary>What sort of type a <see cref="TypeSymbol"/> is.</summary>
public enum TypeKind : byte
{
	/// <summary>A .NET type: <see cref="TypeSymbol.ClrType"/>.</summary>
	Clr,

	/// <summary><c>dynamic</c>: any value, with operations resolved on its run-time type.</summary>
	Dynamic,

	/// <summary>The type of the <c>null</c> literal, which converts to any type that can be null.</summary>
	Null,

	/// <summary>No value: what a procedure without a <c>return value</c> returns.</summary>
	Void,

	/// <summary>A type that could not be worked out; a diagnostic said why. Converts to and from anything, so one error is reported once.</summary>
	Error,
}

/// <summary>
/// A type, as the binder sees it. A .NET type is a <see cref="TypeSymbol"/> of kind
/// <see cref="TypeKind.Clr"/>, one instance per <see cref="Type"/>, so types compare by reference;
/// the one exception is a type that says more than its .NET type does, made each time: a tuple type
/// that names its elements or has a <c>dynamic</c> one (<see cref="Tuple"/>), and a type made of such
/// a type or of <c>dynamic</c>, <c>List of (x as int, y as int)</c> (<see cref="Constructed"/>). It is
/// the same type as the one of its .NET type, and <c>==</c> says so (language design §4: names never
/// change what a type is); <see cref="Exactly"/> tells them apart.
/// </summary>
public sealed class TypeSymbol
{
	static readonly ConcurrentDictionary<Type, TypeSymbol> clrTypes = new();
	static readonly ConcurrentDictionary<Type, bool> referenceHolders = new();
	static readonly System.Reflection.MethodInfo IsReferenceOrContainsReferences =
		typeof(System.Runtime.CompilerServices.RuntimeHelpers).GetMethod(nameof(System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences))!;

	/// <summary>A type that could not be worked out.</summary>
	public static readonly TypeSymbol Error = new(TypeKind.Error, typeof(object), "?");

	/// <summary>No value.</summary>
	public static readonly TypeSymbol Void = new(TypeKind.Void, typeof(void), "void");

	/// <summary><c>dynamic</c>.</summary>
	public static readonly TypeSymbol Dynamic = new(TypeKind.Dynamic, typeof(object), "dynamic");

	/// <summary>The type of <c>null</c>.</summary>
	public static readonly TypeSymbol Null = new(TypeKind.Null, typeof(object), "null");

	/// <summary>
	/// What a lambda is before something gives it a delegate type: an argument or a value on its way
	/// to a conversion, which binds it (.NET interop §2, <i>Lambdas and delegates</i>). Of the error
	/// kind, so nothing else goes on with it; the binder never leaves one in a bound tree.
	/// </summary>
	public static readonly TypeSymbol Lambda = new(TypeKind.Error, typeof(object), "lambda");

	/// <summary>
	/// The type of an array literal that has none of its own (<c>[]</c>, <c>[1, "a"]</c>) on its way to
	/// a conversion, which gives it the declared one (language design §4). Of the error kind, as
	/// <see cref="Lambda"/> is; the binder never leaves one in a bound tree.
	/// </summary>
	public static readonly TypeSymbol UntypedCollection = new(TypeKind.Error, typeof(object), "an array literal");

	/// <summary>A dictionary literal's entry, <c>key: value</c>, before the literal's type says what it becomes.</summary>
	public static readonly TypeSymbol UntypedEntry = new(TypeKind.Error, typeof(object), "a dictionary entry");

	/// <summary>An enum member named without its enum (.NET interop §2, <i>Enums</i>), before its place says which enum. Of the error kind, as <see cref="Lambda"/> is.</summary>
	public static readonly TypeSymbol UntypedMember = new(TypeKind.Error, typeof(object), "an enum member's name");

	/// <summary>A <c>select</c> whose values have no common type, on its way to a conversion, which gives each the declared one (language design §7). Of the error kind, as <see cref="Lambda"/> is.</summary>
	public static readonly TypeSymbol UntypedSelect = new(TypeKind.Error, typeof(object), "a 'select'");

	/// <summary>As <see cref="UntypedSelect"/>, of an <c>if</c> that is a value.</summary>
	public static readonly TypeSymbol UntypedIf = new(TypeKind.Error, typeof(object), "an 'if'");

	/// <summary><c>bool</c>.</summary>
	public static readonly TypeSymbol Bool = From(typeof(bool));

	/// <summary><c>int</c>.</summary>
	public static readonly TypeSymbol Int = From(typeof(int));

	/// <summary><c>string</c>.</summary>
	public static readonly TypeSymbol String = From(typeof(string));

	/// <summary><c>object</c>.</summary>
	public static readonly TypeSymbol Object = From(typeof(object));

	/// <summary>
	/// Whether a value of <paramref name="type"/> can keep an object reachable: a reference, or a struct
	/// with one in it, as .NET itself answers it. A hidden variable that cannot is not worth clearing
	/// (language design §11): an <c>int</c> or <c>double</c> loop limit cannot, a <c>BigInteger</c> one
	/// can. A pointer, a function pointer, or a <c>ref</c> local's type, is never cleared: it is not a
	/// value to clear, and .NET's answer cannot be asked for it.
	/// </summary>
	public static bool HoldsReference(Type type) =>
		!type.IsByRef && !type.IsPointer && !type.IsFunctionPointer
			&& referenceHolders.GetOrAdd(type, static t => (bool)IsReferenceOrContainsReferences.MakeGenericMethod(t).Invoke(null, null)!);

	TypeSymbol(TypeKind kind, Type clrType, string name)
	{
		Kind = kind;
		ClrType = clrType;
		Name = name;
		Numeric = kind == TypeKind.Clr ? NumericKinds.Of(clrType) : NumericKind.None;
	}

	TypeSymbol(Type tuple, ImmutableArray<TypeSymbol> elements, ImmutableArray<string?> names, string name)
		: this(TypeKind.Clr, tuple, name)
	{
		this.elements = elements;
		ElementNames = names;
		details = $"({string.Join(',', elements.Select((e, i) => $"{(names.IsDefault ? null : names[i])}:{e.Details}"))})";
	}

	TypeSymbol(Type constructed, ImmutableArray<TypeSymbol> arguments, string name)
		: this(TypeKind.Clr, constructed, name)
	{
		this.arguments = arguments;
		details = $"<{string.Join(',', arguments.Select(a => a.Details))}>";
	}

	/// <summary>The elements of a tuple type made by <see cref="Tuple"/>; default for any other type.</summary>
	readonly ImmutableArray<TypeSymbol> elements;

	/// <summary>The type arguments of a type made by <see cref="Constructed"/>, one of which has details; default for any other type.</summary>
	readonly ImmutableArray<TypeSymbol> arguments;

	/// <summary>
	/// What the type says that its .NET type does not, spelled so that two symbols of one .NET type say
	/// the same exactly when these are equal; <see langword="null"/> when it says nothing more.
	/// </summary>
	readonly string? details;

	string? Details => Kind == TypeKind.Dynamic ? "dynamic" : details;

	/// <summary>
	/// Whether it says something its .NET type does not (language design §4): it is <c>dynamic</c>, a
	/// tuple type that names an element, or a type made of such a type, <c>List of (x as int, y as int)</c>.
	/// </summary>
	public bool HasDetails => Details is not null;

	/// <summary>
	/// The type as a .NET field, parameter or element holds it: itself, or <see cref="Object"/> for
	/// <c>dynamic</c>, whose own storage is a <see cref="ReqqValue"/>.
	/// </summary>
	public TypeSymbol Held => Kind == TypeKind.Dynamic ? Object : this;

	/// <summary>
	/// For a tuple type that names its elements, <c>(x as int, y as int)</c>, each element's name, or
	/// <see langword="null"/> for one without; default for any other type.
	/// </summary>
	public ImmutableArray<string?> ElementNames { get; }

	/// <summary>Whether it is a tuple type, <c>(int, string)</c>, of two or more elements.</summary>
	public bool IsTuple => Kind == TypeKind.Clr && Tuples.IsTuple(ClrType);

	/// <summary>
	/// For a tuple type, the types of its elements, the rest's included: <c>dynamic</c> for a
	/// <c>dynamic</c> one, whose .NET type is <see cref="object"/>, and a tuple type that names its
	/// elements for one that does. Default for any other type.
	/// </summary>
	public ImmutableArray<TypeSymbol> TupleElements =>
		!elements.IsDefault ? elements : IsTuple ? [.. Tuples.ElementTypes(ClrType).Select(From)] : default;

	/// <summary>The name of element <paramref name="index"/> of a tuple type, if it has one.</summary>
	public string? ElementName(int index) => ElementNames.IsDefault ? null : ElementNames[index];

	/// <summary>
	/// The tuple type of <paramref name="elements"/>, two or more of them, named by
	/// <paramref name="names"/> (language design §4): the one symbol of its .NET type when no element
	/// has a name, a <c>dynamic</c> type or such a tuple type of its own, else a symbol of its own.
	/// </summary>
	public static TypeSymbol Tuple(IReadOnlyList<TypeSymbol> elements, IReadOnlyList<string?>? names = null)
	{
		var clr = Tuples.Make([.. elements.Select(e => e.ClrType)]);
		var named = names is not null && names.Any(n => n is not null);
		if (!named && !elements.Any(e => e.HasDetails))
			return From(clr);
		var name = $"({string.Join(", ", elements.Select((e, i) => named && names![i] is { } n ? $"{n} as {e.Name}" : e.Name))})";
		return new(clr, [.. elements], named ? [.. names!] : default, name);
	}

	/// <summary>
	/// <paramref name="type"/>, a constructed generic type, an array type or a <c>T?</c>, made of
	/// <paramref name="arguments"/>: its type arguments, its element type or its <c>T</c>. The one
	/// symbol of its .NET type when none of them has details, else a symbol that keeps them (language
	/// design §4), so what comes out of the type (an element, a member's value) has them too.
	/// </summary>
	public static TypeSymbol Constructed(Type type, IReadOnlyList<TypeSymbol> arguments)
	{
		if (!arguments.Any(a => a.HasDetails))
			return From(type);
		// 'ValueTuple of (dynamic, int)' is the tuple type '(dynamic, int)'; an eighth argument is a tuple of the elements left.
		if (Tuples.IsTuple(type))
			return Tuple(arguments.Count <= Tuples.MaxDirect ? arguments
				: [.. arguments.Take(Tuples.MaxDirect), .. arguments[Tuples.MaxDirect] is { IsTuple: true } rest ? rest.TupleElements : arguments[Tuples.MaxDirect].Arguments]);
		return new(type, [.. arguments], NameOf(type, [.. arguments.Select(a => a.Name)]));
	}

	/// <summary>The array type of <paramref name="element"/> with <paramref name="rank"/> dimensions, one unless it says more.</summary>
	public static TypeSymbol ArrayOf(TypeSymbol element, int rank = 1) =>
		Constructed(rank == 1 ? element.ClrType.MakeArrayType() : element.ClrType.MakeArrayType(rank), [element]);

	/// <summary>
	/// What the type is made of: a generic type's type arguments (a long tuple type's rest as one, as
	/// .NET has it), an array type's element type, the <c>T</c> of <c>T?</c>; empty for any other type.
	/// </summary>
	public ImmutableArray<TypeSymbol> Arguments
	{
		get
		{
			if (!arguments.IsDefault)
				return arguments;
			if (Kind != TypeKind.Clr)
				return [];
			if (!elements.IsDefault)
				return elements.Length <= Tuples.MaxDirect ? elements : [.. elements[..Tuples.MaxDirect], RestOf(elements[Tuples.MaxDirect..])];
			return ClrType.IsArray ? [From(ClrType.GetElementType()!)] : [.. ClrType.GenericTypeArguments.Select(From)];

			// The rest of eight elements is a ValueTuple of one, which is no tuple type Reqq writes.
			TypeSymbol RestOf(ImmutableArray<TypeSymbol> rest) =>
				rest.Length > 1 ? Tuple(rest) : Constructed(ClrType.GenericTypeArguments[Tuples.MaxDirect], rest);
		}
	}

	/// <summary>
	/// The base type or interface <paramref name="type"/> of this type, with what this type's own type
	/// arguments say of its: <c>IEnumerable of (x as int, y as int)</c> for a list of those.
	/// </summary>
	public TypeSymbol As(Type type)
	{
		if (type == ClrType)
			return this;
		if (!HasDetails || Kind != TypeKind.Clr || !type.IsConstructedGenericType)
			return From(type);
		var own = Arguments;
		if (ClrType.IsArray)
			return type.GenericTypeArguments is [var element] && element == own[0].ClrType ? Constructed(type, own) : From(type);

		var definition = type.GetGenericTypeDefinition();
		var open = ClrType.GetGenericTypeDefinition();
		for (var b = open.BaseType; b is not null; b = b.BaseType)
			if (Match(b) is { } found)
				return found;
		if (type.IsInterface)
			foreach (var face in open.GetInterfaces())
				if (Match(face) is { } found)
					return found;
		return From(type);

		TypeSymbol? Match(Type candidate) =>
			candidate.IsGenericType && candidate.GetGenericTypeDefinition() == definition
				&& DeclaredTypes.Substitute(candidate, p => own[p.GenericParameterPosition]) is var made && made.ClrType == type
				? made : null;
	}

	/// <summary>
	/// Two symbols of one .NET type as one, where C# merges the types two places give for one thing: an
	/// element name both have stays and any other goes, and <c>dynamic</c> wins over <c>object</c>.
	/// </summary>
	public static TypeSymbol Merge(TypeSymbol a, TypeSymbol b)
	{
		if (a.Details == b.Details || a.Kind == TypeKind.Dynamic)
			return a;
		if (b.Kind == TypeKind.Dynamic)
			return b;
		if (a.IsTuple)
		{
			var (x, y) = (a.TupleElements, b.TupleElements);
			return Tuple([.. x.Select((e, i) => Merge(e, y[i]))], [.. x.Select((_, i) => a.ElementName(i) == b.ElementName(i) ? a.ElementName(i) : null)]);
		}

		var others = b.Arguments;
		return Constructed(a.ClrType, [.. a.Arguments.Select((e, i) => Merge(e, others[i]))]);
	}

	/// <summary>
	/// Compares types with their details, where <see cref="op_Equality"/> says two types that differ only
	/// in those are the same type: for what is remembered by type and depends on the names in it.
	/// </summary>
	public static IEqualityComparer<TypeSymbol> Exactly { get; } = EqualityComparer<TypeSymbol>.Create(
		static (x, y) => ReferenceEquals(x, y) || x is not null && x == y && x.details == y!.details,
		static x => x.GetHashCode());

	/// <summary>
	/// Whether two types are the same type: the same symbol, or two .NET types that are one, which
	/// only types with details (<see cref="HasDetails"/>) can be (language design §4).
	/// </summary>
	public static bool operator ==(TypeSymbol? left, TypeSymbol? right) =>
		ReferenceEquals(left, right)
		|| left is { Kind: TypeKind.Clr } && right is { Kind: TypeKind.Clr } && left.ClrType == right.ClrType;

	/// <summary>Whether two types are different types: see <see cref="op_Equality"/>.</summary>
	public static bool operator !=(TypeSymbol? left, TypeSymbol? right) => !(left == right);

	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is TypeSymbol other && this == other;

	/// <inheritdoc/>
	public override int GetHashCode() => Kind == TypeKind.Clr ? ClrType.GetHashCode() : RuntimeHelpers.GetHashCode(this);

	/// <summary>What sort of type it is.</summary>
	public TypeKind Kind { get; }

	/// <summary>The .NET type that holds its values: the type itself, or <see cref="object"/> for <c>dynamic</c>.</summary>
	public Type ClrType { get; }

	/// <summary>
	/// The .NET type compiled code holds a value of the type in, and a cell holds it in on both tiers
	/// (<see cref="VariableSymbol.CellType"/>): <see cref="ClrType"/>, <see cref="ReqqValue"/> for <c>dynamic</c>, <c>void</c>
	/// for no value. One place for both tiers, so the cells an interpreted run makes are the IL tier's own, which it takes over
	/// when the run moves (language design §11, <i>Tiering</i>).
	/// </summary>
	public Type StorageType => Kind switch
	{
		TypeKind.Dynamic => typeof(ReqqValue),
		TypeKind.Void => typeof(void),
		_ => ClrType,
	};

	/// <summary>The name as Reqq writes it: <c>int</c>, <c>string?</c>, <c>byte[]</c>, <c>BigInteger</c>.</summary>
	public string Name { get; }

	/// <summary>Which predefined numeric type it is, if any.</summary>
	public NumericKind Numeric { get; }

	/// <summary>Whether it is a predefined numeric type (<c>char</c> included).</summary>
	public bool IsNumeric => Numeric != NumericKind.None;

	/// <summary>Whether it is an integer type (<c>char</c> included).</summary>
	public bool IsIntegral => Numeric is >= NumericKind.SByte and <= NumericKind.UInt64;

	/// <summary>Whether it is <c>T?</c> for a value type <c>T</c>.</summary>
	public bool IsNullableValue => Kind == TypeKind.Clr && Nullable.GetUnderlyingType(ClrType) is not null;

	/// <summary>For <c>T?</c>, <c>T</c>; otherwise the type itself.</summary>
	public TypeSymbol WithoutNullable => IsNullableValue ? Arguments[0] : this;

	/// <summary>An array type's element type; <see langword="null"/> for any other type.</summary>
	public TypeSymbol? ElementType => Kind == TypeKind.Clr && ClrType.IsArray ? Arguments[0] : null;

	/// <summary>Whether it is a delegate type, which a lambda converts to and a call invokes: not <see cref="Delegate"/> or <see cref="MulticastDelegate"/> themselves.</summary>
	public bool IsDelegate => Kind == TypeKind.Clr && ClrType.IsSubclassOf(typeof(MulticastDelegate));

	/// <summary>Whether a value of the type can be null: a reference type, <c>T?</c>, <c>dynamic</c>.</summary>
	public bool CanBeNull => Kind != TypeKind.Clr || !ClrType.IsValueType || IsNullableValue;

	/// <summary>Whether it is <c>dynamic</c> or the error type, on which anything goes.</summary>
	public bool IsDynamicOrError => Kind is TypeKind.Dynamic or TypeKind.Error;

	/// <summary>The symbol for a .NET type.</summary>
	public static TypeSymbol From(Type type)
	{
		if (clrTypes.TryGetValue(type, out var symbol))
			return symbol;
		return clrTypes.GetOrAdd(type, static t => new TypeSymbol(TypeKind.Clr, t, NameOf(t)));
	}

	/// <summary><c>T?</c> for a value type; a reference type is already nullable and comes back as it is.</summary>
	public static TypeSymbol NullableOf(TypeSymbol type) =>
		type.Kind == TypeKind.Clr && type.ClrType.IsValueType && !type.IsNullableValue
			? Constructed(typeof(Nullable<>).MakeGenericType(type.ClrType), [type])
			: type;

	/// <summary>
	/// The types Reqq knows by a single name before .NET types are bound: C#'s keywords,
	/// <c>dynamic</c>, and the numeric types the numeric model names.
	/// </summary>
	public static TypeSymbol? FromKeyword(string name) => name switch
	{
		"bool" => Bool,
		"byte" => From(typeof(byte)),
		"sbyte" => From(typeof(sbyte)),
		"short" => From(typeof(short)),
		"ushort" => From(typeof(ushort)),
		"int" => Int,
		"uint" => From(typeof(uint)),
		"long" => From(typeof(long)),
		"ulong" => From(typeof(ulong)),
		"nint" => From(typeof(nint)),
		"nuint" => From(typeof(nuint)),
		"char" => From(typeof(char)),
		"float" => From(typeof(float)),
		"double" => From(typeof(double)),
		"decimal" => From(typeof(decimal)),
		"string" => String,
		"object" => Object,
		"dynamic" => Dynamic,
		"Half" => From(typeof(Half)),
		"Int128" => From(typeof(Int128)),
		"UInt128" => From(typeof(UInt128)),
		"BigInteger" => From(typeof(BigInteger)),
		"Complex" => From(typeof(Complex)),
		_ => null,
	};

	/// <inheritdoc/>
	public override string ToString() => Name;

	/// <summary>The name of <paramref name="type"/>, made of types with the names <paramref name="parts"/>, or those .NET's have.</summary>
	static string NameOf(Type type, string[]? parts = null)
	{
		if (Nullable.GetUnderlyingType(type) is { } underlying)
			return (parts?[0] ?? NameOf(underlying)) + "?";
		// As Reqq writes them (language design §4): array of byte, (int, string).
		if (type.IsSZArray)
			return "array of " + (parts?[0] ?? NameOf(type.GetElementType()!));
		if (type.IsArray)
			return $"array {type.GetArrayRank()}d of " + (parts?[0] ?? NameOf(type.GetElementType()!));
		if (Tuples.IsTuple(type))
			return $"({string.Join(", ", Tuples.ElementTypes(type).Select(t => NameOf(t)))})";
		if (type == typeof(nint))
			return "nint";
		if (type == typeof(nuint))
			return "nuint";
		if (ReqqText.NestedInGeneric(type) is { } nested)
			return ReqqText.Generic(nested, parts ?? [.. type.GenericTypeArguments.Select(t => NameOf(t))]);
		if (type.IsEnum)
			return type.Name;
		if (type.IsConstructedGenericType)
		{
			// As Reqq writes it: List of int, Dictionary of (string, int).
			// The backtick is only a convention: an obfuscator or a tool that writes IL may leave it out.
			var tick = type.Name.IndexOf('`');
			if (tick < 0)
				return type.Name;
			var name = type.Name[..tick];
			parts ??= [.. type.GenericTypeArguments.Select(t => NameOf(t))];
			return parts.Length == 1 ? $"{name} of {parts[0]}" : $"{name} of ({string.Join(", ", parts)})";
		}

		return Type.GetTypeCode(type) switch
		{
			TypeCode.Boolean => "bool",
			TypeCode.Byte => "byte",
			TypeCode.SByte => "sbyte",
			TypeCode.Int16 => "short",
			TypeCode.UInt16 => "ushort",
			TypeCode.Int32 => "int",
			TypeCode.UInt32 => "uint",
			TypeCode.Int64 => "long",
			TypeCode.UInt64 => "ulong",
			TypeCode.Char => "char",
			TypeCode.Single => "float",
			TypeCode.Double => "double",
			TypeCode.Decimal => "decimal",
			TypeCode.String => "string",
			_ when type == typeof(object) => "object",
			_ => type.Name,
		};
	}
}
