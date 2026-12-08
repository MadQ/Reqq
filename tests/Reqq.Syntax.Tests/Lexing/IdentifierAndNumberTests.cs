using Reqq.Syntax.Lexing;
using static Reqq.Syntax.Tests.Lexing.LexerTestHelpers;

namespace Reqq.Syntax.Tests.Lexing;

/// <summary>
/// Identifiers, the keyword table, and numeric literals: the tokens whose boundaries the lexer
/// decides by character class, where an off-by-one swallows or splits a name.
/// </summary>
public class IdentifierAndNumberTests
{
	/// <summary>
	/// A lowercase keyword is tagged with its <see cref="Keyword"/>, and a word that only starts
	/// like one (<c>sayit</c>) is not: the lookup compares the whole name, not a prefix.
	/// </summary>
	[Test]
	public async Task Keywords_are_tagged_on_exact_matches_only()
	{
		var say = First("say");
		await Assert.That(say.Keyword).IsEqualTo(Keyword.Say);
		await Assert.That(say.Has(TokenFlags.KeywordCaseMismatch)).IsFalse();
		await Assert.That(First("sayit").Keyword).IsEqualTo(Keyword.None);
		await Assert.That(First("s").Keyword).IsEqualTo(Keyword.None);
	}

	/// <summary>
	/// Keywords are lowercase only, but <c>SAY</c> and <c>Say</c> are flagged with the keyword they
	/// resemble, so the parser can say "did you mean 'say'?" (language design § 3) instead of
	/// treating them as unknown names.
	/// </summary>
	[Test]
	[Arguments("SAY")]
	[Arguments("Say")]
	[Arguments("sAy")]
	public async Task Keyword_in_the_wrong_case_is_flagged(string source)
	{
		var token = First(source);
		await Assert.That(token.Kind).IsEqualTo(TokenKind.Identifier);
		await Assert.That(token.Keyword).IsEqualTo(Keyword.Say);
		await Assert.That(token.Has(TokenFlags.KeywordCaseMismatch)).IsTrue();
	}

	/// <summary>
	/// The keyword lookup is a hand-written switch, so it can drift from the <see cref="Keyword"/>
	/// enum. For every member this checks that its spelling is found, that its uppercase spelling
	/// is found as a case mismatch, and that it fits <see cref="Keywords.MaxLength"/>, the bound the
	/// lookup rejects longer names by.
	/// </summary>
	[Test]
	public async Task Keyword_table_matches_the_enum()
	{
		foreach (var keyword in Enum.GetValues<Keyword>())
		{
			if (keyword == Keyword.None)
				continue;

			var text = Keywords.GetText(keyword);
			var utf8 = System.Text.Encoding.UTF8.GetBytes(text);
			var upper = System.Text.Encoding.UTF8.GetBytes(text.ToUpperInvariant());
			await Assert.That(Keywords.Find(utf8)).IsEqualTo(keyword);
			await Assert.That(Keywords.FindIgnoringCase(upper)).IsEqualTo(keyword);
			await Assert.That(text.Length).IsLessThanOrEqualTo(Keywords.MaxLength);
		}
	}

	/// <summary>
	/// Identifiers follow C#'s Unicode rules: letters of any script start one, and digits and
	/// combining marks continue one. Each input must come out as one identifier, not split at the
	/// first non-ASCII byte.
	/// </summary>
	[Test]
	[Arguments("café")]
	[Arguments("naïve_2")]
	[Arguments("变量")]
	[Arguments("_private")]
	[Arguments("ét́é")]
	public async Task Unicode_identifiers_are_one_token(string source) =>
		await Assert.That(Tokens(source)).IsEqualTo($"Identifier:{source} | ;");

	/// <summary>
	/// <c>$</c>, <c>@</c> and <c>!</c> are not identifier characters (unlike Rexx's), and do not
	/// start a token: RQ0001, and the name after them lexes on its own.
	/// </summary>
	[Test]
	public async Task Rexx_symbol_characters_are_not_identifiers()
	{
		await Assert.That(Tokens("$x !y")).IsEqualTo("Bad:$ | Identifier:x | Bad:! | Identifier:y | ;");
		await Assert.That(DiagnosticIds("$x !y")).IsEqualTo("RQ0001 RQ0001");
	}

	/// <summary>
	/// Well-formed C# numeric literals each lex as exactly one number with no diagnostic: digit
	/// separators, a leading dot, exponents, hex and binary with a separator after the prefix, and
	/// every suffix in the cases C# accepts.
	/// </summary>
	[Test]
	[Arguments("0")]
	[Arguments("1_000_000")]
	[Arguments("3.14")]
	[Arguments(".5")]
	[Arguments("1e10")]
	[Arguments("1.5E-3")]
	[Arguments("0xFF")]
	[Arguments("0x_FF_FF")]
	[Arguments("0b1010_0101")]
	[Arguments("10u")]
	[Arguments("10UL")]
	[Arguments("10lu")]
	[Arguments("1.5f")]
	[Arguments("2m")]
	[Arguments("1e5d")]
	[Arguments("0xFFul")]
	public async Task Valid_numbers(string source)
	{
		await Assert.That(Tokens(source)).IsEqualTo($"Number:{source} | ;");
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
	}

	/// <summary>
	/// Malformed numbers are one token with RQ0008, so the error points at the whole literal:
	/// a trailing separator, a prefix with no digits, a digit the radix lacks, letters glued on
	/// (<c>10px</c> is not a concatenation in Reqq), an exponent without digits, an integer suffix
	/// on a real, and a real suffix on a hex or binary number.
	/// </summary>
	[Test]
	[Arguments("1_")]
	[Arguments("0x")]
	[Arguments("0b2")]
	[Arguments("10px")]
	[Arguments("1e")]
	[Arguments("1.5u")]
	[Arguments("0b1f")]
	[Arguments("2abc")]
	public async Task Invalid_numbers(string source)
	{
		await Assert.That(Tokens(source)).IsEqualTo($"Number:{source} | ;");
		await Assert.That(DiagnosticIds(source)).IsEqualTo("RQ0008");
	}

	/// <summary>
	/// A dot after an integer is member access unless a digit follows: <c>1.ToString</c> calls a
	/// method on <c>1</c>, it is not a malformed real.
	/// </summary>
	[Test]
	public async Task Dot_after_an_integer_is_member_access() =>
		await Assert.That(Tokens("1.ToString")).IsEqualTo("Number:1 | Dot:. | Identifier:ToString | ;");
}
