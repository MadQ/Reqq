namespace Reqq.Syntax.Parsing;

/// <summary>
/// One node of a syntax tree. Nodes are stored in postorder (children before their parent), and
/// a node knows how many nodes its subtree holds, itself included, so a parent never points at
/// its children: they are the subtrees just before it. See <see cref="ParseResult"/>.
/// </summary>
/// <remarks>
/// 12 bytes, like a token. The layout is the one Carbon's toolchain uses for its parse tree:
/// appending in postorder needs no fix-ups (a parent is written once its children are done), and
/// a walk over the array is a walk over contiguous memory.
/// </remarks>
/// <param name="Token">
/// The index of the token the node stands for: its keyword or operator, or the token of a leaf.
/// For an <see cref="NodeFlags.Implicit"/> node, the first token of its subtree; for a
/// <see cref="NodeFlags.Missing"/> one, the token it was expected before.
/// </param>
/// <param name="SubtreeSize">The number of nodes in the subtree: 1 for a leaf.</param>
/// <param name="Kind">What the node is.</param>
/// <param name="Flags">Whether it is missing or implicit.</param>
public readonly record struct Node(int Token, int SubtreeSize, NodeKind Kind, NodeFlags Flags = NodeFlags.None)
{
	/// <summary>Whether the parser made the node up because the source lacks it.</summary>
	public bool IsMissing => (Flags & NodeFlags.Missing) != 0;

	/// <summary>Whether <see cref="Token"/> belongs to this node. Every token but clause ends belongs to exactly one node.</summary>
	public bool OwnsToken => (Flags & (NodeFlags.Missing | NodeFlags.Implicit)) == 0;
}

/// <summary>What is special about a node.</summary>
[Flags]
public enum NodeFlags : byte
{
	/// <summary>An ordinary node: it owns its token.</summary>
	None = 0,

	/// <summary>Missing from the source; a diagnostic says so. It owns no token.</summary>
	Missing = 1,

	/// <summary>A node with no token of its own, such as a call or a blank concatenation: only its children have tokens.</summary>
	Implicit = 2,

	/// <summary>The name of a tuple type's element, <c>(name as Type, …)</c>: a <see cref="NodeKind.Declaration"/> that declares no variable.</summary>
	TupleElement = 4,
}

/// <summary>
/// What a node is. The children of each kind are listed in order; <c>[…]</c> is optional,
/// <c>…*</c> repeats, and <c>Token(x)</c> is a <see cref="Token"/> leaf for the keyword or
/// punctuation <c>x</c>.
/// </summary>
public enum NodeKind : byte
{
	/// <summary>The root. Owns the end-of-file token. Children: the file's clauses.</summary>
	CompilationUnit,

	// ── Leaves ──────────────────────────────────────────────────────────────────────

	/// <summary>A keyword or a piece of punctuation that only marks a place, such as <c>(</c>, <c>,</c> or <c>then</c>. The token says which.</summary>
	Token,

	/// <summary>A token skipped while recovering from an error. A diagnostic was reported for it or before it.</summary>
	Skipped,

	/// <summary>A name: a variable, a type, a member, a label.</summary>
	Name,

	/// <summary>A literal: a number, a string of any kind, a character, <c>true</c>, <c>false</c> or <c>null</c>.</summary>
	Literal,

	/// <summary>The literal text between the holes of an interpolated string.</summary>
	InterpolatedText,

	/// <summary>A directive line, <c>#…</c>.</summary>
	Directive,

	// ── Expressions ─────────────────────────────────────────────────────────────────

	/// <summary>Implicit. <c>(x)</c>. Children: Token((), expression, Token()).</summary>
	Parenthesized,

	/// <summary>
	/// Implicit. <c>(a, b)</c>, as an expression or a type. Children: Token((), item, (Token(,), item)*, Token()).
	/// An item of a value may be a NamedArgument, <c>x: 1</c>; one of a type a Declaration, <c>x as int</c>.
	/// </summary>
	Tuple,

	/// <summary><c>-x</c>, <c>+x</c>, <c>not x</c>. Owns the operator. Children: operand.</summary>
	Unary,

	/// <summary><c>await task</c>. Owns <c>await</c>. Children: operand.</summary>
	Await,

	/// <summary>An operator between two operands, <c>||</c> included. Owns the operator. Children: left, right.</summary>
	Binary,

