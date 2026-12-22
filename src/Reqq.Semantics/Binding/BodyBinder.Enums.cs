using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Enum operators: C#'s predefined ones (C# spec §12.10.6, §12.11.3, §12.12.6), bound as the
// operator on the underlying numbers between two explicit enumeration conversions, which is
// what C# defines them as: 'E + U' is (E)((U)x + y), 'E - E' is (U)((U)x - (U)y), 'and', 'or',
// 'xor' and 'not' (C#'s & | ^ ~) work bit by bit, and two values of one enum type compare.
// Every one lifts to E?. In a checked context only + and - check their result, as Roslyn
// compiles them; the bitwise operators cannot leave the underlying type's range.
sealed partial class BodyBinder
{
	/// <summary>The enum type of <paramref name="type"/>, or of the nullable it is; <see langword="null"/> for any other type.</summary>
	internal static TypeSymbol? EnumOf(TypeSymbol type) => Conversions.IsEnum(type.WithoutNullable) ? type.WithoutNullable : null;

	/// <summary><c>x op y</c> on an enum, or <see langword="null"/> when neither operand is one, or no enum operator takes them.</summary>
	BoundExpression? BindEnumBinary(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		if (FindEnumBinary(op, left, right) is not { } found)
			return null;
		var (e, lt, rt, result, lifted) = found;

		var u = Conversions.UnderlyingOf(e);
		var value = BindBinary(node, op, ToNumber(left, lt), ToNumber(right, rt));
		if (value.Type.Kind == TypeKind.Error || ReferenceEquals(result, TypeSymbol.Bool))
			return value;
		return EnumConversion(value, lifted ? TypeSymbol.NullableOf(result) : result, op is BinaryOperator.Add or BinaryOperator.Subtract && IsChecked);

		// The operand converted to its parameter type, and from the enum to its number.
		BoundExpression ToNumber(BoundExpression operand, TypeSymbol type)
		{
			var converted = ConvertPlain(operand, lifted ? TypeSymbol.NullableOf(type) : type, operand.Syntax);
			return ReferenceEquals(type, e) ? EnumConversion(converted, lifted ? TypeSymbol.NullableOf(u) : u, isChecked: false) : converted;
		}
	}

	/// <summary>
	/// The enum operator C# has for <c>x op y</c> (its enum, its parameter types without
	/// <c>?</c>, its result, and whether the operands take its lifted form), by the operands'
	/// types and constants alone, reporting nothing: the binder's and the run-time binder's
	/// (<see cref="DynamicOperatorBinder"/>). <see langword="null"/> when neither operand is an enum,
	/// or no enum operator takes them.
	/// </summary>
	internal static (TypeSymbol Enum, TypeSymbol Left, TypeSymbol Right, TypeSymbol Result, bool Lifted)? FindEnumBinary(BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		var le = EnumOf(left.Type);
		var re = EnumOf(right.Type);
		if ((le is null && re is null) || left.Type.IsDynamicOrError || right.Type.IsDynamicOrError)
			return null;

		var lifted = left.Type.IsNullableValue || right.Type.IsNullableValue;
		var e = le ?? re!;
		var u = Conversions.UnderlyingOf(e);
		switch (op)
		{
			case >= BinaryOperator.Equal and <= BinaryOperator.GreaterOrEqual or BinaryOperator.BitwiseAnd or BinaryOperator.BitwiseOr or BinaryOperator.Xor:
				if (!Fits(left, e) || !Fits(right, e))
					return null;
				return (e, e, e, op is >= BinaryOperator.Equal and <= BinaryOperator.GreaterOrEqual ? TypeSymbol.Bool : e, lifted);
			case BinaryOperator.Add when le is not null && Fits(right, u):
				return (e, e, u, e, lifted);
			case BinaryOperator.Add when re is not null && Fits(left, u):
				return (e, u, e, e, lifted);
			case BinaryOperator.Subtract when le is not null && re is not null && Fits(right, e):
				return (e, e, e, u, lifted);
			case BinaryOperator.Subtract when le is not null && Fits(right, u):
				return (e, e, u, e, lifted);
			default:
				return null;
		}

		bool Fits(BoundExpression operand, TypeSymbol type) =>
			Conversions.ClassifyImplicit(operand.Type, lifted ? TypeSymbol.NullableOf(type) : type, operand as BoundLiteral) != ConversionKind.None;
	}

	/// <summary><c>not x</c> on an enum: the complement of its number, as an enum again. <see langword="null"/> for any other operator or operand.</summary>
	BoundExpression? BindEnumUnary(SyntaxNode node, UnaryOperator op, BoundExpression operand)
	{
		if (op != UnaryOperator.LogicalNot || EnumOf(operand.Type) is not { } e)
			return null;
		var lifted = operand.Type.IsNullableValue;
		var u = Conversions.UnderlyingOf(e);
		var value = MakeUnary(node, op, EnumConversion(operand, lifted ? TypeSymbol.NullableOf(u) : u, isChecked: false));
		if (value.Type.Kind == TypeKind.Error)
			return value;
		return EnumConversion(value, lifted ? TypeSymbol.NullableOf(e) : e, isChecked: false);
	}

	/// <summary>An explicit enumeration conversion (or the numeric step of one) to <paramref name="type"/>; a constant folds.</summary>
	BoundExpression EnumConversion(BoundExpression expression, TypeSymbol type, bool isChecked)
	{
		if (ReferenceEquals(expression.Type, type))
			return expression;
		if (expression is BoundLiteral { Value: { } value } && !type.IsNullableValue)
		{
			var converted = Operators.ConvertEnumConstant(value, type, out var error, isChecked);
			if (error != Operators.FoldError.None)
			{
				Report(DiagnosticCode.ConstantOverflow, expression.Syntax, type.Name);
				return new BoundError(expression.Syntax);
			}

			if (converted is not null)
				return new BoundLiteral(expression.Syntax, converted, type);
		}

		return new BoundConversion(expression.Syntax, expression, type, ConversionKind.ExplicitEnum, isChecked);
	}
}
