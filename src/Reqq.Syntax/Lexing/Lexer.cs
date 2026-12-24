using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Lexing;

/// <summary>Turns source text into tokens.</summary>
/// <remarks>
/// One pass over UTF-8 bytes, without decoding anything but non-ASCII identifiers. The lexer never
/// fails: what it cannot read becomes a <see cref="TokenKind.Bad"/> token or a flagged one, with a
/// diagnostic, and lexing goes on. Whitespace and comments are not tokens; the gaps between tokens
/// are, and the flags on the token after a gap say what was in it.
/// </remarks>
public static class Lexer
{
	/// <summary>How deeply interpolated strings may nest: <c>$"{ $"{ … }" }"</c> is two.</summary>
	public const int MaxInterpolationDepth = 16;

	static readonly SearchValues<byte> identifierPart = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_"u8);
	static readonly SearchValues<byte> decimalDigits = SearchValues.Create("0123456789"u8);
	static readonly SearchValues<byte> hexDigits = SearchValues.Create("0123456789ABCDEFabcdef"u8);
	static readonly SearchValues<byte> binaryDigits = SearchValues.Create("01"u8);
	static readonly SearchValues<byte> newlines = SearchValues.Create("\r\n"u8);
	static readonly SearchValues<byte> commentStops = SearchValues.Create("*/"u8);
	static readonly SearchValues<byte> charStops = SearchValues.Create("'\r\n"u8);
	static readonly SearchValues<byte> formatStops = SearchValues.Create("}\r\n"u8);
	static readonly SearchValues<byte> regularStringStops = SearchValues.Create("\"\\\r\n"u8);
	static readonly SearchValues<byte> rawStringStops = SearchValues.Create("\"\r\n"u8);
	static readonly SearchValues<byte> regularTextStops = SearchValues.Create("\"\\{}\r\n"u8);
	static readonly SearchValues<byte> verbatimTextStops = SearchValues.Create("\"{}"u8);
	static readonly SearchValues<byte> rawTextStops = SearchValues.Create("\"{}\r\n"u8);

	/// <summary>
	/// Whether <paramref name="text"/> is one name as the lexer reads one: a letter, <c>_</c> or letter
	/// number, then any of those, digits, combining marks, connectors and format characters. For a host
	/// that gives a name a script is to write, such as an <c>address</c> environment's. Keywords count,
	/// as they are not reserved.
	/// </summary>
	public static bool IsName(ReadOnlySpan<char> text)
	{
		var first = true;
		foreach (var rune in text.EnumerateRunes())
		{
			// A lone surrogate comes through as U+FFFD, which is neither, so it is refused as the lexer refuses it.
			if (!(first ? Scanner.IsIdentifierStart(rune) : Scanner.IsIdentifierPart(rune)))
				return false;
			first = false;
		}

		return !first;
	}

	/// <summary>Lexes a whole source text.</summary>
	public static LexResult Lex(SourceText source)
	{
		ArgumentNullException.ThrowIfNull(source);
		var scanner = new Scanner(source);
		scanner.Run();
		return scanner.ToResult();
	}

	enum StringKind : byte { Regular, Verbatim, Raw }

	/// <summary>An interpolated string the lexer is inside of.</summary>
	struct Frame
	{
		/// <summary>Where its prefix starts, for the unterminated-string diagnostic.</summary>
		public int Start;

		/// <summary>Where its text starts, just past the opening quotes.</summary>
		public int ContentStart;

		public StringKind Kind;

		/// <summary>The number of <c>$</c>: how many braces open and close a hole in a raw string.</summary>
		public int Dollars;

		/// <summary>The number of quotes that close it.</summary>
		public int Quotes;

		/// <summary>Parentheses and brackets open in the current hole; a <c>:</c> starts a format only outside them.</summary>
		public int HoleDepth;

		/// <summary>Whether the lexer is in a hole (code) rather than in the text.</summary>
		public bool InHole;

		/// <summary>A raw string whose opening quotes end their line.</summary>
		public bool MultiLine;
	}

	[InlineArray(MaxInterpolationDepth)]
	struct Frames
	{
#pragma warning disable IDE0044, IDE0051, CS0169 // The element of an inline array is only reached through the indexer.
		Frame element;
#pragma warning restore IDE0044, IDE0051, CS0169
	}