	/// <summary>Implicit. Two terms with a blank between them and no operator: <c>"Total:" total</c>. Children: left, right.</summary>
	BlankConcatenation,

	/// <summary>Implicit. Two terms with nothing between them: <c>name"!"</c>. Children: left, right.</summary>
	AbuttalConcatenation,

	/// <summary>
	/// <c>x is null</c>, <c>x is not null</c>, <c>x is T</c>, <c>x is 33</c>, <c>x is &gt;= 2</c>, <c>x is (A or B)</c>. Owns
	/// <c>is</c>. Children: left, [Token(not)], then a type, or the value, <see cref="Comparison"/> or <see cref="Parenthesized"/>
	/// of a pattern (language design §6). Only the first part of a pattern without brackets: <c>x is A or B</c> is a
	/// <see cref="Binary"/> of this and <c>B</c>, which the binder gives its left side.
	/// </summary>
	Is,

	/// <summary>A comparison with its left side left out, a part of a pattern: the <c>&gt;= 2</c> of <c>x is &gt;= 2</c>. Owns the operator. Children: right.</summary>
	Comparison,

	/// <summary><c>a.b</c>. Owns the dot. Children: left, Name.</summary>
	MemberAccess,

	/// <summary>
	/// Implicit. What the dot of a name that starts with one is of: the item of a terse lambda, <c>.name</c> for
	/// <c>lam x to x.name</c> (language design §10). A leaf, the left side of a <see cref="MemberAccess"/>, which owns the dot.
	/// </summary>
	Item,

	/// <summary>Implicit. <c>f(a, b)</c>. Children: callee, Token((), [argument, (Token(,), argument)*], Token()).</summary>
	Call,

	/// <summary>Implicit. <c>a[i, j]</c>. Children: target, Token([), argument, (Token(,), argument)*, Token(]).</summary>
	Index,

	/// <summary>
	/// A generic type: <c>List of int</c>. Owns <c>of</c>. Children: type, type argument (a <see cref="Tuple"/> for several).
	/// For an array type with a rank, <c>array 2d of int</c>, the rank is between them, a <see cref="Literal"/>.
	/// </summary>
	Generic,

	/// <summary>A nullable type: <c>int?</c>. Owns <c>?</c>. Children: type.</summary>
	Nullable,

	/// <summary>A value with a default for missing entries: <c>Dictionary of (string, int) default 0</c>, also a declaration's type (<c>count as Dictionary of (string, int) default 0</c>). Owns <c>default</c>. Children: value or type, default.</summary>
	DefaultValue,

	/// <summary>Implicit. <c>$"…{x}…"</c>. Children: Token($"), (InterpolatedText or Interpolation)*, Token(").</summary>
	InterpolatedString,

	/// <summary>Implicit. One hole: <c>{x,10:N2}</c>. Children: Token({), expression, [Token(,), alignment], [Token(:N2)], Token(}).</summary>
	Interpolation,

	/// <summary>
	/// <c>lam x to x * 2</c>, <c>lam (a, b) do … end</c>. Owns <c>lam</c>. Children: the parameters
	/// (one Parameter, or Token((), Parameter, (Token(,), Parameter)*, Token())), then either
	/// Token(to) and an expression, or Token(do), clauses and End.
	/// </summary>
	Lambda,

	/// <summary>A parameter: <c>name [as Type] [= default]</c>. Owns the name. Children: [Token(as), type], [Token(=), default].</summary>
	Parameter,

	/// <summary>An argument passed by reference: <c>out n</c>, <c>ref total</c>. Owns <c>out</c> or <c>ref</c>. Children: the variable (a name, or what was written instead).</summary>
	ByReference,

	// ── Clauses ─────────────────────────────────────────────────────────────────────

	/// <summary><c>name:</c>. Owns the colon. Children: Name.</summary>
	Label,

	/// <summary><c>name as Type [= value]</c>. Owns the name. Children: Token(as), type, [Token(=), value].</summary>
	Declaration,

	/// <summary>
	/// <c>constant Name [as Type] = value</c> (language design §4, <i>Constants</i>). Owns the name.
	/// Children: Token(constant), [Token(as), type], Token(=), value; no value after RQ0042. The keyword is
	/// a child so the node's span is the whole clause, which a REPL session keeps as text (§13).
	/// </summary>
	Constant,

