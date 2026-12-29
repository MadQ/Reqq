using System.Collections.Immutable;
using System.Reflection;
using Reqq.Runtime;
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

/// <summary><c>-x</c>, <c>+x</c>, <c>not x</c>. The operand has already been converted to the operator's type.</summary>
public sealed class BoundUnary(SyntaxNode syntax, UnaryOperator op, BoundExpression operand, TypeSymbol type, bool isChecked, DynamicSite? site = null) : BoundExpression(syntax, type)
{
	/// <summary>On a <c>dynamic</c> operand, the site that chooses the operator when it runs (<see cref="DynamicSite.Unary"/>); otherwise <see langword="null"/>.</summary>
	public DynamicSite? Site { get; } = site;

	/// <summary>The operator.</summary>
	public UnaryOperator Operator { get; } = op;

	/// <summary>The operand.</summary>
	public BoundExpression Operand { get; } = operand;

	/// <summary>Whether an integer negation that overflows throws (C#'s <c>checked</c>).</summary>
	public bool IsChecked { get; } = isChecked;
}

/// <summary>
/// A binary operator. Both operands have already been converted to <see cref="OperandType"/>
/// (for a shift, only the left one; the count is an <c>int</c>), so a tier only needs to know
/// the operator and that one type.
/// </summary>
public sealed class BoundBinary(SyntaxNode syntax, BinaryOperator op, BoundExpression left, BoundExpression right, TypeSymbol operandType, TypeSymbol type, bool isChecked, DynamicSite? site = null)
	: BoundExpression(syntax, type)
{
	/// <summary>When <see cref="OperandType"/> is <c>dynamic</c>, the site that chooses the operator when it runs (<see cref="DynamicSite.Binary"/>); otherwise <see langword="null"/>.</summary>
	public DynamicSite? Site { get; } = site;

	/// <summary>The operator.</summary>
	public BinaryOperator Operator { get; } = op;

	/// <summary>The left operand.</summary>
	public BoundExpression Left { get; } = left;

	/// <summary>The right operand.</summary>
	public BoundExpression Right { get; } = right;

	/// <summary>The type the operator works on: <c>int</c>, <c>double</c>, <c>string</c>, <c>bool</c>, <c>dynamic</c>, ….</summary>
	public TypeSymbol OperandType { get; } = operandType;

	/// <summary>Whether integer arithmetic that overflows throws (C#'s <c>checked</c>).</summary>
	public bool IsChecked { get; } = isChecked;
}

/// <summary>What the lifted form of a user-defined operator gives when an operand is null.</summary>
public enum LiftedNull
{
	/// <summary>Null: arithmetic and the other operators that return a value type.</summary>
	Null,

	/// <summary><see langword="false"/>: <c>&lt;</c>, <c>&gt;</c>, <c>&lt;=</c>, <c>&gt;=</c>.</summary>
	False,

	/// <summary><c>=</c>: <see langword="true"/> when both are null, <see langword="false"/> when one is.</summary>
	Equal,

	/// <summary><c>&lt;&gt;</c>: <see langword="false"/> when both are null, <see langword="true"/> when one is.</summary>
	NotEqual,
}

/// <summary>
/// The lifted form of a user-defined operator (C# spec §12.4.8): <paramref name="method"/> takes
/// and returns non-nullable value types, and the operands are their nullable forms. With a value
/// in every operand the method is called on the values (and its result wrapped, when
/// <see cref="BoundExpression.Type"/> is nullable); otherwise the result is <see cref="WhenNull"/>.
/// Both operands are evaluated first, as C# does.
/// </summary>
public sealed class BoundLiftedOperator(SyntaxNode syntax, MethodInfo method, ImmutableArray<BoundExpression> operands, TypeSymbol type, LiftedNull whenNull)
	: BoundExpression(syntax, type)
{
	/// <summary>The operator's method, on non-nullable types.</summary>
	public MethodInfo Method { get; } = method;

	/// <summary>One operand per parameter, each of the parameter's nullable type.</summary>
	public ImmutableArray<BoundExpression> Operands { get; } = operands;

	/// <summary>The result when an operand is null.</summary>
	public LiftedNull WhenNull { get; } = whenNull;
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

/// <summary><c>a default b</c>, C#'s <c>??</c>: <c>a</c> unless it is null; <c>b</c> is evaluated only then.</summary>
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

	/// <summary>A reference to a base class, an interface it implements, or a variant interface: nothing changes when it runs.</summary>
	ImplicitReference,

	/// <summary>A value type to an interface it implements, or to <see cref="ValueType"/>: boxing.</summary>
	Boxing,

	/// <summary>From <c>dynamic</c>: an implicit conversion of the value's run-time type, checked when it runs.</summary>
	FromDynamic,

	/// <summary>A numeric conversion that may lose information or overflow.</summary>
	ExplicitNumeric,

	/// <summary><c>T?</c> to <c>T</c>: fails on null.</summary>
	ExplicitNullable,

	/// <summary>
	/// C#'s explicit enumeration conversion: between an enum and a number, or two enums, through
	/// their underlying numbers (checked or not, as the conversion says). Either both types are
	/// nullable, null staying null, or only the target is. The binder also uses it for the
	/// numeric step of an enum operator's result (<c>int?</c> to <c>byte?</c>).
	/// </summary>
	ExplicitEnum,

	/// <summary>
	/// From a reference type (<c>object</c>, an interface) to a value type or its nullable form, as
	/// IL's <c>unbox.any</c>: the box must hold that type (an enum and its underlying number unbox
	/// as each other); null is <see cref="NullReferenceException"/>, or null for a nullable target.
	/// </summary>
	Unboxing,

	/// <summary>A reference to a type derived from its own, or across an interface: checked when it runs (<see cref="InvalidCastException"/>); null stays null.</summary>
	ExplicitReference,

	/// <summary>
	/// A user-defined conversion: a type's own <c>implicit</c> or <c>explicit</c> operator. The
	/// binder turns it into a call of the operator, with a standard conversion before and after,
	/// so no <see cref="BoundConversion"/> carries this kind.
	/// </summary>
	UserDefined,

	/// <summary>
	/// A tuple type to another of as many elements, each converting implicitly (language design §4),
	/// or to a nullable one. The binder makes the target tuple of the source's elements, each
	/// converted, so no <see cref="BoundConversion"/> carries this kind.
	/// </summary>
	ImplicitTuple,
}

