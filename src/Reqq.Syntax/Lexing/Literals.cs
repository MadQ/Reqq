using System.Globalization;
using System.Text;

namespace Reqq.Syntax.Lexing;

/// <summary>
/// The values of literal tokens. The lexer checks a literal's form and reports what is wrong
/// with it; these decode a token it accepted. A token the lexer reported an error for decodes to
/// something, but not to anything meaningful.
/// </summary>
public static class Literals
{
	/// <summary>
	/// The value of a number token, typed as C# types it: an <see cref="int"/>, <see cref="uint"/>,
	/// <see cref="long"/> or <see cref="ulong"/> for an integer (the first that fits, or as its
	/// suffix says), a <see cref="double"/>, <see cref="float"/> or <see cref="decimal"/> for the
	/// rest. <see langword="null"/> when the value does not fit its type: an integer above
	/// <see cref="ulong.MaxValue"/>, or a real number too large for its type.
	/// </summary>
	public static object? DecodeNumber(ReadOnlySpan<byte> text)
	{
		Span<byte> buffer = text.Length <= 256 ? stackalloc byte[text.Length] : new byte[text.Length];
		var length = 0;
		foreach (var b in text)
			if (b != '_')
				buffer[length++] = b;
		var digits = buffer[..length];

		var isRadix = digits.Length > 2 && digits[0] == '0' && (digits[1] | 0x20) is 'x' or 'b';
		var suffixStart = digits.Length;
		if (isRadix)
		{
			// Hex digits include b, d, e and f, so only u and l are suffixes here.
			while (suffixStart > 2 && (digits[suffixStart - 1] | 0x20) is 'u' or 'l')
				suffixStart--;
		}
		else
		{
			while (suffixStart > 0 && (digits[suffixStart - 1] | 0x20) is 'u' or 'l' or 'f' or 'd' or 'm')
				suffixStart--;
		}

		var suffix = digits[suffixStart..];
		var body = digits[..suffixStart];
		var real = suffix is [var s] && (s | 0x20) is 'f' or 'd' or 'm';
		if (!isRadix && (real || body.IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0))
		{
			var kind = suffix.IsEmpty ? 'd' : (char)(suffix[0] | 0x20);
			const NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
			switch (kind)
			{
				case 'f':
					var f = float.Parse(body, style, CultureInfo.InvariantCulture);
					return float.IsFinite(f) ? f : null;
				case 'm':
					return decimal.TryParse(body, style, CultureInfo.InvariantCulture, out var m) ? m : null;
				default:
					var d = double.Parse(body, style, CultureInfo.InvariantCulture);
					return double.IsFinite(d) ? d : null;
			}
		}

		ulong value = 0;
		var radix = 10u;
		var start = 0;
		if (isRadix)
		{
			radix = (digits[1] | 0x20) == 'x' ? 16u : 2u;
			start = 2;
		}

		foreach (var digit in body[start..])
		{
			var n = digit <= '9' ? (uint)(digit - '0') : (uint)((digit | 0x20) - 'a' + 10);
			if (value > (ulong.MaxValue - n) / radix)
				return null;
			value = value * radix + n;
		}

		var unsigned = suffix.IndexOfAny((byte)'u', (byte)'U') >= 0;
		var isLong = suffix.IndexOfAny((byte)'l', (byte)'L') >= 0;
		if (!unsigned && !isLong && value <= int.MaxValue)
			return (int)value;
		if (!isLong && value <= uint.MaxValue)
			return (uint)value;
		if (!unsigned && value <= long.MaxValue)
			return (long)value;
		return value;
	}

	/// <summary>
	/// The text of a string token of any form: regular, verbatim or raw, and with a <c>u8</c>
	/// suffix the text it encodes. Not for hex and binary strings, which are bytes (<see cref="DecodeBytes"/>).
	/// </summary>
	public static string DecodeString(LexResult lex, in Token token)
	{
		var text = lex.GetText(token);
		if (token.Kind == TokenKind.Utf8String)
			text = text[..^2];

		if (token.Has(TokenFlags.Verbatim))
			return Unescape(text[2..^1], StringForm.Verbatim);

		if (token.Has(TokenFlags.Raw))
		{
			var quotes = text.IndexOfAnyExcept((byte)'"');
			if (quotes < 0)
				return "";
			var content = text[quotes..^quotes];
			return IsMultiLineRaw(content) ? DecodeRawLines(content, first: true, last: true, Indentation(content)) : Encoding.UTF8.GetString(content);
		}

		return text.Length <= 2 ? "" : Unescape(text[1..^1], StringForm.Regular);
	}

