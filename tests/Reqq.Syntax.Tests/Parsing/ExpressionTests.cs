using static Reqq.Syntax.Tests.Parsing.ParserTestHelpers;

namespace Reqq.Syntax.Tests.Parsing;

/// <summary>
/// How the parser builds expressions: precedence and associativity (numeric model § 5), Rexx's
/// blank concatenation and abuttal (language design § 6), and the postfix forms (calls, members,
/// indexers, generic types). Each test parses a clause such as <c>x = …</c> or <c>say …</c>,
/// because Reqq has no bare expression clauses.
/// </summary>
public class ExpressionTests
{
	/// <summary>
	/// <c>*</c> binds tighter than <c>+</c>, and both are left-associative: <c>a - b - c</c> is
	/// <c>(a - b) - c</c>. A precedence-climbing bug usually shows in exactly one of these.
	/// </summary>
	[Test]
	public async Task Arithmetic_precedence_and_left_associativity()
	{
		await Assert.That(Tree("x = a + b * c")).IsEqualTo("(Assignment:= Name:x (Binary:+ Name:a (Binary:* Name:b Name:c)))");
		await Assert.That(Tree("x = a - b - c")).IsEqualTo("(Assignment:= Name:x (Binary:- (Binary:- Name:a Name:b) Name:c))");
	}

	/// <summary>
	/// <c>**</c> is right-associative (<c>2 ** 3 ** 2</c> is <c>2 ** 9</c>, as in mathematics), and
	/// the numeric model puts unary minus above it, so <c>-a ** 2</c> is <c>(-a) ** 2</c>. Both are
	/// easy to get backwards.
	/// </summary>
	[Test]
	public async Task Power_is_right_associative_and_below_unary_minus()
	{
		await Assert.That(Tree("x = a ** b ** c")).IsEqualTo("(Assignment:= Name:x (Binary:** Name:a (Binary:** Name:b Name:c)))");
		await Assert.That(Tree("x = -a ** 2")).IsEqualTo("(Assignment:= Name:x (Binary:** (Unary:- Name:a) Literal:2))");
	}

	/// <summary>
	/// The word operators keep their levels: <c>and</c> above <c>xor</c> above <c>or</c> above
	/// <c>otherwise</c>, and comparison above all of them. <c>a or b and c = d</c> must group as
	/// <c>a or (b and (c = d))</c>.
	/// </summary>
	[Test]
	public async Task Word_operators_keep_their_levels()
	{
		await Assert.That(Tree("x = a or b and c = d")).IsEqualTo("(Assignment:= Name:x (Binary:or Name:a (Binary:and Name:b (Binary:= Name:c Name:d))))");
		await Assert.That(Tree("x = a otherwise b or c")).IsEqualTo("(Assignment:= Name:x (Binary:otherwise Name:a (Binary:or Name:b Name:c)))");
		await Assert.That(Tree("x = a shl 2 + 1")).IsEqualTo("(Assignment:= Name:x (Binary:shl Name:a (Binary:+ Literal:2 Literal:1)))");
	}

	/// <summary>
	/// A blank between two terms concatenates them with a blank, and terms glued together concatenate
	/// without one (Rexx). The two must be different node kinds, since they produce different
	/// strings, and <c>||</c> is an ordinary binary operator.
	/// </summary>
	[Test]
	public async Task Blank_concatenation_abuttal_and_bars()
	{
		await Assert.That(Tree("say \"Total:\" total")).IsEqualTo("(Say (BlankConcatenation Literal:\"Total:\" Name:total))");
		await Assert.That(Tree("say name\"!\"")).IsEqualTo("(Say (AbuttalConcatenation Name:name Literal:\"!\"))");
		await Assert.That(Tree("say a || b")).IsEqualTo("(Say (Binary:|| Name:a Name:b))");
	}

	/// <summary>
	/// Concatenation sits below arithmetic and above comparison (numeric model § 5):
	/// <c>a b + 1 = c</c> is <c>(a (b + 1)) = c</c>. A blank chain is left-associative.
	/// </summary>
	[Test]
	public async Task Concatenation_sits_between_arithmetic_and_comparison()
	{
		await Assert.That(Tree("x = a b + 1 = c")).IsEqualTo("(Assignment:= Name:x (Binary:= (BlankConcatenation Name:a (Binary:+ Name:b Literal:1)) Name:c))");
		await Assert.That(Tree("say a b c")).IsEqualTo("(Say (BlankConcatenation (BlankConcatenation Name:a Name:b) Name:c))");
	}

