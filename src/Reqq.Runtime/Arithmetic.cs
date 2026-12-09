using System.Numerics;

namespace Reqq.Runtime;

/// <summary>
/// C#'s predefined numeric operators on <see cref="ReqqValue"/>s whose type is known: both
/// operands already of the operator's type (for a shift, the count an <c>int</c>), as the binder
/// leaves them, or as <see cref="DynamicOperations"/> promotes them.
/// </summary>
/// <remarks>
/// One generic method per family (integers, IEEE floating point, <c>decimal</c>) does the work, so
/// each operator is written once and C#'s own operators give the results: <c>checked(a + b)</c> on a
/// type parameter calls the type's checked operator, as the compiler would for the concrete type.
/// </remarks>
public static class Arithmetic
{
	/// <summary>A binary operator on two values of <paramref name="kind"/>, giving that type (or <c>bool</c> for a comparison).</summary>
	public static ReqqValue Binary(BinaryOperator op, ReqqValue left, ReqqValue right, NumericKind kind, bool isChecked) => kind switch
	{
		NumericKind.Int32 => Integer(op, left.AsInt32, right, isChecked),
		NumericKind.UInt32 => Integer(op, left.AsUInt32, right, isChecked),
		NumericKind.NInt => Integer(op, left.AsNInt, right, isChecked),
		NumericKind.NUInt => Integer(op, left.AsNUInt, right, isChecked),
		NumericKind.Int64 => Integer(op, left.AsInt64, right, isChecked),
		NumericKind.UInt64 => Integer(op, left.AsUInt64, right, isChecked),
		NumericKind.Single => Floating(op, left.AsSingle, right.AsSingle),
		NumericKind.Double => Floating(op, left.AsDouble, right.AsDouble),
		NumericKind.Decimal => Decimal(op, left.AsDecimal, right.AsDecimal),
		_ => throw new InvalidOperationException($"No predefined operator {op} on {kind}."),
	};

	/// <summary>A unary operator on a value of <paramref name="kind"/>.</summary>
	public static ReqqValue Unary(UnaryOperator op, ReqqValue operand, NumericKind kind, bool isChecked) => kind switch
	{
		NumericKind.Int32 => Integer(op, operand.AsInt32, isChecked),
		NumericKind.UInt32 => Integer(op, operand.AsUInt32, isChecked),
		NumericKind.NInt => Integer(op, operand.AsNInt, isChecked),
		NumericKind.NUInt => Integer(op, operand.AsNUInt, isChecked),
		NumericKind.Int64 => Integer(op, operand.AsInt64, isChecked),
		NumericKind.UInt64 => Integer(op, operand.AsUInt64, isChecked),
		NumericKind.Single => ReqqValue.From(op == UnaryOperator.Negate ? -operand.AsSingle : operand.AsSingle),
		NumericKind.Double => ReqqValue.From(op == UnaryOperator.Negate ? -operand.AsDouble : operand.AsDouble),
		NumericKind.Decimal => ReqqValue.From(op == UnaryOperator.Negate ? -operand.AsDecimal : operand.AsDecimal),
		_ => throw new InvalidOperationException($"No predefined operator {op} on {kind}."),
	};

	static ReqqValue Integer<T>(BinaryOperator op, T a, ReqqValue right, bool isChecked) where T : IBinaryInteger<T>
	{
		if (op is BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight)
		{
			// The count is an int, masked to the type's width as C# masks it; a shift never overflows.
			var count = right.AsInt32;
			return ReqqValue.Of(op switch
			{
				BinaryOperator.ShiftLeft => a << count,
				BinaryOperator.ShiftRight => a >> count,
				_ => a >>> count,
			});
		}

		var b = Read<T>(right);
		return op switch
		{
			BinaryOperator.Add => ReqqValue.Of(isChecked ? checked(a + b) : unchecked(a + b)),
			BinaryOperator.Subtract => ReqqValue.Of(isChecked ? checked(a - b) : unchecked(a - b)),
			BinaryOperator.Multiply => ReqqValue.Of(isChecked ? checked(a * b) : unchecked(a * b)),
			BinaryOperator.Divide => ReqqValue.Of(a / b),
			BinaryOperator.Remainder => ReqqValue.Of(a % b),
			BinaryOperator.Power => ReqqValue.Of(IntegerPower(a, b, isChecked)),
			BinaryOperator.BitwiseAnd => ReqqValue.Of(a & b),
			BinaryOperator.BitwiseOr => ReqqValue.Of(a | b),
			BinaryOperator.Xor => ReqqValue.Of(a ^ b),
			_ => Compare(op, a, b),
		};
	}

	static ReqqValue Integer<T>(UnaryOperator op, T a, bool isChecked) where T : IBinaryInteger<T> => op switch
	{
		UnaryOperator.Negate => ReqqValue.Of(isChecked ? checked(-a) : unchecked(-a)),
		UnaryOperator.Complement => ReqqValue.Of(~a),
		_ => ReqqValue.Of(a),
	};

