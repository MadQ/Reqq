using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Enum members without the enum's name (.NET interop §2, Enums): 'day as DayOfWeek = Monday'. A name that is
// nothing in the script, where a value is on its way to a conversion or beside an enum, waits for its enum as an
// unbound lambda waits for its delegate type (BoundUnboundEnum). What it becomes is the literal 'DayOfWeek.Monday'
// is, so the tiers see nothing new. A name that is a value of the script as well as a member of the enum its place
// expects is RQ0208: neither reading is chosen silently.
sealed partial class BodyBinder
{
	/// <summary>The name <see cref="BindMember"/> is binding, which may be an enum member's.</summary>
	SyntaxNode? enumSite;

	/// <summary>Set while an array or dictionary literal takes its elements' own type: no enum is expected of them.</summary>
	bool ownTypes;

	/// <summary>The last comparison with an enum that was bound, and the enum: what 'style = Bold or Italic' got wrong (<see cref="HintedAtParentheses"/>).</summary>
	(SyntaxNode Node, TypeSymbol Enum)? compared;

	/// <summary>The enum operands of each <c>and</c>, <c>or</c>, <c>xor</c> and <c>not</c> that has some, for <see cref="ClashIn"/>.</summary>
	Dictionary<SyntaxNode, List<BoundExpression>>? enumOperands;

	/// <summary>Whether a name at <paramref name="node"/> may be left for an enum to give it a meaning.</summary>
	bool IsEnumSite(SyntaxNode node) => IsGroupSite(node) || enumSite is { } site && site.Equals(node);

	/// <summary>
	/// A value where an enum may be expected but no delegate or collection: an operand, a constant's value. A name that is
	/// nothing in the script stays unbound, alone or under <c>and</c>, <c>or</c>, <c>xor</c> and <c>not</c>; anything else is
	/// <see cref="BindExpression"/>.
	/// </summary>
	BoundExpression BindMember(SyntaxNode node, bool allowVoid = false)
	{
		var inner = Unparenthesized(node);
		switch (inner.Kind)
		{
			case NodeKind.Name when !inner.IsMissing:
				var saved = enumSite;
				enumSite = inner;
				try
				{
					return BindExpression(node, allowVoid);
				}
				finally
				{
					enumSite = saved;
				}
			case NodeKind.Unary when !inner.IsMissing && inner.TokenKind is not (TokenKind.Minus or TokenKind.Plus):
			{
				var operand = BindMember(inner.Children[0]);
				NoteEnumOperands(inner, operand);
				return operand is BoundUnboundEnum ? new BoundEnumOperation(inner, this, default, operand, null) : MakeUnary(inner, UnaryOperator.LogicalNot, operand);
			}
			case NodeKind.Binary when !inner.IsMissing && inner.Keyword is Keyword.And or Keyword.Or or Keyword.Xor:
			{
				if (inner.Keyword != Keyword.Xor && BindPatternChain(inner) is { } pattern)
					return pattern;
				var op = inner.Keyword switch { Keyword.And => BinaryOperator.BitwiseAnd, Keyword.Or => BinaryOperator.BitwiseOr, _ => BinaryOperator.Xor };
				var left = BindMember(inner.Children[0]);
				var right = BindMember(inner.Children[1]);
				NoteEnumOperands(inner, left, right);
				// With an operand whose type settles it, an enum or a bool, it is an operator like any other.
				return left is BoundUnboundEnum && Waits(right) || right is BoundUnboundEnum && Waits(left)
					? new BoundEnumOperation(inner, this, op, left, right)
					: BindBinary(inner, op, left, right);
			}
			default:
				return BindExpression(node, allowVoid);
		}

		static bool Waits(BoundExpression operand) =>
			operand is BoundUnboundEnum || operand.Type.Kind != TypeKind.Error && operand.Type != TypeSymbol.Bool && EnumOf(operand.Type) is null;
	}

	/// <summary>The value of the member <paramref name="name"/> of the enum <paramref name="type"/>, or <see langword="null"/> when it has none.</summary>
	internal static object? EnumMember(TypeSymbol type, string name) =>
		type.ClrType.GetField(name, BindingFlags.Public | BindingFlags.Static) is { IsLiteral: true } field ? field.GetValue(null) : null;

