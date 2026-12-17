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
/// the one exception is a tuple type that names its elements or has a <c>dynamic</c> one, made by
/// <see cref="Tuple"/> each time. It is the same type as the tuple type of its .NET type, and
/// <c>==</c> says so (language design §4: names never change what a type is).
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
	}

	/// <summary>The elements of a tuple type made by <see cref="Tuple"/>; default for any other type.</summary>
	readonly ImmutableArray<TypeSymbol> elements;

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
		if (!named && elements.All(e => e.Kind == TypeKind.Clr && e.elements.IsDefault))
			return From(clr);
		var name = $"({string.Join(", ", elements.Select((e, i) => named && names![i] is { } n ? $"{n} as {e.Name}" : e.Name))})";
		return new(clr, [.. elements], named ? [.. names!] : default, name);
	}

	/// <summary>
	/// The type of a .NET member's value, <paramref name="type"/>, with the tuple element names C#
	/// keeps for it in <see cref="TupleElementNamesAttribute"/> on <paramref name="member"/> (a
	/// method's return parameter, a property or a field): <c>Math.DivRem</c> returns
	/// <c>(Quotient as int, Remainder as int)</c>. Names on a type argument are not kept (§16).
	/// </summary>
	public static TypeSymbol OfMember(Type type, ICustomAttributeProvider member)
	{
		if (!Tuples.IsTuple(type) || member.GetCustomAttributes(typeof(TupleElementNamesAttribute), false) is not [TupleElementNamesAttribute { TransformNames: var names }])
			return From(type);
		var index = 0;
		return Decode(type, names, ref index);

		// C# lists the names of every tuple type in the type, its elements' first, depth first.
		static TypeSymbol Decode(Type type, IList<string?> names, ref int index)
		{
			if (!Tuples.IsTuple(type))
			{
				Skip(type, names, ref index);
				return From(type);
			}

			var types = Tuples.ElementTypes(type);
			var own = new string?[types.Count];
			for (var i = 0; i < own.Length; i++)
				own[i] = index < names.Count ? names[index++] : null;
			var elements = new TypeSymbol[types.Count];
			for (var i = 0; i < elements.Length; i++)
				elements[i] = Decode(types[i], names, ref index);
			return Tuple(elements, own);
		}

		// Past the names of the tuple types in a type that keeps none: an array's element, a type argument.
		static void Skip(Type type, IList<string?> names, ref int index)
		{
			if (type.HasElementType)
				Skip(type.GetElementType()!, names, ref index);
			else if (type.IsConstructedGenericType)
				foreach (var argument in type.GenericTypeArguments)
					Decode(argument, names, ref index);
		}
	}

	/// <summary>
	/// Whether two types are the same type: the same symbol, or two .NET types that are one, which
	/// only tuple types with element names or a <c>dynamic</c> element can be (language design §4).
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
	public TypeSymbol WithoutNullable => Nullable.GetUnderlyingType(ClrType) is { } underlying && Kind == TypeKind.Clr ? From(underlying) : this;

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
			? From(typeof(Nullable<>).MakeGenericType(type.ClrType))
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

	static string NameOf(Type type)
	{
		if (Nullable.GetUnderlyingType(type) is { } underlying)
			return NameOf(underlying) + "?";
		// As Reqq writes them (language design §4): array of byte, (int, string).
		if (type.IsSZArray)
			return "array of " + NameOf(type.GetElementType()!);
		if (type.IsArray)
			return NameOf(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
		if (Tuples.IsTuple(type))
			return $"({string.Join(", ", Tuples.ElementTypes(type).Select(NameOf))})";
		if (type == typeof(nint))
			return "nint";
		if (type == typeof(nuint))
			return "nuint";
		if (type.IsEnum)
			return type.Name;
		if (type.IsConstructedGenericType)
		{
			// As Reqq writes it: List of int, Dictionary of (string, int).
			// A type nested in a generic one (List of int's Enumerator) has no arity of its own.
			var tick = type.Name.IndexOf('`');
			if (tick < 0)
				return type.Name;
			var name = type.Name[..tick];
			var arguments = type.GenericTypeArguments;
			return arguments.Length == 1
				? $"{name} of {NameOf(arguments[0])}"
				: $"{name} of ({string.Join(", ", arguments.Select(NameOf))})";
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
