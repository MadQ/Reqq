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
	internal static bool HasUserOperators(TypeSymbol type)
	{
		var t = type.WithoutNullable;
		return t.Kind == TypeKind.Clr && t.Numeric == NumericKind.None && !t.ClrType.IsEnum
			&& t != TypeSymbol.String && t != TypeSymbol.Bool && t.ClrType != typeof(object);
	}

	/// <summary>The metadata names of a binary operator's methods, the checked one first where there is one and the context is checked.</summary>
	static string[] OperatorNames(BinaryOperator op, bool isChecked)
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
		return @checked is not null && isChecked ? [@checked, regular] : [regular];
	}

	/// <summary>
	/// <c>x op y</c> by a user-defined operator of either operand's type, or <see langword="null"/>
	/// when neither type has one that takes the operands (the predefined operators are next).
	/// </summary>
	BoundExpression? BindUserBinary(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		List<BoundExpression> operands = [left, right];
		if (FindUserBinary(op, operands, IsChecked) is not { } chosen)
			return null;
		if (!CheckOperator(node, chosen, operands))
			return new BoundError(node);
		if (chosen.Tie is not null)
		{
			Report(DiagnosticCode.AmbiguousOperator, node, Operators.Spelling(op), $"{left.Type.Name} and {right.Type.Name}");
			return new BoundError(node);
		}

		return MakeUserOperator(node, chosen.Candidate, chosen.Lifted, operands, WhenNull(op));
	}

	/// <summary>
	/// The user-defined operator for <c>x op y</c> that best takes <paramref name="operands"/>, by
	/// their types (and constants) alone, reporting nothing: the binder's for the operands it binds,
	/// the run-time binder's for the run-time types of <c>dynamic</c> ones
	/// (<see cref="DynamicOperatorBinder"/>), so an operator means the same either way.
	/// <see langword="null"/> when neither type has one that takes them.
	/// </summary>
	internal static OperatorChoice? FindUserBinary(BinaryOperator op, List<BoundExpression> operands, bool isChecked)
	{
		var (left, right) = (operands[0].Type, operands[1].Type);
		if (left.IsDynamicOrError || right.IsDynamicOrError || !(HasUserOperators(left) || HasUserOperators(right)))
			return null;

		var candidates = new List<(Candidate Candidate, bool Lifted)>();
		var names = OperatorNames(op, isChecked);
		AddOperators(candidates, left, names, operands, op, PowerMethods(op, left));
		if (left.WithoutNullable != right.WithoutNullable)
			AddOperators(candidates, right, names, operands, op, []);
		return candidates.Count == 0 ? null : ChooseOperator(candidates, operands);
	}

	/// <summary>
	/// Whether a script may use an operator, which is a member and runs its type's code as any other does; RQ0133 when not. One
	/// of the operands that has the operator, by its own type or a base of it, must be of a granted type, which shows what it
	/// inherits, as with other members. (On a <c>dynamic</c> value a type that is not granted isn't seen in the first place:
	/// <see cref="DynamicBinder.Visible(TypeScope, Type)"/>.)
	/// </summary>
	bool CheckOperator(SyntaxNode node, OperatorChoice chosen, List<BoundExpression> operands)
	{
		var declaring = chosen.Candidate.Method.DeclaringType!;
		TypeSymbol? without = null;
		foreach (var operand in operands)
		{
			var type = operand.Type.WithoutNullable;
			if (type.Kind != TypeKind.Clr || !declaring.IsAssignableFrom(type.ClrType))
				continue;
			if (program.Types.IsGranted(type.ClrType))
				return true;
			without ??= type;
		}

		return without is null || CheckGranted(without, node);
	}
	/// <summary>What a lifted form of <paramref name="op"/> gives when an operand is null: C#'s rule.</summary>
	internal static LiftedNull WhenNull(BinaryOperator op) => op switch
	{
		BinaryOperator.Equal => LiftedNull.Equal,
		BinaryOperator.NotEqual => LiftedNull.NotEqual,
		BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual => LiftedNull.False,
		_ => LiftedNull.Null,
	};

	/// <summary>
	/// <c>-x</c>, <c>+x</c> or <c>not x</c> by a user-defined operator of the operand's type, or
	/// <see langword="null"/> when it has none that takes it. <c>not</c> is the type's <c>~</c>
	/// where it has one, else its <c>!</c>.
	/// </summary>
	BoundExpression? BindUserUnary(SyntaxNode node, UnaryOperator op, BoundExpression operand)
	{
		if (FindUserUnary(op, operand, IsChecked) is not { } chosen)
			return null;
		if (!CheckOperator(node, chosen, [operand]))
			return new BoundError(node);
		if (chosen.Tie is not null)
		{
			Report(DiagnosticCode.AmbiguousOperator, node, OperatorSpelling.Of(op), operand.Type.Name);
			return new BoundError(node);
		}

		return MakeUserOperator(node, chosen.Candidate, chosen.Lifted, [operand], LiftedNull.Null);
	}

	/// <summary>
	/// The user-defined operator for <c>op x</c> that best takes <paramref name="operand"/>, reporting
	/// nothing, for the binder and the run-time binder alike (see <see cref="FindUserBinary"/>).
	/// </summary>
	internal static OperatorChoice? FindUserUnary(UnaryOperator op, BoundExpression operand, bool isChecked)
	{
		if (operand.Type.IsDynamicOrError || !HasUserOperators(operand.Type))
			return null;

		string[][] tries = op switch
		{
			UnaryOperator.Negate => [isChecked ? ["op_CheckedUnaryNegation", "op_UnaryNegation"] : ["op_UnaryNegation"]],
			UnaryOperator.Plus => [["op_UnaryPlus"]],
			_ => [["op_OnesComplement"], ["op_LogicalNot"]],
		};

		List<BoundExpression> operands = [operand];
		foreach (var names in tries)
		{
			var candidates = new List<(Candidate Candidate, bool Lifted)>();
			AddOperators(candidates, operand.Type, names, operands, null, []);
			if (candidates.Count > 0)
				return ChooseOperator(candidates, operands);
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
				if (method.IsSpecialName && Array.IndexOf(names, method.Name) >= 0 && method.GetParameters().Length == operands.Count && Unusable(method, References.ReadOnly) is null)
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
		// An 'in' parameter lifts as its type does, as in C#: the operator sees only values either way.
		var types = Array.ConvertAll(parameters, p => p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType);
		if (!IsPlainValueType(method.ReturnType) || types.Any(t => !IsPlainValueType(t)))
			return null;
		if (op is >= BinaryOperator.Equal and <= BinaryOperator.GreaterOrEqual && method.ReturnType != typeof(bool))
			return null;

		var targets = new TypeSymbol[parameters.Length];
		for (var i = 0; i < parameters.Length; i++)
		{
			targets[i] = TypeSymbol.NullableOf(TypeSymbol.From(types[i]));
			if (Conversions.ClassifyImplicit(operands[i].Type, targets[i], operands[i] as BoundLiteral) == ConversionKind.None)
				return null;
		}

		return new Candidate(method, parameters, false, false, targets);

		static bool IsPlainValueType(Type type) => type.IsValueType && Nullable.GetUnderlyingType(type) is null && type != typeof(void);
	}

	/// <summary>An operator overload resolution chose, its lifted form or not, and another as good when there is one: then the choice is ambiguous.</summary>
	internal readonly record struct OperatorChoice(Candidate Candidate, bool Lifted, Candidate? Tie);

	/// <summary>The best of the candidates for the operands, with a tie when another is as good.</summary>
	static OperatorChoice ChooseOperator(List<(Candidate Candidate, bool Lifted)> candidates, List<BoundExpression> operands)
	{
		var best = candidates[0];
		foreach (var candidate in candidates)
			if (Compare(candidate.Candidate, best.Candidate, operands) > 0)
				best = candidate;
		foreach (var other in candidates)
			if (other != best && Compare(best.Candidate, other.Candidate, operands) <= 0)
				return new(best.Candidate, best.Lifted, other.Candidate);
		return new(best.Candidate, best.Lifted, null);
	}

	/// <summary>
	/// A user-defined conversion as the calls it is: a standard conversion to the operator's
	/// source type, the operator (or its lifted form), and a standard conversion to
	/// <paramref name="type"/>. For an explicit conversion the standard ones may be explicit too.
	/// The place expects <paramref name="type"/>, not an enum the operator takes, so no RQ0208 is due (<see cref="ConvertPlain"/>).
	/// </summary>
	BoundExpression UserConversion(BoundExpression expression, TypeSymbol type, Conversions.UserConversion conversion, SyntaxNode where, bool isExplicit = false)
	{
		// A conversion a type defines *from* itself runs the code of the value the script holds: a member, which needs the type's
		// grant. One *to* a type that is not granted stays: only a member the host did grant can ask for such a value
		// (LINQ to XML's 'Element("name")' takes an XName).
		var from = expression.Type.WithoutNullable;
		if (from.Kind == TypeKind.Clr && conversion.Method.DeclaringType!.IsAssignableFrom(from.ClrType) && !CheckGranted(from, where))
			return new BoundError(expression.Syntax);

		var source = isExplicit ? ConvertExplicitly(expression, conversion.Source, where) : ConvertPlain(expression, conversion.Source, where);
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
			arguments.Add(ConvertPlain(operands[i], chosen.Targets[i], operands[i].Syntax));
		if (!lifted)
			return new BoundMethodCall(node, null, method, arguments.MoveToImmutable());

		var result = TypeSymbol.From(method.ReturnType);
		var type = whenNull == LiftedNull.Null ? TypeSymbol.NullableOf(result) : result;
		return new BoundLiftedOperator(node, method, arguments.MoveToImmutable(), type, whenNull);
	}
}