	/// <summary>
	/// Whether <paramref name="value"/> is a value of the script read by a name that is also a member of
	/// <paramref name="type"/>, the enum its place expects. Not a constant that is that very member, where both readings agree.
	/// </summary>
	static bool Clashes(BoundExpression value, TypeSymbol type)
	{
		if (value.Syntax is not { Kind: NodeKind.Name } name || EnumMember(type, name.Text) is not { } member)
			return false;
		return value switch
		{
			BoundVariable { Variable: var variable } => variable.Name == name.Text, // not a temporary that holds it
			BoundMethodCall { Receiver: BoundEnvironment } => true, // a name the host exposed
			// The constant 0 is every enum's.
			BoundLiteral { Value: var constant } literal => !(Equals(constant, member)
				|| Conversions.ClassifyImplicit(literal.Type, type, literal) == ConversionKind.ImplicitConstant && Equals(Enum.ToObject(type.ClrType, 0), member)),
			_ => false,
		};
	}

	/// <summary>
	/// The name in <paramref name="value"/> that <see cref="Clashes"/> with a member of <paramref name="type"/>: itself, or an
	/// operand under the <c>and</c>, <c>or</c>, <c>xor</c> or <c>not</c> it is, which pass the enum down.
	/// </summary>
	SyntaxNode? ClashIn(BoundExpression value, TypeSymbol? type)
	{
		// An error's clash, if that is what it is, was reported.
		if (type is null || value.Type.Kind == TypeKind.Error)
			return null;
		if (enumOperands is not null && enumOperands.TryGetValue(value.Syntax, out var operands))
		{
			foreach (var operand in operands)
				if (ClashIn(operand, type) is { } name)
					return name;
			return null;
		}

		return Clashes(value, type) ? value.Syntax : null;
	}

	/// <summary>
	/// Keeps the enum operands of the operator at <paramref name="node"/> as they were bound: once it is one, nothing in it
	/// says which of its operands was a variable's name.
	/// </summary>
	void NoteEnumOperands(SyntaxNode node, params ReadOnlySpan<BoundExpression> operands)
	{
		enumOperands?.Remove(node); // from a trial of the lambda it is in
		foreach (var operand in operands)
		{
			if (EnumOf(operand.Type) is null)
				continue;
			enumOperands ??= [];
			if (!enumOperands.TryGetValue(node, out var noted))
				enumOperands.Add(node, noted = []);
			noted.Add(operand);
		}
	}

	/// <summary>Whether <paramref name="value"/>, or an element of the array or dictionary literal it is, clashes (<see cref="ClashIn"/>) with what <paramref name="type"/> expects of it.</summary>
	bool HoldsClash(BoundExpression value, TypeSymbol type)
	{
		if (value is BoundEntry entry)
			return PairOf(type) is var (keyType, valueType) && (HoldsClash(entry.Key, keyType) || HoldsClash(entry.Value, valueType));
		if (CollectionElements(value) is { IsDefault: false } elements)
			return CollectionElementType(type) is { } element && elements.Any(e => HoldsClash(e, element));
		if (PartsOf(value) is { } select)
			return select.Values.Any(v => HoldsClash(v, type));
		return ClashIn(value, EnumOf(type)) is not null;
	}

	/// <summary>RQ0208: <paramref name="name"/> is <paramref name="type"/>'s member and a value of the script.</summary>
	BoundExpression ReportClash(SyntaxNode name, TypeSymbol type)
	{
		Report(DiagnosticCode.NameIsAlsoMember, name, name.Text, type.Name);
		return new BoundError(name);
	}

	/// <summary>An unbound name as the member of <paramref name="type"/>, or what is wrong with it.</summary>
	internal BoundExpression ConvertEnumName(BoundEnumName name, TypeSymbol type)
	{
		if (type.Kind == TypeKind.Error)
			return new BoundError(name.Syntax);
		if (EnumOf(type) is not { } e)
			return name.Natural();
		if (EnumMember(e, name.Name) is not { } member)
			return UnknownName(name.Syntax, e);
		Note(name.Syntax, TextKind.Member);
		if (program.Word is not null)
			Mean(name.Syntax, e.ClrType.GetField(name.Name), e);
		if (name.IsProcedure)
			return ReportClash(name.Syntax, e);
		if (!CheckGranted(e, name.Syntax))
			return new BoundError(name.Syntax);
		return ConvertPlain(new BoundLiteral(name.Syntax, member, e), type, name.Syntax);
	}

	/// <summary><c>Bold or Italic</c>, <c>not Bold</c> on the enum <paramref name="type"/>: its operator on operands that are each converted to it.</summary>
	internal BoundExpression ConvertEnumOperation(BoundEnumOperation operation, TypeSymbol type, SyntaxNode where)
	{
		if (type.Kind == TypeKind.Error)
			return new BoundError(operation.Syntax);
		if (EnumOf(type) is not { } e)
			return operation.Natural();
		var left = Convert(operation.Left, e, operation.Left.Syntax);
		if (operation.Right is null)
			return left is BoundError ? left : ConvertPlain(MakeUnary(operation.Syntax, UnaryOperator.LogicalNot, left), type, where);
		var right = Convert(operation.Right, e, operation.Right.Syntax);
		return left is BoundError || right is BoundError
			? new BoundError(operation.Syntax)
			: ConvertPlain(BindBinary(operation.Syntax, operation.Operator, left, right), type, where);
	}

