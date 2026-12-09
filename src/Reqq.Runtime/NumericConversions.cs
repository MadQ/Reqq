using System.Numerics;

namespace Reqq.Runtime;

/// <summary>C#'s numeric conversions, implicit and explicit, checked and unchecked, on <see cref="ReqqValue"/>s.</summary>
/// <remarks>
/// <para>
/// .NET's generic math gives C#'s results: <c>CreateChecked</c> is a cast in a <c>checked</c>
/// context (it throws <see cref="OverflowException"/> where the cast would), <c>CreateTruncating</c>
/// an unchecked one (integers wrap; a floating-point value saturates and NaN becomes 0, as C#'s
/// unchecked casts do since .NET 9).
/// </para>
/// <para>
/// A conversion from or to <c>decimal</c> throws on overflow whether or not the context is checked,
/// as in C#; so it always goes through <c>CreateChecked</c>.
/// </para>
/// </remarks>
public static class NumericConversions
{
	/// <summary><paramref name="value"/>, of <paramref name="from"/>, converted to <paramref name="to"/>.</summary>
	public static ReqqValue Convert(ReqqValue value, NumericKind from, NumericKind to, bool isChecked)
	{
		if (from == to)
			return value;
		return from switch
		{
			NumericKind.SByte => To(value.AsSByte, to, isChecked),
			NumericKind.Byte => To(value.AsByte, to, isChecked),
			NumericKind.Int16 => To(value.AsInt16, to, isChecked),
			NumericKind.UInt16 => To(value.AsUInt16, to, isChecked),
			NumericKind.Char => To(value.AsChar, to, isChecked),
			NumericKind.Int32 => To(value.AsInt32, to, isChecked),
			NumericKind.UInt32 => To(value.AsUInt32, to, isChecked),
			NumericKind.NInt => To(value.AsNInt, to, isChecked),
			NumericKind.NUInt => To(value.AsNUInt, to, isChecked),
			NumericKind.Int64 => To(value.AsInt64, to, isChecked),
			NumericKind.UInt64 => To(value.AsUInt64, to, isChecked),
			NumericKind.Single => To(value.AsSingle, to, isChecked),
			NumericKind.Double => To(value.AsDouble, to, isChecked),
			NumericKind.Decimal => To(value.AsDecimal, to, isChecked: true),
			_ => throw new InvalidOperationException($"Not a numeric type: {from}."),
		};
	}

	// char implements INumberBase<char> explicitly, so its Create methods are only reachable through a type parameter.
	static T CreateChecked<T, TFrom>(TFrom x) where T : INumberBase<T> where TFrom : INumberBase<TFrom> => T.CreateChecked(x);

	static T CreateTruncating<T, TFrom>(TFrom x) where T : INumberBase<T> where TFrom : INumberBase<TFrom> => T.CreateTruncating(x);

	static ReqqValue To<TFrom>(TFrom x, NumericKind to, bool isChecked) where TFrom : INumberBase<TFrom>
	{
		if (isChecked || to == NumericKind.Decimal)
		{
			return to switch
			{
				NumericKind.SByte => ReqqValue.From(sbyte.CreateChecked(x)),
				NumericKind.Byte => ReqqValue.From(byte.CreateChecked(x)),
				NumericKind.Int16 => ReqqValue.From(short.CreateChecked(x)),
				NumericKind.UInt16 => ReqqValue.From(ushort.CreateChecked(x)),
				NumericKind.Char => ReqqValue.From(CreateChecked<char, TFrom>(x)),
				NumericKind.Int32 => ReqqValue.From(int.CreateChecked(x)),
				NumericKind.UInt32 => ReqqValue.From(uint.CreateChecked(x)),
				NumericKind.NInt => ReqqValue.From(nint.CreateChecked(x)),
				NumericKind.NUInt => ReqqValue.From(nuint.CreateChecked(x)),
				NumericKind.Int64 => ReqqValue.From(long.CreateChecked(x)),
				NumericKind.UInt64 => ReqqValue.From(ulong.CreateChecked(x)),
				NumericKind.Single => ReqqValue.From(float.CreateChecked(x)),
				NumericKind.Double => ReqqValue.From(double.CreateChecked(x)),
				NumericKind.Decimal => ReqqValue.From(decimal.CreateChecked(x)),
				_ => throw new InvalidOperationException($"Not a numeric type: {to}."),
			};
		}

		return to switch
		{
			NumericKind.SByte => ReqqValue.From(sbyte.CreateTruncating(x)),
			NumericKind.Byte => ReqqValue.From(byte.CreateTruncating(x)),
			NumericKind.Int16 => ReqqValue.From(short.CreateTruncating(x)),
			NumericKind.UInt16 => ReqqValue.From(ushort.CreateTruncating(x)),
			NumericKind.Char => ReqqValue.From(CreateTruncating<char, TFrom>(x)),
			NumericKind.Int32 => ReqqValue.From(int.CreateTruncating(x)),
			NumericKind.UInt32 => ReqqValue.From(uint.CreateTruncating(x)),
			NumericKind.NInt => ReqqValue.From(nint.CreateTruncating(x)),
			NumericKind.NUInt => ReqqValue.From(nuint.CreateTruncating(x)),
			NumericKind.Int64 => ReqqValue.From(long.CreateTruncating(x)),
			NumericKind.UInt64 => ReqqValue.From(ulong.CreateTruncating(x)),
			NumericKind.Single => ReqqValue.From(float.CreateTruncating(x)),
			NumericKind.Double => ReqqValue.From(double.CreateTruncating(x)),
			_ => throw new InvalidOperationException($"Not a numeric type: {to}."),
		};
	}
}
