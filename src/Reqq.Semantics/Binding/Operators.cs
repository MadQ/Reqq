using System.Numerics;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>How an operator resolved.</summary>
public enum OperatorResolution : byte
{
	/// <summary>Resolved: one best operand type.</summary>
	Resolved,

	/// <summary>No operator takes these operand types.</summary>
	NotDefined,

	/// <summary>Several operators take them, none better than the rest (C#'s CS0034: <c>ulong + int</c>).</summary>
	Ambiguous,
}

/// <summary>
/// C#'s predefined operators: which one an operator and its operand types pick, and their values
/// on constants. Overload resolution among predefined operators is C#'s rule: the operand types
/// both operands convert to implicitly, and among those the one that converts to all the others.
/// </summary>
public static class Operators
{
	static readonly TypeSymbol[] arithmetic = Types(typeof(int), typeof(uint), typeof(nint), typeof(nuint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal));
	static readonly TypeSymbol[] integral = Types(typeof(int), typeof(uint), typeof(nint), typeof(nuint), typeof(long), typeof(ulong));
	static readonly TypeSymbol[] negatable = Types(typeof(int), typeof(nint), typeof(long), typeof(float), typeof(double), typeof(decimal));

	static TypeSymbol[] Types(params Type[] types) => Array.ConvertAll(types, TypeSymbol.From);

	/// <summary>The C# spelling of an operator, for messages.</summary>
	public static string Spelling(BinaryOperator op) => op switch
	{
		BinaryOperator.Add => "+",
		BinaryOperator.Subtract => "-",
		BinaryOperator.Multiply => "*",
		BinaryOperator.Divide => "/",
		BinaryOperator.Remainder => "%",
		BinaryOperator.Power => "**",
		BinaryOperator.ShiftLeft => "shl",
		BinaryOperator.ShiftRight => "shr",
		BinaryOperator.UnsignedShiftRight => "ushr",
		BinaryOperator.Equal => "=",
		BinaryOperator.NotEqual => "<>",
		BinaryOperator.Less => "<",
		BinaryOperator.LessOrEqual => "<=",
		BinaryOperator.Greater => ">",
		BinaryOperator.GreaterOrEqual => ">=",
		BinaryOperator.BitwiseAnd or BinaryOperator.LogicalAnd => "and",
		BinaryOperator.BitwiseOr or BinaryOperator.LogicalOr => "or",
		BinaryOperator.Xor => "xor",
		_ => op.ToString(),
	};