	/// <summary>
	/// <c>target = value</c>, or a compound assignment (<c>+=</c>, …). Owns the operator. Children:
	/// target, value. With <c>=</c> the target may be a Tuple of targets, a deconstruction
	/// (language design §4), whose elements may be <see cref="Discard"/>s and Tuples in turn.
	/// </summary>
	Assignment,

	/// <summary>Implicit. A call as a clause: <c>list.Add(x)</c>. Children: the <see cref="Call"/>.</summary>
	CallClause,

	/// <summary>Implicit. An <c>await</c> as a clause: <c>await task</c>. Children: the <see cref="Await"/>.</summary>
	AwaitClause,

	/// <summary>Implicit. A command for the host inside <c>do address</c>: a clause that starts with a string. Children: the expression, [CommandInput].</summary>
	Command,

	/// <summary>Implicit. An expression that cannot be a clause; a diagnostic says so. Children: the expression.</summary>
	InvalidClause,

	/// <summary><c>say [expression]</c>. Children: [expression].</summary>
	Say,

	/// <summary><c>warn [expression]</c>. Children: [expression].</summary>
	Warn,

	/// <summary><c>nop</c>. No children.</summary>
	Nop,

	/// <summary>
	/// <c>if condition then clause [else clause]</c>. Owns <c>if</c>. Children: condition,
	/// Token(then), clause, [Token(else), clause].
	/// </summary>
	If,

	/// <summary>
	/// <c>do [header] … end</c>. Owns <c>do</c>. Children: [header: Forever, While, Until, Iteration,
	/// Over, Address or UsingResource], clauses, End. A <c>catch</c> or <c>finally</c> written on it
	/// (RQ0028) is kept as a Catch or Finally child before End.
	/// </summary>
	Do,

	/// <summary><c>forever</c> in a <c>do</c> header. A leaf.</summary>
	Forever,

	/// <summary><c>while condition</c>, in a <c>do</c> header or after <c>end</c>. Children: condition.</summary>
	While,

	/// <summary><c>until condition</c> after <c>end</c> (in a <c>do</c> header it is an error). Children: condition.</summary>
	Until,

	/// <summary>
	/// <c>i = start [to limit] [by step]</c> in a <c>do</c> header. Owns the <c>=</c>. Children: Name or
	/// Declaration, start, [Token(to), limit], [Token(by), step].
	/// </summary>
	Iteration,

	/// <summary>
	/// <c>item over items</c> in a <c>do</c> header. Owns <c>over</c>. Children: Name, Declaration, or
	/// a Tuple (or Parenthesized) of targets that each item is deconstructed into; then the collection.
	/// </summary>
	Over,

	/// <summary><c>catch [name] [as Type] [when condition]</c> and its clauses, in a <see cref="Try"/>. Children: [Name], [Token(as), type], [Token(when), condition], clauses.</summary>
	Catch,

	/// <summary><c>finally</c> and its clauses. Children: clauses.</summary>
	Finally,

	/// <summary><c>end [name | while condition | until condition]</c>. Children: [Name, While or Until].</summary>
	End,

	/// <summary><c>select … end</c>. Children: When*, [Otherwise], End.</summary>
	Select,

	/// <summary><c>when condition then clause</c>. Children: condition, Token(then), clause.</summary>
	When,

	/// <summary><c>otherwise</c> and its clauses, in a <c>select</c>. Children: clauses.</summary>
	Otherwise,

	/// <summary><c>leave [name]</c>. Children: [Name].</summary>
	Leave,

	/// <summary><c>iterate [name]</c>. Children: [Name].</summary>
	Iterate,

	/// <summary><c>jump [anyway] label</c>. Children: [Token(anyway)], Name.</summary>
	Jump,

	/// <summary><c>return [expression]</c>. Children: [expression].</summary>
	Return,

	/// <summary><c>exit [expression]</c>. Children: [expression].</summary>
	Exit,

	/// <summary><c>raise [expression]</c>; without one, a rethrow. Children: [expression].</summary>
	Raise,

	/// <summary>
	/// <c>trace [setting]</c>. Children: none (<c>off</c>); [Name] for a setting; [Token(<c>?</c>), Name] for an
	/// interactive one, or [Token(<c>?</c>)] alone for the interactive toggle; [Token(<c>value</c>), expression] for a setting given as a string.
	/// </summary>
	Trace,

	/// <summary>
	/// The Rexx-style call: <c>call name a, b</c> or <c>call name(a, b)</c>. Owns <c>call</c>. Children:
	/// callee (Name or MemberAccess), then the arguments with their Token(,) separators, inside
	/// Token(() and Token()) when they were written in parentheses.
	/// </summary>
	CallInstruction,