	/// <summary>
	/// With abutment on, only a glued parenthesis makes a call: <c>f (x)</c> is <c>f</c> concatenated
	/// with <c>(x)</c>. <c>#abutment off</c> turns blanks back into whitespace, so <c>f (x)</c> is a
	/// call and two terms in a row are an error.
	/// </summary>
	[Test]
	public async Task Abutment_decides_what_a_blank_before_a_parenthesis_means()
	{
		await Assert.That(Tree("say f(x)")).IsEqualTo("(Say (Call Name:f Name:x))");
		await Assert.That(Tree("say f (x)")).IsEqualTo("(Say (BlankConcatenation Name:f (Parenthesized Name:x)))");
		await Assert.That(Tree("#abutment off\nsay f (x)")).IsEqualTo("Directive:#abutment off | (Say (Call Name:f Name:x))");
		await Assert.That(DiagnosticIds("#abutment off\nsay a b")).IsEqualTo("RQ0020");
	}

	/// <summary>
	/// A bracket follows the parenthesis's rule (#17, language design § 6): with abutment on, only a
	/// glued <c>[</c> indexes, and one after a blank starts an array literal, concatenated with the term
	/// before it, so <c>say "Items:" [1, 2]</c> says a list. Checked on a name, where the old reading
	/// indexed it, and on a literal string, which a glued bracket still indexes (<c>"abc"[1]</c>).
	/// <c>#abutment off</c> keeps a blank as whitespace, so there <c>xs [1]</c> still indexes.
	/// </summary>
	[Test]
	public async Task Abutment_decides_what_a_blank_before_a_bracket_means()
	{
		await Assert.That(Tree("say xs[1]")).IsEqualTo("(Say (Index Name:xs Literal:1))");
		await Assert.That(Tree("say xs [1]")).IsEqualTo("(Say (BlankConcatenation Name:xs (Collection Literal:1)))");
		await Assert.That(Tree("say \"Items:\" [1, 2]")).IsEqualTo("(Say (BlankConcatenation Literal:\"Items:\" (Collection Literal:1 Literal:2)))");
		await Assert.That(Tree("say \"abc\"[1]")).IsEqualTo("(Say (Index Literal:\"abc\" Literal:1))");
		await Assert.That(Tree("#abutment off\nsay xs [1]")).IsEqualTo("Directive:#abutment off | (Say (Index Name:xs Literal:1))");
	}

	/// <summary>
	/// Postfix forms chain left to right: members, calls with several arguments, and indexers with
	/// several indexes, as in <c>table.Rows[r, c].Value(1, 2)</c>.
	/// </summary>
	[Test]
	public async Task Postfix_forms_chain()
	{
		await Assert.That(Tree("x = a.b[1, 2].c(3, 4)")).IsEqualTo(
			"(Assignment:= Name:x (Call (MemberAccess (Index (MemberAccess Name:a Name:b) Literal:1 Literal:2) Name:c) Literal:3 Literal:4))");
	}

	/// <summary>
	/// Named arguments (.NET interop §2, <i>Named arguments</i>): <c>name:</c> at the start of an
	/// argument, in parentheses, in brackets and after <c>call</c>, makes a NamedArgument that owns
	/// the name and holds the value. The name may be a keyword, as a .NET parameter may be called
	/// <c>to</c>; and the value may be an <c>out</c> argument. The cases cover each place an argument
	/// list is parsed, because each reaches the shared argument parser by its own path, and the
	/// keyword name because keywords are lexed as identifiers with a keyword attached, which the
	/// check for a name must accept. The last case checks that the parser reports nothing for it:
	/// a ':' had no meaning in an argument before, and must not be reported as a stray token now.
	/// </summary>
	[Test]
	public async Task Named_arguments()
	{
		await Assert.That(Tree("say f(count: 3, x)")).IsEqualTo("(Say (Call Name:f (NamedArgument:count Literal:3) Name:x))");
		await Assert.That(Tree("say a[key: k]")).IsEqualTo("(Say (Index Name:a (NamedArgument:key Name:k)))");
		await Assert.That(Tree("say f(to: 1)")).IsEqualTo("(Say (Call Name:f (NamedArgument:to Literal:1)))");
		await Assert.That(Tree("ok = int.TryParse(result: out n, s: t)"))
			.IsEqualTo("(Assignment:= Name:ok (Call (MemberAccess Name:int Name:TryParse) (NamedArgument:result (ByReference Name:n)) (NamedArgument:s Name:t)))");
		await Assert.That(Tree("call shout text: \"hey\"")).IsEqualTo("(CallInstruction Name:shout (NamedArgument:text Literal:\"hey\"))");
		await Assert.That(DiagnosticIds("say f(count: 3)")).IsEqualTo("");
	}

