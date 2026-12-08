using Reqq.Syntax.Lexing;
using static Reqq.Syntax.Tests.Lexing.LexerTestHelpers;

namespace Reqq.Syntax.Tests.Lexing;

/// <summary>
/// String and character literals. Reqq takes C#'s forms whole (<c>"…"</c> with escapes,
/// <c>@"…"</c>, <c>"""…"""</c>, <c>'c'</c>) and adds Rexx's <c>x</c> and <c>b</c> suffixes, so
/// these tests mostly pin down that the C# rules hold byte for byte, and where an error lands.
/// </summary>
public class StringTests
{
	/// <summary>
	/// Every escape C# knows, <c>\e</c> included, is accepted in a regular string: the whole
	/// literal is one token and nothing is reported.
	/// </summary>
	[Test]
	[Arguments("\"hello\"")]
	[Arguments("\"\"")]
	[Arguments("\"\\' \\\" \\\\ \\0 \\a \\b \\e \\f \\n \\r \\t \\v\"")]
	[Arguments("\"\\x4 \\x41 \\u0041 \\U0001F600\"")]
	[Arguments("\"\\ud83d\\ude00\"")]
	public async Task Regular_strings_with_escapes(string source)
	{
		await Assert.That(Tokens(source)).IsEqualTo($"String:{source} | ;");
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
	}

	/// <summary>
	/// An escape C# does not know is RQ0006, and so is <c>\u</c> with fewer than four digits and a
	/// <c>\U</c> beyond U+10FFFF. The string itself still ends at its quote.
	/// </summary>
	[Test]
	[Arguments("\"\\q\"")]
	[Arguments("\"\\u12\"")]
	[Arguments("\"\\U00110000\"")]
	[Arguments("\"\\x\"")]
	public async Task Unknown_escapes_are_reported(string source)
	{
		await Assert.That(Tokens(source)).IsEqualTo($"String:{source} | ;");
		await Assert.That(DiagnosticIds(source)).IsEqualTo("RQ0006");
	}

	/// <summary>
	/// In a verbatim string a backslash is just a backslash (so a path can end with one), and
	/// <c>""</c> is a quote. Both literals must be one token, flagged verbatim.
	/// </summary>
	[Test]
	[Arguments("@\"C:\\dir\\\"")]
	[Arguments("@\"say \"\"hi\"\"\"")]
	[Arguments("@\"two\nlines\"")]
	public async Task Verbatim_strings(string source)
	{
		await Assert.That(Tokens(source)).IsEqualTo($"String:{source} | ;");
		await Assert.That(First(source).Has(TokenFlags.Verbatim)).IsTrue();
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
	}

	/// <summary>
	/// A regular string ends at the end of its line: RQ0002, and the next line lexes normally
	/// instead of being swallowed into the string. A regular string cannot continue on the next
	/// line, so the result is not incomplete.
	/// </summary>
	[Test]
	public async Task Unterminated_regular_string_stops_at_the_newline()
	{
		const string source = "say \"abc\nsay x";
		await Assert.That(Tokens(source)).IsEqualTo("Identifier:say | String:\"abc | ; | Identifier:say | Identifier:x | ;");
		await Assert.That(DiagnosticIds(source)).IsEqualTo("RQ0002");
		await Assert.That(Lex(source).IsIncomplete).IsFalse();
	}

	/// <summary>
	/// Raw strings: quotes inside that are fewer than the opening run are text, and a multi-line
	/// raw string with its closing quotes on their own line is valid. Each is one token, flagged raw.
	/// </summary>
	[Test]
	[Arguments("\"\"\"a \"quoted\" word\"\"\"")]
	[Arguments("\"\"\"\"has \"\"\" inside\"\"\"\"")]
	[Arguments("\"\"\"\n  first\n  second\n  \"\"\"")]
	public async Task Raw_strings(string source)
	{
		await Assert.That(Tokens(source)).IsEqualTo($"String:{source} | ;");
		await Assert.That(First(source).Has(TokenFlags.Raw)).IsTrue();
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
	}

	/// <summary>
	/// The layout rules of raw strings, each with its own diagnostic: text after the opening quotes
	/// of a multi-line string (RQ0015), text before its closing quotes (RQ0016), and more closing
	/// quotes than opening ones (RQ0014).
	/// </summary>
	[Test]
	[Arguments("\"\"\"a\nb\"\"\"", "RQ0015 RQ0016")]
	[Arguments("\"\"\"\n  hi\"\"\"", "RQ0016")]
	[Arguments("\"\"\"a\"\"\"\"", "RQ0014")]
	public async Task Raw_string_layout_errors(string source, string expected) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo(expected);

