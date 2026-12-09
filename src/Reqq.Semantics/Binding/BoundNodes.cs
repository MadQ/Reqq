using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// The bound tree: what the program means, with every name resolved, every type known and every
// conversion explicit. Both execution tiers walk it. It is a tree of objects rather than a flat
// array like the syntax tree: lowering rewrites it, and the interpreter will cache what it learns
// on its nodes; it is as large as the code, so allocating it costs little.

/// <summary>A node of the bound tree.</summary>
public abstract class BoundNode(SyntaxNode syntax)
{
	/// <summary>The syntax the node was bound from, for diagnostics and run-time errors.</summary>
	public SyntaxNode Syntax { get; } = syntax;
}

// ── Expressions ─────────────────────────────────────────────────────────────────────

/// <summary>An expression: something with a value and a type.</summary>
public abstract class BoundExpression(SyntaxNode syntax, TypeSymbol type) : BoundNode(syntax)
{
	/// <summary>The type of the value.</summary>
	public TypeSymbol Type { get; } = type;
}

/// <summary>A constant: a literal, or an expression folded at bind time.</summary>
public sealed class BoundLiteral(SyntaxNode syntax, object? value, TypeSymbol type) : BoundExpression(syntax, type)
{
	/// <summary>The value, of <see cref="BoundExpression.Type"/>'s .NET type; <see langword="null"/> for <c>null</c>.</summary>
	public object? Value { get; } = value;
}

/// <summary>
/// A hex, binary or <c>u8</c> string: a <c>byte[]</c>, and a fresh copy each time it is evaluated,
/// so code that changes the array never changes the literal. Not a constant for that reason.
/// </summary>
public sealed class BoundBytes(SyntaxNode syntax, byte[] value) : BoundExpression(syntax, TypeSymbol.From(typeof(byte[])))
{
	/// <summary>The bytes; a tier copies them before handing them out.</summary>
	public ImmutableArray<byte> Value { get; } = [.. value];
}

/// <summary>A variable read.</summary>
public sealed class BoundVariable(SyntaxNode syntax, VariableSymbol variable) : BoundExpression(syntax, variable.Type ?? TypeSymbol.Error)
{
	/// <summary>The variable.</summary>
	public VariableSymbol Variable { get; } = variable;
}

/// <summary>A unary operator.</summary>
public enum UnaryOperator : byte
{
	/// <summary><c>-x</c>.</summary>
	Negate,

	/// <summary><c>+x</c>.</summary>
	Plus,

	/// <summary><c>not x</c> on a <c>bool</c>.</summary>
	LogicalNot,

	/// <summary><c>not x</c> on an integer: the bitwise complement.</summary>
	Complement,
}

/// <summary><c>-x</c>, <c>+x</c>, <c>not x</c>. The operand has already been converted to the operator's type.</summary>
public sealed class BoundUnary(SyntaxNode syntax, UnaryOperator op, BoundExpression operand, TypeSymbol type) : BoundExpression(syntax, type)
{
	/// <summary>The operator.</summary>
	public UnaryOperator Operator { get; } = op;

	/// <summary>The operand.</summary>
	public BoundExpression Operand { get; } = operand;
}

/// <summary>A binary operator.</summary>
public enum BinaryOperator : byte
{
	Add, Subtract, Multiply, Divide, Remainder, Power,
	ShiftLeft, ShiftRight, UnsignedShiftRight,
	Equal, NotEqual, Less, LessOrEqual, Greater, GreaterOrEqual,

	/// <summary><c>and</c> on integers: bitwise.</summary>
	BitwiseAnd,

	/// <summary><c>or</c> on integers: bitwise.</summary>
	BitwiseOr,

	/// <summary><c>xor</c> on integers (bitwise) or on <c>bool</c> (logical; there is no short circuit to take).</summary>
	Xor,

	/// <summary><c>and</c> on <c>bool</c>: short-circuit.</summary>
	LogicalAnd,

	/// <summary><c>or</c> on <c>bool</c>: short-circuit.</summary>
	LogicalOr,
}

/// <summary>
/// A binary operator. Both operands have already been converted to <see cref="OperandType"/>
/// (for a shift, only the left one; the count is an <c>int</c>), so a tier only needs to know
/// the operator and that one type.
/// </summary>
public sealed class BoundBinary(SyntaxNode syntax, BinaryOperator op, BoundExpression left, BoundExpression right, TypeSymbol operandType, TypeSymbol type)
	: BoundExpression(syntax, type)
{
	/// <summary>The operator.</summary>
	public BinaryOperator Operator { get; } = op;

	/// <summary>The left operand.</summary>
	public BoundExpression Left { get; } = left;

	/// <summary>The right operand.</summary>
	public BoundExpression Right { get; } = right;

	/// <summary>The type the operator works on: <c>int</c>, <c>double</c>, <c>string</c>, <c>bool</c>, <c>dynamic</c>, ….</summary>
	public TypeSymbol OperandType { get; } = operandType;
}

