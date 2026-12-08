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

	/// <summary>RQ0019: something the grammar needs is missing; the argument says what.</summary>
	Expected = 19,

	/// <summary>RQ0020: a token after a complete clause; the argument is the token.</summary>
	UnexpectedToken = 20,

	/// <summary>RQ0021: a keyword written in another case, such as <c>SAY</c>; the argument is the keyword.</summary>
	KeywordCase = 21,

	/// <summary>RQ0022: an expression on its own as a clause, when it is not a call.</summary>
	NotAnInstruction = 22,

	/// <summary>RQ0023: the left side of an assignment is not a variable, a member or an indexer.</summary>
	InvalidAssignmentTarget = 23,

	/// <summary>RQ0024: <c>==</c>, which is not a Reqq operator.</summary>
	DoubleEquals = 24,

	/// <summary>RQ0025: a clause keyword with no block to belong to, such as <c>else</c> without <c>if</c>; the argument is the keyword.</summary>
	MisplacedKeyword = 25,

	/// <summary>RQ0026: a block without its <c>end</c>; the argument is the keyword that opened it.</summary>
	UnclosedBlock = 26,

	/// <summary>RQ0027: <c>end name</c> with a name the block it closes does not have; the argument is the name.</summary>
	EndNameMismatch = 27,

	/// <summary>RQ0028: <c>catch</c> or <c>finally</c> on a loop.</summary>
	CatchOnLoop = 28,

	/// <summary>RQ0029: a blank before or after <c>.</c>.</summary>
	BlankAroundDot = 29,

	/// <summary>RQ0030: an instruction that is planned but not designed yet; the argument is its keyword.</summary>
	NotSupportedYet = 30,

	/// <summary>RQ0031: <c>#abutment</c> after the first clause.</summary>
	DirectiveTooLate = 31,

	/// <summary>RQ0032: <c>#abutment</c> with something other than <c>on</c> or <c>off</c>.</summary>
	InvalidAbutmentDirective = 32,

	/// <summary>RQ0033: <c>do until</c>; Reqq writes the condition at the bottom, <c>end until</c>.</summary>
	TopTestedUntil = 33,

	/// <summary>RQ0034: code nested so deeply that parsing it would exhaust the stack.</summary>
	NestedTooDeeply = 34,
}

/// <summary>A problem found in source text.</summary>
/// <param name="Code">What the problem is.</param>
/// <param name="Span">Where it is.</param>
/// <param name="Argument">What the message names, for the codes whose message names something (what was expected, which keyword).</param>
public readonly record struct Diagnostic(DiagnosticCode Code, TextSpan Span, string? Argument = null)
{
	/// <summary>The diagnostic's ID, such as <c>RQ0002</c>.</summary>
	public string Id => $"RQ{(int)Code:D4}";

	/// <summary>How serious it is. Every diagnostic the lexer and the parser report is an error.</summary>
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
		DiagnosticCode.Expected => $"Expected {Argument}.",
		DiagnosticCode.UnexpectedToken => $"Unexpected {Argument}: the clause is complete before it. Separate clauses with a new line or ';'.",
		DiagnosticCode.KeywordCase => $"Keywords are lowercase: did you mean '{Argument}'?",
		DiagnosticCode.NotAnInstruction => "Only an instruction, an assignment or a call can be a clause. A command for the host goes to 'address' (or inside 'do address').",
		DiagnosticCode.InvalidAssignmentTarget => "Only a variable, a member or an indexer can be assigned to.",
		DiagnosticCode.DoubleEquals => "'==' is not an operator: Reqq compares with '='.",
		DiagnosticCode.MisplacedKeyword => $"'{Argument}' has no block to belong to here.",
		DiagnosticCode.UnclosedBlock => $"This '{Argument}' has no 'end'.",
		DiagnosticCode.EndNameMismatch => $"'end {Argument}' does not name the block it closes.",
		DiagnosticCode.CatchOnLoop => "'catch' and 'finally' go on a plain 'do', not a loop. Put a 'do' block inside or around the loop.",
		DiagnosticCode.BlankAroundDot => "No blank is allowed before or after '.'.",
		DiagnosticCode.NotSupportedYet => $"'{Argument}' is not supported yet.",
		DiagnosticCode.DirectiveTooLate => "'#abutment' must come before the first clause: it applies to the whole file.",
		DiagnosticCode.InvalidAbutmentDirective => "'#abutment' takes 'on' or 'off'.",
		DiagnosticCode.NestedTooDeeply => "The code is nested too deeply to parse; the rest of the text is skipped.",
		DiagnosticCode.TopTestedUntil => "Reqq tests 'until' where it is written: start the loop with a plain 'do' and end it with 'end until …'.",
		_ => Code.ToString(),
	};

	/// <inheritdoc/>
	public override string ToString() => $"{Id} {Span}: {Message}";
}
