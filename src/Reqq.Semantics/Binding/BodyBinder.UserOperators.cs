using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// User-defined operators: C#'s rules (C# spec §12.4.4–§12.4.8). The candidates come from both
// operands' types: the operators of the type itself, or of its nearest base type that has an
// applicable one. When there are any, overload resolution picks among them and the predefined
// operators are not considered; when there are none, the predefined operators are. An operator
// on non-nullable value types also has a lifted form on their nullable forms.
//
// In a checked context (Reqq's default) a type's checked operator ('operator checked +') is
// preferred to the regular one with the same parameters, as C# prefers it in a checked block.
sealed partial class BodyBinder
{
	/// <summary>
	/// Whether operators on <paramref name="type"/> come from its own declarations rather than
	/// from the predefined ones: a .NET type that is not a number, <c>bool</c>, <c>string</c>, an
	/// enum or <c>object</c>.
	/// </summary>
	static bool HasUserOperators(TypeSymbol type)
	{
		var t = type.WithoutNullable;
		return t.Kind == TypeKind.Clr && t.Numeric == NumericKind.None && !t.ClrType.IsEnum
			&& t != TypeSymbol.String && t != TypeSymbol.Bool && t.ClrType != typeof(object);
	}

	/// <summary>The metadata names of a binary operator's methods, the checked one first where there is one and the context is checked.</summary>
	string[] OperatorNames(BinaryOperator op)
	{
		var (regular, @checked) = op switch
		{
			BinaryOperator.Add => ("op_Addition", "op_CheckedAddition"),
			BinaryOperator.Subtract => ("op_Subtraction", "op_CheckedSubtraction"),
			BinaryOperator.Multiply => ("op_Multiply", "op_CheckedMultiply"),
			BinaryOperator.Divide => ("op_Division", "op_CheckedDivision"),
			BinaryOperator.Remainder => ("op_Modulus", null),
			BinaryOperator.BitwiseAnd => ("op_BitwiseAnd", null),
			BinaryOperator.BitwiseOr => ("op_BitwiseOr", null),
			BinaryOperator.Xor => ("op_ExclusiveOr", null),
			BinaryOperator.ShiftLeft => ("op_LeftShift", null),
			BinaryOperator.ShiftRight => ("op_RightShift", null),
			BinaryOperator.UnsignedShiftRight => ("op_UnsignedRightShift", null),
			BinaryOperator.Equal => ("op_Equality", null),
			BinaryOperator.NotEqual => ("op_Inequality", null),
			BinaryOperator.Less => ("op_LessThan", null),
			BinaryOperator.LessOrEqual => ("op_LessThanOrEqual", null),
			BinaryOperator.Greater => ("op_GreaterThan", null),
			BinaryOperator.GreaterOrEqual => ("op_GreaterThanOrEqual", null),
			_ => ((string?)null, (string?)null),
		};
		if (regular is null)
			return [];
		return @checked is not null && IsChecked ? [@checked, regular] : [regular];
	}

	/// <summary>
	/// <c>x op y</c> by a user-defined operator of either operand's type, or <see langword="null"/>
	/// when neither type has one that takes the operands (the predefined operators are next).
	/// </summary>
	BoundExpression? BindUserBinary(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		if (left.Type.IsDynamicOrError || right.Type.IsDynamicOrError || !(HasUserOperators(left.Type) || HasUserOperators(right.Type)))
			return null;

		List<BoundExpression> operands = [left, right];
		var candidates = new List<(Candidate Candidate, bool Lifted)>();
		var names = OperatorNames(op);
		AddOperators(candidates, left.Type, names, operands, op, PowerMethods(op, left.Type));
		if (!ReferenceEquals(left.Type.WithoutNullable, right.Type.WithoutNullable))
			AddOperators(candidates, right.Type, names, operands, op, []);
		if (candidates.Count == 0)
			return null;

		var chosen = Choose(node, candidates, operands, Operators.Spelling(op), $"{left.Type.Name} and {right.Type.Name}");
		if (chosen is not { } c)
			return new BoundError(node);
		return MakeUserOperator(node, c.Candidate, c.Lifted, operands, op switch
		{
			BinaryOperator.Equal => LiftedNull.Equal,
			BinaryOperator.NotEqual => LiftedNull.NotEqual,
			BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual => LiftedNull.False,
			_ => LiftedNull.Null,
		});
	}