	/// <summary>
	/// Whitespace around <c>.</c> is an error (language design § 6) that keeps <c>a .b</c> from being
	/// ambiguous; the member access is still built, so the rest of the clause parses.
	/// </summary>
	[Test]
	public async Task Blank_around_a_dot_is_reported()
	{
		await Assert.That(DiagnosticIds("x = a .b")).IsEqualTo("RQ0029");
		await Assert.That(Tree("x = a .b")).IsEqualTo("(Assignment:= Name:x (MemberAccess Name:a Name:b))");
	}

	/// <summary>
	/// Type syntax appears inside expressions: <c>of</c> builds a generic type, right-associative,
	/// <c>?</c> before <c>of</c> makes the generic type itself nullable, and <c>default</c> gives a
	/// collection its default value (language design § 4).
	/// </summary>
	[Test]
	public async Task Generic_types_and_defaults_in_expressions()
	{
		await Assert.That(Tree("count = Dictionary of (string, int) default 0"))
			.IsEqualTo("(Assignment:= Name:count (DefaultValue (Generic Name:Dictionary (Tuple Name:string Name:int)) Literal:0))");
		await Assert.That(Tree("x = List? of List of int?"))
			.IsEqualTo("(Assignment:= Name:x (Generic (Nullable Name:List) (Generic Name:List (Nullable Name:int))))");
		await Assert.That(Tree("x = List of int()")).IsEqualTo("(Assignment:= Name:x (Call (Generic Name:List Name:int)))");
	}

	/// <summary>
	/// <c>is</c> takes <c>null</c>, <c>not null</c> or a type on its right, and it compares at the
	/// comparison level, so it binds tighter than <c>and</c>.
	/// </summary>
	[Test]
	public async Task Is_null_is_not_null_and_type_tests()
	{
		await Assert.That(Tree("x = a is null and b is not null")).IsEqualTo("(Assignment:= Name:x (Binary:and (Is Name:a Literal:null) (Is Name:b Literal:null)))");
		await Assert.That(FullTree("x = b is not null")).IsEqualTo("(Assignment:= Name:x (Is Name:b Token:not Literal:null))");
		await Assert.That(Tree("x = o is List of int")).IsEqualTo("(Assignment:= Name:x (Is Name:o (Generic Name:List Name:int)))");
	}

	/// <summary>
	/// <c>==</c> is not an operator; the parser reports it with a hint and parses it as <c>=</c> so the
	/// rest of the clause is not lost.
	/// </summary>
	[Test]
	public async Task Double_equals_is_reported_and_parsed_as_equals()
	{
		await Assert.That(DiagnosticIds("x = a == b")).IsEqualTo("RQ0024");
		await Assert.That(Tree("x = a == b")).IsEqualTo("(Assignment:= Name:x (Binary:== Name:a Name:b))");
	}

	/// <summary>
	/// The lambda forms of language design § 10: one parameter, several in parentheses, a typed
	/// parameter, and a block body. The block body is the case that makes the expression parser call
	/// back into the clause parser.
	/// </summary>
	[Test]
	public async Task Lambdas()
	{
		await Assert.That(Tree("f = lam x to x * x")).IsEqualTo("(Assignment:= Name:f (Lambda Parameter:x (Binary:* Name:x Name:x)))");
		await Assert.That(Tree("f = lam (x, i) to x + i")).IsEqualTo("(Assignment:= Name:f (Lambda Parameter:x Parameter:i (Binary:+ Name:x Name:i)))");
		await Assert.That(Tree("f = lam (x as int) to x")).IsEqualTo("(Assignment:= Name:f (Lambda (Parameter:x Name:int) Name:x))");
		await Assert.That(Tree("f = lam m do\n\tsay m\nend")).IsEqualTo("(Assignment:= Name:f (Lambda Parameter:m (Say Name:m) End:end))");
	}