	/// <summary>An operation whose names no enum gives a meaning: the operator on them as they are, which reports each.</summary>
	internal BoundExpression NaturalEnumOperation(BoundEnumOperation operation) =>
		operation.Right is null
			? MakeUnary(operation.Syntax, UnaryOperator.LogicalNot, Natural(operation.Left))
			: BindBinary(operation.Syntax, operation.Operator, operation.Left, operation.Right);

	/// <summary>
	/// The operands of the written operator <paramref name="node"/>, where one is an enum and the other a name: the name
	/// becomes the enum's member (<c>day = Monday</c>, <c>flags and Bold</c>, <c>day - Monday</c>).
	/// </summary>
	(BoundExpression Left, BoundExpression Right) TakeEnum(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		if (node.Kind != NodeKind.Binary || op is not (>= BinaryOperator.Equal and <= BinaryOperator.GreaterOrEqual
			or BinaryOperator.BitwiseAnd or BinaryOperator.BitwiseOr or BinaryOperator.Xor or BinaryOperator.Subtract))
			return (left, right);
		var (ofLeft, ofRight) = (EnumOf(left.Type), EnumOf(right.Type));
		if ((ofLeft ?? ofRight) is { } e && op is >= BinaryOperator.Equal and <= BinaryOperator.GreaterOrEqual)
			compared = (node, e);
		return (Taken(left, ofRight), Taken(right, ofLeft));

		BoundExpression Taken(BoundExpression operand, TypeSymbol? type) =>
			type is null ? operand
			: operand is BoundUnboundEnum name ? name.ConvertTo(type, operand.Syntax)
			: ClashIn(operand, type) is { } clash ? ReportClash(clash, type)
			: operand;
	}

	/// <summary>
	/// <c>style = Bold or Italic</c>, which is <c>(style = Bold) or Italic</c>: reported at <c>Italic</c>, with the parentheses
	/// it needs. False when that is not what <paramref name="node"/> is.
	/// </summary>
	bool HintedAtParentheses(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		if (op is not (BinaryOperator.BitwiseAnd or BinaryOperator.BitwiseOr or BinaryOperator.Xor) || compared is not var (comparison, e))
			return false;
		var name = right is BoundUnboundEnum r && left.Syntax.Equals(comparison) ? r
			: left is BoundUnboundEnum l && right.Syntax.Equals(comparison) ? l
			: null;
		if (name is null || !name.ConvertsTo(e))
			return false;
		var word = op switch { BinaryOperator.BitwiseAnd => "and", BinaryOperator.BitwiseOr => "or", _ => "xor" };
		Report(DiagnosticCode.UndefinedName, name.Syntax, Text(name.Syntax), $"A comparison binds tighter than '{word}': to compare with several members of {e.Name}, put them in parentheses, as in 'x = (A {word} B)'.{(op == BinaryOperator.BitwiseOr ? " To ask for any one of them, use 'is': 'x is A or B'." : "")}");
		compared = (node, e); // 'style = A or B or C' has the same mistake twice
		return true;
	}

	/// <summary>
	/// The unbound names in <paramref name="arguments"/> that no parameter of <paramref name="candidates"/> gives a meaning,
	/// reported as names that are nothing: what is wrong with the call is the name, not that no overload takes it.
	/// </summary>
	bool ReportUnknownNames(MethodBase[] candidates, List<BoundExpression> arguments)
	{
		List<TypeSymbol>? types = null;
		var reported = false;
		foreach (var argument in arguments)
		{
			var names = new List<BoundUnboundEnum>();
			CollectNames(argument, names);
			if (names.Count == 0)
				continue;
			types ??= [.. candidates.SelectMany(TypesOf).Distinct().Where(t => !t.ContainsGenericParameters).Select(TypeSymbol.From)];
			if (types.Exists(t => Converts(argument, t)))
				continue;
			// One enum it could have been a member of: the message names it.
			var enums = types.Select(EnumOf).OfType<TypeSymbol>().Distinct().ToList();
			foreach (var name in names)
				if (enums is [var only] && ReferenceEquals(name, argument))
					name.ConvertTo(only, name.Syntax);
				else
					name.Natural();
			reported = true;
		}

		return reported;

		static IEnumerable<Type> TypesOf(MethodBase method)
		{
			foreach (var parameter in method.GetParameters())
			{
				var type = parameter.ParameterType;
				yield return type.IsByRef ? type.GetElementType()! : type;
				if (IsParams(parameter) && type.GetElementType() is { } element)
					yield return element;
			}
		}
	}

