using System.Numerics;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Interpreter;

// Typed closures: an operator, negation or conversion on numeric types that are not nullable, and
// the bool operators, evaluate to their own .NET type, so an expression like i * 3 % 7 is three
// closures doing checked(a * b) and a % b on ints, with no ReqqValue between them and no switch on
// the operator or the type. A ReqqValue is made only where the value leaves for a slot, a call or
// another operator (Box). The operators are C#'s own on a type parameter, as in Arithmetic and
// NumericConversions, so the results are theirs.
sealed partial class ClosureCompiler
{
	/// <summary>Whether <paramref name="type"/> is a numeric type with typed operators: one of <see cref="NumericKinds.Arithmetic"/>, not nullable.</summary>
	static bool HasOperators(TypeSymbol type) => IsPlainNumeric(type) && type.Numeric is >= NumericKind.Int32 and <= NumericKind.Decimal;

	/// <summary>Whether <paramref name="type"/> is a predefined numeric type, not nullable.</summary>
	static bool IsPlainNumeric(TypeSymbol type) => type.Kind == TypeKind.Clr && !type.IsNullableValue && type.IsNumeric;

	static bool IsComparison(BinaryOperator op) => op is >= BinaryOperator.Equal and <= BinaryOperator.GreaterOrEqual;

	/// <summary>Whether <paramref name="expression"/> is numeric work the typed closures do: its value is of its own (numeric) type.</summary>
	static bool IsTypedNumeric(BoundExpression expression) => expression switch
	{
		BoundBinary binary => !IsComparison(binary.Operator) && binary.Operator is not (BinaryOperator.LogicalAnd or BinaryOperator.LogicalOr)
			&& HasOperators(binary.OperandType) && binary.Type == binary.OperandType,
		BoundUnary unary => unary.Operator != UnaryOperator.LogicalNot && HasOperators(unary.Operand.Type) && unary.Type == unary.Operand.Type,
		BoundConversion conversion => conversion.Kind is ConversionKind.ImplicitNumeric or ConversionKind.ImplicitConstant or ConversionKind.ExplicitNumeric
			&& IsPlainNumeric(conversion.Operand.Type) && IsPlainNumeric(conversion.Type) && conversion.Operand.Type.Numeric != conversion.Type.Numeric,
		_ => false,
	};

	/// <summary>Whether <paramref name="expression"/> is <c>bool</c> work the typed closures do (see <see cref="Bool"/>).</summary>
	static bool IsTypedBool(BoundExpression expression) => expression switch
	{
		BoundBinary binary => (IsComparison(binary.Operator) && HasOperators(binary.OperandType)) || binary.OperandType == TypeSymbol.Bool,
		BoundUnary unary => unary.Operator == UnaryOperator.LogicalNot && unary.Operand.Type == TypeSymbol.Bool,
		_ => false,
	};

	/// <summary><paramref name="expression"/>, whose type is <typeparamref name="T"/>, evaluated to a <typeparamref name="T"/>.</summary>
	Eval<T> Typed<T>(BoundExpression expression)
	{
		nesting++;
		return Nested(TypedCode<T>(expression));
	}

	Eval<T> TypedCode<T>(BoundExpression expression)
	{
		switch (expression)
		{
			case BoundTraced traced when !tracing:
				return Typed<T>(traced.Value);
			case BoundVariable { Variable: { IsCaptured: false } variable }:
			{
				var slot = variable.Slot;
				if (variable.Owner is null)
					return m => ReqqValue.To<T>(m.Globals[slot]);
				return m => ReqqValue.To<T>(m.Stack[m.Base + slot]);
			}
			case BoundLiteral literal:
			{
				var value = ReqqValue.To<T>(LiteralValue(literal));
				return m => value;
			}
			case var _ when IsTypedNumeric(expression):
				return (Eval<T>)TypedNumeric(expression);
			default:
			{
				var value = Expression(expression);
				return m => ReqqValue.To<T>(value(m));
			}
		}
	}

