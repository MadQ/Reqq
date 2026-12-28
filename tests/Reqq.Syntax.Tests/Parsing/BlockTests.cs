using static Reqq.Syntax.Tests.Parsing.ParserTestHelpers;

namespace Reqq.Syntax.Tests.Parsing;

/// <summary>
/// The block structures of language design § 7: <c>if</c>, every <c>do</c> form, <c>select</c>,
/// <c>catch</c>/<c>finally</c> and <c>procedure</c>, and how <c>end</c> closes them.
/// </summary>
public class BlockTests
{
	/// <summary>
	/// <c>if</c> on one line, with <c>then</c> and <c>else</c> each starting a line, and with an
	/// inline <c>else</c>: all four layouts must give the same tree.
	/// </summary>
	[Test]
	public async Task If_then_else_layouts()
	{
		const string expected = "(If Name:a (Say Literal:1) (Say Literal:2))";
		await Assert.That(Tree("if a then say 1; else say 2")).IsEqualTo(expected);
		await Assert.That(Tree("if a then say 1 else say 2")).IsEqualTo(expected);
		await Assert.That(Tree("if a then\n\tsay 1\nelse\n\tsay 2")).IsEqualTo(expected);
		await Assert.That(Tree("if a\nthen say 1\nelse say 2")).IsEqualTo(expected);
	}

	/// <summary>A dangling <c>else</c> belongs to the nearest <c>if</c>, as in Rexx and C#.</summary>
	[Test]
	public async Task Dangling_else_goes_to_the_nearest_if() =>
		await Assert.That(Tree("if a then if b then say 1; else say 2"))
			.IsEqualTo("(If Name:a (If Name:b (Say Literal:1) (Say Literal:2)))");

	/// <summary>An <c>if</c> without an <c>else</c> leaves the next clause alone.</summary>
	[Test]
	public async Task If_without_else() =>
		await Assert.That(Tree("if a then say 1\nsay 2")).IsEqualTo("(If Name:a (Say Literal:1)) | (Say Literal:2)");

	/// <summary>
	/// Every loop header of language design § 7: counted (with a typed control variable, <c>to</c>
	/// and <c>by</c>), <c>over</c>, <c>while</c>, <c>forever</c>, and test-last with <c>end while</c>
	/// / <c>end until</c>.
	/// </summary>
	[Test]
	public async Task Loop_headers()
	{
		await Assert.That(Tree("do i = 1 to 10 by 2\n\tsay i\nend i"))
			.IsEqualTo("(Do (Iteration Name:i Literal:1 Literal:10 Literal:2) (Say Name:i) (End Name:i))");
		await Assert.That(Tree("do i as long = 1 to n\nend"))
			.IsEqualTo("(Do (Iteration (Declaration:i Name:long) Literal:1 Name:n) End:end)");
		await Assert.That(Tree("do c as Customer over customers\nend"))
			.IsEqualTo("(Do (Over (Declaration:c Name:Customer) Name:customers) End:end)");
		await Assert.That(Tree("do while queue.Count > 0\nend"))
			.IsEqualTo("(Do (While (Binary:> (MemberAccess Name:queue Name:Count) Literal:0)) End:end)");
		await Assert.That(Tree("do forever\nend")).IsEqualTo("(Do Forever:forever End:end)");
		await Assert.That(Tree("do\n\tsay 1\nend until done")).IsEqualTo("(Do (Say Literal:1) (End (Until Name:done)))");
	}

