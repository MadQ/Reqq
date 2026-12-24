using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// Variables, control flow and loops: what the clauses of a program mean, as the bound tree the
/// tiers will run.
/// </summary>
public class StatementBindingTests
{
	/// <summary>
	/// An untyped local takes the type of its first assignment, like C#'s <c>var</c> (numeric model
	/// §7), and a later assignment converts to it: <c>x = 2.5</c> after <c>x = 1</c> is an error.
	/// </summary>
	[Test]
	public async Task First_assignment_fixes_the_type()
	{
		await Assert.That(TopLevel("x = 1\nx = 2")).IsEqualTo("(= x int:1) | (= x int:2)");
		await Assert.That(DiagnosticIds("x = 1\nx = 2.5")).IsEqualTo("RQ0102");
		await Assert.That(TopLevel("x = 1L\nx = 2")).IsEqualTo("(= x long:1) | (= x long:2)");
	}

	/// <summary>
	/// A declaration without a value initializes its variable: a string to <c>""</c>, everything
	/// else to its default (language design §4). Running the clause sets it, so it is an assignment.
	/// </summary>
	[Test]
	public async Task Declarations_initialize() =>
		await Assert.That(TopLevel("s as string\nn as int\nd as double = 1\nm as int?")).IsEqualTo("(= s string:\"\") | (= n int:0) | (= d double:1) | (= m int?:null)");

	/// <summary>
	/// Reading a name nothing has declared or assigned is an error (Rexx's "a variable is its own
	/// name" is gone); so is declaring one twice, as a procedure is one scope; so is inferring a type
	/// from <c>null</c>.
	/// </summary>
	[Test]
	public async Task Name_errors()
	{
		await Assert.That(DiagnosticIds("say x")).IsEqualTo("RQ0100");
		await Assert.That(DiagnosticIds("x as int\nx as int")).IsEqualTo("RQ0104");
		await Assert.That(DiagnosticIds("x = 1\nx as int")).IsEqualTo("RQ0104");
		await Assert.That(DiagnosticIds("x = null")).IsEqualTo("RQ0119");
		await Assert.That(DiagnosticIds("x as Customer")).IsEqualTo("RQ0101");
	}

	/// <summary>
	/// One scope per body: a variable first assigned inside an <c>if</c> is visible after it, the
	/// Rexx pattern language design §7 keeps.
	/// </summary>
	[Test]
	public async Task Blocks_share_the_scope() =>
		await Assert.That(TopLevel("c = true\nif c then s = \"yes\"\nelse s = \"no\"\nsay s"))
			.IsEqualTo("(= c bool:true) | (if c (= s string:\"yes\") (= s string:\"no\")) | (say s)");

	/// <summary>
	/// A compound assignment is an assignment of the operation, with C#'s narrowing: <c>b += 1</c> on
	/// a <c>byte</c> adds as <c>int</c> and converts back, checked. <c>||=</c> concatenates.
	/// </summary>
	[Test]
	public async Task Compound_assignment()
	{
		await Assert.That(TopLevel("b as byte\nb += 1")).IsEqualTo("(= b byte:0) | (= b (conv byte ExplicitNumeric (+ int (conv int ImplicitNumeric b) int:1)))");
		await Assert.That(TopLevel("s = \"a\"\ns ||= \"b\"")).IsEqualTo("(= s string:\"a\") | (= s (|| s string:\"b\"))");
		await Assert.That(DiagnosticIds("n = 1\nn += 1.5")).IsEqualTo("RQ0102");
		await Assert.That(DiagnosticIds("n += 1")).IsEqualTo("RQ0100");
	}

	/// <summary>
	/// Conditions must be <c>bool</c>: there is no Rexx-style <c>1</c> for true, no truthiness.
	/// </summary>
	[Test]
	public async Task Conditions_are_bool() =>
		await Assert.That(DiagnosticIds("if 1 then say 1")).IsEqualTo("RQ0102");