/// <summary>
/// Concatenation: blank, abuttal or <c>||</c>. Each operand is turned into text as concatenation
/// does (the current culture, or the file's <c>#culture</c>; <c>null</c> reads as <c>""</c>).
/// </summary>
public sealed class BoundConcatenation(SyntaxNode syntax, BoundExpression left, BoundExpression right, string separator)
	: BoundExpression(syntax, TypeSymbol.String)
{
	/// <summary>The left operand.</summary>
	public BoundExpression Left { get; } = left;

	/// <summary>The right operand.</summary>
	public BoundExpression Right { get; } = right;

	/// <summary>What goes between them: <c>" "</c> for blank concatenation, <c>""</c> otherwise.</summary>
	public string Separator { get; } = separator;
}

/// <summary>One part of an interpolated string: literal text, or a hole.</summary>
/// <param name="Text">The text, for a text part.</param>
/// <param name="Value">The value, for a hole.</param>
/// <param name="Alignment">The hole's alignment, <c>{x,10}</c>.</param>
/// <param name="Format">The hole's format, <c>{x:N2}</c>.</param>
public readonly record struct BoundInterpolationPart(string? Text, BoundExpression? Value, int? Alignment, string? Format);

/// <summary><c>$"…{x}…"</c>.</summary>
public sealed class BoundInterpolatedString(SyntaxNode syntax, ImmutableArray<BoundInterpolationPart> parts) : BoundExpression(syntax, TypeSymbol.String)
{
	/// <summary>The parts, in order.</summary>
	public ImmutableArray<BoundInterpolationPart> Parts { get; } = parts;
}

/// <summary><c>x is null</c>, <c>x is not null</c>: a test of the reference (or <c>HasValue</c>), never <c>operator ==</c>.</summary>
public sealed class BoundIsNull(SyntaxNode syntax, BoundExpression operand, bool negated) : BoundExpression(syntax, TypeSymbol.Bool)
{
	/// <summary>The value tested.</summary>
	public BoundExpression Operand { get; } = operand;

	/// <summary>Whether it is <c>is not null</c>.</summary>
	public bool Negated { get; } = negated;
}

/// <summary><c>x is T</c>, <c>x is not T</c>: a run-time type test.</summary>
public sealed class BoundIsType(SyntaxNode syntax, BoundExpression operand, TypeSymbol testType, bool negated) : BoundExpression(syntax, TypeSymbol.Bool)
{
	/// <summary>The value tested.</summary>
	public BoundExpression Operand { get; } = operand;

	/// <summary>The type tested for.</summary>
	public TypeSymbol TestType { get; } = testType;

	/// <summary>Whether it is <c>is not T</c>.</summary>
	public bool Negated { get; } = negated;
}

/// <summary><c>a otherwise b</c>, C#'s <c>??</c>: <c>a</c> unless it is null; <c>b</c> is evaluated only then.</summary>
public sealed class BoundCoalesce(SyntaxNode syntax, BoundExpression left, BoundExpression right, TypeSymbol type) : BoundExpression(syntax, type)
{
	/// <summary>The value used when it is not null. For a <c>T?</c> whose result is <c>T</c>, the tier unwraps it.</summary>
	public BoundExpression Left { get; } = left;

	/// <summary>The value used otherwise, already converted to the result type.</summary>
	public BoundExpression Right { get; } = right;
}

/// <summary>How a value is converted.</summary>
public enum ConversionKind : byte
{
	/// <summary>No conversion exists.</summary>
	None,

	/// <summary>The types are the same.</summary>
	Identity,

	/// <summary>A numeric conversion that loses nothing: <c>int</c> to <c>long</c>, <c>int</c> to <c>double</c>.</summary>
	ImplicitNumeric,

	/// <summary>A constant that fits a smaller type: <c>b as byte = 1</c>.</summary>
	ImplicitConstant,

	/// <summary><c>T</c> to <c>U?</c>, or <c>T?</c> to <c>U?</c>, where <c>T</c> converts to <c>U</c>; null stays null.</summary>
	ImplicitNullable,

	/// <summary><c>null</c> to a type that can be null.</summary>
	NullLiteral,

	/// <summary>To <c>object</c>: boxing for a value type, nothing for a reference type.</summary>
	ToObject,

	/// <summary>To <c>dynamic</c>.</summary>
	ToDynamic,

	/// <summary>From <c>dynamic</c>: an implicit conversion of the value's run-time type, checked when it runs.</summary>
	FromDynamic,