	/// <summary>
	/// <c>do using</c> (.NET interop §2, <i>Disposing: do using</i>) in its three forms: a name and a
	/// value, a declaration with a type and a value, and a value alone. <c>using</c> followed by
	/// <c>=</c> is a loop over a variable called <c>using</c>, as before. A declaration without a value
	/// has nothing to dispose (RQ0019). The block is not a loop, so <c>end while</c> may not follow it
	/// (RQ0043, which names the block rather than reading the word as a wrong name); nor may <c>catch</c>,
	/// which belongs to a <c>try</c> around it (RQ0028).
	/// </summary>
	[Test]
	public async Task Do_using_headers()
	{
		await Assert.That(Tree("do using r = open(p)\nend")).IsEqualTo("(Do (UsingResource Name:r (Call Name:open Name:p)) End:end)");
		await Assert.That(Tree("do using r as Stream = open(p)\nend")).IsEqualTo("(Do (UsingResource (Declaration:r Name:Stream (Call Name:open Name:p))) End:end)");
		await Assert.That(Tree("do using guard.Enter()\nend")).IsEqualTo("(Do (UsingResource (Call (MemberAccess Name:guard Name:Enter))) End:end)");
		await Assert.That(Tree("do using = 1 to 2\nend")).IsEqualTo("(Do (Iteration Name:using Literal:1 Literal:2) End:end)");
		await Assert.That(DiagnosticIds("do using r as Stream\nend")).IsEqualTo("RQ0019");
		await Assert.That(DiagnosticIds("do using r = open(p)\ncatch\n\tnop\nend")).IsEqualTo("RQ0028");
		await Assert.That(DiagnosticIds("do using r = open(p)\nend while more")).IsEqualTo("RQ0043");
	}

	/// <summary>
	/// <c>end while x</c> and <c>end until x</c> close any loop (language design § 7, Loops): a plain <c>do</c>, and one
	/// with a header of each kind, which until 2026-12-17 read the word as a wrong block name (RQ0027). <c>do address</c>,
	/// like <c>do using</c> above, is no loop (RQ0043). The word always starts a condition, so with none after it, as
	/// when a loop is itself called <c>while</c>, it is RQ0044 rather than the generic "expected an expression", and
	/// only that: the missing condition is not reported twice.
	/// </summary>
	[Test]
	public async Task End_conditions_close_any_loop()
	{
		await Assert.That(DiagnosticIds("do\nend until done")).IsEqualTo("");
		await Assert.That(DiagnosticIds("do i = 1 to 3\nend until i = 2")).IsEqualTo("");
		await Assert.That(DiagnosticIds("do x over xs\nend while x < 3")).IsEqualTo("");
		await Assert.That(DiagnosticIds("do forever\nend until done")).IsEqualTo("");
		await Assert.That(DiagnosticIds("do while a\nend until b")).IsEqualTo("");
		await Assert.That(DiagnosticIds("do address log\nend until done")).IsEqualTo("RQ0043");
		await Assert.That(DiagnosticIds("do n = 1 to 3\nend until")).IsEqualTo("RQ0044");
		await Assert.That(DiagnosticIds("do i = 1 to 3\nend while")).IsEqualTo("RQ0044");
	}

	/// <summary>
	/// Classic Rexx's <c>do until x</c> is replaced by <c>end until x</c> (language design § 7); the
	/// old spelling gets a diagnostic that says where the condition goes.
	/// </summary>
	[Test]
	public async Task Do_until_at_the_top_is_reported() =>
		await Assert.That(DiagnosticIds("do until done\nend")).IsEqualTo("RQ0033");

	/// <summary>
	/// <c>end name</c> must name the block: its label, or the loop's control variable. A name the
	/// block does not have is an error, which catches an <c>end</c> closing the wrong loop.
	/// </summary>
	[Test]
	public async Task End_names_are_checked()
	{
		await Assert.That(DiagnosticIds("rows: do r over table\nend rows")).IsEqualTo("");
		await Assert.That(DiagnosticIds("do r over table\nend r")).IsEqualTo("");
		await Assert.That(DiagnosticIds("do r over table\nend rows")).IsEqualTo("RQ0027");
		await Assert.That(DiagnosticIds("procedure greet()\nend greet")).IsEqualTo("");
		await Assert.That(DiagnosticIds("procedure greet()\nend grete")).IsEqualTo("RQ0027");
	}

	/// <summary>
	/// <c>catch</c> and <c>finally</c> on a <c>try</c> block (language design § 7), with every catch
	/// form: a name and a type, a <c>when</c> filter, and a bare <c>catch</c> with a rethrow.
	/// </summary>
	[Test]
	public async Task Catch_and_finally()
	{
		const string source = """
			try
				text = read(path)
			catch e as FileNotFoundException
				say "missing"
			catch e as HttpRequestException when e.StatusCode = 404
				nop
			catch
				raise
			finally
				say "done"
			end
			""";
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
		await Assert.That(Tree(source)).IsEqualTo(
			"(Try (Assignment:= Name:text (Call Name:read Name:path))"
			+ " (Catch Name:e Name:FileNotFoundException (Say Literal:\"missing\"))"
			+ " (Catch Name:e Name:HttpRequestException (Binary:= (MemberAccess Name:e Name:StatusCode) Literal:404) Nop:nop)"
			+ " (Catch Raise:raise) (Finally (Say Literal:\"done\")) End:end)");
	}