	/// <summary>
	/// <c>async</c> (.NET interop §3, slice 5b) is a keyword in three places only, and a name everywhere else, so no
	/// script that used it as a name breaks: before <c>procedure</c>, and in a lambda before its parameter list or its
	/// one parameter's name.
	/// </summary>
	/// <remarks>
	/// Each line tries one side of the parser's look-ahead, with the full tree, since the keyword is a token leaf that
	/// <see cref="ParserTestHelpers.Tree"/> leaves out. <c>async procedure</c> leaves a <c>Token:async</c> leaf after the
	/// name, which is what the binder reads; <c>lam async (n)</c> and <c>lam async n</c> leave one before the
	/// parameters. <c>lam async to …</c> and <c>lam async do</c> have no parameter after <c>async</c> (the next word is
	/// the body's keyword), so <c>async</c> is the parameter, as it would have been before the keyword existed; that is
	/// why an async lambda with no parameters is written <c>lam async () …</c>. The assignment and the call show it is an
	/// ordinary name as a variable and as a procedure.
	/// </remarks>
	[Test]
	public async Task Async_is_a_keyword_only_before_procedure_and_a_lambdas_parameters()
	{
		await Assert.That(FullTree("async procedure p()\nend")).IsEqualTo("(Procedure Name:p Token:async Token:( Token:) End:end)");
		await Assert.That(FullTree("f = lam async (n) to n")).IsEqualTo("(Assignment:= Name:f (Lambda Token:async Token:( Parameter:n Token:) Token:to Name:n))");
		await Assert.That(FullTree("f = lam async n to n")).IsEqualTo("(Assignment:= Name:f (Lambda Token:async Parameter:n Token:to Name:n))");
		await Assert.That(FullTree("f = lam async to async")).IsEqualTo("(Assignment:= Name:f (Lambda Parameter:async Token:to Name:async))");
		await Assert.That(Tree("async = 1")).IsEqualTo("(Assignment:= Name:async Literal:1)");
		await Assert.That(Tree("call async")).IsEqualTo("(CallInstruction Name:async)");
	}

	/// <summary>
	/// A block lambda inside call parentheses gets no clause ends from the lexer (a newline inside
	/// brackets ends nothing), so the parser ends its clauses at line starts instead. Without that,
	/// <c>say x</c> would run on into the next line.
	/// </summary>
	[Test]
	public async Task Block_lambda_inside_brackets_ends_clauses_at_line_starts()
	{
		const string source = "xs.ForEach(lam x do\n\tsay x\n\ty = x\nend)";
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
		await Assert.That(Tree(source)).IsEqualTo(
			"(CallClause (Call (MemberAccess Name:xs Name:ForEach) (Lambda Parameter:x (Say Name:x) (Assignment:= Name:y Name:x) End:end)))");
	}

	/// <summary>
	/// An interpolated string is a node whose children are its text pieces and holes; a hole holds
	/// an expression, an optional alignment and an optional format.
	/// </summary>
	[Test]
	public async Task Interpolated_strings()
	{
		await Assert.That(Tree("say $\"a{x + 1,5:N2}b\"")).IsEqualTo(
			"(Say (InterpolatedString InterpolatedText:a (Interpolation (Binary:+ Name:x Literal:1) Literal:5) InterpolatedText:b))");
	}

	/// <summary>
	/// Parentheses around one expression only group it; with a comma they make a tuple. The
	/// difference matters to the binder, so they are different kinds.
	/// </summary>
	[Test]
	public async Task Parentheses_and_tuples()
	{
		await Assert.That(Tree("x = (a + b) * c")).IsEqualTo("(Assignment:= Name:x (Binary:* (Parenthesized (Binary:+ Name:a Name:b)) Name:c))");
		await Assert.That(Tree("x = (a, b)")).IsEqualTo("(Assignment:= Name:x (Tuple Name:a Name:b))");
	}

	/// <summary>
	/// A keyword is only a keyword where it means something: at the start of a condition <c>then</c>
	/// is a plain name, and the second <c>then</c> ends the condition (language design § 3, keywords
	/// are not reserved).
	/// </summary>
	[Test]
	public async Task Keywords_are_names_where_they_mean_nothing()
	{
		await Assert.That(Tree("if then = 1 then say then")).IsEqualTo("(If (Binary:= Name:then Literal:1) (Say Name:then))");
	}
}