	/// <summary>
	/// Resolves a binary operator. <paramref name="op"/> comes in as the arithmetic, comparison
	/// or bitwise form (<see cref="BinaryOperator.BitwiseAnd"/> for <c>and</c>) and goes out as
	/// the one that applies (<see cref="BinaryOperator.LogicalAnd"/> on <c>bool</c>).
	/// <paramref name="operandType"/> is what both operands convert to; for a shift, the left one
	/// (the count converts to <c>int</c>).
	/// </summary>
	public static OperatorResolution ResolveBinary(ref BinaryOperator op, BoundExpression left, BoundExpression right, out TypeSymbol operandType, out TypeSymbol resultType)
	{
		operandType = resultType = TypeSymbol.Error;
		var l = left.Type;
		var r = right.Type;
		if (l.Kind == TypeKind.Error || r.Kind == TypeKind.Error)
			return OperatorResolution.Resolved;

		var comparison = op is >= BinaryOperator.Equal and <= BinaryOperator.GreaterOrEqual;
		if (l.Kind == TypeKind.Dynamic || r.Kind == TypeKind.Dynamic)
		{
			if (l.Kind == TypeKind.Void || r.Kind == TypeKind.Void)
				return OperatorResolution.NotDefined;
			op = op switch
			{
				BinaryOperator.BitwiseAnd => BinaryOperator.LogicalAnd,
				BinaryOperator.BitwiseOr => BinaryOperator.LogicalOr,
				_ => op,
			};
			operandType = resultType = TypeSymbol.Dynamic;
			return OperatorResolution.Resolved;
		}

		// Logical operators on bool; and, or and xor are bitwise on integers.
		if (op is BinaryOperator.BitwiseAnd or BinaryOperator.BitwiseOr or BinaryOperator.Xor
			&& IsBool(l) && IsBool(r))
		{
			op = op switch
			{
				BinaryOperator.BitwiseAnd => BinaryOperator.LogicalAnd,
				BinaryOperator.BitwiseOr => BinaryOperator.LogicalOr,
				_ => op,
			};
			return Lift(TypeSymbol.Bool, l, r, isComparison: false, out operandType, out resultType);
		}

		if (comparison)
		{
			var sameNonNumeric = ReferenceEquals(l.WithoutNullable, r.WithoutNullable) && !l.IsNumeric && !l.WithoutNullable.IsNumeric;
			if (sameNonNumeric && l.WithoutNullable == TypeSymbol.String)
			{
				operandType = TypeSymbol.String;
				resultType = TypeSymbol.Bool;
				return OperatorResolution.Resolved;
			}

			if (sameNonNumeric && op is BinaryOperator.Equal or BinaryOperator.NotEqual && l.WithoutNullable == TypeSymbol.Bool)
				return Lift(TypeSymbol.Bool, l, r, isComparison: true, out operandType, out resultType);

			// Reference equality, as C# allows it: two reference types, one convertible to the other.
			if (op is BinaryOperator.Equal or BinaryOperator.NotEqual && l.Kind == TypeKind.Clr && r.Kind == TypeKind.Clr
				&& !l.ClrType.IsValueType && !r.ClrType.IsValueType
				&& (l.ClrType.IsAssignableFrom(r.ClrType) || r.ClrType.IsAssignableFrom(l.ClrType)))
			{
				operandType = TypeSymbol.Object;
				resultType = TypeSymbol.Bool;
				return OperatorResolution.Resolved;
			}
		}

		var candidates = op switch
		{
			BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight => integral,
			BinaryOperator.BitwiseAnd or BinaryOperator.BitwiseOr or BinaryOperator.Xor => integral,
			_ => arithmetic,
		};

		if (op is BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight)
		{
			// The count is an int whatever the value's type, as in C#.
			if (Conversions.ClassifyImplicit(r.WithoutNullable, TypeSymbol.Int, right as BoundLiteral) == ConversionKind.None)
				return OperatorResolution.NotDefined;
			var shifted = Best(candidates, left, null);
			if (shifted.Resolution != OperatorResolution.Resolved)
				return shifted.Resolution;
			return Lift(shifted.Type!, l, r, isComparison: false, out operandType, out resultType);
		}

		var best = Best(candidates, left, right);
		if (best.Resolution != OperatorResolution.Resolved)
			return best.Resolution;
		return Lift(best.Type!, l, r, comparison, out operandType, out resultType);
	}

	/// <summary>Resolves a unary operator; <paramref name="op"/> comes in as <see cref="UnaryOperator.LogicalNot"/> for <c>not</c>.</summary>
	public static OperatorResolution ResolveUnary(ref UnaryOperator op, BoundExpression operand, out TypeSymbol type)
	{
		type = TypeSymbol.Error;
		var t = operand.Type;
		if (t.Kind == TypeKind.Error)
			return OperatorResolution.Resolved;
		if (t.Kind == TypeKind.Dynamic)
		{
			type = TypeSymbol.Dynamic;
			return OperatorResolution.Resolved;
		}

		if (op == UnaryOperator.LogicalNot && IsBool(t))
		{
			type = t;
			return OperatorResolution.Resolved;
		}

		if (op == UnaryOperator.LogicalNot)
			op = UnaryOperator.Complement;
		var candidates = op switch
		{
			UnaryOperator.Negate => negatable,
			UnaryOperator.Complement => integral,
			_ => arithmetic,
		};

		var best = Best(candidates, operand, null);
		if (best.Resolution == OperatorResolution.Resolved)
			type = t.IsNullableValue ? TypeSymbol.NullableOf(best.Type!) : best.Type!;
		return best.Resolution;
	}