	/// <summary>
	/// <c>-x</c>, <c>+x</c> or <c>not x</c> by a user-defined operator of the operand's type, or
	/// <see langword="null"/> when it has none that takes it. <c>not</c> is the type's <c>~</c>
	/// where it has one, else its <c>!</c>.
	/// </summary>
	BoundExpression? BindUserUnary(SyntaxNode node, UnaryOperator op, BoundExpression operand)
	{
		if (operand.Type.IsDynamicOrError || !HasUserOperators(operand.Type))
			return null;

		string[][] tries = op switch
		{
			UnaryOperator.Negate => [IsChecked ? ["op_CheckedUnaryNegation", "op_UnaryNegation"] : ["op_UnaryNegation"]],
			UnaryOperator.Plus => [["op_UnaryPlus"]],
			_ => [["op_OnesComplement"], ["op_LogicalNot"]],
		};

		List<BoundExpression> operands = [operand];
		foreach (var names in tries)
		{
			var candidates = new List<(Candidate Candidate, bool Lifted)>();
			AddOperators(candidates, operand.Type, names, operands, null, []);
			if (candidates.Count == 0)
				continue;

			var spelling = op switch { UnaryOperator.Negate => "-", UnaryOperator.Plus => "+", _ => "not" };
			var chosen = Choose(node, candidates, operands, spelling, operand.Type.Name);
			if (chosen is not { } c)
				return new BoundError(node);
			return MakeUserOperator(node, c.Candidate, c.Lifted, operands, LiftedNull.Null);
		}

		return null;
	}

	/// <summary><c>**</c> on a <c>BigInteger</c> is <c>BigInteger.Pow</c> (numeric model §5), resolved like an operator of the type.</summary>
	static MethodInfo[] PowerMethods(BinaryOperator op, TypeSymbol left) =>
		op == BinaryOperator.Power && left.WithoutNullable.ClrType == typeof(BigInteger)
			? [typeof(BigInteger).GetMethod(nameof(BigInteger.Pow), [typeof(BigInteger), typeof(int)])!]
			: [];