	/// <summary>
	/// <c>do i = a to b by c</c> lowers to the general loop: the control variable is assigned, the
	/// limit and a non-constant step go into temporaries once, a constant step decides the test's
	/// direction, any other is checked not to be 0 (RQ1020), and the increment runs after each pass.
	/// The test after a pass is whether the next step fits the type: against its end less the step, folded for a constant one. A loop without <c>by</c> steps by an
	/// <c>int</c> 1 and narrows back, so a <c>char</c> loop works as C#'s <c>c++</c> does.
	/// </summary>
	[Test]
	public async Task Counting_loops_lower()
	{
		await Assert.That(TopLevel("do i = 1 to 3\nsay i\nend"))
			.IsEqualTo("(loop i init:(block (= i int:1)) while:(<= int i int:3) (block (say i)) next:(= i (+ int i int:1)) end-while:(<= int i int:2147483646))");
		await Assert.That(TopLevel("do c = 'a' to 'c'\nend"))
			.IsEqualTo("(loop c init:(block (= c char:'a')) while:(<= int (conv int ImplicitNumeric c) int:99) (block) next:(= c (conv char ExplicitNumeric (+ int (conv int ImplicitNumeric c) int:1))) end-while:(<= int (conv int ImplicitNumeric c) int:65534))");
		await Assert.That(TopLevel("n = 3\ndo i = n to 1 by -1\nend"))
			.IsEqualTo("(= n int:3) | (loop i init:(block (= i n)) while:(>= int i int:1) (block) next:(= i (+ int i int:-1)) end-while:(>= int i int:-2147483647))");
		await Assert.That(TopLevel("n = 9\nd = 2\ndo i as long = 1 to n by d\nend"))
			.IsEqualTo("(= n int:9) | (= d int:2) | (loop i init:(block (= i long:1) (= <t0> (conv long ImplicitNumeric n)) (= <t1> (conv long ImplicitNumeric d)) (if (= long <t1> long:0) (raise)) (if (>= long <t1> long:0) (= <t2> (- long long:9223372036854775807 <t1>)) (= <t2> (- long long:-9223372036854775808 <t1>)))) while:(or? bool (and? bool (>= long <t1> long:0) (<= long i <t0>)) (and? bool (< long <t1> long:0) (>= long i <t0>))) (block) next:(= i (+ long i <t1>)) end-while:(or? bool (and? bool (>= long <t1> long:0) (<= long i <t2>)) (and? bool (< long <t1> long:0) (>= long i <t2>))))");
	}

	/// <summary>
	/// The other loop forms: <c>forever</c>, a top test, and the bottom tests <c>end while</c> and
	/// <c>end until</c> (the latter negated, so the loop has one meaning for "continue while true").
	/// </summary>
	[Test]
	public async Task Other_loops()
	{
		await Assert.That(TopLevel("do forever\nleave\nend")).IsEqualTo("(loop loop init:_ while:_ (block (leave loop)) next:_ end-while:_)");
		await Assert.That(TopLevel("c = true\ndo while c\nc = false\nend")).IsEqualTo("(= c bool:true) | (loop loop init:_ while:c (block (= c bool:false)) next:_ end-while:_)");
		await Assert.That(TopLevel("c = true\ndo\nc = false\nend until c")).IsEqualTo("(= c bool:true) | (loop loop init:_ while:_ (block (= c bool:false)) next:_ end-while:(LogicalNot bool c))");
	}

	/// <summary>
	/// <c>do x over items</c> walks an array or a string, the loop variable getting the element
	/// type; a declared variable of another type gets each element converted at the top of the pass.
	/// An <c>int</c> is no collection: it has no GetEnumerator and is not IEnumerable, so that is
	/// RQ0146 (C#'s foreach rejects it the same way), not a loop of zero passes.
	/// </summary>
	[Test]
	public async Task Over_loops()
	{
		await Assert.That(TopLevel("do c over \"ab\"\nsay c\nend")).IsEqualTo("(over c c string:\"ab\" (block (say c)))");
		await Assert.That(TopLevel("do b as int over \"ff\"x\nend")).IsEqualTo("(over b <t0> bytes:FF (block (= b (conv int ImplicitNumeric <t0>))))");
		await Assert.That(DiagnosticIds("n = 1\ndo x over n\nend")).IsEqualTo("RQ0146");
	}

	/// <summary>
	/// <c>leave</c> and <c>iterate</c> find their loop by its label or its control variable, the
	/// innermost one when no name is given; outside a loop, or with a name no loop has, they are errors.
	/// </summary>
	[Test]
	public async Task Leave_and_iterate_find_their_loop()
	{
		await Assert.That(TopLevel("outer: do i = 1 to 2\ndo j = 1 to 2\nleave outer\niterate i\nleave\nend\nend"))
			.Contains("(leave outer) (iterate outer) (leave j)"); // the dump names a loop by its label first
		await Assert.That(DiagnosticIds("leave")).IsEqualTo("RQ0115");
		await Assert.That(DiagnosticIds("do forever\nleave nowhere\nend")).IsEqualTo("RQ0116");
		await Assert.That(DiagnosticIds("do\niterate\nend")).IsEqualTo("RQ0115");
	}

	/// <summary>
	/// <c>jump</c> goes to a label in its own block or a block around it, forward or back, and
	/// never into a block. A label in front of a <c>do</c> names that block, and jumping to it is an
	/// open question (language design §7), so an error for now.
	/// </summary>
	[Test]
	public async Task Jump_targets()
	{
		await Assert.That(TopLevel("jump done\nsay 1\ndone:\nsay 2")).IsEqualTo("(jump done) | (say int:1) | done: | (say int:2)");
		await Assert.That(TopLevel("top:\nsay 0\ndo\njump top\nend")).IsEqualTo("top: | (say int:0) | (block (jump top))");
		await Assert.That(DiagnosticIds("jump inside\ndo\ninside:\nend")).IsEqualTo("RQ0120");
		await Assert.That(DiagnosticIds("loop: do forever\njump loop\nend")).IsEqualTo("RQ0121");
		await Assert.That(DiagnosticIds("a:\na:")).IsEqualTo("RQ0122");
	}