	/// <summary>The bytes of a hex string, a binary string or a <c>u8</c> string. A fresh array each time.</summary>
	public static byte[] DecodeBytes(LexResult lex, in Token token)
	{
		if (token.Kind == TokenKind.Utf8String)
			return Encoding.UTF8.GetBytes(DecodeString(lex, token));

		var hex = token.Kind == TokenKind.HexString;
		var content = lex.GetText(token)[1..^2];
		Span<byte> digits = content.Length <= 256 ? stackalloc byte[content.Length] : new byte[content.Length];
		var count = 0;
		foreach (var b in content)
			if (b is not ((byte)' ' or (byte)'\t'))
				digits[count++] = b;

		// The first group may be short and is padded on the left: pad the whole to whole bytes.
		var bitsPerDigit = hex ? 4 : 1;
		var totalBits = count * bitsPerDigit;
		var bytes = new byte[(totalBits + 7) / 8];
		var bit = bytes.Length * 8 - totalBits;
		foreach (var digit in digits[..count])
		{
			var value = hex ? (digit <= '9' ? digit - '0' : (digit | 0x20) - 'a' + 10) : digit - '0';
			for (var i = bitsPerDigit - 1; i >= 0; i--, bit++)
				if ((value >> i & 1) != 0)
					bytes[bit / 8] |= (byte)(0x80 >> (bit % 8));
		}

		return bytes;
	}

	/// <summary>The value of a character literal: <c>'a'</c>, <c>'\n'</c>, <c>'A'</c>.</summary>
	public static char DecodeChar(LexResult lex, in Token token)
	{
		var text = lex.GetText(token);
		if (text.Length < 3)
			return '\0';
		var decoded = Unescape(text[1..^1], StringForm.Regular);
		return decoded.Length > 0 ? decoded[0] : '\0';
	}

	/// <summary>
	/// The text of an <see cref="TokenKind.InterpolatedStringText"/> token: escapes and doubled
	/// braces decoded, and in a multi-line raw string the first line, the indentation and the last
	/// line removed as for a raw string.
	/// </summary>
	/// <param name="lex">The tokens.</param>
	/// <param name="start">The index of the string's <see cref="TokenKind.InterpolatedStringStart"/>.</param>
	/// <param name="text">The index of the text token.</param>
	/// <param name="end">The index of the string's <see cref="TokenKind.InterpolatedStringEnd"/>.</param>
	public static string DecodeInterpolatedText(LexResult lex, int start, int text, int end)
	{
		var startToken = lex[start];
		var content = lex.GetText(lex[text]);
		if (startToken.Has(TokenFlags.Verbatim))
			return Unescape(content, StringForm.InterpolatedVerbatim);
		if (!startToken.Has(TokenFlags.Raw))
			return Unescape(content, StringForm.InterpolatedRegular);

		var opening = lex.GetText(startToken);
		var whole = lex.Source.Utf8.Span[startToken.Start..lex[end].End];
		var quotes = opening.Length - opening.IndexOf((byte)'"');
		var inner = whole[opening.Length..^(quotes + (IsUtf8(lex, end) ? 2 : 0))];
		if (!IsMultiLineRaw(inner))
			return Encoding.UTF8.GetString(content);
		return DecodeRawLines(content, first: text == start + 1, last: text == end - 1, Indentation(inner));
	}

	/// <summary>Whether the interpolated string that ends with the token at <paramref name="end"/> has a <c>u8</c> suffix, which is part of that token.</summary>
	public static bool IsUtf8(LexResult lex, int end) => lex.GetText(lex[end]) is [.., (byte)'8'];

	enum StringForm { Regular, Verbatim, InterpolatedRegular, InterpolatedVerbatim }

	/// <summary>Decodes C# escapes (regular forms), doubled quotes (verbatim forms) and doubled braces (interpolated forms).</summary>
	static string Unescape(ReadOnlySpan<byte> text, StringForm form)
	{
		var escapes = form is StringForm.Regular or StringForm.InterpolatedRegular;
		var braces = form is StringForm.InterpolatedRegular or StringForm.InterpolatedVerbatim;
		var quotes = form is StringForm.Verbatim or StringForm.InterpolatedVerbatim;
		if (text.IndexOfAny(escapes ? "\\{}"u8 : "\"{}"u8) < 0)
			return Encoding.UTF8.GetString(text);

		var sb = new StringBuilder(text.Length);
		var runStart = 0;
		var i = 0;
		while (i < text.Length)
		{
			var c = text[i];
			if ((braces && c is (byte)'{' or (byte)'}' && i + 1 < text.Length && text[i + 1] == c)
				|| (quotes && c == '"' && i + 1 < text.Length && text[i + 1] == '"'))
			{
				Flush(sb, text, runStart, i);
				sb.Append((char)c);
				i += 2;
				runStart = i;
				continue;
			}

			if (escapes && c == '\\' && i + 1 < text.Length)
			{
				Flush(sb, text, runStart, i);
				i = AppendEscape(sb, text, i + 1);
				runStart = i;
				continue;
			}

			i++;
		}

		Flush(sb, text, runStart, text.Length);
		return sb.ToString();

		static void Flush(StringBuilder sb, ReadOnlySpan<byte> text, int from, int to)
		{
			if (to > from)
				sb.Append(Encoding.UTF8.GetString(text[from..to]));
		}
	}

