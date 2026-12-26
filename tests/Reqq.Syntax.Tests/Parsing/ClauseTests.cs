using static Reqq.Syntax.Tests.Parsing.ParserTestHelpers;

namespace Reqq.Syntax.Tests.Parsing;

/// <summary>
/// How the parser tells clauses apart from their first one or two tokens (language design § 4,
/// § 7 and § 8), and the one-line instructions.
/// </summary>
public class ClauseTests
{
	/// <summary>
	/// The second token decides first: a name followed by <c>=</c> is an assignment even when the
	/// name spells a keyword, because keywords are not reserved. <c>say = 5</c> assigns to a
	/// variable called <c>say</c>; <c>say 5</c> is the instruction.
	/// </summary>
	[Test]
	public async Task A_keyword_followed_by_equals_is_an_assignment()
	{
		await Assert.That(Tree("say = 5")).IsEqualTo("(Assignment:= Name:say Literal:5)");
		await Assert.That(Tree("say 5")).IsEqualTo("(Say Literal:5)");
	}

	/// <summary>Compound assignments are assignments with their own operator token.</summary>
	[Test]
	public async Task Compound_assignment() =>
		await Assert.That(Tree("total += x ** 2")).IsEqualTo("(Assignment:+= Name:total (Binary:** Name:x Literal:2))");

	/// <summary>
	/// <c>name as Type [= value]</c> is a declaration (language design § 4), with any type syntax,
	/// and the value is optional.
	/// </summary>
	[Test]
	public async Task Declarations()
	{
		await Assert.That(Tree("count as int")).IsEqualTo("(Declaration:count Name:int)");
		await Assert.That(Tree("items as List? of Customer = null")).IsEqualTo("(Declaration:items (Generic (Nullable Name:List) Name:Customer) Literal:null)");
	}

	/// <summary>
	/// A member or an indexer can be assigned to. The target is parsed as a postfix expression first,
	/// because inside a full expression <c>=</c> would be the comparison.
	/// </summary>
	[Test]
	public async Task Member_and_indexer_assignment()
	{
		await Assert.That(Tree("obj.Tags = x")).IsEqualTo("(Assignment:= (MemberAccess Name:obj Name:Tags) Name:x)");
		await Assert.That(Tree("grid[x, y] = \"#\"")).IsEqualTo("(Assignment:= (Index Name:grid Name:x Name:y) Literal:\"#\")");
	}

	/// <summary>Assigning to a call's result makes no sense; the parser says what can be assigned to.</summary>
	[Test]
	public async Task Assigning_to_a_call_is_reported() =>
		await Assert.That(DiagnosticIds("f(x) = 1")).IsEqualTo("RQ0023");

	/// <summary>
	/// A call is a clause on its own (language design § 7), with its result discarded; any other
	/// expression is an error, since Reqq has no implicit host commands (§ 8).
	/// </summary>
	[Test]
	public async Task A_call_is_a_clause_and_other_expressions_are_not()
	{
		await Assert.That(Tree("list.Add(x)")).IsEqualTo("(CallClause (Call (MemberAccess Name:list Name:Add) Name:x))");
		await Assert.That(DiagnosticIds("a + b")).IsEqualTo("RQ0022");
		await Assert.That(DiagnosticIds("\"rm -rf\" path")).IsEqualTo("RQ0022");
	}

	/// <summary>
	/// The Rexx-style <c>call</c> keeps both spellings: arguments without parentheses, and a glued
	/// argument list, which must not be read as one parenthesized argument.
	/// </summary>
	[Test]
	public async Task Call_instruction_with_and_without_parentheses()
	{
		await Assert.That(Tree("call log \"a\", b")).IsEqualTo("(CallInstruction Name:log Literal:\"a\" Name:b)");
		await Assert.That(FullTree("call app.log(a, b)")).IsEqualTo("(CallInstruction (MemberAccess Name:app Name:log) Token:( Name:a Token:, Name:b Token:))");
	}