	/// <summary>
	/// <c>select</c>: each <c>when</c> condition is a <c>bool</c>, tested in order, with
	/// <c>otherwise</c> as the default.
	/// </summary>
	[Test]
	public async Task Select() =>
		await Assert.That(TopLevel("n = 1\nselect\nwhen n < 0 then say \"neg\"\nwhen n = 0 then say \"zero\"\notherwise\nsay \"pos\"\nend"))
			.IsEqualTo("(= n int:1) | (select (when (< int n int:0) (say string:\"neg\")) (when (= int n int:0) (say string:\"zero\")) (otherwise (block (say string:\"pos\"))))");

	/// <summary>
	/// What this slice does not bind yet says so, rather than binding to something wrong: a
	/// <c>dynamic</c> argument to a method of a mutable struct variable, which the IL tier would call
	/// on a copy (.NET interop §2), an <c>out</c> argument to a call chosen at run time, which passes
	/// nothing by reference yet (slice 4c), whether the call is dynamic for another argument or for
	/// the <c>dynamic</c> variable passed by reference itself, a member whose type is a span.
	/// </summary>
	[Test]
	[Arguments("p = ValueTuple of (int, int)(1, 2)\no as dynamic = 1\nx = p.Equals(o)")]
	[Arguments("d as dynamic = \"5\"\nok = int.TryParse(d, out n)")]
	[Arguments("d as dynamic = 0\nok = int.TryParse(\"5\", out d)")]
	[Arguments("x = Encoding.UTF8.Preamble")]
	public async Task Not_supported_yet(string source) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo("RQ0030");

	/// <summary>
	/// Members and types this slice cannot run are refused when the script is bound, not when it
	/// runs, even once the host grants them: a variable cannot hold a ref struct (a span lives only
	/// on the stack, and the interpreter's slots are not on it), whether it is declared with the type,
	/// made by calling the type, or read from a property (<c>Encoding.Preamble</c> is the safe core's
	/// own case, in <see cref="Not_supported_yet"/>); and a static abstract interface property has no
	/// body to call, which C# reaches only through a type parameter (CS8926). Nor has a static abstract
	/// interface event's add accessor, which <c>+=</c> calls: the same RQ0030, not a direct call of an
	/// abstract method that the IL tier would reject when it compiles it and the interpreter when it
	/// makes the call, each its own way. Each binds to RQ0030
	/// alone, where it used to bind and then fail on the first run, or crash the interpreter's
	/// compilation for a variable that was only declared.
	/// </summary>
	/// <remarks>
	/// The scope is the safe core with <see cref="ReadOnlySpan{T}"/> and <see cref="IHasZero"/>
	/// granted, so that RQ0133 (not granted) cannot be what each case reports.
	/// </remarks>
	[Test]
	[Arguments("x as ReadOnlySpan of byte")]
	[Arguments("x = ReadOnlySpan of byte()")]
	[Arguments("x = IHasZero.Zero")]
	[Arguments("IHasZero.Changed += lam () do\nend")]
	public async Task Not_supported_even_when_granted(string source) =>
		await Assert.That(DiagnosticIds(source, Symbols.TypeScope.SafeCore.With([typeof(ReadOnlySpan<>), typeof(IHasZero)]))).IsEqualTo("RQ0030");

	/// <summary>
	/// A static abstract interface property with only a setter is not something a script can reach:
	/// the binder knows the properties a script can read, so assigning <c>IHasZero.Sink</c> is "no
	/// such member" (RQ0129) when the script is bound, never a call to an abstract setter when it
	/// runs, where each tier would fail its own way.
	/// </summary>
	[Test]
	public async Task Write_only_static_abstract_property_is_not_a_member() =>
		await Assert.That(DiagnosticIds("IHasZero.Sink = 1", Symbols.TypeScope.SafeCore.With([typeof(IHasZero)]))).IsEqualTo("RQ0129");

	/// <summary>
	/// A <c>do address</c> block whose environment name is missing still has its commands bound, so a
	/// mistake inside one, here an undefined variable in a hole (RQ0100), is reported with the
	/// parser's error for the header instead of only after the header is fixed. The expected IDs are
	/// the header's "expected a name" (RQ0019) and the variable's, in source order, nothing else: no
	/// RQ0175, as there is no name to look up.
	/// </summary>
	[Test]
	public async Task A_command_in_a_block_without_a_name_is_still_bound() =>
		await Assert.That(DiagnosticIds("do address\n\t$\"x {nope}\"\nend")).IsEqualTo("RQ0019 RQ0100");
}

/// <summary>
/// An interface with a static abstract property, for
/// <see cref="StatementBindingTests.Not_supported_even_when_granted"/>. Top-level, because a script
/// names a granted type by its simple name only when it is not nested.
/// </summary>
public interface IHasZero
{
	/// <summary>The property a script cannot call through the interface.</summary>
	static abstract int Zero { get; }

	/// <summary>A write-only one, which a script cannot see at all.</summary>
	static abstract int Sink { set; }

	/// <summary>An event whose add accessor a script cannot call through the interface.</summary>
	static abstract event Action? Changed;
}
