using Reqq.Syntax.Text;

namespace Reqq.Syntax.Lexing;

/// <summary>
/// One token: what it is and where it is. Tokens hold no text; <see cref="LexResult.GetText"/>
/// slices it from the source when it is needed.
/// </summary>
/// <remarks>
/// Kept at 12 bytes (the offsets first, then three bytes of kind, flags and keyword), so a
/// million tokens fit in 12 MB and the lexer's output array stays dense.
/// </remarks>
/// <param name="Start">The byte offset of the token's first byte.</param>
/// <param name="Length">The token's length in bytes.</param>
/// <param name="Kind">What the token is.</param>
/// <param name="Flags">What surrounds it, and how it is written.</param>
/// <param name="Keyword">The keyword an identifier spells, if any. Whether it is used as one is the parser's decision.</param>
public readonly record struct Token(int Start, int Length, TokenKind Kind, TokenFlags Flags = TokenFlags.None, Keyword Keyword = Keyword.None)
{
	/// <summary>The offset just past the token.</summary>
	public int End => Start + Length;

	/// <summary>The token's span.</summary>
	public TextSpan Span => new(Start, Length);

	/// <summary>Whether all of <paramref name="flags"/> are set.</summary>
	public bool Has(TokenFlags flags) => (Flags & flags) == flags;
}

/// <summary>What a token is.</summary>
public enum TokenKind : byte
{
	/// <summary>The end of the text. Always the last token, zero bytes long.</summary>
	EndOfFile,

	/// <summary>A newline that ends a clause, or a <c>;</c>. Newlines inside brackets and interpolation holes do not end a clause.</summary>
	EndOfClause,

	/// <summary>A name. <see cref="Token.Keyword"/> says whether it spells a keyword.</summary>
	Identifier,

	/// <summary>A numeric literal, with its suffix.</summary>
	Number,

	/// <summary>A string: <c>"…"</c>, <c>@"…"</c> or <c>"""…"""</c>.</summary>
	String,

	/// <summary>A string with the <c>u8</c> suffix.</summary>
	Utf8String,

	/// <summary>A string with the <c>x</c> suffix: <c>"48 65"x</c>.</summary>
	HexString,

	/// <summary>A string with the <c>b</c> suffix: <c>"0100 1000"b</c>.</summary>
	BinaryString,

	/// <summary>A character literal: <c>'a'</c>.</summary>
	Char,

	/// <summary>The start of an interpolated string, prefix and opening quotes included: <c>$"</c>, <c>$@"</c>, <c>$$"""</c>.</summary>
	InterpolatedStringStart,

	/// <summary>Literal text between the holes of an interpolated string.</summary>
	InterpolatedStringText,

	/// <summary>The brace (or braces, in a raw string) that open a hole.</summary>
	InterpolationStart,

	/// <summary>A hole's format specifier, from the colon up to the closing brace: <c>:N2</c>.</summary>
	InterpolationFormat,

	/// <summary>The brace (or braces) that close a hole.</summary>
	InterpolationEnd,

	/// <summary>The closing quote (or quotes) of an interpolated string.</summary>
	InterpolatedStringEnd,

	/// <summary>A directive: a line starting with <c>#</c>, up to the end of the line.</summary>
	Directive,

	/// <summary><c>(</c></summary>
	OpenParen,

	/// <summary><c>)</c></summary>
	CloseParen,

	/// <summary><c>[</c></summary>
	OpenBracket,

	/// <summary><c>]</c></summary>
	CloseBracket,

	/// <summary><c>.</c></summary>
	Dot,

	/// <summary><c>,</c></summary>
	Comma,

	/// <summary><c>:</c></summary>
	Colon,

	/// <summary><c>?</c></summary>
	Question,

	/// <summary><c>+</c></summary>
	Plus,

	/// <summary><c>-</c></summary>
	Minus,

	/// <summary><c>*</c></summary>
	Star,

	/// <summary><c>/</c></summary>
	Slash,

	/// <summary><c>%</c></summary>
	Percent,

	/// <summary><c>**</c></summary>
	StarStar,

	/// <summary><c>||</c></summary>
	BarBar,

	/// <summary><c>=</c></summary>
	Equals,

	/// <summary><c>==</c>: not a Reqq operator. Lexed so the parser can suggest <c>=</c>.</summary>
	EqualsEquals,

	/// <summary><c>&lt;&gt;</c></summary>
	LessGreater,

	/// <summary><c>&lt;</c></summary>
	Less,

	/// <summary><c>&gt;</c></summary>
	Greater,

	/// <summary><c>&lt;=</c></summary>
	LessEquals,

	/// <summary><c>&gt;=</c></summary>
	GreaterEquals,

	/// <summary><c>+=</c></summary>
	PlusEquals,

	/// <summary><c>-=</c></summary>
	MinusEquals,

	/// <summary><c>*=</c></summary>
	StarEquals,

	/// <summary><c>/=</c></summary>
	SlashEquals,

	/// <summary><c>%=</c></summary>
	PercentEquals,

	/// <summary><c>**=</c></summary>
	StarStarEquals,

	/// <summary><c>||=</c></summary>
	BarBarEquals,

	/// <summary>Something that is not a token; a diagnostic says what.</summary>
	Bad,
}

/// <summary>What surrounds a token, and how it is written.</summary>
[Flags]
public enum TokenFlags : byte
{
	/// <summary>No flags.</summary>
	None = 0,

	/// <summary>Whitespace, a newline or a comment comes right before the token. Blank concatenation and the call rule (<c>f(x)</c> vs <c>f (x)</c>) depend on it.</summary>
	PrecededByBlank = 1,

	/// <summary>The first token on its line.</summary>
	FirstOnLine = 2,

	/// <summary>An identifier that spells a keyword in the wrong case, such as <c>SAY</c>. <see cref="Token.Keyword"/> says which.</summary>
	KeywordCaseMismatch = 4,

	/// <summary>A doc comment (<c>///</c> or <c>---</c>) comes before the token; <see cref="LexResult.DocComments"/> has it.</summary>
	PrecededByDocComment = 8,

	/// <summary>A verbatim string: <c>@"…"</c> or <c>$@"…"</c>.</summary>
	Verbatim = 16,

	/// <summary>A raw string: <c>"""…"""</c> or <c>$"""…"""</c>.</summary>
	Raw = 32,

	/// <summary>A diagnostic was reported inside the token.</summary>
	HasError = 64,
}