	/// <summary>A numeric conversion that may lose information or overflow.</summary>
	ExplicitNumeric,

	/// <summary><c>T?</c> to <c>T</c>: fails on null.</summary>
	ExplicitNullable,
}

/// <summary>A conversion made explicit by the binder.</summary>
public sealed class BoundConversion(SyntaxNode syntax, BoundExpression operand, TypeSymbol type, ConversionKind kind, bool isChecked)
	: BoundExpression(syntax, type)
{
	/// <summary>The value converted.</summary>
	public BoundExpression Operand { get; } = operand;

	/// <summary>How.</summary>
	public ConversionKind Kind { get; } = kind;

	/// <summary>Whether a numeric conversion that does not fit throws (<c>#checked on</c>, the default) rather than wraps.</summary>
	public bool IsChecked { get; } = isChecked;
}

/// <summary>A call to a procedure. Left-out arguments are filled in with the parameters' defaults.</summary>
public sealed class BoundCall(SyntaxNode syntax, ProcedureSymbol procedure, ImmutableArray<BoundExpression> arguments, TypeSymbol type)
	: BoundExpression(syntax, type)
{
	/// <summary>The procedure.</summary>
	public ProcedureSymbol Procedure { get; } = procedure;

	/// <summary>One argument per parameter, converted to its type.</summary>
	public ImmutableArray<BoundExpression> Arguments { get; } = arguments;
}

/// <summary>An expression that could not be bound; a diagnostic says why.</summary>
public sealed class BoundError(SyntaxNode syntax) : BoundExpression(syntax, TypeSymbol.Error);

// ── Statements ──────────────────────────────────────────────────────────────────────

/// <summary>A statement.</summary>
public abstract class BoundStatement(SyntaxNode syntax) : BoundNode(syntax);

/// <summary>Statements in order.</summary>
public sealed class BoundBlock(SyntaxNode syntax, ImmutableArray<BoundStatement> statements) : BoundStatement(syntax)
{
	/// <summary>A block with nothing in it.</summary>
	public static readonly BoundBlock Empty = new(default, []);

	/// <summary>The statements.</summary>
	public ImmutableArray<BoundStatement> Statements { get; } = statements;
}

/// <summary>An expression evaluated for what it does, its value discarded: a call clause.</summary>
public sealed class BoundExpressionStatement(SyntaxNode syntax, BoundExpression expression) : BoundStatement(syntax)
{
	/// <summary>The expression.</summary>
	public BoundExpression Expression { get; } = expression;
}

/// <summary><c>x = value</c>. A compound assignment is bound as one: <c>x += 1</c> is <c>x = x + 1</c>.</summary>
public sealed class BoundAssignment(SyntaxNode syntax, VariableSymbol variable, BoundExpression value) : BoundStatement(syntax)
{
	/// <summary>The variable assigned.</summary>
	public VariableSymbol Variable { get; } = variable;

	/// <summary>The value, already converted to the variable's type.</summary>
	public BoundExpression Value { get; } = value;
}

/// <summary><c>say [value]</c>: writes the value as text (as concatenation formats it) and a line break.</summary>
public sealed class BoundSay(SyntaxNode syntax, BoundExpression? value) : BoundStatement(syntax)
{
	/// <summary>What to write; <see langword="null"/> for an empty line.</summary>
	public BoundExpression? Value { get; } = value;
}

/// <summary><c>if condition then … [else …]</c>.</summary>
public sealed class BoundIf(SyntaxNode syntax, BoundExpression condition, BoundStatement then, BoundStatement? @else) : BoundStatement(syntax)
{
	/// <summary>The condition, a <c>bool</c>.</summary>
	public BoundExpression Condition { get; } = condition;

	/// <summary>What runs when it is true.</summary>
	public BoundStatement Then { get; } = then;

	/// <summary>What runs when it is false.</summary>
	public BoundStatement? Else { get; } = @else;
}

/// <summary>
/// A loop: every <c>do</c> with a header, and <c>do … end while/until</c>, lowered to one shape:
/// <code>
/// Initializer
/// while Condition:
///     Body
///     (iterate lands here)
///     Increment
///     if not BottomCondition: leave
/// (leave lands here)
/// </code>
/// A missing condition is true. <c>do i = a to b by c</c> evaluates <c>b</c> and <c>c</c> once,
/// into temporaries, in the initializer.
/// </summary>
public sealed class BoundLoop(
	SyntaxNode syntax, LoopSymbol loop, BoundStatement? initializer, BoundExpression? condition, BoundStatement body,
	BoundStatement? increment, BoundExpression? bottomCondition) : BoundStatement(syntax)
{
	/// <summary>The loop, the target of <c>leave</c> and <c>iterate</c>.</summary>
	public LoopSymbol Loop { get; } = loop;

	/// <summary>What runs once, before the first test.</summary>
	public BoundStatement? Initializer { get; } = initializer;

	/// <summary>Tested before each pass; the loop ends when it is false.</summary>
	public BoundExpression? Condition { get; } = condition;

	/// <summary>The clauses of the loop.</summary>
	public BoundStatement Body { get; } = body;

	/// <summary>What runs after each pass, also after <c>iterate</c>.</summary>
	public BoundStatement? Increment { get; } = increment;

	/// <summary>Tested after each pass (<c>end while x</c>, or <c>not x</c> for <c>end until x</c>); the loop ends when it is false.</summary>
	public BoundExpression? BottomCondition { get; } = bottomCondition;
}