	/// <summary>
	/// Adds the operators of <paramref name="type"/> named <paramref name="names"/> that take the
	/// operands, in normal or lifted form: those of the type itself, or else of its nearest base
	/// type that has any (C# spec §12.4.6). A checked operator hides the regular one with the
	/// same parameters. Candidates already added (from the other operand's type) are not repeated.
	/// </summary>
	static void AddOperators(List<(Candidate Candidate, bool Lifted)> candidates, TypeSymbol type, string[] names, List<BoundExpression> operands, BinaryOperator? op, MethodInfo[] extra)
	{
		if (!HasUserOperators(type))
			return;

		for (var t = type.WithoutNullable.ClrType; t is not null && t != typeof(object); t = t.BaseType)
		{
			var declared = new List<MethodInfo>(extra);
			extra = [];
			foreach (var method in t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
				if (method.IsSpecialName && Array.IndexOf(names, method.Name) >= 0 && method.GetParameters().Length == operands.Count && Unusable(method) is null)
					declared.Add(method);

			var found = false;
			foreach (var method in declared)
			{
				if (names.Length > 1 && method.Name == names[1] && declared.Any(c => c.Name == names[0] && SameParameters(c, method)))
					continue;
				if (candidates.Any(c => c.Candidate.Method == method))
				{
					found = true;
					continue;
				}

				if (Applicable(method, operands, expanded: false) is { } normal)
				{
					candidates.Add((normal, false));
					found = true;
				}
				else if (Lifted(method, operands, op) is { } lifted)
				{
					candidates.Add((lifted, true));
					found = true;
				}
			}

			if (found)
				return;
		}

		static bool SameParameters(MethodInfo a, MethodInfo b) =>
			a.GetParameters().Select(p => p.ParameterType).SequenceEqual(b.GetParameters().Select(p => p.ParameterType));
	}

	/// <summary>
	/// The lifted form of <paramref name="method"/> as a candidate for the operands, or
	/// <see langword="null"/> when it has none or it does not take them. A lifted form exists when
	/// the parameters and the result are non-nullable value types; for a comparison the result
	/// must be <c>bool</c>, and stays <c>bool</c>.
	/// </summary>
	static Candidate? Lifted(MethodInfo method, List<BoundExpression> operands, BinaryOperator? op)
	{
		var parameters = method.GetParameters();
		if (!IsPlainValueType(method.ReturnType) || parameters.Any(p => !IsPlainValueType(p.ParameterType)))
			return null;
		if (op is >= BinaryOperator.Equal and <= BinaryOperator.GreaterOrEqual && method.ReturnType != typeof(bool))
			return null;

		var targets = new TypeSymbol[parameters.Length];
		for (var i = 0; i < parameters.Length; i++)
		{
			targets[i] = TypeSymbol.NullableOf(TypeSymbol.From(parameters[i].ParameterType));
			if (Conversions.ClassifyImplicit(operands[i].Type, targets[i], operands[i] as BoundLiteral) == ConversionKind.None)
				return null;
		}

		return new Candidate(method, parameters, false, false, targets);

		static bool IsPlainValueType(Type type) => type.IsValueType && Nullable.GetUnderlyingType(type) is null && type != typeof(void);
	}

	/// <summary>The best of the candidates for the operands; <see langword="null"/>, with a diagnostic, when several are equally good.</summary>
	(Candidate Candidate, bool Lifted)? Choose(SyntaxNode node, List<(Candidate Candidate, bool Lifted)> candidates, List<BoundExpression> operands, string spelling, string types)
	{
		var best = candidates[0];
		foreach (var candidate in candidates)
			if (Compare(candidate.Candidate, best.Candidate, operands) > 0)
				best = candidate;
		foreach (var other in candidates)
		{
			if (other != best && Compare(best.Candidate, other.Candidate, operands) <= 0)
			{
				Report(DiagnosticCode.AmbiguousOperator, node, spelling, types);
				return null;
			}
		}

		return best;
	}

	/// <summary>
	/// A user-defined conversion as the calls it is: a standard conversion to the operator's
	/// source type, the operator (or its lifted form), and a standard conversion to
	/// <paramref name="type"/>. For an explicit conversion the standard ones may be explicit too.
	/// </summary>
	BoundExpression UserConversion(BoundExpression expression, TypeSymbol type, Conversions.UserConversion conversion, SyntaxNode where, bool isExplicit = false)
	{
		var source = isExplicit ? ConvertExplicitly(expression, conversion.Source, where) : Convert(expression, conversion.Source, where);
		if (source.Type.Kind == TypeKind.Error)
			return source;

		BoundExpression call = conversion.Lifted
			? new BoundLiftedOperator(expression.Syntax, conversion.Method, [source], conversion.Target, LiftedNull.Null)
			: new BoundMethodCall(expression.Syntax, null, conversion.Method, [source]);
		return isExplicit ? ConvertExplicitly(call, type, where) : Convert(call, type, where);
	}

	/// <summary>The call of the chosen operator: a static method call, or its lifted form.</summary>
	BoundExpression MakeUserOperator(SyntaxNode node, Candidate chosen, bool lifted, List<BoundExpression> operands, LiftedNull whenNull)
	{
		var method = (MethodInfo)chosen.Method;
		var arguments = ImmutableArray.CreateBuilder<BoundExpression>(operands.Count);
		for (var i = 0; i < operands.Count; i++)
			arguments.Add(Convert(operands[i], chosen.Targets[i], operands[i].Syntax));
		if (!lifted)
			return new BoundMethodCall(node, null, method, arguments.MoveToImmutable());

		var result = TypeSymbol.From(method.ReturnType);
		var type = whenNull == LiftedNull.Null ? TypeSymbol.NullableOf(result) : result;
		return new BoundLiftedOperator(node, method, arguments.MoveToImmutable(), type, whenNull);
	}
}