	/// <summary>
	/// <c>catch</c> at the start of a clause of a <c>try</c>'s own is always the keyword (language
	/// design § 7, Errors; issue #18), so <c>catch as FormatException</c> is a <c>catch</c> with a type
	/// and no name, as C#'s <c>catch (FormatException)</c>, not a variable named <c>catch</c>. Before,
	/// <c>name as Type</c> won and the <c>try</c> was left with no <c>catch</c> (RQ0035). The rule
	/// reaches only where a <c>catch</c> clause can start: in a <c>do</c> or a <c>select</c> nested in
	/// the <c>try</c>, and outside any <c>try</c>, <c>catch as int = 1</c> still declares a variable,
	/// which the trees show as a Declaration. Inside the <c>try</c>, <c>catch = 1</c> is a <c>catch</c>
	/// followed by text that cannot follow it, not an assignment.
	/// </summary>
	[Test]
	public async Task Catch_with_a_type_and_no_name()
	{
		const string source = "try\n\tsay 1\ncatch as FormatException\n\tsay 2\ncatch as Exception when x\n\tsay 3\nend";
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
		await Assert.That(Tree(source)).IsEqualTo(
			"(Try (Say Literal:1) (Catch Name:FormatException (Say Literal:2)) (Catch Name:Exception Name:x (Say Literal:3)) End:end)");

		const string nested = "try\n\tdo\n\t\tcatch as int = 1\n\tend\n\tselect\n\twhen x then catch as int = 2\n\tend\ncatch\n\tnop\nend";
		await Assert.That(DiagnosticIds(nested)).IsEqualTo("");
		await Assert.That(Tree(nested)).IsEqualTo(
			"(Try (Do (Declaration:catch Name:int Literal:1) End:end) (Select (When Name:x (Declaration:catch Name:int Literal:2)) End:end)"
			+ " (Catch Nop:nop) End:end)");

		await Assert.That(DiagnosticIds("catch as int = 1")).IsEqualTo("");
		await Assert.That(DiagnosticIds("try\n\tcatch = 1\nend")).IsEqualTo("RQ0020");
	}

	/// <summary>
	/// Only a <c>try</c> catches: a loop cannot (it would be unclear whether one iteration or the
	/// whole loop is protected), nor can a plain <c>do</c>, which <c>try</c> replaced as the block that
	/// catches, so the old spelling is pointed at the new one. A <c>catch</c> outside any block has
	/// nothing to belong to, and a <c>try</c> with neither <c>catch</c> nor <c>finally</c> protects nothing.
	/// </summary>
	[Test]
	public async Task Catch_on_a_loop_or_outside_a_block_is_reported()
	{
		await Assert.That(DiagnosticIds("do forever\ncatch\nend")).IsEqualTo("RQ0028");
		await Assert.That(DiagnosticIds("do\nnop\nfinally\nnop\nend")).IsEqualTo("RQ0028");
		await Assert.That(DiagnosticIds("catch e")).IsEqualTo("RQ0025");
		await Assert.That(DiagnosticIds("try\nnop\nend")).IsEqualTo("RQ0035");
	}

	/// <summary><c>select</c> with <c>when</c> clauses on one line and on two, and an <c>otherwise</c> with several clauses.</summary>
	[Test]
	public async Task Select() =>
		await Assert.That(Tree("select\n\twhen a then say 1\n\twhen b\n\tthen say 2\n\totherwise\n\t\tsay 3\n\t\tsay 4\nend"))
			.IsEqualTo("(Select (When Name:a (Say Literal:1)) (When Name:b (Say Literal:2)) (Otherwise (Say Literal:3) (Say Literal:4)) End:end)");