	static bool IsBool(TypeSymbol t) => t.WithoutNullable == TypeSymbol.Bool;

	/// <summary>C#'s lifted operators: on <c>T?</c> operands an operator of <c>T</c> works on <c>T?</c>; a comparison still gives <c>bool</c>.</summary>
	static OperatorResolution Lift(TypeSymbol type, TypeSymbol l, TypeSymbol r, bool isComparison, out TypeSymbol operandType, out TypeSymbol resultType)
	{
		var lifted = l.IsNullableValue || r.IsNullableValue;
		operandType = lifted ? TypeSymbol.NullableOf(type) : type;
		resultType = isComparison ? TypeSymbol.Bool : operandType;
		return OperatorResolution.Resolved;
	}

	/// <summary>The best of <paramref name="candidates"/> both operands convert to (only the left one when <paramref name="right"/> is null).</summary>
	static (OperatorResolution Resolution, TypeSymbol? Type) Best(TypeSymbol[] candidates, BoundExpression left, BoundExpression? right)
	{
		Span<int> applicable = stackalloc int[candidates.Length];
		var count = 0;
		for (var i = 0; i < candidates.Length; i++)
		{
			if (Converts(left, candidates[i]) && (right is null || Converts(right, candidates[i])))
				applicable[count++] = i;
		}

		if (count == 0)
			return (OperatorResolution.NotDefined, null);

		foreach (var c in applicable[..count])
		{
			var isBest = true;
			foreach (var d in applicable[..count])
			{
				if (c != d && !Beats(candidates[c], candidates[d], left, right))
				{
					isBest = false;
					break;
				}
			}

			if (isBest)
				return (OperatorResolution.Resolved, candidates[c]);
		}

		return (OperatorResolution.Ambiguous, null);

		static bool Converts(BoundExpression e, TypeSymbol to) =>
			Conversions.ClassifyImplicit(e.Type.WithoutNullable, to, e as BoundLiteral) != ConversionKind.None;

		// C#'s better function member: no operand converts worse to c than to d, and one converts better.
		static bool Beats(TypeSymbol c, TypeSymbol d, BoundExpression left, BoundExpression? right)
		{
			var l = left.Type.WithoutNullable;
			var r = right?.Type.WithoutNullable;
			if (IsBetterConversion(l, d, c) || (r is not null && IsBetterConversion(r, d, c)))
				return false;
			return IsBetterConversion(l, c, d) || (r is not null && IsBetterConversion(r, c, d));
		}
	}

	/// <summary>
	/// C#'s better conversion from an expression of type <paramref name="source"/>: an exact match
	/// beats any conversion (so <c>1 + 2</c> is an <c>int</c> addition, though <c>1</c> also converts to
	/// <c>uint</c> as a constant); otherwise the better conversion target.
	/// </summary>
	static bool IsBetterConversion(TypeSymbol source, TypeSymbol t1, TypeSymbol t2)
	{
		if (ReferenceEquals(t1, t2))
			return false;
		if (ReferenceEquals(source, t1))
			return true;
		if (ReferenceEquals(source, t2))
			return false;
		return IsBetterTarget(t1.Numeric, t2.Numeric);
	}

	/// <summary>
	/// C#'s better conversion target: the type that converts to the other and not back, or the
	/// signed one of a signed and an unsigned integer type (which is why <c>char + char</c> and
	/// <c>byte + byte</c> are <c>int</c> additions, not ambiguous between <c>int</c> and <c>uint</c>).
	/// </summary>
	static bool IsBetterTarget(NumericKind t1, NumericKind t2)
	{
		if (Conversions.IsImplicitNumeric(t1, t2) && !Conversions.IsImplicitNumeric(t2, t1))
			return true;
		return t1 switch
		{
			NumericKind.SByte => t2 is NumericKind.Byte or NumericKind.UInt16 or NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt,
			NumericKind.Int16 => t2 is NumericKind.UInt16 or NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt,
			NumericKind.Int32 => t2 is NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt,
			NumericKind.NInt => t2 is NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt,
			NumericKind.Int64 => t2 is NumericKind.UInt64,
			_ => false,
		};
	}

