using Reqq.Syntax.Text;

namespace Reqq.Syntax.Diagnostics;

/// <summary>How serious a diagnostic is.</summary>
public enum DiagnosticSeverity : byte
{
	/// <summary>The code cannot run.</summary>
	Error,

	/// <summary>The code runs, but probably not as intended.</summary>
	Warning,

	/// <summary>A hint.</summary>
	Info,
}

/// <summary>
/// What a diagnostic is about. The number is the diagnostic's ID: <c>RQ0001</c> is 1. Numbers are
/// never reused, and each has a page in <c>docs/diagnostics/</c>.
/// </summary>
public enum DiagnosticCode : ushort
{
	/// <summary>RQ0001: a character that cannot start a token.</summary>
	UnexpectedCharacter = 1,

	/// <summary>RQ0002: a string without its closing quote.</summary>
	UnterminatedString = 2,

	/// <summary>RQ0003: a character literal without its closing quote.</summary>
	UnterminatedCharLiteral = 3,

	/// <summary>RQ0004: <c>''</c>.</summary>
	EmptyCharLiteral = 4,

	/// <summary>RQ0005: more than one character between single quotes.</summary>
	TooManyCharactersInCharLiteral = 5,

	/// <summary>RQ0006: a backslash escape C# does not know.</summary>
	InvalidEscapeSequence = 6,

	/// <summary>RQ0007: a <c>/*</c> comment without its <c>*/</c>.</summary>
	UnterminatedComment = 7,

	/// <summary>RQ0008: a malformed number, or letters glued to one.</summary>
	InvalidNumericLiteral = 8,

	/// <summary>RQ0009: letters glued to a closing quote that are not a known suffix.</summary>
	InvalidStringSuffix = 9,

	/// <summary>RQ0010: a <c>"…"x</c> string that is not hexadecimal digits in groups.</summary>
	InvalidHexString = 10,

	/// <summary>RQ0011: a <c>"…"b</c> string that is not binary digits in groups.</summary>
	InvalidBinaryString = 11,

	/// <summary>RQ0012: a single <c>}</c> in the text of an interpolated string.</summary>
	UnescapedCloseBrace = 12,

	/// <summary>RQ0013: a run of braces in a raw interpolated string that its <c>$</c> count cannot tell apart.</summary>
	TooManyBracesInRawString = 13,

	/// <summary>RQ0014: more closing quotes than opened the raw string.</summary>
	TooManyQuotesInRawString = 14,

	/// <summary>RQ0015: a multi-line raw string with text on its opening line.</summary>
	RawStringMustStartOnNewLine = 15,

	/// <summary>RQ0016: a multi-line raw string whose closing quotes are not alone on their line.</summary>
	RawStringClosingNotOnOwnLine = 16,

	/// <summary>RQ0017: interpolated strings nested deeper than the lexer tracks.</summary>
	InterpolationNestedTooDeeply = 17,

	/// <summary>RQ0018: <c>$$"</c> or more dollars on a string that is not raw.</summary>
	InvalidInterpolatedStringPrefix = 18,
}

/// <summary>A problem found in source text.</summary>
/// <param name="Code">What the problem is.</param>
/// <param name="Span">Where it is.</param>
public readonly record struct Diagnostic(DiagnosticCode Code, TextSpan Span)
{
	/// <summary>The diagnostic's ID, such as <c>RQ0002</c>.</summary>
	public string Id => $"RQ{(int)Code:D4}";

	/// <summary>How serious it is. Every diagnostic the lexer reports is an error.</summary>
	public DiagnosticSeverity Severity => DiagnosticSeverity.Error;

	/// <summary>The message shown to the user.</summary>
	public string Message => Code switch
	{
		DiagnosticCode.UnexpectedCharacter => "Unexpected character.",
		DiagnosticCode.UnterminatedString => "The string has no closing quote.",
		DiagnosticCode.UnterminatedCharLiteral => "The character literal has no closing quote.",
		DiagnosticCode.EmptyCharLiteral => "A character literal needs a character: '' is empty. For an empty string, use \"\".",
		DiagnosticCode.TooManyCharactersInCharLiteral => "A character literal holds one character. For a string, use double quotes.",
		DiagnosticCode.InvalidEscapeSequence => "Unknown escape sequence. Use \\\\ for a backslash, or a verbatim string: @\"…\".",
		DiagnosticCode.UnterminatedComment => "The comment has no closing */.",
		DiagnosticCode.InvalidNumericLiteral => "Invalid number.",
		DiagnosticCode.InvalidStringSuffix => "Unknown string suffix. Known suffixes are x (hex), b (binary) and u8 (UTF-8 bytes); a blank before a name concatenates it.",
		DiagnosticCode.InvalidHexString => "A hex string holds hexadecimal digits, in groups of whole bytes separated by blanks.",
		DiagnosticCode.InvalidBinaryString => "A binary string holds 0 and 1, in groups of four separated by blanks.",
		DiagnosticCode.UnescapedCloseBrace => "A '}' in an interpolated string must be doubled: '}}'.",
		DiagnosticCode.TooManyBracesInRawString => "Too many braces in a row for this raw string; start it with more '$'.",
		DiagnosticCode.TooManyQuotesInRawString => "More closing quotes than the raw string opened with.",
		DiagnosticCode.RawStringMustStartOnNewLine => "A multi-line raw string starts on the line after its opening quotes.",
		DiagnosticCode.RawStringClosingNotOnOwnLine => "The closing quotes of a multi-line raw string go on a line of their own.",
		DiagnosticCode.InterpolationNestedTooDeeply => "Interpolated strings are nested too deeply.",
		DiagnosticCode.InvalidInterpolatedStringPrefix => "Only a raw string (\"\"\"…\"\"\") can start with more than one '$'.",
		_ => Code.ToString(),
	};

	/// <inheritdoc/>
	public override string ToString() => $"{Id} {Span}: {Message}";
}
