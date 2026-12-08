using System.Runtime.CompilerServices;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Text;
using static Reqq.Syntax.Tests.Lexing.LexerTestHelpers;

namespace Reqq.Syntax.Tests.Lexing;

/// <summary>
/// Operators, and the properties every token stream must have whatever the input: tokens in
/// order and not overlapping, nothing but whitespace and comments between them, one
/// end-of-file token at the end.
/// </summary>
public class OperatorAndInvariantTests
{
	/// <summary>
	/// Each operator lexes as one token of its kind, by longest match: <c>**=</c> is one token,
	/// not <c>**</c> then <c>=</c>. <c>==</c> is lexed although Reqq has no such operator, so the
	/// parser can suggest <c>=</c> or <c>is</c>.
	/// </summary>
	[Test]
	[Arguments("+", TokenKind.Plus)]
	[Arguments("-", TokenKind.Minus)]
	[Arguments("*", TokenKind.Star)]
	[Arguments("/", TokenKind.Slash)]
	[Arguments("%", TokenKind.Percent)]
	[Arguments("**", TokenKind.StarStar)]
	[Arguments("||", TokenKind.BarBar)]
	[Arguments("=", TokenKind.Equals)]
	[Arguments("==", TokenKind.EqualsEquals)]
	[Arguments("<>", TokenKind.LessGreater)]
	[Arguments("<", TokenKind.Less)]
	[Arguments(">", TokenKind.Greater)]
	[Arguments("<=", TokenKind.LessEquals)]
	[Arguments(">=", TokenKind.GreaterEquals)]
	[Arguments("+=", TokenKind.PlusEquals)]
	[Arguments("-=", TokenKind.MinusEquals)]
	[Arguments("*=", TokenKind.StarEquals)]
	[Arguments("/=", TokenKind.SlashEquals)]
	[Arguments("%=", TokenKind.PercentEquals)]
	[Arguments("**=", TokenKind.StarStarEquals)]
	[Arguments("||=", TokenKind.BarBarEquals)]
	[Arguments("?", TokenKind.Question)]
	[Arguments(":", TokenKind.Colon)]
	[Arguments(",", TokenKind.Comma)]
	[Arguments(".", TokenKind.Dot)]
	public async Task Operators(string source, TokenKind kind) =>
		await Assert.That(Tokens(source)).IsEqualTo($"{kind}:{source} | ;");

	/// <summary>
	/// <c>--</c> starts a comment, so negating a negation needs a blank (<c>- -b</c>); and a single
	/// <c>|</c> is not an operator (Reqq spells it <c>or</c>), so it is RQ0001.
	/// </summary>
	[Test]
	public async Task Minus_minus_and_single_bar()
	{
		await Assert.That(Tokens("a - -b")).IsEqualTo("Identifier:a | Minus:- | Minus:- | Identifier:b | ;");
		await Assert.That(Tokens("a--b")).IsEqualTo("Identifier:a | ;");
		await Assert.That(DiagnosticIds("a | b")).IsEqualTo("RQ0001");
	}

	/// <summary>
	/// A token is 12 bytes: two ints and three one-byte fields, ordered so there is no padding.
	/// Adding a field, or widening an enum, would grow every token array by a third; this makes
	/// that a deliberate decision.
	/// </summary>
	[Test]
	public async Task Token_is_twelve_bytes() =>
		await Assert.That(Unsafe.SizeOf<Token>()).IsEqualTo(12);

	/// <summary>
	/// For a sample with every kind of token and trivia, the tokens are in order and do not
	/// overlap, the stream ends with exactly one zero-length end-of-file at the end of the text,
	/// and every gap between tokens re-lexes to nothing: whatever the lexer skipped was
	/// whitespace or comments, never code it dropped. The sample includes the error cases, which
	/// is where dropping bytes would most likely happen.
	/// </summary>
	[Test]
	public async Task Tokens_cover_the_text_without_dropping_code()
	{
		const string sample = """"
			#!/usr/bin/env reqq
			#checked off
			/// Greets.
			greet: procedure expose name -- a comment
				say $"Hello, {name:N0}!" "x"  /* nested /* comment */ */
				n = 0x_FF + .5e3 ** 2; n += 1
				s = @"C:\dir\" || "48 65"x || 'c'
				t = $$"""{{a}} {b}"""
				bad = $ # 'oops' "\q" 1_
				return f(a,
					b[1])
			"""";
		var result = Lex(sample);
		var text = result.Source;
		// Indexed, not through the Tokens span: a span cannot live across an await.
		var last = result[result.Count - 1];

		await Assert.That(last.Kind).IsEqualTo(TokenKind.EndOfFile);
		await Assert.That(last.Start).IsEqualTo(text.Length);
		await Assert.That(last.Length).IsEqualTo(0);

		var previousEnd = 0;
		for (var i = 0; i < result.Count; i++)
		{
			var token = result[i];
			await Assert.That(token.Start).IsGreaterThanOrEqualTo(previousEnd);
			if (token.Kind == TokenKind.EndOfFile)
				await Assert.That(i).IsEqualTo(result.Count - 1);

			var gap = Lexer.Lex(SourceText.FromUtf8(text.Utf8[previousEnd..token.Start]));
			for (var j = 0; j < gap.Count; j++)
				await Assert.That(gap[j].Kind is TokenKind.EndOfClause or TokenKind.EndOfFile).IsTrue();
			await Assert.That(gap.Diagnostics.Count).IsEqualTo(0);

			previousEnd = token.End;
		}
	}

	/// <summary>
	/// The token array starts at a guess (a quarter of the text length) and doubles. Input denser
	/// than the guess, one-byte tokens with one-byte separators, must force several resizes and
	/// still keep every token: 4000 identifiers and 4000 clause ends, plus end-of-file.
	/// </summary>
	[Test]
	public async Task Token_array_grows_past_its_initial_guess()
	{
		var source = string.Concat(Enumerable.Repeat("a;", 4000));
		await Assert.That(Lex(source).Count).IsEqualTo(8001);
	}

	/// <summary>
	/// Line positions count lines across all three newline forms and count characters in UTF-16
	/// units, not bytes: <c>é</c> is two bytes but one character, which is what editors expect.
	/// The offsets are byte offsets into <c>a b \r \n c é(2) \n x \r y</c>.
	/// </summary>
	[Test]
	[Arguments(0, 0, 0)]
	[Arguments(4, 1, 0)]
	[Arguments(7, 1, 2)]
	[Arguments(8, 2, 0)]
	[Arguments(10, 3, 0)]
	public async Task Line_positions(int offset, int line, int character)
	{
		var text = SourceText.From("ab\r\ncé\nx\ry");
		await Assert.That(text.GetLinePosition(offset)).IsEqualTo(new LinePosition(line, character));
	}
}