	/// <summary>
	/// <c>procedure name([parameters]) [as Type] [expose names] … end [name]</c>. Children: Name,
	/// [Token((), Parameter, (Token(,), Parameter)*, Token())], [Token(as), type], [Expose], clauses, End.
	/// </summary>
	Procedure,

	/// <summary><c>expose a, b</c>. Children: Name, (Token(,), Name)*.</summary>
	Expose,

	/// <summary><c>using a, b</c> after <c>interpret</c>. Children: Name, (Token(,), Name)*.</summary>
	Using,

	/// <summary><c>address env [command]</c>, or <c>address env</c> in a <c>do</c> header. Children: Name, [expression, [CommandInput]].</summary>
	Address,

	/// <summary><c>with input expression</c> after a command. Children: Token(input), expression.</summary>
	CommandInput,

	/// <summary><c>interpret code [expose names | using names]</c>. Children: expression, [Expose or Using].</summary>
	Interpret,

	/// <summary>
	/// <c>using name [as Type] = value</c> or <c>using value</c> in a <c>do</c> header: a value the
	/// block disposes when it ends. Owns <c>using</c>. Children: Name, Token(=), value; or a
	/// Declaration with its value; or the value alone.
	/// </summary>
	UsingResource,

	/// <summary>
	/// <c>name: value</c> as an argument of a call or an index: the argument for the parameter called
	/// <c>name</c>. Owns the name. Children: Token(:), then the value or a ByReference.
	/// </summary>
	NamedArgument,

	/// <summary>
	/// <c>try … [catch …]* [finally …] end</c>. Owns <c>try</c>. Children: clauses, Catch*, [Finally],
	/// End. Last among the kinds, so adding it moved no other kind's number.
	/// </summary>
	Try,

	/// <summary>
	/// <c>parse [upper | lower] [caseless] source template</c> (language design §7, <i>Parsing text</i>).
	/// Owns <c>parse</c>. Children: [Token(upper) or Token(lower)], [Token(caseless)], then the source:
	/// Token(var), Name; Token(value), [expression], Token(with); Token(arg); or Token(pull). Then the
	/// templates: [Template], (Token(,), [Template])*. An empty template has no node, so the commas
	/// say which argument of <c>parse arg</c> a template takes.
	/// </summary>
	Parse,

	/// <summary>
	/// Implicit. One template of a <see cref="Parse"/>. Children, in order: targets (Name, a Declaration for
	/// a typed one, <c>count as int</c>, or Token(.) for the placeholder; a <see cref="TargetDefault"/> around one with a default) and patterns: a string (literal), a number (an absolute column), a
	/// TemplatePosition, or a Parenthesized expression (a variable pattern).
	/// </summary>
	Template,

	/// <summary><c>=column</c>, <c>+offset</c> or <c>-offset</c> in a template. Owns the sign. Children: a number literal or a Parenthesized expression.</summary>
	TemplatePosition,

	/// <summary>
	/// <c>use Type, …</c>: the .NET types a script needs (.NET interop §1, <i>Stating what a script
	/// needs</i>). Owns <c>use</c>. Children: a type (a MemberAccess, or a Generic of one), then
	/// (Token(,), type)*.
	/// </summary>
	Use,

	/// <summary>
	/// <c>requires "path"</c>: a module the script loads (language design §7, <i>Modules</i>). Owns <c>requires</c>.
	/// Children: the Literal string that names the module.
	/// </summary>
	Requires,

	/// <summary>
	/// <c>requires library "path"</c>: a .NET library the script uses (.NET interop §1, <i>Libraries of a script's own</i>). Owns
	/// <c>requires</c>. Children: Token(library), the Literal string that names the library.
	/// </summary>
	RequiresLibrary,

	/// <summary>
	/// <c>requires package "id" "version"</c>: a NuGet package the script uses (docs/design/packages.md). Owns <c>requires</c>. Children:
	/// Token(package), the Literal string that names the package, the Literal string of its version.
	/// </summary>
	RequiresPackage,

	/// <summary>
	/// Implicit. An expression, or a call, as a clause at the top level of a REPL entry (language design
	/// §13): the REPL says its value. Anywhere else an expression alone is an <see cref="InvalidClause"/>
	/// and a call a <see cref="CallClause"/>. Children: the expression.
	/// </summary>
	Echo,

