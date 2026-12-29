using System.Globalization;
using System.Numerics;
using System.Reflection;

namespace Reqq.Runtime;

/// <summary>
/// Reads a value from text: for a cast of a string, <c>int(s)</c> (numeric model §4), and for a typed <c>parse</c> target,
/// <c>count as int</c> (<see cref="TemplateCursor"/>). One reader for both, so a type reads the same text in either.
/// </summary>
public static class TextReading
{
	/// <summary>A space or a tab: what a word ends at, and what the text is trimmed of.</summary>
	internal const string Blanks = " \t";

	/// <summary><paramref name="text"/> read as <typeparamref name="T"/> in <paramref name="culture"/>; <paramref name="type"/> is the type as written, for the message.</summary>
	/// <exception cref="ReqqException">RQ1012: the type cannot read it, or it is null or blank, as absence reads as empty.</exception>
	public static T Read<T>(string? text, CultureInfo culture, string type) where T : ISpanParsable<T> =>
		TryRead<T>(text.AsSpan().Trim(Blanks), culture, out var value) ? value : throw ReqqErrors.TextNotRead(text, type);

	/// <summary>As <see cref="Read{T}"/>, for a cast to a nullable type, <c>Nullable of int(s)</c>: null for a text that is null or blank.</summary>
	public static T? ReadOrNull<T>(string? text, CultureInfo culture, string type) where T : struct, ISpanParsable<T> =>
		text.AsSpan().Trim(Blanks).IsEmpty ? null : Read<T>(text, culture, type);

	/// <summary><paramref name="text"/> read as a member's name of the enum <typeparamref name="T"/>, in its own case. A name has no culture; it is there so that every reader is called alike.</summary>
	/// <exception cref="ReqqException">RQ1012: no member has that name, or the text is null or blank.</exception>
	public static T ReadEnum<T>(string? text, CultureInfo culture, string type) where T : struct, Enum =>
		TryReadEnum<T>(text.AsSpan().Trim(Blanks), caseless: false, out var value) ? value : throw ReqqErrors.TextNotRead(text, type);

	/// <summary>As <see cref="ReadEnum{T}"/>, for a cast to a nullable enum: null for a text that is null or blank.</summary>
	public static T? ReadEnumOrNull<T>(string? text, CultureInfo culture, string type) where T : struct, Enum =>
		text.AsSpan().Trim(Blanks).IsEmpty ? null : ReadEnum<T>(text, culture, type);

	/// <summary>The reader of <paramref name="type"/>, an enum or a type that is <c>ISpanParsable</c>, for a cast of a <c>dynamic</c> value that turns out to be text.</summary>
	public static Func<string, CultureInfo, ReqqValue> ReaderOf(Type type) =>
		(Func<string, CultureInfo, ReqqValue>)typeof(TextReading).GetMethod(type.IsEnum ? nameof(EnumReader) : nameof(Reader), BindingFlags.NonPublic | BindingFlags.Static)!
			.MakeGenericMethod(type).Invoke(null, null)!;

	static Func<string, CultureInfo, ReqqValue> Reader<T>() where T : ISpanParsable<T>
	{
		var name = ReqqText.TypeName(typeof(T));
		return (text, culture) => ReqqValue.FromObject(Read<T>(text, culture, name));
	}

	static Func<string, CultureInfo, ReqqValue> EnumReader<T>() where T : struct, Enum
	{
		var name = ReqqText.TypeName(typeof(T));
		return (text, culture) => ReqqValue.FromObject(ReadEnum<T>(text, culture, name));
	}

	/// <summary>
	/// <paramref name="word"/>, trimmed of blanks, read by the type's own parser straight from the span, with no
	/// string made of it. <c>TryParse</c>, not <c>Parse</c>, so a word the type cannot read costs no .NET
	/// exception before Reqq's own. The value must start the word, as an enum's name must (<see cref="TryReadEnum{T}"/>):
	/// a word splits at blanks only, and .NET's parsers skip other white space before a value, so <c>"\n3"</c> would
	/// otherwise read as 3. White space after the value, as a CRLF line's <c>\r</c>, is trimmed here and ignored for
	/// every type, not only for those whose parser allows it (a <c>char</c>'s does not).
	/// </summary>
	internal static bool TryRead<T>(ReadOnlySpan<char> word, CultureInfo culture, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value) where T : ISpanParsable<T>
	{
		value = default;
		if (word.IsEmpty || char.IsWhiteSpace(word[0]))
			return false;
		word = word.TrimEnd();
		// Complex reads only '<5; 0>' itself. A plain number is one too, as it is when it converts to a Complex.
		if (typeof(T) == typeof(Complex) && double.TryParse(word, culture, out var real))
		{
			value = (T)(object)new Complex(real, 0);
			return true;
		}

		return T.TryParse(word, culture, out value);
	}

	/// <summary>
	/// <paramref name="word"/>, trimmed of blanks, as a member's name of <typeparamref name="T"/>. <c>Enum.TryParse</c>
	/// also reads a number, any number, and names joined by commas, after trimming every kind of white space; so a
	/// word is refused before it is asked when it starts with white space (<c>"\n3"</c> would otherwise read as 3) or
	/// as a number does to .NET (a digit, <c>+</c> or <c>-</c>), or when it holds a comma. Any other first character
	/// is left to the names, which may start with a letter number (<c>Ⅰ</c>) as well as a letter or <c>_</c>. White
	/// space after the name, as a CRLF line's <c>\r</c>, is trimmed by <c>Enum.TryParse</c> and ignored, as a number's is.
	/// </summary>
	internal static bool TryReadEnum<T>(ReadOnlySpan<char> word, bool caseless, out T value) where T : struct, Enum
	{
		value = default;
		return !word.IsEmpty && word[0] is var first && !char.IsWhiteSpace(first) && !char.IsAsciiDigit(first) && first is not ('+' or '-')
			&& !word.Contains(',') && Enum.TryParse(word, caseless, out value);
	}
}
