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
/// The numeric types C# has predefined operators for, plus <c>char</c> and the small integers
/// that promote to them. Ordered so <c>&lt;= Int64</c> style tests are not needed: use the helpers.
/// </summary>
public enum NumericKind : byte
{
	/// <summary>Not a predefined numeric type.</summary>
	None,
	SByte, Byte, Int16, UInt16, Char, Int32, UInt32, NInt, NUInt, Int64, UInt64, Single, Double, Decimal,
}

/// <summary>
/// A type, as the binder sees it. A .NET type is a <see cref="TypeSymbol"/> of kind
/// <see cref="TypeKind.Clr"/>, one instance per <see cref="Type"/>, so types compare by reference.
/// </summary>
public sealed class TypeSymbol
{
	static readonly ConcurrentDictionary<Type, TypeSymbol> clrTypes = new();

	/// <summary>A type that could not be worked out.</summary>
	public static readonly TypeSymbol Error = new(TypeKind.Error, typeof(object), "?");

	/// <summary>No value.</summary>
	public static readonly TypeSymbol Void = new(TypeKind.Void, typeof(void), "void");

	/// <summary><c>dynamic</c>.</summary>
	public static readonly TypeSymbol Dynamic = new(TypeKind.Dynamic, typeof(object), "dynamic");

	/// <summary>The type of <c>null</c>.</summary>
	public static readonly TypeSymbol Null = new(TypeKind.Null, typeof(object), "null");

	/// <summary><c>bool</c>.</summary>
	public static readonly TypeSymbol Bool = From(typeof(bool));

	/// <summary><c>int</c>.</summary>
	public static readonly TypeSymbol Int = From(typeof(int));

	/// <summary><c>string</c>.</summary>
	public static readonly TypeSymbol String = From(typeof(string));

	/// <summary><c>object</c>.</summary>
	public static readonly TypeSymbol Object = From(typeof(object));

	TypeSymbol(TypeKind kind, Type clrType, string name)
	{
		Kind = kind;
		ClrType = clrType;
		Name = name;
		Numeric = kind == TypeKind.Clr ? NumericKindOf(clrType) : NumericKind.None;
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

	static NumericKind NumericKindOf(Type type) => Type.GetTypeCode(type) switch
	{
		_ when type == typeof(nint) => NumericKind.NInt,
		_ when type == typeof(nuint) => NumericKind.NUInt,
		_ when type.IsEnum => NumericKind.None,
		TypeCode.SByte => NumericKind.SByte,
		TypeCode.Byte => NumericKind.Byte,
		TypeCode.Int16 => NumericKind.Int16,
		TypeCode.UInt16 => NumericKind.UInt16,
		TypeCode.Char => NumericKind.Char,
		TypeCode.Int32 => NumericKind.Int32,
		TypeCode.UInt32 => NumericKind.UInt32,
		TypeCode.Int64 => NumericKind.Int64,
		TypeCode.UInt64 => NumericKind.UInt64,
		TypeCode.Single => NumericKind.Single,
		TypeCode.Double => NumericKind.Double,
		TypeCode.Decimal => NumericKind.Decimal,
		_ => NumericKind.None,
	};

	static string NameOf(Type type)
	{
		if (Nullable.GetUnderlyingType(type) is { } underlying)
			return NameOf(underlying) + "?";
		if (type.IsArray)
			return NameOf(type.GetElementType()!) + "[]";
		if (type == typeof(nint))
			return "nint";
		if (type == typeof(nuint))
			return "nuint";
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