	/// <summary>
	/// A keyword in another case is an error with a "did you mean" (language design § 3), and the
	/// clause is still parsed as that instruction, so one typo gives one error. <c>Exit(1)</c> stays a
	/// call: a .NET method may well be called that.
	/// </summary>
	[Test]
	public async Task A_keyword_in_the_wrong_case_is_reported_once()
	{
		await Assert.That(DiagnosticIds("SAY \"hi\"")).IsEqualTo("RQ0021");
		await Assert.That(Tree("SAY \"hi\"")).IsEqualTo("(Say Literal:\"hi\")");
		await Assert.That(DiagnosticIds("Exit(1)")).IsEqualTo("");
	}

	/// <summary>The single-keyword instructions, with and without their optional part.</summary>
	[Test]
	public async Task Simple_instructions()
	{
		await Assert.That(Tree("nop; return; return x; exit 1; raise; raise e; leave; iterate rows"))
			.IsEqualTo("Nop:nop | Return:return | (Return Name:x) | (Exit Literal:1) | Raise:raise | (Raise Name:e) | Leave:leave | (Iterate Name:rows)");
		await Assert.That(FullTree("jump anyway done")).IsEqualTo("(Jump Token:anyway Name:done)");
	}

	/// <summary>A label is its own clause, and the clause it names may follow on the same line.</summary>
	[Test]
	public async Task Labels() =>
		await Assert.That(Tree("done: say 1")).IsEqualTo("(Label Name:done) | (Say Literal:1)");

	/// <summary>
	/// <c>interpret</c> lists what the code may see (language design § 9); <c>expose</c> and
	/// <c>using</c> end the expression before them.
	/// </summary>
	[Test]
	public async Task Interpret_with_expose_and_using()
	{
		await Assert.That(Tree("interpret code expose total, names")).IsEqualTo("(Interpret Name:code (Expose Name:total Name:names))");
		await Assert.That(Tree("interpret code using factor")).IsEqualTo("(Interpret Name:code (Using Name:factor))");
	}

	/// <summary>
	/// Inside <c>do address</c>, a clause that starts with a string is a command for the host;
	/// everything else is ordinary Reqq, and outside the block the same clause is an error.
	/// </summary>
	[Test]
	public async Task Commands_inside_do_address()
	{
		await Assert.That(Tree("address db \"delete\"")).IsEqualTo("(Address Name:db Literal:\"delete\")");
		await Assert.That(Tree("do address db\n\t$\"insert {x}\"\n\trows = result\nend"))
			.IsEqualTo("(Do (Address Name:db) (Command (InterpolatedString InterpolatedText:insert  (Interpolation Name:x))) (Assignment:= Name:rows Name:result) End:end)");
	}

	/// <summary>
	/// <c>address env "…"</c> is also an expression, whose value is the handler's (language design
	/// §8), and it takes the rest of the expression as its command, as <c>lam</c> takes its body: in
	/// <c>(address db "x") + 1</c> the brackets end it. Only a name followed by a string on the same
	/// line makes <c>address</c> the keyword there, so it stays an ordinary name otherwise: a variable
	/// called <c>address</c> can be assigned, added to and printed.
	/// </summary>
	[Test]
	public async Task Address_is_an_expression_only_before_a_name_and_a_string()
	{
		await Assert.That(Tree("n = address db $\"count {x}\"")).IsEqualTo("(Assignment:= Name:n (Address Name:db (InterpolatedString InterpolatedText:count  (Interpolation Name:x))))");
		await Assert.That(Tree("n = (address db \"x\") + 1")).IsEqualTo("(Assignment:= Name:n (Binary:+ (Parenthesized (Address Name:db Literal:\"x\")) Literal:1))");
		await Assert.That(Tree("n = address + 1")).IsEqualTo("(Assignment:= Name:n (Binary:+ Name:address Literal:1))");
		await Assert.That(DiagnosticIds("address = 1\nsay address street")).IsEqualTo("");
	}

	/// <summary>
	/// Rexx's <c>address env</c> alone made <c>env</c> the default for every later command; Reqq
	/// says where commands go with <c>do address env</c> … <c>end</c>, and the clause alone is RQ0039,
	/// whose message points there. In a <c>do</c> header the same words are the block's environment,
	/// with no error.
	/// </summary>
	[Test]
	public async Task Address_without_a_command_points_to_do_address()
	{
		var diagnostics = Parse("address db").Diagnostics;
		await Assert.That(string.Join(" ", diagnostics.Select(d => d.Id))).IsEqualTo("RQ0039");
		await Assert.That(diagnostics[0].Message).Contains("do address db");
		await Assert.That(DiagnosticIds("do address db\n\t\"x\"\nend")).IsEqualTo("");
	}

