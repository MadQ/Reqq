using Reqq.Syntax.Lexing;
using static Reqq.Syntax.Tests.Lexing.LexerTestHelpers;

namespace Reqq.Syntax.Tests.Lexing;

/// <summary>
/// Interpolated strings, the one place the lexer switches modes: between text and code (the
/// holes), with a stack of open strings for nesting. The token stream of an interpolated string
/// is start, then text and holes in turn, then end; the parser relies on that shape.
/// </summary>
public class InterpolatedStringTests
{
	/// <summary>The basic shape: text, a hole with an expression, more text, all bracketed by start and end.</summary>
	[Test]
	public async Task Text_and_holes_alternate() =>
		await Assert.That(Tokens("$\"a{x}b\"")).IsEqualTo(
			"InterpolatedStringStart:$\" | InterpolatedStringText:a | InterpolationStart:{ | Identifier:x | InterpolationEnd:} | InterpolatedStringText:b | InterpolatedStringEnd:\" | ;");

	/// <summary>
	/// A <c>:</c> at the top level of a hole starts a format specifier that runs to the closing
	/// brace, as in C#; a <c>:</c> inside parentheses in the hole is an ordinary colon.
	/// </summary>
	[Test]
	public async Task Format_specifier_only_at_the_top_of_a_hole()
	{
		await Assert.That(Tokens("$\"{x:N2}\"")).IsEqualTo(
			"InterpolatedStringStart:$\" | InterpolationStart:{ | Identifier:x | InterpolationFormat::N2 | InterpolationEnd:} | InterpolatedStringEnd:\" | ;");
		await Assert.That(Tokens("$\"{f(x: 1)}\"")).IsEqualTo(
			"InterpolatedStringStart:$\" | InterpolationStart:{ | Identifier:f | OpenParen:( | Identifier:x | Colon:: | Number:1 | CloseParen:) | InterpolationEnd:} | InterpolatedStringEnd:\" | ;");
	}

	/// <summary><c>{{</c> and <c>}}</c> are literal braces in the text and open no hole.</summary>
	[Test]
	public async Task Doubled_braces_are_text() =>
		await Assert.That(Tokens("$\"{{x}}\"")).IsEqualTo("InterpolatedStringStart:$\" | InterpolatedStringText:{{x}} | InterpolatedStringEnd:\" | ;");

	/// <summary>
	/// An interpolated string inside a hole of another: the inner string's quote must close the
	/// inner string, not the outer one, which is what the frame stack is for.
	/// </summary>
	[Test]
	public async Task Interpolated_strings_nest() =>
		await Assert.That(Tokens("$\"a{$\"b{c}\"}d\"")).IsEqualTo(
			"InterpolatedStringStart:$\" | InterpolatedStringText:a | InterpolationStart:{ | "
			+ "InterpolatedStringStart:$\" | InterpolatedStringText:b | InterpolationStart:{ | Identifier:c | InterpolationEnd:} | InterpolatedStringEnd:\" | "
			+ "InterpolationEnd:} | InterpolatedStringText:d | InterpolatedStringEnd:\" | ;");

	/// <summary>
	/// A hole may span lines, and a newline in it ends no clause: the expression <c>a + b</c> stays
	/// one expression.
	/// </summary>
	[Test]
	public async Task Newline_in_a_hole_does_not_end_a_clause() =>
		await Assert.That(Tokens("$\"{a +\n b}\"")).IsEqualTo(
			"InterpolatedStringStart:$\" | InterpolationStart:{ | Identifier:a | Plus:+ | Identifier:b | InterpolationEnd:} | InterpolatedStringEnd:\" | ;");