	// ── Constant folding ────────────────────────────────────────────────────────────

	/// <summary>Why a fold failed.</summary>
	public enum FoldError : byte
	{
		/// <summary>No error: the fold produced a value, or the operator is not folded (the value is then <see langword="null"/>).</summary>
		None,

		/// <summary>The result does not fit its type.</summary>
		Overflow,

		/// <summary>An integer or decimal division by zero.</summary>
		DivisionByZero,
	}

	/// <summary>
	/// The value of a numeric conversion of a constant, checked: <see langword="null"/> with
	/// <see cref="FoldError.Overflow"/> when it does not fit.
	/// </summary>
	public static object? ConvertConstant(object value, TypeSymbol to, out FoldError error)
	{
		error = FoldError.None;
		var target = to.Numeric;
		try
		{
			if (target is NumericKind.Single or NumericKind.Double or NumericKind.Decimal)
			{
				return value switch
				{
					float or double => target switch
					{
						NumericKind.Single => (float)ToDouble(value),
						NumericKind.Double => ToDouble(value),
						_ => (decimal)ToDouble(value),
					},
					decimal m => target switch
					{
						NumericKind.Single => (float)m,
						NumericKind.Double => (double)m,
						_ => m,
					},
					_ => target switch
					{
						NumericKind.Single => (float)ToInt128(value),
						NumericKind.Double => (double)ToInt128(value),
						_ => (decimal)ToInt128(value),
					},
				};
			}

			Int128 whole = value switch
			{
				float or double => ToDouble(value) is var d && double.IsFinite(d) && Math.Abs(d) < 1.8e38 ? (Int128)Math.Truncate(d) : throw new OverflowException(),
				decimal m => (Int128)decimal.Truncate(m),
				_ => ToInt128(value),
			};
			var converted = FromInt128(whole, target);
			if (converted is null)
				error = FoldError.Overflow;
			return converted;
		}
		catch (OverflowException)
		{
			error = FoldError.Overflow;
			return null;
		}
	}

	/// <summary>
	/// The value of a unary operator on a constant, or <see langword="null"/> when it is not
	/// folded (a lifted operator, <c>nint</c>) or fails (<paramref name="error"/> says why).
	/// </summary>
	public static object? FoldUnary(UnaryOperator op, object? operand, TypeSymbol type, out FoldError error)
	{
		error = FoldError.None;
		if (operand is null || type.IsNullableValue)
			return null;
		if (op == UnaryOperator.LogicalNot && operand is bool b)
			return !b;

		switch (type.Numeric)
		{
			case NumericKind.Int32 or NumericKind.UInt32 or NumericKind.Int64 or NumericKind.UInt64:
				var v = ToInt128(operand);
				Int128 result = op switch
				{
					UnaryOperator.Negate => -v,
					UnaryOperator.Complement => type.Numeric switch
					{
						NumericKind.Int32 => ~(int)v,
						NumericKind.UInt32 => ~(uint)v,
						NumericKind.Int64 => ~(long)v,
						_ => ~(ulong)v,
					},
					_ => v,
				};
				return Checked(result, type.Numeric, ref error);
			case NumericKind.Single:
				return op == UnaryOperator.Negate ? -(float)operand : (float)operand;
			case NumericKind.Double:
				return op == UnaryOperator.Negate ? -(double)operand : (double)operand;
			case NumericKind.Decimal:
				return op == UnaryOperator.Negate ? -(decimal)operand : (decimal)operand;
			default:
				return null;
		}
	}

	/// <summary>
	/// The value of a binary operator on constants already converted to <paramref name="operandType"/>,
	/// or <see langword="null"/> when it is not folded or fails (<paramref name="error"/> says why).
	/// Overflow is an error whether or not the file is checked, as in C#.
	/// </summary>
	public static object? FoldBinary(BinaryOperator op, object? left, object? right, TypeSymbol operandType, out FoldError error)
	{
		error = FoldError.None;
		if (left is null || right is null || operandType.IsNullableValue)
			return null;