	ref struct Scanner
	{
		readonly SourceText source;
		readonly ReadOnlySpan<byte> text;
		readonly List<Diagnostic> diagnostics;
		readonly List<TextSpan> docComments;
		Token[] tokens;
		int count;
		int position;

		/// <summary>The flags the next token gets from the gap before it.</summary>
		TokenFlags pending;

		/// <summary>Diagnostics past this index were reported inside the token being scanned.</summary>
		int diagnosticsMark;

		/// <summary>Brackets open outside interpolation holes: a newline ends no clause while one is open.</summary>
		int bracketDepth;

		Frames frames;
		int frameCount;
		bool incomplete;

		public Scanner(SourceText source)
		{
			this.source = source;
			text = source.Utf8.Span;
			// Real code runs around five bytes per token, whitespace included.
			tokens = new Token[Math.Max(16, text.Length / 4)];
			diagnostics = [];
			docComments = [];
		}

		public readonly LexResult ToResult() => new(source, tokens, count, diagnostics, docComments, incomplete);

		public void Run()
		{
			if (text is [0xEF, 0xBB, 0xBF, ..])
				position = 3;
			if (text[position..] is [(byte)'#', (byte)'!', ..])
				SkipToEndOfLine();

			pending = TokenFlags.FirstOnLine;
			while (true)
			{
				if (frameCount > 0 && !frames[frameCount - 1].InHole)
				{
					if (!ScanInterpolatedText())
						break;
					continue;
				}

				SkipTrivia();
				if (position >= text.Length)
					break;

				diagnosticsMark = diagnostics.Count;
				ScanToken();
			}

			if (frameCount > 0)
			{
				Report(DiagnosticCode.UnterminatedString, frames[0].Start, frames[0].ContentStart);
				// A regular string cannot go on to the next line; everything else can.
				for (var i = 0; i < frameCount; i++)
					incomplete |= frames[i].Kind != StringKind.Regular || frames[i].InHole;
			}

			incomplete |= bracketDepth > 0;

			diagnosticsMark = diagnostics.Count;
			AddClauseEnd(text.Length, text.Length);
			Add(TokenKind.EndOfFile, text.Length);
		}

		// ---- Tokens ----

		void ScanToken()
		{
			var start = position;
			var b = text[position];
			switch (b)
			{
				case (byte)'"':
					ScanString(start);
					return;
				case (byte)'\'':
					ScanChar(start);
					return;
				case (byte)'@':
					if (Peek(1) == '"')
					{
						ScanVerbatimString(start);
						return;
					}
					if (Peek(1) == '$')
					{
						ScanInterpolatedStart(start);
						return;
					}
					break;
				case (byte)'$':
					ScanInterpolatedStart(start);
					return;
				case >= (byte)'0' and <= (byte)'9':
					ScanNumber(start);
					return;
				case (byte)'.':
					if (IsDecimalDigit(Peek(1)))
						ScanNumber(start);
					else
					{
						if ((pending & TokenFlags.FirstOnLine) != 0 && bracketDepth == 0 && frameCount == 0 && Peek(1) != '.')
							TakeBackLineEnd();
						Emit(TokenKind.Dot, 1);
					}
					return;
				case (byte)'(':
					Open(TokenKind.OpenParen);
					return;
				case (byte)'[':
					Open(TokenKind.OpenBracket);
					return;
				case (byte)')':
					Close(TokenKind.CloseParen);
					return;
				case (byte)']':
					Close(TokenKind.CloseBracket);
					return;
				case (byte)',':
					Emit(TokenKind.Comma, 1);
					return;
				case (byte)'?':
					Emit(TokenKind.Question, 1);
					return;
				case (byte)':':
					if (frameCount > 0 && frames[frameCount - 1].HoleDepth == 0)
						ScanFormat(start);
					else
						Emit(TokenKind.Colon, 1);
					return;
				case (byte)'}':
					if (frameCount > 0 && ScanHoleEnd())
						return;
					break;
				case (byte)';':
					position++;
					AddClauseEnd(start, position);
					pending &= TokenFlags.PrecededByDocComment;
					return;
				case (byte)'#':
					if ((pending & TokenFlags.FirstOnLine) != 0 && bracketDepth == 0 && frameCount == 0)
					{
						SkipToEndOfLine();
						Add(TokenKind.Directive, start);
						return;
					}
					break;
				case (byte)'+':
					EmitOrEquals(TokenKind.Plus, TokenKind.PlusEquals);
					return;
				case (byte)'-':
					EmitOrEquals(TokenKind.Minus, TokenKind.MinusEquals);
					return;
				case (byte)'*':
					if (Peek(1) == '*')
						EmitOrEquals(TokenKind.StarStar, TokenKind.StarStarEquals, 2);
					else
						EmitOrEquals(TokenKind.Star, TokenKind.StarEquals);
					return;
				case (byte)'/':
					EmitOrEquals(TokenKind.Slash, TokenKind.SlashEquals);
					return;
				case (byte)'%':
					EmitOrEquals(TokenKind.Percent, TokenKind.PercentEquals);
					return;
				case (byte)'|':
					if (Peek(1) == '|')
					{
						EmitOrEquals(TokenKind.BarBar, TokenKind.BarBarEquals, 2);
						return;
					}
					break;
				case (byte)'=':
					if (Peek(1) == '=')
						Emit(TokenKind.EqualsEquals, 2);
					else
						Emit(TokenKind.Equals, 1);
					return;
				case (byte)'<':
					if (Peek(1) == '>')
						Emit(TokenKind.LessGreater, 2);
					else
						EmitOrEquals(TokenKind.Less, TokenKind.LessEquals);
					return;
				case (byte)'>':
					EmitOrEquals(TokenKind.Greater, TokenKind.GreaterEquals);
					return;
				default:
					if (IsIdentifierStartAt(position))
					{
						ScanIdentifier(start);
						return;
					}
					break;
			}

			Unexpected(start);
		}

		void Emit(TokenKind kind, int length)
		{
			var start = position;
			position += length;
			Add(kind, start);
		}

		void EmitOrEquals(TokenKind plain, TokenKind withEquals, int length = 1)
		{
			if (Peek(length) == '=')
				Emit(withEquals, length + 1);
			else
				Emit(plain, length);
		}

		void Open(TokenKind kind)
		{
			if (frameCount > 0)
				frames[frameCount - 1].HoleDepth++;
			else
				bracketDepth++;
			Emit(kind, 1);
		}

		void Close(TokenKind kind)
		{
			// An unmatched closer stays at depth zero; the parser reports it.
			if (frameCount > 0)
			{
				ref var frame = ref frames[frameCount - 1];
				if (frame.HoleDepth > 0)
					frame.HoleDepth--;
			}
			else if (bracketDepth > 0)
			{
				bracketDepth--;
			}

			Emit(kind, 1);
		}

		void Unexpected(int start)
		{
			// Consume the prefix of a string that never came ($, $$, @$) as one token.
			if (position == start)
				position += ScalarLength(position);
			Report(DiagnosticCode.UnexpectedCharacter, start, position);
			Add(TokenKind.Bad, start);
		}

		// ---- Trivia ----

		void SkipTrivia()
		{
			while (position < text.Length)
			{
				switch (text[position])
				{
					case (byte)' ' or (byte)'\t' or (byte)'\f' or (byte)'\v':
						position++;
						pending |= TokenFlags.PrecededByBlank;
						continue;
					case (byte)'\r' or (byte)'\n':
						NewLine();
						continue;
					case (byte)'-' when Peek(1) == '-':
					case (byte)'/' when Peek(1) == '/':
						LineComment();
						continue;
					case (byte)'/' when Peek(1) == '*':
						BlockComment();
						continue;
					case >= 0x80:
						if (DecodeRune(position, out var rune, out var length) && Rune.IsWhiteSpace(rune))
						{
							position += length;
							pending |= TokenFlags.PrecededByBlank;
							continue;
						}
						return;
					default:
						return;
				}
			}
		}

		void NewLine()
		{
			var start = position;
			position += text[position] == '\r' && Peek(1) == '\n' ? 2 : 1;
			if (bracketDepth == 0 && frameCount == 0)
				AddClauseEnd(start, position);
			pending = (pending & TokenFlags.PrecededByDocComment) | TokenFlags.PrecededByBlank | TokenFlags.FirstOnLine;
		}

		void LineComment()
		{
			var start = position;
			var marker = text[position];
			// Exactly three: ////// and ------ are ordinary comments, often used as rules.
			var isDoc = Peek(2) == marker && Peek(3) != marker;
			SkipToEndOfLine();
			pending |= TokenFlags.PrecededByBlank;
			if (isDoc)
			{
				docComments.Add(TextSpan.FromBounds(start, position));
				pending |= TokenFlags.PrecededByDocComment;
			}
		}

		/// <summary>
		/// A <c>/* … */</c> comment; they nest. As in Rexx, a newline inside one ends no clause.
		/// </summary>
		void BlockComment()
		{
			var start = position;
			position += 2;
			var depth = 1;
			while (true)
			{
				var n = text[position..].IndexOfAny(commentStops);
				if (n < 0)
					break;

				position += n;
				if (text[position] == '*' && Peek(1) == '/')
				{
					position += 2;
					if (--depth == 0)
					{
						pending |= TokenFlags.PrecededByBlank;
						return;
					}
				}
				else if (text[position] == '/' && Peek(1) == '*')
				{
					position += 2;
					depth++;
				}
				else
				{
					position++;
				}
			}

			position = text.Length;
			Report(DiagnosticCode.UnterminatedComment, start, start + 2);
			incomplete = true;
			pending |= TokenFlags.PrecededByBlank;
		}

		void SkipToEndOfLine()
		{
			var n = text[position..].IndexOfAny(newlines);
			position = n < 0 ? text.Length : position + n;
		}

		// ---- Identifiers ----

		void ScanIdentifier(int start)
		{
			ScanIdentifierRest();
			var name = text[start..position];
			var flags = TokenFlags.None;
			var keyword = Keywords.Find(name);
			if (keyword == Keyword.None)
			{
				keyword = Keywords.FindIgnoringCase(name);
				if (keyword != Keyword.None)
					flags = TokenFlags.KeywordCaseMismatch;
			}

			Add(TokenKind.Identifier, start, flags, keyword);
		}

		/// <summary>Moves past identifier characters: ASCII by a vectorized search, the rest one scalar at a time.</summary>
		void ScanIdentifierRest()
		{
			while (true)
			{
				var n = text[position..].IndexOfAnyExcept(identifierPart);
				if (n < 0)
				{
					position = text.Length;
					return;
				}

				position += n;
				if (text[position] < 0x80 || !DecodeRune(position, out var rune, out var length) || !IsIdentifierPart(rune))
					return;
				position += length;
			}
		}

		readonly bool IsIdentifierStartAt(int at)
		{
			if (at >= text.Length)
				return false;
			var b = text[at];
			if (b < 0x80)
				return (uint)((b | 0x20) - 'a') <= 'z' - 'a' || b == '_';
			return DecodeRune(at, out var rune, out _) && IsIdentifierStart(rune);
		}

		internal static bool IsIdentifierStart(Rune rune) =>
			Rune.IsLetter(rune) || rune.Value == '_' || Rune.GetUnicodeCategory(rune) == UnicodeCategory.LetterNumber;

		internal static bool IsIdentifierPart(Rune rune) =>
			IsIdentifierStart(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.DecimalDigitNumber
				or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
				or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.Format;

		// ---- Numbers ----

		void ScanNumber(int start)
		{
			var valid = true;
			var isReal = false;
			var isRadix = false;
			if (text[position] == '0' && (Peek(1) | 0x20) is (byte)'x' or (byte)'b')
			{
				isRadix = true;
				var digits = (Peek(1) | 0x20) == 'x' ? hexDigits : binaryDigits;
				position += 2;
				valid = ScanDigits(digits);
			}
			else
			{
				if (text[position] != '.')
					valid = ScanDigits(decimalDigits);
				if (Peek() == '.' && IsDecimalDigit(Peek(1)))
				{
					position++;
					valid &= ScanDigits(decimalDigits);
					isReal = true;
				}

				if ((Peek() | 0x20) == 'e')
				{
					var save = position;
					position++;
					if (Peek() is (byte)'+' or (byte)'-')
						position++;
					if (IsDecimalDigit(Peek()))
					{
						valid &= ScanDigits(decimalDigits);
						isReal = true;
					}
					else
					{
						// Not an exponent: 1e is a 1 with a bad suffix.
						position = save;
					}
				}
			}

			var suffixStart = position;
			if (position < text.Length && (IsIdentifierStartAt(position) || IsDecimalDigit(text[position])))
				ScanIdentifierRest();
			if (position > suffixStart)
				valid &= IsValidNumberSuffix(text[suffixStart..position], isReal, isRadix);

			if (!valid)
				Report(DiagnosticCode.InvalidNumericLiteral, start, position);
			Add(TokenKind.Number, start);
		}

		/// <summary>Digits with <c>_</c> between them: at least one digit, and no <c>_</c> at the end.</summary>
		bool ScanDigits(SearchValues<byte> digits)
		{
			var any = false;
			var trailingUnderscore = false;
			while (position < text.Length)
			{
				var c = text[position];
				if (digits.Contains(c))
				{
					any = true;
					trailingUnderscore = false;
				}
				else if (c == '_')
				{
					trailingUnderscore = true;
				}
				else
				{
					break;
				}

				position++;
			}

			return any && !trailingUnderscore;
		}

		/// <summary>C#'s suffixes: <c>u l ul lu</c> on integers, <c>f d m</c> on decimal numbers, in either case.</summary>
		static bool IsValidNumberSuffix(ReadOnlySpan<byte> suffix, bool isReal, bool isRadix)
		{
			if (suffix.Length == 1)
			{
				var c = suffix[0] | 0x20;
				if (c is 'u' or 'l')
					return !isReal;
				return c is 'f' or 'd' or 'm' && !isRadix;
			}

			if (suffix.Length == 2)
			{
				var a = suffix[0] | 0x20;
				var b = suffix[1] | 0x20;
				return !isReal && ((a == 'u' && b == 'l') || (a == 'l' && b == 'u'));
			}

			return false;
		}

		// ---- Strings ----

		/// <summary><c>"…"</c>, <c>""</c> or <c>"""…"""</c>, with a suffix.</summary>
		void ScanString(int start)
		{
			var quotes = RunLength((byte)'"');
			var flags = TokenFlags.None;
			bool terminated;
			if (quotes == 1)
			{
				position++;
				var reported = diagnostics.Count;
				terminated = ScanRegularBody(start);
				// '$"a {x b"': no string starts here. The quote ends the one around the hole, which has no '}'.
				if (!terminated && frameCount > 0 && frames[frameCount - 1].Kind == StringKind.Regular)
				{
					diagnostics.RemoveRange(reported, diagnostics.Count - reported);
					diagnostics.Add(new Diagnostic(DiagnosticCode.Expected, new(start, 1), "'}'"));
					position = start;
					Add(TokenKind.InterpolationEnd, start);
					position++;
					Add(TokenKind.InterpolatedStringEnd, start);
					frameCount--;
					return;
				}
			}
			else if (quotes == 2)
			{
				position += 2;
				terminated = true;
			}
			else
			{
				flags = TokenFlags.Raw;
				terminated = ScanRawBody(start, quotes);
			}

			var kind = terminated ? ScanStringSuffix(start, quotes == 1 ? start + 1 : start + 2, flags) : TokenKind.String;
			Add(kind, start, flags);
		}

		void ScanVerbatimString(int start)
		{
			position += 2;
			var terminated = false;
			while (true)
			{
				var n = text[position..].IndexOf((byte)'"');
				if (n < 0)
				{
					position = text.Length;
					Report(DiagnosticCode.UnterminatedString, start, start + 2);
					incomplete = true;
					break;
				}

				position += n + 1;
				if (Peek() != '"')
				{
					terminated = true;
					break;
				}

				position++;
			}

			var kind = terminated ? ScanStringSuffix(start, 0, TokenFlags.Verbatim) : TokenKind.String;
			Add(kind, start, TokenFlags.Verbatim);
		}

		/// <summary>The body of a regular string, with C# escapes; it ends at its quote or, unterminated, at the end of the line.</summary>
		bool ScanRegularBody(int start)
		{
			while (true)
			{
				var n = text[position..].IndexOfAny(regularStringStops);
				if (n < 0)
				{
					position = text.Length;
					break;
				}

				position += n;
				var c = text[position];
				if (c == '"')
				{
					position++;
					return true;
				}

				if (c != '\\')
					break;
				ScanEscape(out _);
			}

			Report(DiagnosticCode.UnterminatedString, start, position);
			return false;
		}

		bool ScanRawBody(int start, int quotes)
		{
			position += quotes;
			var multiLine = RestOfLineIsBlank();
			while (true)
			{
				var n = text[position..].IndexOfAny(rawStringStops);
				if (n < 0)
				{
					position = text.Length;
					Report(DiagnosticCode.UnterminatedString, start, start + quotes);
					incomplete = true;
					return false;
				}

				position += n;
				if (text[position] != '"')
				{
					if (!multiLine)
					{
						Report(DiagnosticCode.RawStringMustStartOnNewLine, start, start + quotes);
						multiLine = true;
					}

					position++;
					continue;
				}

				var run = RunLength((byte)'"');
				if (run < quotes)
				{
					position += run;
					continue;
				}

				var closeStart = position;
				CloseRaw(quotes, run, multiLine);
				if (multiLine && OnlyBlanksBefore(closeStart))
					CheckRawLines(start + quotes, closeStart, hole: false, RawIndentation(closeStart));
				return true;
			}
		}

		/// <summary>Moves past the closing quotes of a raw string, checking them.</summary>
		void CloseRaw(int quotes, int run, bool multiLine)
		{
			var closeStart = position;
			position += run;
			if (run > quotes)
				Report(DiagnosticCode.TooManyQuotesInRawString, closeStart + quotes, position);
			if (multiLine && !OnlyBlanksBefore(closeStart))
				Report(DiagnosticCode.RawStringClosingNotOnOwnLine, closeStart, position);
		}

		/// <summary>The blanks before the closing quotes at <paramref name="closeStart"/>, which every line of the raw string starts with.</summary>
		readonly ReadOnlySpan<byte> RawIndentation(int closeStart)
		{
			var i = closeStart;
			while (i > 0 && text[i - 1] is (byte)' ' or (byte)'\t')
				i--;
			return text[i..closeStart];
		}

		/// <summary>
		/// C#'s CS8999: a line of a multi-line raw string that does not start with the blanks before its closing quotes, which are
		/// taken off every line. Reports the first such line that starts in <paramref name="from"/> to <paramref name="to"/>, one
		/// text of the string. A line of blanks is an empty line, unless a hole follows them (<paramref name="hole"/>).
		/// </summary>
		bool CheckRawLines(int from, int to, bool hole, ReadOnlySpan<byte> indentation)
		{
			while (true)
			{
				var n = text[from..to].IndexOfAny((byte)'\r', (byte)'\n');
				if (n < 0)
					return true;
				from += n + (text[from + n] == '\r' && from + n + 1 < to && text[from + n + 1] == '\n' ? 2 : 1);
				var line = text[from..to];
				if (line.StartsWith(indentation))
					continue;
				var blanks = line.IndexOfAnyExcept((byte)' ', (byte)'\t');
				if (blanks < 0 ? !hole : line[blanks] is (byte)'\r' or (byte)'\n')
					continue;
				if (blanks < 0)
					blanks = line.Length;
				Report(DiagnosticCode.RawStringLineIndent, from, from + Math.Max(blanks, 1));
				return false;
			}
		}

		/// <summary><see cref="CheckRawLines"/> for the texts of the interpolated raw string that closes at <paramref name="closeStart"/>, whose tokens are the last ones.</summary>
		void CheckInterpolatedRawLines(int closeStart)
		{
			var indentation = RawIndentation(closeStart);
			if (indentation.IsEmpty)
				return;
			var first = count;
			for (var depth = 1; depth > 0;)
				depth += tokens[--first].Kind switch
				{
					TokenKind.InterpolatedStringEnd => 1,
					TokenKind.InterpolatedStringStart => -1,
					_ => 0,
				};

			var inside = 0; // strings in the holes, whose texts are their own
			for (var i = first + 1; i < count; i++)
			{
				var token = tokens[i];
				if (token.Kind == TokenKind.InterpolatedStringStart)
					inside++;
				else if (token.Kind == TokenKind.InterpolatedStringEnd)
					inside--;
				else if (token.Kind == TokenKind.InterpolatedStringText && inside == 0 && !CheckRawLines(token.Start, token.End, i < count - 1, indentation))
					return;
			}
		}

		/// <summary>
		/// Letters glued to a closing quote: <c>u8</c> on any string, <c>x</c> and <c>b</c> on a
		/// regular one. A blank in between would make the name a concatenation instead.
		/// </summary>
		TokenKind ScanStringSuffix(int start, int contentStart, TokenFlags flags)
		{
			if (!IsIdentifierStartAt(position))
				return TokenKind.String;

			var contentEnd = position - 1;
			var suffixStart = position;
			ScanIdentifierRest();
			var suffix = text[suffixStart..position];
			if (suffix is [(byte)'u' or (byte)'U', (byte)'8'])
				return TokenKind.Utf8String;

			if (flags == TokenFlags.None)
			{
				var content = contentStart <= contentEnd ? text[contentStart..contentEnd] : default;
				if (suffix is [(byte)'x'])
				{
					if (!IsValidGroups(content, hexDigits, 2))
						Report(DiagnosticCode.InvalidHexString, start, position);
					return TokenKind.HexString;
				}

				if (suffix is [(byte)'b'])
				{
					if (!IsValidGroups(content, binaryDigits, 4))
						Report(DiagnosticCode.InvalidBinaryString, start, position);
					return TokenKind.BinaryString;
				}
			}

			Report(DiagnosticCode.InvalidStringSuffix, suffixStart, position);
			return TokenKind.String;
		}

		/// <summary>
		/// Rexx's hex and binary strings: digits in groups separated by blanks, with no blank at
		/// either end. Every group but the first is whole bytes (hex) or nibbles (binary); the first
		/// may be short, and is padded on the left.
		/// </summary>
		static bool IsValidGroups(ReadOnlySpan<byte> content, SearchValues<byte> digits, int groupMultiple)
		{
			if (content.IsEmpty)
				return true;

			var first = true;
			var i = 0;
			while (true)
			{
				var groupStart = i;
				while (i < content.Length && digits.Contains(content[i]))
					i++;
				var length = i - groupStart;
				if (length == 0 || (!first && length % groupMultiple != 0))
					return false;

				first = false;
				if (i == content.Length)
					return true;
				if (content[i] is not ((byte)' ' or (byte)'\t'))
					return false;
				while (i < content.Length && content[i] is (byte)' ' or (byte)'\t')
					i++;
				if (i == content.Length)
					return false;
			}
		}

		/// <summary>A C# escape: <c>\' \" \\ \0 \a \b \e \f \n \r \t \v</c>, <c>\xH…</c>, <c>\uHHHH</c>, <c>\UHHHHHHHH</c>.</summary>
		/// <param name="utf16Length">How many UTF-16 code units the escape stands for; 2 for a <c>\U</c> above U+FFFF.</param>
		bool ScanEscape(out int utf16Length)
		{
			var start = position;
			position++;
			utf16Length = 1;
			switch (Peek())
			{
				case (byte)'\'' or (byte)'"' or (byte)'\\' or (byte)'0' or (byte)'a' or (byte)'b' or (byte)'e'
					or (byte)'f' or (byte)'n' or (byte)'r' or (byte)'t' or (byte)'v':
					position++;
					return true;
				case (byte)'x':
				{
					var n = CountHexDigits(position + 1, 4);
					if (n > 0)
					{
						position += 1 + n;
						return true;
					}

					break;
				}
				case (byte)'u':
					if (CountHexDigits(position + 1, 4) == 4)
					{
						position += 5;
						return true;
					}

					break;
				case (byte)'U':
					if (CountHexDigits(position + 1, 8) == 8)
					{
						var value = 0u;
						foreach (var digit in text.Slice(position + 1, 8))
							value = (value << 4) | (uint)HexValue(digit);
						position += 9;
						if (value <= 0x10FFFF)
						{
							utf16Length = value > 0xFFFF ? 2 : 1;
							return true;
						}

						Report(DiagnosticCode.InvalidEscapeSequence, start, position);
						return false;
					}

					break;
			}

			// The backslash and the character after it, unless that ends the line.
			if (position < text.Length && text[position] is not ((byte)'\r' or (byte)'\n'))
				position += ScalarLength(position);
			Report(DiagnosticCode.InvalidEscapeSequence, start, position);
			return false;
		}

		readonly int CountHexDigits(int at, int max)
		{
			var n = 0;
			while (n < max && at + n < text.Length && hexDigits.Contains(text[at + n]))
				n++;
			return n;
		}

		static int HexValue(byte digit) => digit <= '9' ? digit - '0' : (digit | 0x20) - 'a' + 10;

		/// <summary><c>'a'</c>: one character, or one escape. A UTF-16 <c>char</c>, so not a character above U+FFFF.</summary>
		void ScanChar(int start)
		{
			position++;
			var c = Peek();
			if (position >= text.Length || c is (byte)'\r' or (byte)'\n')
			{
				Report(DiagnosticCode.UnterminatedCharLiteral, start, position);
				Add(TokenKind.Char, start);
				return;
			}

			if (c == '\'')
			{
				position++;
				Report(DiagnosticCode.EmptyCharLiteral, start, position);
				Add(TokenKind.Char, start);
				return;
			}

			int units;
			if (c == '\\')
			{
				ScanEscape(out units);
			}
			else
			{
				units = DecodeRune(position, out var rune, out _) ? rune.Utf16SequenceLength : 1;
				position += ScalarLength(position);
			}

			if (Peek() == '\'')
			{
				position++;
				if (units > 1)
					Report(DiagnosticCode.TooManyCharactersInCharLiteral, start, position);
			}
			else
			{
				// 'hello': take it up to its quote, so a Rexx habit gets one clear error.
				var n = text[position..].IndexOfAny(charStops);
				if (n >= 0 && text[position + n] == '\'')
				{
					position += n + 1;
					Report(DiagnosticCode.TooManyCharactersInCharLiteral, start, position);
				}
				else
				{
					Report(DiagnosticCode.UnterminatedCharLiteral, start, position);
				}
			}

			Add(TokenKind.Char, start);
		}

		// ---- Interpolated strings ----

		/// <summary><c>$"</c>, <c>$@"</c>, <c>@$"</c>, <c>$"""</c> or <c>$$"""</c>: pushes a frame and emits the start token.</summary>
		void ScanInterpolatedStart(int start)
		{
			var verbatim = false;
			if (text[position] == '@')
			{
				verbatim = true;
				position++;
			}

			var dollars = RunLength((byte)'$');
			position += dollars;
			if (!verbatim && Peek() == '@')
			{
				verbatim = true;
				position++;
			}

			if (Peek() != '"')
			{
				Unexpected(start);
				return;
			}

			if (frameCount == MaxInterpolationDepth)
			{
				SkipToEndOfLine();
				Report(DiagnosticCode.InterpolationNestedTooDeeply, start, position);
				Add(TokenKind.Bad, start);
				return;
			}

			var quotes = verbatim ? 1 : RunLength((byte)'"');
			var kind = verbatim ? StringKind.Verbatim : quotes >= 3 ? StringKind.Raw : StringKind.Regular;
			if (kind != StringKind.Raw)
				quotes = 1;
			if (dollars > 1 && kind != StringKind.Raw)
				Report(DiagnosticCode.InvalidInterpolatedStringPrefix, start, position);

			position += quotes;
			frames[frameCount++] = new Frame
			{
				Start = start,
				ContentStart = position,
				Kind = kind,
				Dollars = dollars,
				Quotes = quotes,
				MultiLine = kind == StringKind.Raw && RestOfLineIsBlank(),
			};
			Add(TokenKind.InterpolatedStringStart, start, FlagsOf(kind));
		}

		static TokenFlags FlagsOf(StringKind kind) => kind switch
		{
			StringKind.Verbatim => TokenFlags.Verbatim,
			StringKind.Raw => TokenFlags.Raw,
			_ => TokenFlags.None,
		};

		/// <summary>
		/// The text of the innermost interpolated string, up to a hole or its end. Returns
		/// <see langword="false"/> at the end of the source.
		/// </summary>
		bool ScanInterpolatedText()
		{
			ref var frame = ref frames[frameCount - 1];
			diagnosticsMark = diagnostics.Count;
			var start = position;
			var stops = frame.Kind switch
			{
				StringKind.Regular => regularTextStops,
				StringKind.Verbatim => verbatimTextStops,
				_ => rawTextStops,
			};

			while (true)
			{
				var n = text[position..].IndexOfAny(stops);
				if (n < 0)
				{
					position = text.Length;
					AddText(start);
					return false;
				}

				position += n;
				switch (text[position])
				{
					case (byte)'\\':
						ScanEscape(out _);
						continue;

					case (byte)'\r' or (byte)'\n':
						if (frame.Kind == StringKind.Regular)
						{
							// Unterminated: close it here, with an empty end token carrying the error.
							AddText(start);
							Report(DiagnosticCode.UnterminatedString, frame.Start, position);
							Add(TokenKind.InterpolatedStringEnd, position);
							frameCount--;
							return true;
						}

						if (!frame.MultiLine)
						{
							Report(DiagnosticCode.RawStringMustStartOnNewLine, frame.Start, frame.ContentStart);
							frame.MultiLine = true;
						}

						position++;
						continue;

					case (byte)'"':
					{
						if (frame.Kind == StringKind.Verbatim && Peek(1) == '"')
						{
							position += 2;
							continue;
						}

						var run = frame.Kind == StringKind.Raw ? RunLength((byte)'"') : 1;
						if (run < frame.Quotes)
						{
							position += run;
							continue;
						}

						AddText(start);
						var closeStart = position;
						CloseRaw(frame.Quotes, run, frame.MultiLine);
						if (frame.MultiLine && OnlyBlanksBefore(closeStart))
							CheckInterpolatedRawLines(closeStart);
						// 'u8' is part of the closing token (Literals.IsUtf8); other letters there are a name that touches the string.
						var closed = position;
						if (IsIdentifierStartAt(closed))
						{
							ScanIdentifierRest();
							if (text[closed..position] is not [(byte)'u' or (byte)'U', (byte)'8'])
								position = closed;
						}
						Add(TokenKind.InterpolatedStringEnd, closeStart, FlagsOf(frame.Kind));
						frameCount--;
						return true;
					}

					case (byte)'{':
					{
						var run = RunLength((byte)'{');
						int need;
						if (frame.Kind != StringKind.Raw)
						{
							need = 1;
							if (run >= 2)
							{
								position += 2; // {{ is a brace
								continue;
							}
						}
						else
						{
							// d dollars: fewer than d braces are text, d to 2d-1 are text then a hole.
							need = frame.Dollars;
							if (run < need)
							{
								position += run;
								continue;
							}

							if (run >= 2 * need)
							{
								Report(DiagnosticCode.TooManyBracesInRawString, position, position + run);
								position += run;
								continue;
							}

							position += run - need;
						}

						AddText(start);
						Emit(TokenKind.InterpolationStart, need);
						frame.InHole = true;
						frame.HoleDepth = 0;
						return true;
					}

					case (byte)'}':
					{
						var run = RunLength((byte)'}');
						if (frame.Kind != StringKind.Raw)
						{
							if (run >= 2)
							{
								position += 2; // }} is a brace
								continue;
							}

							Report(DiagnosticCode.UnescapedCloseBrace, position, position + 1);
							position++;
							continue;
						}

						if (run >= frame.Dollars)
							Report(frame.Dollars == 1 ? DiagnosticCode.UnescapedCloseBrace : DiagnosticCode.TooManyBracesInRawString, position, position + run);
						position += run;
						continue;
					}
				}
			}
		}

		void AddText(int start)
		{
			if (position > start)
				Add(TokenKind.InterpolatedStringText, start);
		}

		/// <summary>
		/// A <c>}</c> in a hole closes it, whatever brackets are still open: nothing else in Reqq
		/// uses braces, so it can only mean the end, and the parser reports the bracket.
		/// </summary>
		bool ScanHoleEnd()
		{
			ref var frame = ref frames[frameCount - 1];
			var need = frame.Kind == StringKind.Raw ? frame.Dollars : 1;
			if (RunLength((byte)'}') < need)
				return false;

			Emit(TokenKind.InterpolationEnd, need);
			frame.InHole = false;
			frame.HoleDepth = 0;
			return true;
		}

		/// <summary>A hole's format, <c>:N2</c>, up to the closing brace.</summary>
		void ScanFormat(int start)
		{
			position++;
			var n = text[position..].IndexOfAny(formatStops);
			position = n < 0 ? text.Length : position + n;
			Add(TokenKind.InterpolationFormat, start);
		}

		// ---- Helpers ----

		readonly byte Peek(int offset = 0)
		{
			var i = position + offset;
			return (uint)i < (uint)text.Length ? text[i] : (byte)0;
		}

		readonly int RunLength(byte b)
		{
			var rest = text[position..];
			var n = rest.IndexOfAnyExcept(b);
			return n < 0 ? rest.Length : n;
		}

		/// <summary>Whether only blanks follow on this line: the test for a multi-line raw string.</summary>
		readonly bool RestOfLineIsBlank()
		{
			var i = position;
			while (i < text.Length && text[i] is (byte)' ' or (byte)'\t')
				i++;
			return i < text.Length && text[i] is (byte)'\r' or (byte)'\n';
		}

		readonly bool OnlyBlanksBefore(int at)
		{
			var i = at - 1;
			while (i >= 0 && text[i] is (byte)' ' or (byte)'\t')
				i--;
			return i < 0 || text[i] is (byte)'\r' or (byte)'\n';
		}

		static bool IsDecimalDigit(byte b) => (uint)(b - '0') <= 9;

		readonly bool DecodeRune(int at, out Rune rune, out int length) =>
			Rune.DecodeFromUtf8(text[at..], out rune, out length) == OperationStatus.Done;

		/// <summary>The length of the scalar at <paramref name="at"/>, or of the invalid bytes there.</summary>
		readonly int ScalarLength(int at)
		{
			Rune.DecodeFromUtf8(text[at..], out _, out var length);
			return Math.Max(length, 1);
		}

		void Report(DiagnosticCode code, int start, int end) =>
			diagnostics.Add(new Diagnostic(code, TextSpan.FromBounds(start, end)));

		void Add(TokenKind kind, int start, TokenFlags extra = TokenFlags.None, Keyword keyword = Keyword.None)
		{
			var flags = pending | extra;
			if (diagnostics.Count > diagnosticsMark)
				flags |= TokenFlags.HasError;
			Append(new Token(start, position - start, kind, flags, keyword));
			pending = TokenFlags.None;
			diagnosticsMark = diagnostics.Count;
		}

		/// <summary>Ends a clause, unless nothing came before it or a clause just ended: blank lines make no empty clauses.</summary>
		void AddClauseEnd(int start, int end)
		{
			if (count == 0 || tokens[count - 1].Kind == TokenKind.EndOfClause)
				return;
			Append(new Token(start, end - start, TokenKind.EndOfClause));
		}

		/// <summary>
		/// Takes back the clause end of the line break before a line that starts with <c>.</c>: it goes on with the clause
		/// before it, as a chain of calls does (language design §3, <i>Clauses and lines</i>). A <c>;</c> stays a clause end, and
		/// so does the end of a directive's line.
		/// </summary>
		void TakeBackLineEnd()
		{
			if (count > 1 && tokens[count - 1].Kind == TokenKind.EndOfClause && text[tokens[count - 1].Start] != ';' && tokens[count - 2].Kind != TokenKind.Directive)
				count--;
		}

		void Append(in Token token)
		{
			if (count == tokens.Length)
				Array.Resize(ref tokens, tokens.Length * 2);
			tokens[count++] = token;
		}
	}
}