	/// <summary>Appends the escape whose letter is at <paramref name="at"/>; returns the index after it.</summary>
	static int AppendEscape(StringBuilder sb, ReadOnlySpan<byte> text, int at)
	{
		var letter = text[at];
		if (letter is (byte)'x' or (byte)'u' or (byte)'U')
		{
			var max = letter == 'U' ? 8 : 4;
			var value = 0u;
			var n = 0;
			while (n < max && at + 1 + n < text.Length && char.IsAsciiHexDigit((char)text[at + 1 + n]))
			{
				var d = text[at + 1 + n];
				value = (value << 4) | (uint)(d <= '9' ? d - '0' : (d | 0x20) - 'a' + 10);
				n++;
			}

			if (value > 0xFFFF && Rune.IsValid(value))
				sb.Append(new Rune(value).ToString());
			else
				sb.Append((char)value);
			return at + 1 + n;
		}

		sb.Append(letter switch
		{
			(byte)'0' => '\0',
			(byte)'a' => '\a',
			(byte)'b' => '\b',
			(byte)'e' => '\u001B',
			(byte)'f' => '\f',
			(byte)'n' => '\n',
			(byte)'r' => '\r',
			(byte)'t' => '\t',
			(byte)'v' => '\v',
			_ => (char)letter, // \' \" \\
		});
		return at + 1;
	}

	/// <summary>Whether a raw string's content starts with a line break after the opening quotes (blanks allowed before it).</summary>
	static bool IsMultiLineRaw(ReadOnlySpan<byte> content)
	{
		var i = content.IndexOfAnyExcept((byte)' ', (byte)'\t');
		return i >= 0 && content[i] is (byte)'\r' or (byte)'\n';
	}

	/// <summary>The blanks before the closing quotes of a multi-line raw string: its content's last line.</summary>
	static ReadOnlySpan<byte> Indentation(ReadOnlySpan<byte> content) =>
		content[(content.LastIndexOfAny((byte)'\r', (byte)'\n') + 1)..];

	/// <summary>
	/// C#'s rules for a multi-line raw string, for the whole content or one text piece of an
	/// interpolated one: the opening line (blanks and its line break) and the closing line (the
	/// last line break and the indentation) are not part of the value, and the indentation is
	/// removed from the start of every line. A piece that starts after a hole is mid-line.
	/// </summary>
	/// <remarks>
	/// A line that does not start with the whole indentation is RQ0050, the lexer's; here it loses what it has of it.
	/// A line of blanks only becomes empty, but not one whose blanks a hole follows.
	/// </remarks>
	static string DecodeRawLines(ReadOnlySpan<byte> piece, bool first, bool last, ReadOnlySpan<byte> indentation)
	{
		var atLineStart = false;
		if (first)
		{
			var i = piece.IndexOfAny((byte)'\r', (byte)'\n');
			if (i >= 0)
			{
				i += piece[i] == '\r' && i + 1 < piece.Length && piece[i + 1] == '\n' ? 2 : 1;
				piece = piece[i..];
			}

			atLineStart = true;
		}

		if (last)
		{
			var lineBreak = piece.LastIndexOfAny((byte)'\r', (byte)'\n');
			if (lineBreak < 0)
			{
				piece = default; // the closing line's blanks only
			}
			else
			{
				if (piece[lineBreak] == '\n' && lineBreak > 0 && piece[lineBreak - 1] == '\r')
					lineBreak--;
				piece = piece[..lineBreak];
			}
		}

		var sb = new StringBuilder(piece.Length);
		while (true)
		{
			if (atLineStart)
			{
				var blanks = piece.IndexOfAnyExcept((byte)' ', (byte)'\t');
				if (blanks < 0 ? last : piece[blanks] is (byte)'\r' or (byte)'\n')
				{
					piece = blanks < 0 ? default : piece[blanks..];
				}
				else
				{
					var n = 0;
					while (n < indentation.Length && n < piece.Length && piece[n] == indentation[n])
						n++;
					piece = piece[n..];
				}
			}

			var lineEnd = piece.IndexOfAny((byte)'\r', (byte)'\n');
			if (lineEnd < 0)
			{
				sb.Append(Encoding.UTF8.GetString(piece));
				return sb.ToString();
			}

			lineEnd += piece[lineEnd] == '\r' && lineEnd + 1 < piece.Length && piece[lineEnd + 1] == '\n' ? 2 : 1;
			sb.Append(Encoding.UTF8.GetString(piece[..lineEnd]));
			piece = piece[lineEnd..];
			atLineStart = true;
		}
	}
}