	/// <summary>The typed closure of numeric work (<see cref="IsTypedNumeric"/>): an <see cref="Eval{T}"/> of its type.</summary>
	Delegate TypedNumeric(BoundExpression expression) => expression switch
	{
		BoundBinary binary => binary.OperandType.Numeric switch
		{
			NumericKind.Int32 => IntegerBinary<int>(binary),
			NumericKind.UInt32 => IntegerBinary<uint>(binary),
			NumericKind.NInt => IntegerBinary<nint>(binary),
			NumericKind.NUInt => IntegerBinary<nuint>(binary),
			NumericKind.Int64 => IntegerBinary<long>(binary),
			NumericKind.UInt64 => IntegerBinary<ulong>(binary),
			NumericKind.Single => FloatingBinary<float>(binary),
			NumericKind.Double => FloatingBinary<double>(binary),
			_ => DecimalBinary(binary),
		},
		BoundUnary unary => unary.Operand.Type.Numeric switch
		{
			NumericKind.Int32 => IntegerUnary<int>(unary),
			NumericKind.UInt32 => IntegerUnary<uint>(unary),
			NumericKind.NInt => IntegerUnary<nint>(unary),
			NumericKind.NUInt => IntegerUnary<nuint>(unary),
			NumericKind.Int64 => IntegerUnary<long>(unary),
			NumericKind.UInt64 => IntegerUnary<ulong>(unary),
			NumericKind.Single => SignedUnary<float>(unary),
			NumericKind.Double => SignedUnary<double>(unary),
			_ => SignedUnary<decimal>(unary),
		},
		BoundConversion conversion => conversion.Type.Numeric switch
		{
			NumericKind.SByte => ConvertTo<sbyte>(conversion),
			NumericKind.Byte => ConvertTo<byte>(conversion),
			NumericKind.Int16 => ConvertTo<short>(conversion),
			NumericKind.UInt16 => ConvertTo<ushort>(conversion),
			NumericKind.Char => ConvertTo<char>(conversion),
			NumericKind.Int32 => ConvertTo<int>(conversion),
			NumericKind.UInt32 => ConvertTo<uint>(conversion),
			NumericKind.NInt => ConvertTo<nint>(conversion),
			NumericKind.NUInt => ConvertTo<nuint>(conversion),
			NumericKind.Int64 => ConvertTo<long>(conversion),
			NumericKind.UInt64 => ConvertTo<ulong>(conversion),
			NumericKind.Single => ConvertTo<float>(conversion),
			NumericKind.Double => ConvertTo<double>(conversion),
			_ => ConvertTo<decimal>(conversion),
		},
		_ => throw new InvalidOperationException($"Not typed numeric work: {expression.GetType().Name}."),
	};

	/// <summary>Numeric work (<see cref="IsTypedNumeric"/>) as a <see cref="ReqqValue"/>, for where one is needed.</summary>
	Eval<ReqqValue> Boxed(BoundExpression expression) => expression.Type.Numeric switch
	{
		NumericKind.SByte => Box(Typed<sbyte>(expression)),
		NumericKind.Byte => Box(Typed<byte>(expression)),
		NumericKind.Int16 => Box(Typed<short>(expression)),
		NumericKind.UInt16 => Box(Typed<ushort>(expression)),
		NumericKind.Char => Box(Typed<char>(expression)),
		NumericKind.Int32 => Box(Typed<int>(expression)),
		NumericKind.UInt32 => Box(Typed<uint>(expression)),
		NumericKind.NInt => Box(Typed<nint>(expression)),
		NumericKind.NUInt => Box(Typed<nuint>(expression)),
		NumericKind.Int64 => Box(Typed<long>(expression)),
		NumericKind.UInt64 => Box(Typed<ulong>(expression)),
		NumericKind.Single => Box(Typed<float>(expression)),
		NumericKind.Double => Box(Typed<double>(expression)),
		_ => Box(Typed<decimal>(expression)),
	};

	static Eval<ReqqValue> Box<T>(Eval<T> value) => m => ReqqValue.Of(value(m));

	// ── Operators ───────────────────────────────────────────────────────────────────