	/// <summary>A raw string can span lines, so one cut off by the end of the text is incomplete: the REPL asks for more.</summary>
	[Test]
	public async Task Unterminated_raw_string_is_incomplete()
	{
		var result = Lex("say \"\"\"\n  text");
		await Assert.That(result.IsIncomplete).IsTrue();
		await Assert.That(DiagnosticIds("say \"\"\"\n  text")).IsEqualTo("RQ0002");
	}

	/// <summary>
	/// Suffixes glued to the closing quote pick the token kind: <c>x</c> hex, <c>b</c> binary,
	/// <c>u8</c> UTF-8. Hex and binary strings follow Rexx's grouping: the first group may be
	/// short, later groups are whole bytes or nibbles.
	/// </summary>
	[Test]
	[Arguments("\"48 65 6C\"x", TokenKind.HexString)]
	[Arguments("\"abc\"x", TokenKind.HexString)]
	[Arguments("\"\"x", TokenKind.HexString)]
	[Arguments("\"0100 1000\"b", TokenKind.BinaryString)]
	[Arguments("\"101\"b", TokenKind.BinaryString)]
	[Arguments("\"abc\"u8", TokenKind.Utf8String)]
	[Arguments("@\"a\\b\"u8", TokenKind.Utf8String)]
	public async Task String_suffixes(string source, TokenKind kind)
	{
		await Assert.That(First(source).Kind).IsEqualTo(kind);
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
	}

	/// <summary>
	/// Malformed hex and binary strings, and suffixes that do not exist or are not allowed on that
	/// string form (Rexx's <c>x</c> on a verbatim string), each with its diagnostic.
	/// </summary>
	[Test]
	[Arguments("\"ab c\"x", "RQ0010")]
	[Arguments("\" ab\"x", "RQ0010")]
	[Arguments("\"ab \"x", "RQ0010")]
	[Arguments("\"xy\"x", "RQ0010")]
	[Arguments("\"1 01\"b", "RQ0011")]
	[Arguments("\"12\"b", "RQ0011")]
	[Arguments("\"abc\"q", "RQ0009")]
	[Arguments("@\"ab\"x", "RQ0009")]
	public async Task Bad_string_suffixes(string source, string expected) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo(expected);

	/// <summary>
	/// A blank between the quote and a name makes it a separate token, which the parser reads as
	/// a blank concatenation: the suffix rule applies only to letters glued to the quote.
	/// </summary>
	[Test]
	public async Task Blank_before_a_name_is_not_a_suffix() =>
		await Assert.That(Tokens("\"a\" x")).IsEqualTo("String:\"a\" | Identifier:x | ;");

	/// <summary>
	/// One character or one escape between single quotes is a char literal, as in C#. A lone
	/// surrogate escape (<c>'\ud83d'</c>) is one UTF-16 code unit, so it is a valid <c>char</c>.
	/// </summary>
	[Test]
	[Arguments("'a'")]
	[Arguments("'\\n'")]
	[Arguments("'\\''")]
	[Arguments("'é'")]
	[Arguments("'\\u00e9'")]
	[Arguments("'\\ud83d'")]
	public async Task Char_literals(string source)
	{
		await Assert.That(Tokens(source)).IsEqualTo($"Char:{source} | ;");
		await Assert.That(DiagnosticIds(source)).IsEqualTo("");
	}

	/// <summary>
	/// Char literal errors. <c>'hello world'</c>, a Rexx string out of habit, must be one token with
	/// one RQ0005 whose message says to use double quotes, not a cascade. A character above U+FFFF
	/// does not fit a UTF-16 <c>char</c>, so it is "too many" too, however it is written: literally,
	/// as <c>\U</c>, or as a surrogate pair of <c>\u</c> escapes. That is C#'s CS1012 exactly.
	/// </summary>
	[Test]
	[Arguments("''", "RQ0004")]
	[Arguments("'ab'", "RQ0005")]
	[Arguments("'hello world'", "RQ0005")]
	[Arguments("'😀'", "RQ0005")]
	[Arguments("'\\U0001F600'", "RQ0005")]
	[Arguments("'\\ud83d\\ude00'", "RQ0005")]
	[Arguments("'a", "RQ0003")]
	[Arguments("'", "RQ0003")]
	public async Task Char_literal_errors(string source, string expected)
	{
		await Assert.That(Tokens(source)).IsEqualTo($"Char:{source} | ;");
		await Assert.That(DiagnosticIds(source)).IsEqualTo(expected);
	}
}