		switch (left, right)
		{
			case (bool a, bool b):
				return op switch
				{
					BinaryOperator.LogicalAnd => a && b,
					BinaryOperator.LogicalOr => a || b,
					BinaryOperator.Xor or BinaryOperator.NotEqual => a != b,
					BinaryOperator.Equal => a == b,
					_ => null,
				};
			case (string a, string b):
				var order = string.CompareOrdinal(a, b);
				return op switch
				{
					BinaryOperator.Equal => order == 0,
					BinaryOperator.NotEqual => order != 0,
					BinaryOperator.Less => order < 0,
					BinaryOperator.LessOrEqual => order <= 0,
					BinaryOperator.Greater => order > 0,
					BinaryOperator.GreaterOrEqual => order >= 0,
					_ => null,
				};
		}

		switch (operandType.Numeric)
		{
			case NumericKind.Int32 or NumericKind.UInt32 or NumericKind.Int64 or NumericKind.UInt64:
				return FoldIntegral(op, ToInt128(left), ToInt128(right), operandType.Numeric, out error);
			case NumericKind.Single:
			{
				var a = (float)left;
				var b = (float)right;
				return op switch
				{
					BinaryOperator.Add => a + b,
					BinaryOperator.Subtract => a - b,
					BinaryOperator.Multiply => a * b,
					BinaryOperator.Divide => a / b,
					BinaryOperator.Remainder => a % b,
					BinaryOperator.Power => MathF.Pow(a, b),
					_ => Compare(op, a.CompareTo(b), float.IsNaN(a) || float.IsNaN(b)),
				};
			}
			case NumericKind.Double:
			{
				var a = (double)left;
				var b = (double)right;
				return op switch
				{
					BinaryOperator.Add => a + b,
					BinaryOperator.Subtract => a - b,
					BinaryOperator.Multiply => a * b,
					BinaryOperator.Divide => a / b,
					BinaryOperator.Remainder => a % b,
					BinaryOperator.Power => Math.Pow(a, b),
					_ => Compare(op, a.CompareTo(b), double.IsNaN(a) || double.IsNaN(b)),
				};
			}
			case NumericKind.Decimal:
			{
				var a = (decimal)left;
				var b = (decimal)right;
				try
				{
					return op switch
					{
						BinaryOperator.Add => a + b,
						BinaryOperator.Subtract => a - b,
						BinaryOperator.Multiply => a * b,
						BinaryOperator.Divide => a / b,
						BinaryOperator.Remainder => a % b,
						BinaryOperator.Power => null,
						_ => Compare(op, a.CompareTo(b), false),
					};
				}
				catch (DivideByZeroException)
				{
					error = FoldError.DivisionByZero;
				}
				catch (OverflowException)
				{
					error = FoldError.Overflow;
				}

				return null;
			}
			default:
				return null;
		}
	}