	/// <summary>The unbound names in <paramref name="value"/>: itself, or those an array or dictionary literal holds.</summary>
	static void CollectNames(BoundExpression value, List<BoundUnboundEnum> names)
	{
		if (value is BoundUnboundEnum name)
		{
			names.Add(name);
		}
		else if (value is BoundEntry entry)
		{
			CollectNames(entry.Key, names);
			CollectNames(entry.Value, names);
		}
		else if (PartsOf(value) is { } select)
		{
			foreach (var one in select.Values)
				CollectNames(one, names);
		}
		else if (CollectionElements(value) is { IsDefault: false } elements)
		{
			foreach (var element in elements)
				CollectNames(element, names);
		}
	}

	/// <summary>
	/// Whether argument <paramref name="index"/> of the call <paramref name="chosen"/> is one an enum is expected of: a bare
	/// member would do in its place. Not what an extension method is called on, nor the one argument that says what
	/// <c>T</c> is (<c>Task.FromResult(Monday)</c>).
	/// </summary>
	static bool ExpectsEnum(Candidate chosen, List<BoundExpression> arguments, int index, bool extension, bool inferred)
	{
		if (extension && index == 0)
			return false;
		if (!inferred || chosen.Method is not MethodInfo { IsGenericMethod: true } method)
			return true;
		var definition = method.GetGenericMethodDefinition();
		if (ParameterTypes(definition, arguments.Count, chosen.Expanded, chosen.Map) is not { } types || !types[index].ContainsGenericParameters)
			return true;
		var others = new List<BoundExpression>(arguments) { [index] = new BoundDefault(arguments[index].Syntax, TypeSymbol.Null) };
		return InferTypeArguments(definition, types, others, out _, out _, out _, TargetsOf(definition, chosen.Expanded, chosen.Map, null)) is not null;
	}
}

/// <summary>
/// An enum member named without its enum (.NET interop §2, <i>Enums</i>), or an operator on such names, before something
/// gives it the enum: an argument, a value on its way to a conversion, or an operand beside an enum. Overload resolution
/// asks it which enums have the member. Never in a bound program.
/// </summary>
abstract class BoundUnboundEnum(SyntaxNode syntax) : BoundUnboundFunction(syntax, TypeSymbol.UntypedMember)
{
	/// <inheritdoc/>
	public override TypeSymbol? InferredReturnType(TypeSymbol delegateType) => null;

	/// <inheritdoc/>
	public override TypeSymbol[]? ExplicitParameterTypes => null;
}

/// <summary>A name that is nothing in the script but maybe an enum's member; or a procedure's, which is then RQ0208.</summary>
sealed class BoundEnumName(SyntaxNode syntax, BodyBinder binder, bool isProcedure) : BoundUnboundEnum(syntax)
{
	/// <summary>The name.</summary>
	public string Name { get; } = syntax.Text;

	/// <summary>Whether a procedure has the name.</summary>
	public bool IsProcedure { get; } = isProcedure;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type) => BodyBinder.EnumOf(type) is { } e && BodyBinder.EnumMember(e, Name) is not null;

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => binder.ConvertEnumName(this, type);

	/// <inheritdoc/>
	public override BoundExpression Natural() => binder.UnknownName(Syntax);
}

/// <summary><c>and</c>, <c>or</c> or <c>xor</c> with a <see cref="BoundUnboundEnum"/> for an operand, or <c>not</c> of one, when <see cref="Right"/> is null.</summary>
sealed class BoundEnumOperation(SyntaxNode syntax, BodyBinder binder, BinaryOperator op, BoundExpression left, BoundExpression? right) : BoundUnboundEnum(syntax)
{
	/// <summary>The operator, when there are two operands.</summary>
	public BinaryOperator Operator { get; } = op;

	/// <summary>The first operand, or the only one.</summary>
	public BoundExpression Left { get; } = left;

	/// <summary>The second operand.</summary>
	public BoundExpression? Right { get; } = right;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type) =>
		BodyBinder.EnumOf(type) is { } e && BodyBinder.Converts(Left, e) && (Right is null || BodyBinder.Converts(Right, e));

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => binder.ConvertEnumOperation(this, type, where);

	/// <inheritdoc/>
	public override BoundExpression Natural() => binder.NaturalEnumOperation(this);
}
