using System.Collections.Concurrent;
using System.Numerics;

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
/// <see cref="TypeKind.Clr"/>, one instance per <see cref="Type"/>, so types compare by reference.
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

	/// <summary>What sort of type it is.</summary>
	public TypeKind Kind { get; }

	/// <summary>The .NET type that holds its values: the type itself, or <see cref="object"/> for <c>dynamic</c>.</summary>
	public Type ClrType { get; }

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