	/// <summary>
	/// <c>.</c> as an element of a Tuple or Parenthesized: an element a deconstruction throws away,
	/// <c>(first, .) = pair</c>, as <c>.</c> is a template's placeholder. Owns the <c>.</c>. Anywhere
	/// but among a deconstruction's targets the binder reports it (RQ0187).
	/// </summary>
	Discard,

	/// <summary>
	/// Implicit. An array literal, <c>[2, 3, 5]</c> (language design §4), where a term starts.
	/// Children: Token([), (element, (Token(,), element)*, Token(,)?)?, Token(]). An element is an expression, a
	/// <see cref="Spread"/> or an <see cref="Entry"/>.
	/// </summary>
	Collection,

	/// <summary>
	/// <c>readonly Name [as Type] = value</c> (language design §4, <i>Read-only variables</i>): a variable only its
	/// declaration sets. Owns the name. Children as a <see cref="Constant"/>'s: Token(readonly), [Token(as), type],
	/// Token(=), value; no value after RQ0042.
	/// </summary>
	ReadOnly,

	/// <summary>
	/// <c>a is [not] same as b</c> (numeric model §5, <i>Same object</i>): whether two values are one object. Owns
	/// <c>is</c>. Children: the left operand, [Token(not)], Token(same), Token(as), the right operand.
	/// </summary>
	SameAs,

	/// <summary>
	/// <c>..xs</c>, an element of a <see cref="Collection"/> that stands for every item of <c>xs</c> (language design §4,
	/// <i>Array literals</i>). Owns the first <c>.</c>. Children: Token(.), the expression.
	/// </summary>
	Spread,

	/// <summary>
	/// <c>key: value</c>, an element of a <see cref="Collection"/> that makes it a dictionary literal (language design §4).
	/// Owns the <c>:</c>. Children: the key, the value, both expressions.
	/// </summary>
	Entry,

	/// <summary>
	/// <c>dir or "."</c> in a <see cref="Template"/>: a target, and its value when nothing is left for it (language design §7, <i>Parsing
	/// text</i>). Owns <c>or</c>. Children: the target, then the value: a literal, a Unary sign and a number, a Name or a Parenthesized expression.
	/// </summary>
	TargetDefault,

	/// <summary>
	/// <c>change target when test to value</c>, or <c>change target</c>, a line for each <c>when</c>, and <c>end</c> (language design §7,
	/// <i>Changing a value</i>). Owns <c>change</c>. Children: the target (a Name, a MemberAccess or an Index), then a <see cref="ChangeWhen"/>;
	/// or in a block any number of them, a <see cref="ChangeOtherwise"/>, if there is one, and the End.
	/// </summary>
	Change,

	/// <summary>
	/// <c>when test to value</c> in a <see cref="Change"/> or a <see cref="SelectValue"/>. Owns <c>when</c>. Children: the test, Token(to), the value. A test that is a
	/// pattern is an <see cref="Is"/> whose left operand is a <see cref="Changed"/>; one that starts with a dot is an expression with an
	/// <see cref="Item"/> in it. After RQ0019, Skipped tokens may be before the test.
	/// </summary>
	ChangeWhen,

	/// <summary><c>otherwise value</c> in a <see cref="Change"/> or a <see cref="SelectValue"/>. Owns <c>otherwise</c>. Children: the value.</summary>
	ChangeOtherwise,

	/// <summary>Implicit. The value a <see cref="Change"/>, a <see cref="SelectValue"/> or a <see cref="Select"/> tests, which a pattern after its <c>when</c> leaves out. No children.</summary>
	Changed,

	/// <summary>
	/// <c>select value</c> or <c>select</c>, a <see cref="ChangeWhen"/> for each value it may give, and <c>end</c>, where a value goes (language
	/// design §7, <i>`select` as a value</i>). Owns <c>select</c>. Children: the value tested, if there is one, any number of ChangeWhens, a
	/// <see cref="ChangeOtherwise"/>, if there is one, and the End. With no value tested, each test is a whole condition.
	/// </summary>
	SelectValue,

	/// <summary>
	/// <c>if test to value else value</c>, where a value goes (language design §7, <i>`if` as a value</i>). Owns <c>if</c>. Children: the test,
	/// Token(to), the value, Token(else), the other value. After RQ0019, any of the last four may be missing, and the first Token may be a <c>then</c>.
	/// </summary>
	IfValue,
}