	Eval<T> IntegerBinary<T>(BoundBinary binary) where T : IBinaryInteger<T>
	{
		var left = Typed<T>(binary.Left);
		if (binary.Operator is BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight)
		{
			// The count is an int, masked to the type's width as C# masks it; a shift never overflows.
			var count = Typed<int>(binary.Right);
			return binary.Operator switch
			{
				BinaryOperator.ShiftLeft => m => left(m) << count(m),
				BinaryOperator.ShiftRight => m => left(m) >> count(m),
				_ => m => left(m) >>> count(m),
			};
		}

		var right = Typed<T>(binary.Right);
		var isChecked = binary.IsChecked;
		return binary.Operator switch
		{
			BinaryOperator.Add => isChecked ? m => checked(left(m) + right(m)) : m => unchecked(left(m) + right(m)),
			BinaryOperator.Subtract => isChecked ? m => checked(left(m) - right(m)) : m => unchecked(left(m) - right(m)),
			BinaryOperator.Multiply => isChecked ? m => checked(left(m) * right(m)) : m => unchecked(left(m) * right(m)),
			BinaryOperator.Divide => m => left(m) / right(m),
			BinaryOperator.Remainder => m => left(m) % right(m),
			BinaryOperator.Power => m => Arithmetic.IntegerPower(left(m), right(m), isChecked),
			BinaryOperator.BitwiseAnd => m => left(m) & right(m),
			BinaryOperator.BitwiseOr => m => left(m) | right(m),
			BinaryOperator.Xor => m => left(m) ^ right(m),
			_ => throw new InvalidOperationException($"No predefined operator {binary.Operator} on {typeof(T).Name}."),
		};
	}

	Eval<T> FloatingBinary<T>(BoundBinary binary) where T : IFloatingPointIeee754<T>
	{
		var left = Typed<T>(binary.Left);
		var right = Typed<T>(binary.Right);
		return binary.Operator switch
		{
			BinaryOperator.Add => m => left(m) + right(m),
			BinaryOperator.Subtract => m => left(m) - right(m),
			BinaryOperator.Multiply => m => left(m) * right(m),
			BinaryOperator.Divide => m => left(m) / right(m),
			BinaryOperator.Remainder => m => left(m) % right(m),
			BinaryOperator.Power => m => T.Pow(left(m), right(m)),
			_ => throw new InvalidOperationException($"No predefined operator {binary.Operator} on {typeof(T).Name}."),
		};
	}

	Eval<decimal> DecimalBinary(BoundBinary binary)
	{
		var left = Typed<decimal>(binary.Left);
		var right = Typed<decimal>(binary.Right);
		return binary.Operator switch
		{
			BinaryOperator.Add => m => left(m) + right(m),
			BinaryOperator.Subtract => m => left(m) - right(m),
			BinaryOperator.Multiply => m => left(m) * right(m),
			BinaryOperator.Divide => m => left(m) / right(m),
			BinaryOperator.Remainder => m => left(m) % right(m),
			BinaryOperator.Power => m => Arithmetic.DecimalPower(left(m), right(m)),
			_ => throw new InvalidOperationException($"No predefined operator {binary.Operator} on decimal."),
		};
	}

	Eval<T> IntegerUnary<T>(BoundUnary unary) where T : IBinaryInteger<T>
	{
		var operand = Typed<T>(unary.Operand);
		return unary.Operator switch
		{
			UnaryOperator.Negate => unary.IsChecked ? m => checked(-operand(m)) : m => unchecked(-operand(m)),
			UnaryOperator.Complement => m => ~operand(m),
			_ => operand,
		};
	}

	/// <summary>Unary <c>-</c> and <c>+</c> on a floating-point type or <c>decimal</c>.</summary>
	Eval<T> SignedUnary<T>(BoundUnary unary) where T : IUnaryNegationOperators<T, T>
	{
		var operand = Typed<T>(unary.Operand);
		if (unary.Operator == UnaryOperator.Negate)
			return m => -operand(m);
		return operand;
	}

	/// <summary>A numeric conversion to <typeparamref name="T"/>, checked as <see cref="NumericConversions"/> checks it: when the conversion is, and always to or from <c>decimal</c>.</summary>
	Eval<T> ConvertTo<T>(BoundConversion conversion) where T : INumberBase<T>
	{
		var from = conversion.Operand.Type.Numeric;
		var isChecked = conversion.IsChecked || from == NumericKind.Decimal || typeof(T) == typeof(decimal);
		var operand = conversion.Operand;
		return from switch
		{
			NumericKind.SByte => ConvertFrom<sbyte, T>(operand, isChecked),
			NumericKind.Byte => ConvertFrom<byte, T>(operand, isChecked),
			NumericKind.Int16 => ConvertFrom<short, T>(operand, isChecked),
			NumericKind.UInt16 => ConvertFrom<ushort, T>(operand, isChecked),
			NumericKind.Char => ConvertFrom<char, T>(operand, isChecked),
			NumericKind.Int32 => ConvertFrom<int, T>(operand, isChecked),
			NumericKind.UInt32 => ConvertFrom<uint, T>(operand, isChecked),
			NumericKind.NInt => ConvertFrom<nint, T>(operand, isChecked),
			NumericKind.NUInt => ConvertFrom<nuint, T>(operand, isChecked),
			NumericKind.Int64 => ConvertFrom<long, T>(operand, isChecked),
			NumericKind.UInt64 => ConvertFrom<ulong, T>(operand, isChecked),
			NumericKind.Single => ConvertFrom<float, T>(operand, isChecked),
			NumericKind.Double => ConvertFrom<double, T>(operand, isChecked),
			_ => ConvertFrom<decimal, T>(operand, isChecked),
		};
	}