	/// <summary>
	/// The trees of a <c>select</c> that is a value and of one that tests a value: the value tested is the first child, a pattern is an <c>is</c>
	/// of an implicit node that stands for it, and what follows the <c>end</c> goes on with the value. The binder and the item dots tell the forms
	/// apart by that first child alone, so its place matters. The last is the name, which <c>select</c> stays with nothing to select after it.
	/// </summary>
	[Test]
	[Arguments("x = select n when 1 to 2; otherwise 3; end", "(Assignment:= Name:x (SelectValue Name:n (ChangeWhen (Is (Changed) Literal:1) Literal:2) (ChangeOtherwise Literal:3) End:end))")]
	[Arguments("x = select\n\twhen a to 2\nend + 1", "(Assignment:= Name:x (Binary:+ (SelectValue (ChangeWhen Name:a Literal:2) End:end) Literal:1))")]
	[Arguments("select n\n\twhen 1 then nop\nend", "(Select Name:n (When (Is (Changed) Literal:1) Nop:nop) End:end)")]
	[Arguments("x = select", "(Assignment:= Name:x Name:select)")]
	public async Task Select_as_a_value_and_of_a_value(string source, string tree) =>
		await Assert.That(Tree(source)).IsEqualTo(tree);

	/// <summary>
	/// The trees of an <c>if</c> that is a value: its parts in order, each value as far as an expression goes, so that a <c>+</c> after it is the
	/// <c>else</c>'s. The first <c>else</c> completes the value and the second is the <c>if</c>'s around it, on the same line and on the next: were
	/// they swapped, a script would do the wrong thing without a word. <c>to</c> and <c>else</c> may start a line, and so may an <c>if</c> after
	/// them, which elsewhere starts a clause. The last ones are names, which <c>if</c> stays with no value after a blank.
	/// </summary>
	[Test]
	[Arguments("x = if a to 1 else 2 + 3", "(Assignment:= Name:x (IfValue Name:a Literal:1 (Binary:+ Literal:2 Literal:3)))")]
	[Arguments("x = if a\n\tto 1\n\telse\n\tif b to 2 else 3", "(Assignment:= Name:x (IfValue Name:a Literal:1 (IfValue Name:b Literal:2 Literal:3)))")]
	[Arguments("if a then x = if b to 1 else 2 else x = 3", "(If Name:a (Assignment:= Name:x (IfValue Name:b Literal:1 Literal:2)) (Assignment:= Name:x Literal:3))")]
	[Arguments("if a then x = if b to 1 else 2\nelse x = 3", "(If Name:a (Assignment:= Name:x (IfValue Name:b Literal:1 Literal:2)) (Assignment:= Name:x Literal:3))")]
	[Arguments("x = if -n to 1 else 2", "(Assignment:= Name:x (IfValue (Unary:- Name:n) Literal:1 Literal:2))")]
	[Arguments("x = if - n", "(Assignment:= Name:x (Binary:- Name:if Name:n))")]
	[Arguments("x = if", "(Assignment:= Name:x Name:if)")]
	public async Task If_as_a_value(string source, string tree) =>
		await Assert.That(Tree(source)).IsEqualTo(tree);

	/// <summary>
	/// A procedure's header (language design § 7): typed and inferred parameters with defaults, a
	/// return type and an <c>expose</c> list, then its clauses and its <c>end</c>.
	/// </summary>
	[Test]
	public async Task Procedure()
	{
		const string source = """
			procedure greet(name as string, punctuation = "!") as string expose total
				total += 1
				return "Hello," name || punctuation
			end greet
			""";
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
		await Assert.That(Tree(source)).IsEqualTo(
			"(Procedure Name:greet (Parameter:name Name:string) (Parameter:punctuation Literal:\"!\") Name:string (Expose Name:total)"
			+ " (Assignment:+= Name:total Literal:1)"
			+ " (Return (Binary:|| (BlankConcatenation Literal:\"Hello,\" Name:name) Name:punctuation))"
			+ " (End Name:greet))");
	}

	/// <summary>
	/// <c>return</c> of a void call (language design § 7) is an ordinary <c>return</c> with an
	/// expression; whether the call returns nothing is the binder's question.
	/// </summary>
	[Test]
	public async Task Return_of_a_call() =>
		await Assert.That(Tree("if p = \"\" then return warn(\"no path\")")).IsEqualTo("(If (Binary:= Name:p Literal:\"\") (Return (Call Name:warn Literal:\"no path\")))");
}