	static ReqqValue Floating<T>(BinaryOperator op, T a, T b) where T : IFloatingPointIeee754<T> => op switch
	{
		BinaryOperator.Add => ReqqValue.Of(a + b),
		BinaryOperator.Subtract => ReqqValue.Of(a - b),
		BinaryOperator.Multiply => ReqqValue.Of(a * b),
		BinaryOperator.Divide => ReqqValue.Of(a / b),
		BinaryOperator.Remainder => ReqqValue.Of(a % b),
		BinaryOperator.Power => ReqqValue.Of(T.Pow(a, b)),
		_ => Compare(op, a, b),
	};

	static ReqqValue Decimal(BinaryOperator op, decimal a, decimal b) => op switch
	{
		BinaryOperator.Add => ReqqValue.From(a + b),
		BinaryOperator.Subtract => ReqqValue.From(a - b),
		BinaryOperator.Multiply => ReqqValue.From(a * b),
		BinaryOperator.Divide => ReqqValue.From(a / b),
		BinaryOperator.Remainder => ReqqValue.From(a % b),
		BinaryOperator.Power => ReqqValue.From(DecimalPower(a, b)),
		_ => Compare(op, a, b),
	};

	/// <summary>A comparison with C#'s results, NaN included: every ordered comparison with NaN is false, <c>&lt;&gt;</c> true.</summary>
	static ReqqValue Compare<T>(BinaryOperator op, T a, T b) where T : IComparisonOperators<T, T, bool> => ReqqValue.From(op switch
	{
		BinaryOperator.Equal => a == b,
		BinaryOperator.NotEqual => a != b,
		BinaryOperator.Less => a < b,
		BinaryOperator.LessOrEqual => a <= b,
		BinaryOperator.Greater => a > b,
		BinaryOperator.GreaterOrEqual => a >= b,
		_ => throw new InvalidOperationException($"No predefined operator {op} on {typeof(T).Name}."),
	});

	/// <summary>
	/// <c>a ** e</c> on an integer type: exact, by squaring, checked when the file is (numeric model
	/// §5). A negative exponent has no integer result and is RQ1001.
	/// </summary>
	public static T IntegerPower<T>(T a, T e, bool isChecked) where T : IBinaryInteger<T>
	{
		if (T.IsNegative(e))
			throw ReqqException.PowerNotDefined("An integer cannot be raised to a negative power: there is no integer result. Use a floating-point base, as in 2.0 ** n.");

		var result = T.One;
		while (e != T.Zero)
		{
			if (T.IsOddInteger(e))
				result = isChecked ? checked(result * a) : unchecked(result * a);
			e >>= 1;
			// Squared only while a factor remains: the result then holds a², so an overflow here is one of the result.
			if (e != T.Zero)
				a = isChecked ? checked(a * a) : unchecked(a * a);
		}

		return result;
	}

	/// <summary>
	/// <c>a ** e</c> on <c>decimal</c>: exact for a whole-number exponent (a negative one divides),
	/// <see cref="OverflowException"/> past <c>decimal</c>'s range, 0 for a negative exponent whose
	/// result is too small for <c>decimal</c>'s scale; a fractional exponent is RQ1001.
	/// </summary>
	public static decimal DecimalPower(decimal a, decimal e)
	{
		if (e != decimal.Truncate(e))
			throw ReqqException.PowerNotDefined("A decimal can only be raised to a whole-number power: decimal has no exact roots. Use a double for a fractional power.");

		var n = (long)e; // OverflowException for an exponent beyond long, which no decimal result survives
		var negative = n < 0;
		var m = negative ? (ulong)(-(n + 1)) + 1 : (ulong)n;
		var result = 1m;
		var square = a;
		try
		{
			while (m != 0)
			{
				if ((m & 1) != 0)
					result *= square;
				m >>= 1;
				if (m != 0)
					square *= square;
			}
		}
		catch (OverflowException) when (negative)
		{
			// a ** |n| is past decimal's range (7.9e28), so a ** n is below 1.3e-29: under half of
			// decimal's smallest step (1e-28), it rounds to 0.
			return 0m;
		}

		// The mirror case: a ** |n| rounded to 0 for a nonzero base, so a ** n is past 2e28. Mostly
		// past decimal's range too; the sliver up to 7.9e28 is lost with the digits that rounded away.
		if (negative && result == 0m && a != 0m)
			throw new OverflowException("Value was either too large or too small for a Decimal.");

		return negative ? 1m / result : result;
	}

	/// <summary>The value of <paramref name="value"/> as <typeparamref name="T"/>, which its tag is known to be.</summary>
	internal static T Read<T>(ReqqValue value)
	{
		if (typeof(T) == typeof(int)) return (T)(object)value.AsInt32;
		if (typeof(T) == typeof(uint)) return (T)(object)value.AsUInt32;
		if (typeof(T) == typeof(nint)) return (T)(object)value.AsNInt;
		if (typeof(T) == typeof(nuint)) return (T)(object)value.AsNUInt;
		if (typeof(T) == typeof(long)) return (T)(object)value.AsInt64;
		if (typeof(T) == typeof(ulong)) return (T)(object)value.AsUInt64;
		throw new InvalidOperationException($"Not an operand type: {typeof(T).Name}.");
	}
}