	Eval<T> ConvertFrom<TFrom, T>(BoundExpression operand, bool isChecked) where TFrom : INumberBase<TFrom> where T : INumberBase<T>
	{
		var value = Typed<TFrom>(operand);
		if (isChecked)
			return m => T.CreateChecked(value(m));
		return m => T.CreateTruncating(value(m));
	}

	// ── bool ────────────────────────────────────────────────────────────────────────

	/// <summary>
	/// A <c>bool</c> expression, evaluated to a bool: comparisons of numbers, the operators on
	/// <c>bool</c> (<c>and</c> and <c>or</c> short-circuit), and the tests, typed; anything else read
	/// from its <see cref="ReqqValue"/>.
	/// </summary>
	Eval<bool> Bool(BoundExpression expression)
	{
		nesting++;
		return Nested(BoolCode(expression));
	}

	Eval<bool> BoolCode(BoundExpression expression)
	{
		switch (expression)
		{
			case BoundVariable or BoundLiteral:
				return Typed<bool>(expression);
			case BoundBinary binary when IsComparison(binary.Operator) && HasOperators(binary.OperandType):
				return Comparison(binary);
			case BoundBinary binary when binary.OperandType == TypeSymbol.Bool:
			{
				var left = Bool(binary.Left);
				var right = Bool(binary.Right);
				return binary.Operator switch
				{
					BinaryOperator.LogicalAnd => m => left(m) && right(m),
					BinaryOperator.LogicalOr => m => left(m) || right(m),
					BinaryOperator.Equal => m => left(m) == right(m),
					_ => m => left(m) != right(m), // <> and xor
				};
			}
			case BoundUnary { Operator: UnaryOperator.LogicalNot } unary when unary.Operand.Type == TypeSymbol.Bool:
			{
				var operand = Bool(unary.Operand);
				return m => !operand(m);
			}
			case BoundTraced traced when traced.Value.Type == TypeSymbol.Bool:
				return TracedBool(traced);
			case BoundIsNull isNull:
			{
				var operand = Expression(isNull.Operand);
				if (isNull.Negated)
					return m => !operand(m).IsNull;
				return m => operand(m).IsNull;
			}
			default:
			{
				var value = Expression(expression);
				return m => value(m).AsBoolean;
			}
		}
	}

	Eval<bool> Comparison(BoundBinary binary) => binary.OperandType.Numeric switch
	{
		NumericKind.Int32 => Compare<int>(binary),
		NumericKind.UInt32 => Compare<uint>(binary),
		NumericKind.NInt => Compare<nint>(binary),
		NumericKind.NUInt => Compare<nuint>(binary),
		NumericKind.Int64 => Compare<long>(binary),
		NumericKind.UInt64 => Compare<ulong>(binary),
		NumericKind.Single => Compare<float>(binary),
		NumericKind.Double => Compare<double>(binary),
		_ => Compare<decimal>(binary),
	};

	/// <summary>A comparison with C#'s results, NaN included: every ordered comparison with NaN is false, <c>&lt;&gt;</c> true.</summary>
	Eval<bool> Compare<T>(BoundBinary binary) where T : IComparisonOperators<T, T, bool>
	{
		var left = Typed<T>(binary.Left);
		var right = Typed<T>(binary.Right);
		return binary.Operator switch
		{
			BinaryOperator.Equal => m => left(m) == right(m),
			BinaryOperator.NotEqual => m => left(m) != right(m),
			BinaryOperator.Less => m => left(m) < right(m),
			BinaryOperator.LessOrEqual => m => left(m) <= right(m),
			BinaryOperator.Greater => m => left(m) > right(m),
			_ => m => left(m) >= right(m),
		};
	}
}