	static object? FoldIntegral(BinaryOperator op, Int128 a, Int128 b, NumericKind type, out FoldError error)
	{
		error = FoldError.None;
		var bits = type is NumericKind.Int32 or NumericKind.UInt32 ? 32 : 64;
		switch (op)
		{
			case BinaryOperator.Add:
				return Checked(a + b, type, ref error);
			case BinaryOperator.Subtract:
				return Checked(a - b, type, ref error);
			case BinaryOperator.Multiply:
				return Checked(a * b, type, ref error);
			case BinaryOperator.Divide or BinaryOperator.Remainder:
				if (b == 0)
				{
					error = FoldError.DivisionByZero;
					return null;
				}

				return Checked(op == BinaryOperator.Divide ? a / b : a % b, type, ref error);
			case BinaryOperator.Power:
			{
				if (b < 0)
					return null; // not an integer: left to the run time, which reports it
				var power = BigInteger.Pow((BigInteger)a, (int)Int128.Min(b, 200));
				if (power > (BigInteger)ulong.MaxValue || power < long.MinValue)
				{
					error = FoldError.Overflow;
					return null;
				}

				return Checked((Int128)power, type, ref error);
			}
			case BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight:
			{
				// C# masks the count and never overflows a shift.
				var count = (int)(b & (bits - 1));
				return (type, op) switch
				{
					(NumericKind.Int32, BinaryOperator.ShiftLeft) => (int)a << count,
					(NumericKind.Int32, BinaryOperator.ShiftRight) => (int)a >> count,
					(NumericKind.Int32, _) => (int)a >>> count,
					(NumericKind.UInt32, BinaryOperator.ShiftLeft) => (uint)a << count,
					(NumericKind.UInt32, _) => (object)((uint)a >> count),
					(NumericKind.Int64, BinaryOperator.ShiftLeft) => (long)a << count,
					(NumericKind.Int64, BinaryOperator.ShiftRight) => (long)a >> count,
					(NumericKind.Int64, _) => (long)a >>> count,
					(_, BinaryOperator.ShiftLeft) => (ulong)a << count,
					_ => (ulong)a >> count,
				};
			}
			case BinaryOperator.BitwiseAnd:
				return Checked(a & b, type, ref error);
			case BinaryOperator.BitwiseOr:
				return Checked(a | b, type, ref error);
			case BinaryOperator.Xor:
				return Checked(a ^ b, type, ref error);
			default:
				return Compare(op, a.CompareTo(b), false);
		}
	}

	static object? Compare(BinaryOperator op, int order, bool unordered) => op switch
	{
		BinaryOperator.Equal => !unordered && order == 0,
		BinaryOperator.NotEqual => unordered || order != 0,
		BinaryOperator.Less => !unordered && order < 0,
		BinaryOperator.LessOrEqual => !unordered && order <= 0,
		BinaryOperator.Greater => !unordered && order > 0,
		BinaryOperator.GreaterOrEqual => !unordered && order >= 0,
		_ => null,
	};

	static object? Checked(Int128 value, NumericKind type, ref FoldError error)
	{
		var result = FromInt128(value, type);
		if (result is null)
			error = FoldError.Overflow;
		return result;
	}

	static object? FromInt128(Int128 value, NumericKind type) => type switch
	{
		NumericKind.SByte when value >= sbyte.MinValue && value <= sbyte.MaxValue => (sbyte)value,
		NumericKind.Byte when value >= byte.MinValue && value <= byte.MaxValue => (byte)value,
		NumericKind.Int16 when value >= short.MinValue && value <= short.MaxValue => (short)value,
		NumericKind.UInt16 when value >= ushort.MinValue && value <= ushort.MaxValue => (ushort)value,
		NumericKind.Char when value >= char.MinValue && value <= char.MaxValue => (char)value,
		NumericKind.Int32 when value >= int.MinValue && value <= int.MaxValue => (int)value,
		NumericKind.UInt32 when value >= uint.MinValue && value <= uint.MaxValue => (uint)value,
		NumericKind.Int64 when value >= long.MinValue && value <= long.MaxValue => (long)value,
		NumericKind.UInt64 when value >= ulong.MinValue && value <= ulong.MaxValue => (ulong)value,
		// nint and nuint constants are kept within 32 bits, which every platform holds.
		NumericKind.NInt when value >= int.MinValue && value <= int.MaxValue => (nint)(int)value,
		NumericKind.NUInt when value >= uint.MinValue && value <= uint.MaxValue => (nuint)(uint)value,
		_ => null,
	};

	static Int128 ToInt128(object value) => value switch
	{
		sbyte v => v,
		byte v => v,
		short v => v,
		ushort v => v,
		char v => v,
		int v => v,
		uint v => v,
		long v => v,
		ulong v => v,
		nint v => v,
		nuint v => v,
		_ => throw new InvalidOperationException($"Not an integer constant: {value.GetType()}"),
	};

	static double ToDouble(object value) => value switch
	{
		float f => f,
		double d => d,
		_ => (double)ToInt128(value),
	};
}
