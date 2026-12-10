using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>Which conversions exist between two types: C#'s rules, for the types this slice binds.</summary>
public static class Conversions
{
	/// <summary>Whether C# converts <paramref name="from"/> to <paramref name="to"/> implicitly.</summary>
	public static bool IsImplicitNumeric(NumericKind from, NumericKind to) => NumericKinds.IsImplicit(from, to);

	/// <summary>
	/// The implicit conversion from <paramref name="from"/> to <paramref name="to"/>, or
	/// <see cref="ConversionKind.None"/>. <paramref name="constant"/> is the value when the
	/// expression is a constant, for the constant conversions (<c>b as byte = 1</c>).
	/// </summary>
	public static ConversionKind ClassifyImplicit(TypeSymbol from, TypeSymbol to, BoundLiteral? constant = null)
	{
		if (ReferenceEquals(from, to) || from.Kind == TypeKind.Error || to.Kind == TypeKind.Error)
			return ConversionKind.Identity;
		if (from.Kind == TypeKind.Void || to.Kind is TypeKind.Void or TypeKind.Null)
			return ConversionKind.None;
		if (from.Kind == TypeKind.Null)
			return to.CanBeNull ? ConversionKind.NullLiteral : ConversionKind.None;
		if (to.Kind == TypeKind.Dynamic)
			return ConversionKind.ToDynamic;
		if (from.Kind == TypeKind.Dynamic)
			return ConversionKind.FromDynamic;
		if (to.ClrType == typeof(object))
			return ConversionKind.ToObject;
		if (IsReferenceOrBoxing(from, to) is var reference and not ConversionKind.None)
			return reference;

		if (IsImplicitNumeric(from.Numeric, to.Numeric))
			return ConversionKind.ImplicitNumeric;
		if (constant is not null && IsConstantConversion(constant.Value, to.Numeric))
			return ConversionKind.ImplicitConstant;

		if (to.IsNullableValue)
		{
			var underlying = to.WithoutNullable;
			var source = from.WithoutNullable;
			if (ReferenceEquals(source, underlying) || IsImplicitNumeric(source.Numeric, underlying.Numeric)
				|| (!from.IsNullableValue && constant is not null && IsConstantConversion(constant.Value, underlying.Numeric)))
				return ConversionKind.ImplicitNullable;
		}

		return ConversionKind.None;
	}

	/// <summary>
	/// The explicit conversion C# allows where there is no implicit one: numeric to numeric, and
	/// <c>T?</c> to <c>T</c>. <see cref="ConversionKind.None"/> otherwise.
	/// </summary>
	public static ConversionKind ClassifyExplicit(TypeSymbol from, TypeSymbol to)
	{
		if (from.IsNumeric && to.IsNumeric)
			return ConversionKind.ExplicitNumeric;
		if (from.IsNullableValue && ReferenceEquals(from.WithoutNullable, to))
			return ConversionKind.ExplicitNullable;
		return ConversionKind.None;
	}

	/// <summary>
	/// C#'s implicit reference conversions (to a base class or an implemented interface, variance and
	/// array covariance included) and boxing conversions (a value type to an interface it implements).
	/// A nullable value type is left out: it boxes as its value, which needs a conversion of its own.
	/// </summary>
	static ConversionKind IsReferenceOrBoxing(TypeSymbol from, TypeSymbol to)
	{
		if (from.Kind != TypeKind.Clr || to.Kind != TypeKind.Clr || to.ClrType.IsValueType || from.IsNullableValue)
			return ConversionKind.None;
		if (!to.ClrType.IsAssignableFrom(from.ClrType))
			return ConversionKind.None;
		// The runtime lets int[] pass as uint[]; C# does not: arrays of value types convert only to themselves.
		if (from.ClrType.IsArray && to.ClrType.IsArray && from.ClrType.GetElementType()!.IsValueType)
			return ConversionKind.None;
		return from.ClrType.IsValueType ? ConversionKind.Boxing : ConversionKind.ImplicitReference;
	}

	/// <summary>C#'s implicit constant conversions: an <c>int</c> constant to a smaller or unsigned integer type it fits, a <c>long</c> one to <c>ulong</c>.</summary>
	static bool IsConstantConversion(object? value, NumericKind to) => value switch
	{
		int i => to switch
		{
			NumericKind.SByte => i is >= sbyte.MinValue and <= sbyte.MaxValue,
			NumericKind.Byte => i is >= byte.MinValue and <= byte.MaxValue,
			NumericKind.Int16 => i is >= short.MinValue and <= short.MaxValue,
			NumericKind.UInt16 => i is >= ushort.MinValue and <= ushort.MaxValue,
			NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt => i >= 0,
			_ => false,
		},
		long l => to == NumericKind.UInt64 && l >= 0,
		_ => false,
	};
}