/// <summary>
/// <c>do item over items</c>. In this slice the collection is an array or a string; <c>null</c>
/// reads as empty, so it runs no passes (§5). Each pass assigns the next element to
/// <see cref="Element"/>, which has the element type; when the loop variable has another type,
/// the body starts with the assignment that converts it.
/// </summary>
public sealed class BoundForEach(
	SyntaxNode syntax, LoopSymbol loop, VariableSymbol element, BoundExpression collection, BoundStatement body, BoundExpression? bottomCondition)
	: BoundStatement(syntax)
{
	/// <summary>The loop, the target of <c>leave</c> and <c>iterate</c>.</summary>
	public LoopSymbol Loop { get; } = loop;

	/// <summary>The variable each element is assigned to, as it is: the loop variable, or a temporary of the element type.</summary>
	public VariableSymbol Element { get; } = element;

	/// <summary>The collection, evaluated once.</summary>
	public BoundExpression Collection { get; } = collection;

	/// <summary>The clauses of the loop.</summary>
	public BoundStatement Body { get; } = body;

	/// <summary>Tested after each pass, as for <see cref="BoundLoop.BottomCondition"/>.</summary>
	public BoundExpression? BottomCondition { get; } = bottomCondition;
}

/// <summary>One <c>when condition then clause</c> of a <c>select</c>.</summary>
public readonly record struct BoundWhen(BoundExpression Condition, BoundStatement Body);

/// <summary><c>select … end</c>: the first <c>when</c> whose condition is true runs, else <c>otherwise</c>.</summary>
public sealed class BoundSelect(SyntaxNode syntax, ImmutableArray<BoundWhen> cases, BoundStatement? otherwise) : BoundStatement(syntax)
{
	/// <summary>The cases, in order.</summary>
	public ImmutableArray<BoundWhen> Cases { get; } = cases;

	/// <summary>What runs when no case does; <see langword="null"/> when there is no <c>otherwise</c>.</summary>
	public BoundStatement? Otherwise { get; } = otherwise;
}

/// <summary><c>leave</c>: C#'s <c>break</c>.</summary>
public sealed class BoundLeave(SyntaxNode syntax, LoopSymbol loop) : BoundStatement(syntax)
{
	/// <summary>The loop left.</summary>
	public LoopSymbol Loop { get; } = loop;
}

/// <summary><c>iterate</c>: C#'s <c>continue</c>.</summary>
public sealed class BoundIterate(SyntaxNode syntax, LoopSymbol loop) : BoundStatement(syntax)
{
	/// <summary>The loop whose next pass starts.</summary>
	public LoopSymbol Loop { get; } = loop;
}

/// <summary><c>name:</c>, where a <c>jump</c> can land.</summary>
public sealed class BoundLabelStatement(SyntaxNode syntax, LabelSymbol label) : BoundStatement(syntax)
{
	/// <summary>The label.</summary>
	public LabelSymbol Label { get; } = label;
}

/// <summary>
/// <c>jump label</c>: a goto. The label is in the block of the <c>jump</c> or in a block around
/// it, so a jump only ever leaves blocks.
/// </summary>
public sealed class BoundJump(SyntaxNode syntax, LabelSymbol label) : BoundStatement(syntax)
{
	/// <summary>Where it goes.</summary>
	public LabelSymbol Label { get; } = label;
}

/// <summary><c>return [value]</c>. At the top level it ends the script, like <c>exit</c>.</summary>
public sealed class BoundReturn(SyntaxNode syntax, BoundExpression? value) : BoundStatement(syntax)
{
	/// <summary>The value, converted to the return type; <see langword="null"/> for none.</summary>
	public BoundExpression? Value { get; } = value;
}

/// <summary><c>exit [value]</c>: ends the script, from anywhere, with an optional result for the host.</summary>
public sealed class BoundExit(SyntaxNode syntax, BoundExpression? value) : BoundStatement(syntax)
{
	/// <summary>The script's result; <see langword="null"/> for none.</summary>
	public BoundExpression? Value { get; } = value;
}