	/// <summary>
	/// <c>#abutment</c> applies to the whole file, so it must come first; anything but <c>on</c> or
	/// <c>off</c> is an error. Other directives are left for the binder and the host.
	/// </summary>
	[Test]
	public async Task Abutment_directive_rules()
	{
		await Assert.That(DiagnosticIds("say 1\n#abutment off")).IsEqualTo("RQ0031");
		await Assert.That(DiagnosticIds("#abutment maybe")).IsEqualTo("RQ0032");
		await Assert.That(DiagnosticIds("#checked off\n#culture nl-NL\nsay 1")).IsEqualTo("");
		await Assert.That(Parse("#abutment off").Abutment).IsFalse();
	}

	/// <summary>
	/// The code of an <c>interpret</c> is parsed in its script's <c>#abutment</c> mode (language design
	/// §3, §9), which the caller passes in. Off, <c>say a b</c> has two clauses' worth of tokens and is
	/// RQ0020, as it is in a file that says <c>#abutment off</c>. The code's own directive still wins:
	/// with <c>#abutment on</c> first, the same <c>say a b</c> is a blank concatenation, and the result
	/// records the mode as on.
	/// </summary>
	[Test]
	public async Task Abutment_can_start_off_and_the_text_can_turn_it_on()
	{
		var off = Reqq.Syntax.Parsing.Parser.Parse(Reqq.Syntax.Text.SourceText.From("say a b", ""), abutment: false);
		await Assert.That(off.Abutment).IsFalse();
		await Assert.That(string.Join(" ", off.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0020");

		var on = Reqq.Syntax.Parsing.Parser.Parse(Reqq.Syntax.Text.SourceText.From("#abutment on\nsay a b", ""), abutment: false);
		await Assert.That(on.Abutment).IsTrue();
		await Assert.That(on.Diagnostics).IsEmpty();
	}

	/// <summary>
	/// <c>with</c> written in another case, as Rexx programmers write <c>PARSE VALUE x WITH a</c>,
	/// still ends the expression of <c>parse value</c>, so the one diagnostic is the case (RQ0021),
	/// as for any keyword in the wrong case.
	/// </summary>
	/// <remarks>
	/// Before the fix, only a lowercase <c>with</c> ended the expression: <c>WITH a b</c> was read as
	/// names abutted to <c>x</c>, and the parser reported a missing <c>with</c> at the end of the line
	/// (RQ0019), which hides that only the case is wrong. Lowercase <c>parse value</c> keeps the test to
	/// that one keyword, and the template after it must parse without a diagnostic of its own.
	/// </remarks>
	[Test]
	public async Task With_in_another_case_ends_the_value_and_is_reported_as_its_case() =>
		await Assert.That(DiagnosticIds("parse value x WITH a b")).IsEqualTo("RQ0021");

	/// <summary>
	/// A byte or char literal where a template expects a pattern, as in Rexx's <c>'09'x</c> tab
	/// separator, is reported once, with a message that says a pattern is text and what to write.
	/// </summary>
	/// <remarks>
	/// A hex string (<c>"09"x</c>) is a <c>byte[]</c> in Reqq and <c>'\t'</c> a <c>char</c>, and
	/// neither converts to a string on its own (principle 3), so a generic "expected a target or a
	/// pattern" would leave someone porting Rexx guessing. The message is checked for the advice it
	/// gives (<c>"\t"</c>); <c>b</c> after the literal must still parse as a target, without a
	/// second diagnostic.
	/// </remarks>
	[Test]
	[Arguments("parse var line a \"09\"x b")]
	[Arguments("parse var line a '\\t' b")]
	public async Task A_byte_or_char_literal_pattern_says_a_pattern_is_text(string source)
	{
		var diagnostics = Parse(source).Diagnostics;
		await Assert.That(diagnostics.Count).IsEqualTo(1);
		await Assert.That(diagnostics[0].Id).IsEqualTo("RQ0019");
		await Assert.That(diagnostics[0].Message).Contains("a pattern is text, so write a string such as \"\\t\"");
	}

	/// <summary>
	/// <c>parse pull</c> takes one template, as <c>parse var</c> and <c>parse value</c> do (language design §7, <i>Parsing
	/// text</i>): only <c>parse arg</c> has several, one per argument, and a line of input is one text.
	/// </summary>
	/// <remarks>
	/// The first source parses with no diagnostic, options before the source included. The second has a comma between
	/// two templates, which is RQ0038 for any source but <c>arg</c>, once: the clause after the comma still parses.
	/// </remarks>
	[Test]
	[Arguments("parse upper caseless pull first \",\" rest", "")]
	[Arguments("parse pull first, second", "RQ0038")]
	public async Task Parse_pull_takes_one_template(string source, string expected) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo(expected);

	/// <summary>
	/// <c>use</c> lists the types a script needs (.NET interop §1), by qualified name, several
	/// separated by commas, and a generic one by its definition with placeholders for its type
	/// parameters, parsed as any generic type is. The tree shows each type as a child of the Use node,
	/// the commas, which the tree leaves out as it leaves out every token leaf, between them.
	/// </summary>
	[Test]
	public async Task Use_lists_types_by_their_qualified_names()
	{
		await Assert.That(Tree("use System.IO.File")).IsEqualTo("(Use (MemberAccess (MemberAccess Name:System Name:IO) Name:File))");
		await Assert.That(Tree("use A.B, A.C of (K, V)"))
			.IsEqualTo("(Use (MemberAccess Name:A Name:B) (Generic (MemberAccess Name:A Name:C) (Tuple Name:K Name:V)))");
	}

	/// <summary>
	/// Keywords are not reserved, so <c>use</c> is the keyword only before a type's name: assigned,
	/// declared (<c>use as int</c>, where <c>as</c> is a name too), called or printed, it is a
	/// variable or a procedure called <c>use</c>, and none of these lines is an error. The tree of
	/// <c>use(1)</c> shows a call, not a Use.
	/// </summary>
	[Test]
	public async Task Use_is_a_keyword_only_before_a_name()
	{
		await Assert.That(DiagnosticIds("use = 1\nuse += 2\nsay use\nn as int = use + 1")).IsEqualTo("");
		await Assert.That(DiagnosticIds("use as int")).IsEqualTo("");
		await Assert.That(Tree("use(1)")).IsEqualTo("(CallClause (Call Name:use Literal:1))");
	}

	/// <summary>
	/// A <c>use</c> states what the whole script needs, so it goes at the top: comments and
	/// directives may come before it, any other clause makes a later <c>use</c> RQ0040, which also
	/// covers one inside a block or a procedure (each begins with a clause). The first case has
	/// two uses, a comment and a directive before any instruction, and no error.
	/// </summary>
	[Test]
	public async Task Use_comes_before_the_first_instruction()
	{
		await Assert.That(DiagnosticIds("-- needs\n#abutment off\nuse A.B\nuse A.C\nsay 1")).IsEqualTo("");
		await Assert.That(DiagnosticIds("say 1\nuse A.B")).IsEqualTo("RQ0040");
		await Assert.That(DiagnosticIds("x = 1\nuse A.B")).IsEqualTo("RQ0040");
		await Assert.That(DiagnosticIds("do\n\tuse A.B\nend")).IsEqualTo("RQ0040");
		await Assert.That(DiagnosticIds("procedure f()\n\tuse A.B\nend")).IsEqualTo("RQ0040");
	}

	/// <summary>
	/// <c>requires</c> (language design §7, <i>Modules</i>) is the keyword only before a string, the module's name: the
	/// tree shows the string as the Requires node's child. Before anything else it is a variable's or a procedure's name,
	/// as any keyword can be, and none of those lines is an error. Like <c>use</c>, it goes before the first instruction:
	/// after one, or inside a block, it is RQ0045. Parsed alone, the text has no modules loaded, which only the binder
	/// reports, so a <c>requires</c> at the top is no parser error.
	/// </summary>
	[Test]
	public async Task Requires_is_a_keyword_only_before_a_string_at_the_top()
	{
		await Assert.That(Tree("requires \"lib/text.reqq\"")).IsEqualTo("(Requires Literal:\"lib/text.reqq\")");
		await Assert.That(DiagnosticIds("requires = 1\nrequires += 2\nsay requires\nrequires(3)")).IsEqualTo("");
		await Assert.That(DiagnosticIds("-- loads\n#checked off\nuse A.B\nrequires \"a\"\nrequires \"b\"\nsay 1")).IsEqualTo("");
		await Assert.That(DiagnosticIds("say 1\nrequires \"a\"")).IsEqualTo("RQ0045");
		await Assert.That(DiagnosticIds("procedure f()\n\trequires \"a\"\nend")).IsEqualTo("RQ0045");
	}

	/// <summary>
	/// <c>requires library</c> (.NET interop §1, <i>Libraries of a script's own</i>) is a clause only with a string after it:
	/// <c>library</c> is no keyword of the lexer's, so each other use of the word, after a variable called <c>requires</c> too,
	/// is a name. Its place is that of any <c>requires</c> (RQ0045).
	/// </summary>
	[Test]
	public async Task Requires_library_is_a_clause_only_before_a_string_at_the_top()
	{
		await Assert.That(Tree("requires library \"a.dll\"")).IsEqualTo("(RequiresLibrary Literal:\"a.dll\")");
		await Assert.That(DiagnosticIds("library = 1\nsay requires library\nlibrary += 1")).IsEqualTo("");
		await Assert.That(DiagnosticIds("requires library \"a\"\nrequires \"b\"\nuse A.B\nsay 1")).IsEqualTo("");
		await Assert.That(DiagnosticIds("say 1\nrequires library \"a\"")).IsEqualTo("RQ0045");
	}

	/// <summary>
	/// <c>requires package</c> (docs/design/packages.md) has a name and a version, both strings. Without the version it is still the clause, with RQ0019 for what is
	/// missing, and not an error about a name <c>package</c>, which is a name like any other in every other place.
	/// </summary>
	[Test]
	public async Task Requires_package_has_a_name_and_a_version()
	{
		await Assert.That(Tree("requires package \"A.B\" \"1.0\"")).IsEqualTo("(RequiresPackage Literal:\"A.B\" Literal:\"1.0\")");
		await Assert.That(DiagnosticIds("requires package \"A.B\"\nsay 1")).IsEqualTo("RQ0019");
		await Assert.That(DiagnosticIds("requires package \"A.B\" 2.1\nsay 1")).StartsWith("RQ0019");
		await Assert.That(DiagnosticIds("package = 1\nsay requires package\npackage += 1")).IsEqualTo("");
		await Assert.That(DiagnosticIds("requires package \"a\" \"1.0\"; requires \"b\"\nuse A.B\nsay 1")).IsEqualTo("");
		await Assert.That(DiagnosticIds("say 1\nrequires package \"a\" \"1.0\"")).IsEqualTo("RQ0045");
	}

	/// <summary>
	/// A <c>use</c> needs a name, and names the type itself, so a <c>?</c> is an error too. Both are RQ0019 (expected), once per clause,
	/// with the message saying what to write. A name without a dot parses, as a library's namespace can be one word: that no library
	/// has it is the binder's to say, and the conformance suite's to test (<c>use/simple-name.reqq</c>).
	/// </summary>
	[Test]
	public async Task Use_takes_a_name_and_no_question_mark()
	{
		var diagnostics = Parse("use A.B, 5").Diagnostics;
		await Assert.That(string.Join(" ", diagnostics.Select(d => d.Id))).IsEqualTo("RQ0019");
		await Assert.That(diagnostics[0].Message).Contains("use System.IO.File");
		await Assert.That(DiagnosticIds("use A.B, C")).IsEqualTo("");
		await Assert.That(DiagnosticIds("use A.B?")).IsEqualTo("RQ0019");
	}

	/// <summary>
	/// <c>USE</c> before a type's name is the instruction in the wrong case, reported as RQ0021 (keywords
	/// are lowercase) as any instruction keyword is, and still parsed as a Use, so the rest of the
	/// script is read as the writer meant. Before a dot it is a name, as <c>Use.Count</c> could be.
	/// </summary>
	[Test]
	public async Task Use_in_another_case_is_reported_and_parsed_as_use()
	{
		await Assert.That(DiagnosticIds("USE A.B")).IsEqualTo("RQ0021");
		await Assert.That(Tree("USE A.B")).IsEqualTo("(Use (MemberAccess Name:A Name:B))");
		await Assert.That(DiagnosticIds("say Use.Count")).IsEqualTo("");
	}
}
