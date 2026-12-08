using Reqq.Syntax.Lexing;
using static Reqq.Syntax.Tests.Lexing.LexerTestHelpers;

namespace Reqq.Syntax.Tests.Lexing;

/// <summary>
/// How the lexer ends clauses and what it does with whitespace, comments, directives and the
/// start of a file. Clause ends are the lexer's job in Reqq (there are no braces or mandatory
/// semicolons), so a mistake here changes what every program means.
/// </summary>
public class ClauseAndTriviaTests
{
	/// <summary>
	/// A newline ends a clause (language design § 3, "Clauses and lines"). Two one-line clauses
	/// must come out as two token runs, each closed by an end-of-clause token, and the last line
	/// gets one too even without a trailing newline, so the parser never special-cases the end.
	/// </summary>
	[Test]
	public async Task Newline_ends_a_clause() =>
		await Assert.That(Tokens("say a\nsay b")).IsEqualTo("Identifier:say | Identifier:a | ; | Identifier:say | Identifier:b | ;");

	/// <summary>
	/// While a <c>(</c> or <c>[</c> is open a newline ends nothing (Python's rule, which replaced
	/// Rexx's trailing-comma continuation). An argument list split over two lines must lex as one
	/// clause.
	/// </summary>
	[Test]
	public async Task Newline_inside_brackets_does_not_end_a_clause() =>
		await Assert.That(Tokens("f(a,\n  b[1\n])")).IsEqualTo("Identifier:f | OpenParen:( | Identifier:a | Comma:, | Identifier:b | OpenBracket:[ | Number:1 | CloseBracket:] | CloseParen:) | ;");

	/// <summary>
	/// Blank lines, leading newlines and a trailing newline make no empty clauses: the parser
	/// would otherwise see a stream of null clauses. Exactly one clause end follows each clause.
	/// </summary>
	[Test]
	public async Task Blank_lines_make_no_empty_clauses() =>
		await Assert.That(Tokens("\n\nsay a\n\n\r\n\nsay b\n")).IsEqualTo("Identifier:say | Identifier:a | ; | Identifier:say | Identifier:b | ;");

	/// <summary><c>;</c> ends a clause like a newline does, and <c>;;</c> is still one clause end.</summary>
	[Test]
	public async Task Semicolon_ends_a_clause() =>
		await Assert.That(Tokens("a = 1;; b = 2")).IsEqualTo("Identifier:a | Equals:= | Number:1 | ; | Identifier:b | Equals:= | Number:2 | ;");

	/// <summary>
	/// <c>--</c> and <c>//</c> both start a comment that runs to the end of the line. The newline
	/// after the comment still ends the clause, which is the case that would break if the comment
	/// swallowed its newline.
	/// </summary>
	[Test]
	public async Task Line_comments_run_to_the_end_of_the_line() =>
		await Assert.That(Tokens("say a -- note\nsay b // note")).IsEqualTo("Identifier:say | Identifier:a | ; | Identifier:say | Identifier:b | ;");

	/// <summary>
	/// <c>/* */</c> comments nest, so commenting out code that already holds a comment works. With
	/// C#'s non-nesting rule the first <c>*/</c> would end the comment and <c>z */</c> would be code.
	/// </summary>
	[Test]
	public async Task Block_comments_nest() =>
		await Assert.That(Tokens("a /* x /* y */ z */ b")).IsEqualTo("Identifier:a | Identifier:b | ;");

	/// <summary>
	/// A newline inside a block comment ends no clause (Rexx's rule): the comment is one blank.
	/// <c>a</c> and <c>b</c> are therefore one clause here.
	/// </summary>
	[Test]
	public async Task Newline_inside_a_block_comment_does_not_end_a_clause() =>
		await Assert.That(Tokens("a /*\n*/ b")).IsEqualTo("Identifier:a | Identifier:b | ;");