	/// <summary>
	/// A raw string with <c>$$</c> opens a hole with two braces, so a single brace is text: the
	/// form for JSON and other brace-heavy text. With three braces, the first is text and the last
	/// two open the hole; after the hole, a single <c>}</c> is text again.
	/// </summary>
	[Test]
	public async Task Raw_interpolation_counts_braces_by_dollars()
	{
		await Assert.That(Tokens("$$\"\"\"{{x}} {y}\"\"\"")).IsEqualTo(
			"InterpolatedStringStart:$$\"\"\" | InterpolationStart:{{ | Identifier:x | InterpolationEnd:}} | InterpolatedStringText: {y} | InterpolatedStringEnd:\"\"\" | ;");
		await Assert.That(Tokens("$$\"\"\"{{{x}}}\"\"\"")).IsEqualTo(
			"InterpolatedStringStart:$$\"\"\" | InterpolatedStringText:{ | InterpolationStart:{{ | Identifier:x | InterpolationEnd:}} | InterpolatedStringText:} | InterpolatedStringEnd:\"\"\" | ;");
		await Assert.That(DiagnosticIds("$$\"\"\"{{{x}}}\"\"\"")).IsEqualTo("");
	}

	/// <summary>
	/// Verbatim interpolated strings, in both prefix orders C# allows: backslashes are text, so
	/// <c>\{</c> is a backslash then a hole.
	/// </summary>
	[Test]
	[Arguments("$@\"C:\\{dir}\\\"", "$@\"")]
	[Arguments("@$\"C:\\{dir}\\\"", "@$\"")]
	public async Task Verbatim_interpolated_strings(string source, string prefix) =>
		await Assert.That(Tokens(source)).IsEqualTo(
			$"InterpolatedStringStart:{prefix} | InterpolatedStringText:C:\\ | InterpolationStart:{{ | Identifier:dir | InterpolationEnd:}} | InterpolatedStringText:\\ | InterpolatedStringEnd:\" | ;");

	/// <summary>
	/// A regular interpolated string cut off by a newline gets RQ0002 and an empty end token, so
	/// the parser always sees a closed string; the next line lexes as code.
	/// </summary>
	[Test]
	public async Task Unterminated_at_a_newline_is_closed_with_an_empty_end()
	{
		const string source = "$\"abc\nsay x";
		await Assert.That(Tokens(source)).IsEqualTo(
			"InterpolatedStringStart:$\" | InterpolatedStringText:abc | InterpolatedStringEnd: | ; | Identifier:say | Identifier:x | ;");
		await Assert.That(DiagnosticIds(source)).IsEqualTo("RQ0002");
		await Assert.That(Lex(source)[2].Has(TokenFlags.HasError)).IsTrue();
	}

	/// <summary>
	/// Errors in interpolated strings: a lone <c>}</c> in the text (RQ0012), a <c>$$</c> on a
	/// non-raw string (RQ0018), and a run of braces in a raw string that its dollar count cannot
	/// split into text and a hole (RQ0013).
	/// </summary>
	[Test]
	[Arguments("$\"a}b\"", "RQ0012")]
	[Arguments("$$\"a\"", "RQ0018")]
	[Arguments("$$\"\"\"{{{{x\"\"\"", "RQ0013")]
	public async Task Interpolated_string_errors(string source, string expected) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo(expected);

	/// <summary>
	/// Nesting is bounded by <see cref="Lexer.MaxInterpolationDepth"/> (the frames live in an
	/// inline array, not on the heap). One level deeper is RQ0017, reported once, not a crash.
	/// </summary>
	[Test]
	public async Task Nesting_too_deep_is_reported()
	{
		var depth = Lexer.MaxInterpolationDepth + 1;
		var source = string.Concat(Enumerable.Repeat("$\"{", depth)) + "x" + string.Concat(Enumerable.Repeat("}\"", depth));
		await Assert.That(DiagnosticIds(source).Split(' ')).Contains("RQ0017");
	}

	/// <summary>
	/// <see cref="LexResult.IsIncomplete"/> is what the REPL uses to ask for another line: set
	/// when the text ends in an open hole or in a raw string, but not in the text of a regular
	/// string, which cannot continue on the next line anyway.
	/// </summary>
	[Test]
	[Arguments("say $\"{x", true)]
	[Arguments("say $\"\"\"\n", true)]
	[Arguments("say $@\"abc", true)]
	[Arguments("say $\"abc", false)]
	[Arguments("say f(1,", true)]
	[Arguments("say 1", false)]
	public async Task Incomplete_input(string source, bool incomplete) =>
		await Assert.That(Lex(source).IsIncomplete).IsEqualTo(incomplete);
}