/// <summary>A conversion made explicit by the binder.</summary>
public sealed class BoundConversion(SyntaxNode syntax, BoundExpression operand, TypeSymbol type, ConversionKind kind, bool isChecked, DynamicSite? site = null)
	: BoundExpression(syntax, type)
{
	/// <summary>For <see cref="ConversionKind.FromDynamic"/>, the site that finds the conversion of the run-time type (<see cref="DynamicSite.Convert"/>); otherwise <see langword="null"/>.</summary>
	public DynamicSite? Site { get; } = site;

	/// <summary>The value converted.</summary>
	public BoundExpression Operand { get; } = operand;

	/// <summary>How.</summary>
	public ConversionKind Kind { get; } = kind;

	/// <summary>Whether a numeric conversion that does not fit throws (<c>#checked on</c>, the default) rather than wraps.</summary>
	public bool IsChecked { get; } = isChecked;

	/// <summary>For <see cref="ConversionKind.FromDynamic"/>, whether text is read as the type, in the script's culture (<see cref="DynamicSite.Cast"/>): a cast the script writes, <c>int(d)</c>, and no other conversion.</summary>
	public bool ReadsText { get; init; }

	/// <summary>
	/// For an array literal with a spread and for a dictionary literal, which are lowered to calls, the elements as bound,
	/// as <see cref="BoundArrayCreation.CollectionElements"/> has them; default for any other conversion. The tiers never read them.
	/// </summary>
	internal ImmutableArray<BoundExpression> CollectionElements { get; init; }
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

// ── .NET members ────────────────────────────────────────────────────────────────────
//
// Bound from the metadata of granted types (.NET interop §2), so each names the member a tier
// calls. A receiver of a reference type is checked for null before anything else, the arguments
// included: a null receiver is RQ1004, not a NullReferenceException. A receiver of a value type
// that is a variable is used in place, so a member that changes it changes the variable; any
// other value-type receiver is a copy, as in C#.

/// <summary>A node that uses a member of a value: what a null receiver is reported as.</summary>
public interface IBoundMemberUse
{
	/// <summary>The value whose member is used; <see langword="null"/> for a static member.</summary>
	BoundExpression? Receiver { get; }

	/// <summary>What RQ1004 says could not be done: <c>read .Name</c>, <c>call .Append</c>, <c>index it</c>.</summary>
	string Action { get; }

	/// <summary>The receiver as the script writes it, for RQ1004: <c>customer</c>, <c>order.Customer</c>.</summary>
	string ReceiverText => Receiver is { Syntax: var syntax } ? syntax.Tree.Source.ToString(syntax.Span) : "";
}

/// <summary>The default value of a type: <c>default(T)</c>. A fresh value each time, so a struct's default is never shared.</summary>
public sealed class BoundDefault(SyntaxNode syntax, TypeSymbol type) : BoundExpression(syntax, type);

/// <summary>
/// The handler of an <c>address</c> environment (language design §8): the run's handler at
/// <see cref="Index"/> in <see cref="BoundProgram.Environments"/>, as a delegate of its type. A
/// command is a call of its <c>Invoke</c>.
/// </summary>
public sealed class BoundEnvironment(SyntaxNode syntax, int index, TypeSymbol type) : BoundExpression(syntax, type)
{
	/// <summary>Where the handler is in <see cref="BoundProgram.Environments"/>, and so in the run's handlers.</summary>
	public int Index { get; } = index;
}

/// <summary>The run's arguments, as the host passed them: what <c>parse arg</c> parses (language design §7, <i>Parsing text</i>).</summary>
public sealed class BoundScriptArguments(SyntaxNode syntax) : BoundExpression(syntax, TypeSymbol.From(typeof(string[])));

/// <summary>
/// The next line of the run's input, null at its end: what <c>parse pull</c> parses (language design §7, <i>Parsing text</i>).
/// Reading it reads the input, so it is read once, when the clause runs.
/// </summary>
public sealed class BoundPulledLine(SyntaxNode syntax) : BoundExpression(syntax, TypeSymbol.String);

/// <summary>The run's culture, which formatting uses (language design §7, <c>#culture</c>): what a typed <c>parse</c> target reads its word in.</summary>
public sealed class BoundScriptCulture(SyntaxNode syntax) : BoundExpression(syntax, TypeSymbol.From(typeof(System.Globalization.CultureInfo)));

/// <summary>The run itself, which an <c>await</c> waits in, so that cancelling the run ends the wait (.NET interop §2, <i>Awaiting</i>).</summary>
public sealed class BoundScriptRun(SyntaxNode syntax) : BoundExpression(syntax, TypeSymbol.From(typeof(ScriptRun)));

/// <summary>A field or a property as the place an assignment writes, which its <see cref="IBoundMemberUse.Action"/> then says in RQ1004.</summary>
interface IWrittenPlace
{
	/// <summary>Whether an assignment writes it.</summary>
	bool IsWritten { get; set; }
}

/// <summary>A field read: <c>t.Item1</c>, <c>DateTime.MinValue</c>. A <c>const</c> field is bound as a <see cref="BoundLiteral"/> instead.</summary>
public sealed class BoundFieldAccess(SyntaxNode syntax, BoundExpression? receiver, FieldInfo field)
	: BoundExpression(syntax, TypeSymbol.From(field.FieldType)), IBoundMemberUse, IWrittenPlace
{
	bool IWrittenPlace.IsWritten { get; set; }

	/// <inheritdoc/>
	public BoundExpression? Receiver { get; } = receiver;

	/// <summary>The field.</summary>
	public FieldInfo Field { get; } = field;

	/// <inheritdoc/>
	public string Action => $"{(((IWrittenPlace)this).IsWritten ? "write" : "read")} .{Field.Name}";
}

/// <summary>A property read, an indexer's included: <c>s.Length</c>, <c>list[0]</c>.</summary>
public sealed class BoundPropertyAccess(SyntaxNode syntax, BoundExpression? receiver, PropertyInfo property, ImmutableArray<BoundExpression> arguments)
	: BoundExpression(syntax, TypeSymbol.From(property.PropertyType)), IBoundMemberUse, IWrittenPlace
{
	bool IWrittenPlace.IsWritten { get; set; }

	/// <inheritdoc/>
	public BoundExpression? Receiver { get; } = receiver;

	/// <summary>The property.</summary>
	public PropertyInfo Property { get; } = property;

	/// <summary>An indexer's arguments, converted to its parameters; empty for a property.</summary>
	public ImmutableArray<BoundExpression> Arguments { get; } = arguments;

	/// <summary>
	/// Whether a null receiver reads as an empty sequence (language design §5): the read gives the
	/// property's default (<c>0</c> for <c>Count</c>, the element default for an indexer), its
	/// arguments not evaluated, where it would otherwise be RQ1004. A write ignores it.
	/// </summary>
	public bool NullReadsAsEmpty { get; init; }

	/// <inheritdoc/>
	public string Action => Arguments.IsEmpty ? $"{(((IWrittenPlace)this).IsWritten ? "write" : "read")} .{Property.Name}" : "index it";
}

/// <summary>An array element: <c>parts[0]</c>, <c>grid[x, y]</c>.</summary>
public sealed class BoundArrayElement(SyntaxNode syntax, BoundExpression array, ImmutableArray<BoundExpression> indices)
	: BoundExpression(syntax, TypeSymbol.From(array.Type.ClrType.GetElementType()!)), IBoundMemberUse
{
	/// <summary>The array.</summary>
	public BoundExpression Array { get; } = array;

	/// <summary>One <c>int</c> index per dimension.</summary>
	public ImmutableArray<BoundExpression> Indices { get; } = indices;

	/// <summary>Whether a null array reads as empty, giving the element default (as <see cref="BoundPropertyAccess.NullReadsAsEmpty"/>). A write ignores it.</summary>
	public bool NullReadsAsEmpty { get; init; }

	/// <inheritdoc/>
	public BoundExpression? Receiver => Array;

	/// <inheritdoc/>
	public string Action => "index it";
}

/// <summary>A call to a .NET method: <c>sb.Append(x)</c>, <c>Math.Max(a, b)</c>.</summary>
public sealed class BoundMethodCall(SyntaxNode syntax, BoundExpression? receiver, MethodInfo method, ImmutableArray<BoundExpression> arguments)
	: BoundExpression(syntax, method.ReturnType == typeof(void) ? TypeSymbol.Void : TypeSymbol.From(method.ReturnType)), IBoundMemberUse
{
	/// <inheritdoc/>
	public BoundExpression? Receiver { get; } = receiver;

	/// <summary>The method overload resolution chose.</summary>
	public MethodInfo Method { get; } = method;

	/// <summary>One argument per parameter, converted to its type: a <c>params</c> array made, defaults filled in.</summary>
	public ImmutableArray<BoundExpression> Arguments { get; } = arguments;

	/// <inheritdoc/>
	/// <remarks>Made when an error message asks for it, not for every call bound; <c>await</c> sets its own.</remarks>
	public string Action { get => field ?? $"call .{Method.Name}"; init; }

	/// <summary>
	/// For the call of <c>AsyncCalls.Start</c> an async call is lowered to (.NET interop §3, slice 5c): what it starts, which the
	/// IL tier starts as a state machine instead. The interpreter runs the call as it is. Null on any other call.
	/// </summary>
	public BoundAsyncStart? Starts { get; init; }
}

/// <summary>
/// What a lowered async call starts (<see cref="BoundMethodCall.Starts"/>): the async procedure <see cref="Procedure"/> with
/// <see cref="Arguments"/>, which read the hidden variables the call evaluated them into, or are literals; or, with no
/// procedure, <see cref="Body"/> itself, the body of a <c>lam async</c>.
/// </summary>
/// <param name="Body">The lambda the lowering starts: one that calls the procedure, or the async lambda's own body.</param>
/// <param name="Procedure">The async procedure called; null for an async lambda's body.</param>
/// <param name="Arguments">The procedure's arguments, read where the call is; empty for an async lambda's body.</param>
public sealed record BoundAsyncStart(LambdaSymbol Body, ProcedureSymbol? Procedure, ImmutableArray<BoundExpression> Arguments);

/// <summary>
/// A delegate made of a .NET method, from a method group converted to a delegate type (.NET
/// interop §2, <i>Method groups</i>): <c>f as Func of (string, int) = int.Parse</c>. The receiver
/// is evaluated, and checked for null, when the delegate is made; a value type's is boxed, a copy,
/// as in C#. A virtual method is bound to the receiver's override.
/// </summary>
public sealed class BoundDelegateCreation(SyntaxNode syntax, BoundExpression? receiver, MethodInfo method, TypeSymbol delegateType)
	: BoundExpression(syntax, delegateType), IBoundMemberUse
{
	/// <inheritdoc/>
	public BoundExpression? Receiver { get; } = receiver;

	/// <summary>The method the delegate calls: made with its type arguments when it is generic.</summary>
	public MethodInfo Method { get; } = method;

	/// <inheritdoc/>
	public string Action => $"make a delegate of .{Method.Name}";
}

/// <summary>
/// An argument passed by reference, <c>out n</c> or <c>ref total</c> (.NET interop §2, <i><c>ref</c>
/// and <c>out</c> arguments</i>): only ever an argument of a <see cref="BoundMethodCall"/> or a
/// <see cref="BoundObjectCreation"/>, whose parameter is a reference to its type. Both tiers copy
/// the variable in (for <c>ref</c>) and copy the value back when the method returns, so they agree;
/// a method that throws leaves the variable as it was.
/// </summary>
public sealed class BoundByReference(SyntaxNode syntax, bool isOut, VariableSymbol? variable, TypeSymbol type) : BoundExpression(syntax, type)
{
	/// <summary>Whether it is <c>out</c>, which passes no value in; otherwise <c>ref</c>.</summary>
	public bool IsOut { get; } = isOut;

	/// <summary>
	/// The variable. In a bound call it is always there; before overload resolution it is
	/// <see langword="null"/> for an <c>out</c> argument whose variable the call declares, and whose
	/// type is then <see cref="TypeSymbol.Error"/> until a method gives it one.
	/// </summary>
	public VariableSymbol? Variable { get; } = variable;

	/// <summary>The name an <c>out</c> argument declares, or <see langword="null"/> for the hidden one a try-call adds.</summary>
	internal string? Declares { get; init; }

	/// <summary>A variable a procedure exposed before the top level gave it a type, which the call then gives one.</summary>
	internal VariableSymbol? Existing { get; init; }
}

/// <summary>
/// <see cref="Value"/> when <see cref="Condition"/> is true, otherwise null. A try-call (.NET interop §2,
/// <i>Try-calls</i>) is one: <c>int.TryParse(s)</c>, a call to a method that returns <c>bool</c> with its last
/// <c>out</c> argument left out, passes a hidden variable for it, which is the value when it returns
/// <see langword="true"/>. So is the conversion of a nullable tuple to another (language design §4).
/// </summary>
public sealed class BoundOrNull(SyntaxNode syntax, BoundExpression condition, BoundExpression value) : BoundExpression(syntax, value.Type)
{
	/// <summary>Whether there is a value, a <c>bool</c>: a try-call's call, whose last argument is a <see cref="BoundByReference"/> to a temporary.</summary>
	public BoundExpression Condition { get; } = condition;

	/// <summary>The value, of a type that has null: evaluated only when the condition is <see langword="true"/>, and made of variables only, so it never awaits.</summary>
	public BoundExpression Value { get; } = value;
}

/// <summary>
/// <see cref="Assignments"/> in order, then <see cref="Value"/>, which is the sequence's value: how
/// named arguments written out of their parameters' order still run in the order they are written
/// (.NET interop §2, <i>Named arguments</i>). Each assignment is to a temporary of the binder's.
/// </summary>
public sealed class BoundSequence(SyntaxNode syntax, ImmutableArray<BoundAssignment> assignments, BoundExpression value) : BoundExpression(syntax, value.Type)
{
	/// <summary>The assignments that run first.</summary>
	public ImmutableArray<BoundAssignment> Assignments { get; } = assignments;

	/// <summary>The value, read after them.</summary>
	public BoundExpression Value { get; } = value;

	/// <summary>
	/// For the sequence an <c>await</c> of a value of a known type is lowered to (.NET interop §2, <i>Awaiting</i>): its parts,
	/// with which the IL tier lets an async body's state machine give up its thread at the wait (§3, slice 5c). The
	/// interpreter runs the sequence as it is, as does the IL tier anywhere else. Null on any other sequence.
	/// </summary>
	public BoundAwaitParts? Await { get; init; }
}

/// <summary>A <c>when test to value</c> of a <see cref="BoundSelectValue"/>: a <c>bool</c>, and a value of the select's type.</summary>
public readonly record struct BoundSelectCase(BoundExpression Condition, BoundExpression Value);

/// <summary>
/// A <c>select</c> that is a value (language design §7): the value of the first case whose condition is true, else <see cref="Otherwise"/>, else
/// RQ1000. The conditions after that one, and the other values, are not evaluated.
/// </summary>
public sealed class BoundSelectValue(SyntaxNode syntax, BoundAssignment? held, ImmutableArray<BoundSelectCase> cases, BoundExpression? otherwise, TypeSymbol type)
	: BoundExpression(syntax, type)
{
	/// <summary>What keeps the value the conditions test, before them; <see langword="null"/> when each is a condition of its own.</summary>
	public BoundAssignment? Held { get; } = held;

	/// <summary>The cases, in order.</summary>
	public ImmutableArray<BoundSelectCase> Cases { get; } = cases;

	/// <summary>The value when no condition is true; <see langword="null"/> when there is no <c>default</c>.</summary>
	public BoundExpression? Otherwise { get; } = otherwise;

	/// <summary>
	/// What it was made of, with which a conversion makes it again, so that each value is converted itself (<c>x as byte = select …</c>). Null once
	/// it is an argument of a call that is resolved when it runs (<see cref="BodyBinder.AtRunTime"/>).
	/// </summary>
	internal SelectParts? Parts { get; set; }
}
/// <summary>
/// The parts of a lowered <c>await</c> (<see cref="BoundSequence.Await"/>), past the stores of <see cref="BoundSequence.Assignments"/>:
/// the awaiter is in <see cref="Awaiter"/> by then.
/// </summary>
/// <param name="Awaiter">The hidden variable that holds the awaiter.</param>
/// <param name="IsCompleted">The awaiter's <c>IsCompleted</c>, read from <see cref="Awaiter"/>.</param>
/// <param name="Awaited">What the run is told an await saw (<c>ScriptRun.Observe</c>): the task as an object, or null.</param>
/// <param name="Result">The awaiter's <c>GetResult()</c>, called on <see cref="Awaiter"/>: the await's value.</param>
public sealed record BoundAwaitParts(VariableSymbol Awaiter, BoundExpression IsCompleted, BoundExpression Awaited, BoundExpression Result);

/// <summary>A new object: calling a type, <c>StringBuilder()</c>.</summary>
/// <remarks>
/// <paramref name="type"/> is the constructor's type, or a tuple value's own tuple type, which names
/// its elements or has a <c>dynamic</c> one (language design §4) and is the same .NET type.
/// </remarks>
public sealed class BoundObjectCreation(SyntaxNode syntax, ConstructorInfo constructor, ImmutableArray<BoundExpression> arguments, TypeSymbol? type = null)
	: BoundExpression(syntax, type ?? TypeSymbol.From(constructor.DeclaringType!))
{
	/// <summary>The constructor overload resolution chose.</summary>
	public ConstructorInfo Constructor { get; } = constructor;

	/// <summary>One argument per parameter, as for <see cref="BoundMethodCall.Arguments"/>.</summary>
	public ImmutableArray<BoundExpression> Arguments { get; } = arguments;

	/// <summary>
	/// For a tuple value, <c>(1, "a")</c> (language design §4), its elements as bound, before they
	/// were converted to the natural tuple's types; default for any other creation. The binder
	/// converts the value to another tuple type element by element from these, as C# does, so
	/// <c>(1, "a")</c> becomes a <c>(long, string)</c>. The tiers never read them.
	/// </summary>
	internal ImmutableArray<BoundExpression> TupleElements { get; init; }
}

/// <summary>A one-dimensional array of the given elements: the arguments of a <c>params</c> parameter, or an array literal, <c>[2, 3, 5]</c>.</summary>
public sealed class BoundArrayCreation(SyntaxNode syntax, TypeSymbol arrayType, ImmutableArray<BoundExpression> elements) : BoundExpression(syntax, arrayType)
{
	/// <summary>The elements, converted to the element type.</summary>
	public ImmutableArray<BoundExpression> Elements { get; } = elements;

	/// <summary>
	/// For an array literal, its elements as bound, before they were converted to the element type;
	/// default for any other creation. The binder makes the literal again from these for a declared
	/// array type (language design §4), so <c>[1, 2]</c> becomes an <c>array of long</c> where one is
	/// wanted. The tiers never read them.
	/// </summary>
	internal ImmutableArray<BoundExpression> CollectionElements { get; init; }
}

/// <summary>
/// A collection made by its constructor that takes nothing, then given each element by its
/// <c>Add</c> method in turn, as C# makes a collection expression of such a type: an array literal
/// as a <c>List of int</c> or a <c>HashSet of string</c> (language design §4).
/// </summary>
public sealed class BoundCollectionCreation(SyntaxNode syntax, TypeSymbol type, ConstructorInfo constructor, MethodInfo add, ImmutableArray<BoundExpression> elements)
	: BoundExpression(syntax, type)
{
	/// <summary>The public constructor of the collection's class that takes no arguments.</summary>
	public ConstructorInfo Constructor { get; } = constructor;

	/// <summary>The public instance <c>Add</c> method that takes one element; what it returns is dropped.</summary>
	public MethodInfo Add { get; } = add;

	/// <summary>The elements, converted to <see cref="Add"/>'s parameter type, evaluated and added one at a time.</summary>
	public ImmutableArray<BoundExpression> Elements { get; } = elements;
}

/// <summary>
/// A member of a <c>dynamic</c> value read, written or called, or a call with a <c>dynamic</c>
/// argument: done by <see cref="Site"/> when it runs, which finds the member or overload by the
/// run-time types (.NET interop §2, <i>Members of <c>dynamic</c> values</i>). Its value is
/// <c>dynamic</c>; a constructor's is converted to the type by the binder.
/// </summary>
public sealed class BoundDynamicOperation(SyntaxNode syntax, DynamicSite site, BoundExpression? receiver, ImmutableArray<BoundExpression> arguments)
	: BoundExpression(syntax, TypeSymbol.Dynamic)
{
	/// <summary>What finds and does the work. One per place in the program, shared by both tiers.</summary>
	public DynamicSite Site { get; } = site;

	/// <summary>The value whose member is used, as a <c>dynamic</c>; <see langword="null"/> for a static method or a constructor. Evaluated first; the site checks it for null.</summary>
	public BoundExpression? Receiver { get; } = receiver;

	/// <summary>The arguments, indexes or value written, each as a <c>dynamic</c>, in the order the script evaluates them: a written value last.</summary>
	public ImmutableArray<BoundExpression> Arguments { get; } = arguments;
}

/// <summary>An expression that could not be bound; a diagnostic says why.</summary>
public sealed class BoundError(SyntaxNode syntax) : BoundExpression(syntax, TypeSymbol.Error);

/// <summary>
/// A lambda, bound to its delegate type (.NET interop §2, <i>Lambdas and delegates</i>): its value
/// is a new delegate, which carries the cells of <see cref="LambdaSymbol.Captures"/> as they are where
/// it is made.
/// </summary>
public sealed class BoundLambda(SyntaxNode syntax, LambdaSymbol lambda) : BoundExpression(syntax, lambda.DelegateType)
{
	/// <summary>The lambda: its parameters, body and captured variables.</summary>
	public LambdaSymbol Lambda { get; } = lambda;
}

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

/// <summary>
/// <c>target = value</c> where the target is a field, a property, an indexer or an array element.
/// The target's receiver and arguments are evaluated first, then the value, then the store. A
/// receiver of a value type is always a variable, changed in place.
/// </summary>
public sealed class BoundMemberAssignment(SyntaxNode syntax, BoundExpression target, BoundExpression value) : BoundStatement(syntax)
{
	/// <summary>Where the value goes: a <see cref="BoundFieldAccess"/>, <see cref="BoundPropertyAccess"/> or <see cref="BoundArrayElement"/>.</summary>
	public BoundExpression Target { get; } = target;

	/// <summary>The value, already converted to the target's type.</summary>
	public BoundExpression Value { get; } = value;
}

/// <summary><c>say [value]</c> or <c>warn [value]</c>: writes the value as text (as concatenation formats it) and a line break.</summary>
public sealed class BoundSay(SyntaxNode syntax, BoundExpression? value) : BoundStatement(syntax)
{
	/// <summary>What to write; <see langword="null"/> for an empty line.</summary>
	public BoundExpression? Value { get; } = value;

	/// <summary>
	/// Whether it is a REPL entry's expression (<see cref="Syntax.Parsing.NodeKind.Echo"/>), which writes nothing
	/// for a null value: a call on a <c>dynamic</c> session variable gives null for a method with no value,
	/// which the binder cannot tell, and a REPL says nothing for those, as Python's says nothing for <c>None</c>.
	/// Entries run on the interpreter alone, so only it reads this.
	/// </summary>
	public bool IsEcho { get; init; }

	/// <summary>Whether it is a <c>warn</c>, which writes to the run's error output (<see cref="Runtime.ScriptRun.Warn"/>). Never an echo too.</summary>
	public bool IsWarning { get; init; }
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
///     if not BottomCondition: leave
///     Increment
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

	/// <summary>
	/// Tested after each pass (<c>end while x</c>, or <c>not x</c> for <c>end until x</c>), before <see cref="Increment"/>, so it sees
	/// the pass just run, as Rexx's <c>do i = 1 to 5 until x</c>; the loop ends when it is false.
	/// </summary>
	public BoundExpression? BottomCondition { get; } = bottomCondition;
}

/// <summary>When <c>do over</c> disposes its enumerator, as C#'s <c>foreach</c> does.</summary>
public enum EnumeratorDisposal
{
	/// <summary>Never: a sealed class or a struct that is not <see cref="IDisposable"/>.</summary>
	None,

	/// <summary>Always (when not null): the enumerator's type is <see cref="IDisposable"/>.</summary>
	Always,

	/// <summary>When the enumerator turns out to be <see cref="IDisposable"/> as it runs: a type that is not sealed.</summary>
	WhenDisposable,
}

/// <summary>
/// How <c>do over</c> walks a collection that is neither an array nor a string, found as C#'s
/// <c>foreach</c> finds it: a public <c>GetEnumerator()</c> whose result has <c>MoveNext()</c> and
/// <c>Current</c>, else <see cref="IEnumerable{T}"/>, else <see cref="System.Collections.IEnumerable"/>.
/// </summary>
/// <param name="GetEnumerator">Called once, on the collection.</param>
/// <param name="MoveNext">Called on the enumerator before each pass.</param>
/// <param name="Current">The getter of the enumerator's <c>Current</c>; its type is the element type.</param>
/// <param name="Disposal">Whether the enumerator is disposed when the loop ends, however it ends.</param>
public sealed record EnumeratorInfo(MethodInfo GetEnumerator, MethodInfo MoveNext, MethodInfo Current, EnumeratorDisposal Disposal)
{
	/// <summary>The enumerator's type, as <see cref="GetEnumerator"/> gives it.</summary>
	public Type Type => GetEnumerator.ReturnType;
}

/// <summary>
/// <c>do item over items</c>: an array, a string, or any collection C#'s <c>foreach</c> takes
/// (<see cref="Enumerator"/>); <c>null</c> reads as empty, so it runs no passes (§5). Each pass
/// assigns the next element to <see cref="Element"/>, which has the element type; when the loop
/// variable has another type, the body starts with the assignment that converts it.
/// </summary>
public sealed class BoundForEach(
	SyntaxNode syntax, LoopSymbol loop, VariableSymbol element, BoundExpression collection, BoundStatement body, BoundExpression? bottomCondition,
	EnumeratorInfo? enumerator = null, VariableSymbol? items = null, VariableSymbol? index = null)
	: BoundStatement(syntax)
{
	/// <summary>
	/// In a program bound to move (language design §11, <i>Tiering</i>, slice 3b), for an array or a string: the hidden
	/// variable that holds the collection while the loop walks it, which a pass that moves hands to compiled code with
	/// <see cref="Index"/>. Null in any other loop.
	/// </summary>
	public VariableSymbol? Items { get; } = items;

	/// <summary>With <see cref="Items"/>: the hidden <c>int</c> variable that holds the index of the next element.</summary>
	public VariableSymbol? Index { get; } = index;

	/// <summary>How to walk the collection, when it is neither an array, a string nor <c>dynamic</c>.</summary>
	public EnumeratorInfo? Enumerator { get; } = enumerator;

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

/// <summary>
/// <see cref="Body"/>, then <see cref="Finally"/> however the body ends: normally, by <c>leave</c>,
/// <c>iterate</c>, <c>jump</c>, <c>return</c> or <c>exit</c>, or by an exception, which goes on after
/// it. C#'s <c>try/finally</c>. Made by the binder for <c>try … finally</c> and <c>do using</c>; no
/// <c>leave</c>, <c>iterate</c>, <c>jump</c> or <c>return</c> leaves <see cref="Finally"/> (RQ0173).
/// </summary>
public sealed class BoundTryFinally(SyntaxNode syntax, BoundBlock body, BoundBlock @finally, bool awaits = false) : BoundStatement(syntax)
{
	/// <summary>The protected statements.</summary>
	public BoundBlock Body { get; } = body;

	/// <summary>What runs when <see cref="Body"/> ends.</summary>
	public BoundBlock Finally { get; } = @finally;

	/// <summary>
	/// Whether <see cref="Finally"/> holds an <c>await</c>. Then both tiers run it as C# compiles a <c>finally</c> that awaits:
	/// an error from <see cref="Body"/> is caught, placed where it was thrown, held while <see cref="Finally"/> runs after
	/// the block, and thrown again after it with its stack trace. So <see cref="Finally"/> runs before the <c>when</c> of a
	/// <c>catch</c> further out tests the error, not after, as C#'s does; and a compiled body can stop in it at a real wait.
	/// </summary>
	public bool Awaits { get; } = awaits;

	/// <summary>
	/// Where the <c>leave</c>s, <c>iterate</c>s and <c>jump</c>s in <see cref="Body"/> go outside it, each once: the branches the
	/// IL tier takes through a <see cref="Finally"/> that awaits, which it runs after the block. Found when first asked.
	/// </summary>
	public ImmutableArray<LoopExit> BodyExits => bodyExits.IsDefault ? bodyExits = MovableLoops.ExitsOf(Body) : bodyExits;

	ImmutableArray<LoopExit> bodyExits;
}

/// <summary>
/// <c>try … catch … end</c>: <see cref="Body"/>, and when it throws, the first of
/// <see cref="Catches"/> that takes the exception. A <c>try</c> with a <c>finally</c> is this inside a
/// <see cref="BoundTryFinally"/>, as C# compiles one.
/// </summary>
public sealed class BoundTryCatch(SyntaxNode syntax, BoundBlock body, ImmutableArray<BoundCatch> catches) : BoundStatement(syntax)
{
	/// <summary>The protected statements.</summary>
	public BoundBlock Body { get; } = body;

	/// <summary>The <c>catch</c> clauses, in order.</summary>
	public ImmutableArray<BoundCatch> Catches { get; } = catches;
}

/// <summary>
/// One <c>catch [name] [as Type] [when condition]</c>. Each tier runs it as an exception filter, in
/// this order: place the error (<see cref="Runtime.ScriptErrors.Locate"/>); take what <see cref="Runtime.Raising.Caught"/>
/// says the script sees (nothing for an <c>exit</c>); test it against <see cref="ExceptionType"/>;
/// assign it to <see cref="Caught"/>; run <see cref="Store"/>; test <see cref="Filter"/>, an error in
/// which counts as false, as in C#. Then, once the frames further in are unwound, <see cref="Body"/>.
/// </summary>
/// <param name="ExceptionType">The type caught: the one written, or <see cref="Exception"/>.</param>
/// <param name="Caught">A hidden variable of that type, holding what was caught: what a bare <c>raise</c> rethrows, whatever the named variable is assigned since.</param>
/// <param name="Store">The assignment of the named variable from <see cref="Caught"/>; <see langword="null"/> for a <c>catch</c> without a name.</param>
/// <param name="Filter">The <c>when</c> condition, as a <c>bool</c>.</param>
/// <param name="Body">The clauses of the <c>catch</c>.</param>
public sealed record BoundCatch(Type ExceptionType, VariableSymbol Caught, BoundAssignment? Store, BoundExpression? Filter, BoundBlock Body);

/// <summary>
/// <c>raise value</c>, which throws the exception <see cref="Value"/> gives (RQ1007 for null), or a
/// bare <c>raise</c>, which throws <see cref="Rethrown"/> again with its stack trace, as C#'s
/// <c>throw;</c> does.
/// </summary>
public sealed class BoundRaise(SyntaxNode syntax, BoundExpression? value, VariableSymbol? rethrown) : BoundStatement(syntax)
{
	/// <summary>The exception to throw, converted to <see cref="Exception"/>; <see langword="null"/> for a bare <c>raise</c>.</summary>
	public BoundExpression? Value { get; } = value;

	/// <summary>For a bare <c>raise</c>: the hidden variable of the <c>catch</c> it is in.</summary>
	public VariableSymbol? Rethrown { get; } = rethrown;
}

/// <summary>One <c>when condition then clause</c> of a <c>select</c>.</summary>
public readonly record struct BoundWhen(BoundExpression Condition, BoundStatement Body);

/// <summary><c>select … end</c>: the first <c>when</c> whose condition is true runs, else <c>default</c>.</summary>
public sealed class BoundSelect(SyntaxNode syntax, ImmutableArray<BoundWhen> cases, BoundStatement? otherwise) : BoundStatement(syntax)
{
	/// <summary>The cases, in order.</summary>
	public ImmutableArray<BoundWhen> Cases { get; } = cases;

	/// <summary>What runs when no case does; <see langword="null"/> when there is no <c>default</c>.</summary>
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

/// <summary>
/// <c>interpret code [expose …] [using …]</c>: compiles the code when it runs, and runs it on the
/// interpreter in the same run (language design §9). It sees the variables its lists give it, in
/// their cells (<see cref="VariableSymbol.IsCaptured"/>), and none of the script's procedures.
/// </summary>
public sealed class BoundInterpret(SyntaxNode syntax, BoundExpression code, bool abutment, bool isChecked, int list, ImmutableArray<VariableSymbol> variables) : BoundStatement(syntax)
{
	/// <summary>Its index in <see cref="BoundProgram.InterpretSites"/>.</summary>
	public int List { get; } = list;

	/// <summary>The variables it gives the code, in the order of the list: their cells are what the code gets.</summary>
	public ImmutableArray<VariableSymbol> Variables { get; } = variables;

	/// <summary>The code, a <c>string</c>; null reads as empty.</summary>
	public BoundExpression Code { get; } = code;

	/// <summary>Whether blank concatenation is on in the script, and so in the code unless it says otherwise (<c>#abutment</c>).</summary>
	public bool Abutment { get; } = abutment;

	/// <summary>Whether arithmetic is checked where the <c>interpret</c> is, and so in the code unless it says otherwise (<c>#checked</c>).</summary>
	public bool IsChecked { get; } = isChecked;
}

// ── Tracing (language design §7, Tracing) ─────────────────────────────────────────

/// <summary>
/// <c>trace setting</c> or <c>trace value text</c>: sets the run's <see cref="ScriptTracer.Setting"/>. Also what
/// a procedure or block lambda that may change the setting ends with, in a <c>finally</c>, to give its caller's setting
/// back. Only in a program whose run has a tracer (<see cref="BoundProgram.NeedsTracer"/>): one that can trace or interprets.
/// </summary>
public sealed class BoundTrace(SyntaxNode syntax, TraceSetting setting, BoundExpression? value) : BoundStatement(syntax)
{
	/// <summary>The setting, when <see cref="Value"/> is null.</summary>
	public TraceSetting Setting { get; } = setting;

	/// <summary>
	/// What it does to pausing (interactive tracing), with <see cref="Setting"/>: <c>trace ?setting</c>, a bare <c>trace ?</c>,
	/// or a setting without <c>?</c>, which turns it off. Null in a program that cannot pause (<see cref="BoundProgram.CanPause"/>),
	/// where it is off and stays off, so the setting is all there is to set.
	/// </summary>
	public TracePause? Pause { get; init; }

	/// <summary>
	/// The setting when the clause runs: a <c>string</c> (<c>trace value</c>, RQ1013 for a word that names no
	/// setting), or an <c>int</c>, a setting <see cref="BoundTraceSetting"/> kept; <see langword="null"/> for <see cref="Setting"/>.
	/// </summary>
	public BoundExpression? Value { get; } = value;
}

/// <summary>
/// The trace setting now, and whether it pauses, as an <c>int</c> (<see cref="ScriptTracer.Keep"/>): what a procedure
/// keeps, to give back when it returns. Evaluating it gives the body a trace flow of its own, a copy of its caller's.
/// </summary>
public sealed class BoundTraceSetting(SyntaxNode syntax) : BoundExpression(syntax, TypeSymbol.Int);

/// <summary>
/// Where a run that pauses (interactive tracing, language design §7) takes the pause due after the clause before: in front of
/// a clause's trace, in a program that can pause (<see cref="BoundProgram.CanPause"/>). Each line typed at it runs as the code
/// of an <c>interpret</c> that gives it every variable in reach there, by its own entry in <see cref="BoundProgram.InterpretSites"/>.
/// </summary>
public sealed class BoundPause(SyntaxNode syntax, bool abutment, bool isChecked, int list, ImmutableArray<VariableSymbol> variables) : BoundStatement(syntax)
{
	/// <summary>Its index in <see cref="BoundProgram.InterpretSites"/>.</summary>
	public int List { get; } = list;

	/// <summary>The variables in reach, in the order of its site's list: their cells are what a line gets.</summary>
	public ImmutableArray<VariableSymbol> Variables { get; } = variables;

	/// <summary>Whether blank concatenation is on where it is, and so in a line typed at it.</summary>
	public bool Abutment { get; } = abutment;

	/// <summary>Whether arithmetic is checked where it is, and so in a line typed at it.</summary>
	public bool IsChecked { get; } = isChecked;
}

/// <summary>
/// A clause shown by <c>trace</c>: when the setting is <see cref="Level"/> or more, writes <see cref="Text"/> and,
/// at <see cref="TraceSetting.Results"/>, <see cref="Result"/>. The binder adds these only to a program that can
/// trace (<see cref="BoundProgram.Traces"/>), so any other runs as if <c>trace</c> did not exist.
/// </summary>
public sealed class BoundTracePoint(SyntaxNode syntax, TraceSetting level, string text, BoundExpression? result) : BoundStatement(syntax)
{
	/// <summary>The least setting that shows it: <see cref="TraceSetting.Labels"/> for a label or a procedure entered, <see cref="TraceSetting.All"/> for a clause.</summary>
	public TraceSetting Level { get; } = level;

	/// <summary>The clause's lines, as the trace shows them: its line number, <c>*-*</c> and its text.</summary>
	public string Text { get; } = text;

	/// <summary>What to show as the clause's result, evaluated only to show it: a loop's variable at each pass; or <see langword="null"/>.</summary>
	public BoundExpression? Result { get; } = result;
}

/// <summary>
/// A value a clause computes, shown by <c>trace results</c>: <see cref="Value"/>, written once it is known. With
/// <see cref="Text"/>, the clause's text first, at <c>trace all</c> or more: for a test made again at each pass
/// (<c>do while</c>, <c>end until</c>, <c>when</c>), whose clause has no statement of its own to put a
/// <see cref="BoundTracePoint"/> before.
/// </summary>
public sealed class BoundTraced(SyntaxNode syntax, BoundExpression value, string? text) : BoundExpression(syntax, value.Type)
{
	/// <summary>The value, whose type this is.</summary>
	public BoundExpression Value { get; } = value;

	/// <summary>The clause's lines, written before <see cref="Value"/> is evaluated; <see langword="null"/> when a <see cref="BoundTracePoint"/> wrote them.</summary>
	public string? Text { get; } = text;

	/// <summary>
	/// <paramref name="statement"/> without the trace of the value it computes, as the binder had it before it added
	/// one (<c>BodyBinder.TraceClause</c>), for a body a tier compiles without tracing.
	/// </summary>
	public static BoundStatement Untraced(BoundStatement statement) => statement switch
	{
		BoundAssignment { Value: BoundTraced traced } a => new BoundAssignment(a.Syntax, a.Variable, traced.Value),
		BoundMemberAssignment { Value: BoundTraced traced } m => new BoundMemberAssignment(m.Syntax, m.Target, traced.Value),
		BoundSay { Value: BoundTraced traced } say => new BoundSay(say.Syntax, traced.Value) { IsEcho = say.IsEcho, IsWarning = say.IsWarning },
		BoundReturn { Value: BoundTraced traced } ret => new BoundReturn(ret.Syntax, traced.Value),
		BoundExit { Value: BoundTraced traced } exit => new BoundExit(exit.Syntax, traced.Value),
		BoundIf { Condition: BoundTraced traced } branch => new BoundIf(branch.Syntax, traced.Value, branch.Then, branch.Else),
		_ => statement,
	};
}