	/// <summary>
	/// A block comment without its <c>*/</c> is RQ0007, and the result is marked incomplete so the
	/// REPL asks for another line instead of reporting the error.
	/// </summary>
	[Test]
	public async Task Unterminated_block_comment_is_reported_and_incomplete()
	{
		var result = Lex("a /* x");
		await Assert.That(DiagnosticIds("a /* x")).IsEqualTo("RQ0007");
		await Assert.That(result.IsIncomplete).IsTrue();
	}

	/// <summary>
	/// Doc comments are exactly three markers, <c>///</c> or <c>---</c>; four or more make an
	/// ordinary comment, because <c>----------</c> rules are common. The two doc lines are recorded
	/// and the next token is flagged, so a later pass can attach them to the declaration.
	/// </summary>
	[Test]
	public async Task Doc_comments_are_recorded_and_flag_the_next_token()
	{
		const string source = "/// Adds.\n--- More.\n---- a rule\n//// another\nadd";
		var result = Lex(source);
		await Assert.That(result.DocComments.Count).IsEqualTo(2);
		await Assert.That(result.Source.ToString(result.DocComments[0])).IsEqualTo("/// Adds.");
		await Assert.That(result.Source.ToString(result.DocComments[1])).IsEqualTo("--- More.");
		await Assert.That(result[0].Has(TokenFlags.PrecededByDocComment)).IsTrue();
	}

	/// <summary>
	/// A <c>#!</c> line at the very start is a Unix shebang, skipped so <c>./script.rqq</c> runs.
	/// It must not become a directive or a bad token, and must not leave an empty clause.
	/// </summary>
	[Test]
	public async Task Shebang_line_is_skipped() =>
		await Assert.That(Tokens("#!/usr/bin/env reqq\nsay 1")).IsEqualTo("Identifier:say | Number:1 | ;");

	/// <summary>A UTF-8 byte order mark is skipped; editors on Windows still write one.</summary>
	[Test]
	public async Task Byte_order_mark_is_skipped() =>
		await Assert.That(Tokens("﻿say 1")).IsEqualTo("Identifier:say | Number:1 | ;");

	/// <summary>
	/// A <c>#</c> that starts a line is a directive, taken whole to the end of the line
	/// (<c>#checked off</c>); the parser reads its words. Elsewhere <c>#</c> is not a Reqq
	/// character and is RQ0001.
	/// </summary>
	[Test]
	public async Task Directive_is_a_whole_line_only_at_the_start_of_one()
	{
		await Assert.That(Tokens("#checked off\nsay 1")).IsEqualTo("Directive:#checked off | ; | Identifier:say | Number:1 | ;");
		await Assert.That(Tokens("say #x")).IsEqualTo("Identifier:say | Bad:# | Identifier:x | ;");
		await Assert.That(DiagnosticIds("say #x")).IsEqualTo("RQ0001");
	}

	/// <summary>
	/// <see cref="TokenFlags.PrecededByBlank"/> is what tells a call <c>f(x)</c> from a
	/// concatenation <c>f (x)</c>, Rexx's abutment rule. The <c>(</c> must carry it only in the
	/// second form. A token after a newline counts as preceded by a blank and is first on its line.
	/// </summary>
	[Test]
	public async Task Blank_and_first_on_line_flags()
	{
		await Assert.That(First("f(x)").Has(TokenFlags.FirstOnLine)).IsTrue();
		await Assert.That(Lex("f(x)")[1].Has(TokenFlags.PrecededByBlank)).IsFalse();
		await Assert.That(Lex("f (x)")[1].Has(TokenFlags.PrecededByBlank)).IsTrue();
		await Assert.That(Lex("f /* c */(x)")[1].Has(TokenFlags.PrecededByBlank)).IsTrue();

		var twoLines = Lex("a\nb");
		await Assert.That(twoLines[2].Has(TokenFlags.FirstOnLine | TokenFlags.PrecededByBlank)).IsTrue();
		await Assert.That(twoLines[0].Has(TokenFlags.PrecededByBlank)).IsFalse();
	}
}
