using System.Globalization;

namespace Reqq.Runtime;

/// <summary>
/// The cursor behind Reqq's <c>parse</c> (language design §7, <i>Parsing text</i>). The binder lowers
/// a template to calls on one cursor in a hidden variable: <see cref="Start"/>, then for each pattern
/// <see cref="Literal"/>, <see cref="Absolute"/>, <see cref="Relative"/> or <see cref="Back"/>, which sets the segment the
/// targets before the pattern share, then <see cref="Word"/>, <see cref="SkipWord"/> and
/// <see cref="Rest"/> for those targets (<see cref="Word{T}"/>, <see cref="Rest{T}"/> and their nullable forms
/// for a typed one, <c>count as int</c>); <see cref="Last"/> gives the segment after the last pattern.
/// Both tiers make the same calls, so they cannot disagree about a template.
/// </summary>
/// <remarks>
/// <para>
/// Rexx's rules (ANSI X3.274, as Regina and ooRexx behave):
/// </para>
/// <list type="bullet">
/// <item>A pattern is matched first, then the targets before it are given what lies between the
/// end of the previous match and the start of this one: their segment.</item>
/// <item>A literal pattern is looked for from the end of the previous match. Found, the segment ends
/// where it starts and the next one begins after it; not found (or empty), the segment runs to the
/// end of the text, and the targets after it get <c>""</c> until a positional pattern moves back.</item>
/// <item>A positional pattern moves to a column: an absolute one to its own (from 0), a relative one
/// from where the previous match started. A column at or before that start gives a segment that runs
/// to the end of the text: <c>0 a 0 b</c> gives <c>a</c> and <c>b</c> all of it. Columns are kept
/// within the text.</item>
/// <item>In a segment, each target but the last takes a word: blanks before it are skipped, it ends
/// at the next blank, and that one blank is dropped. The last takes the rest as it is, so a segment
/// with one target is assigned unchanged, blanks included.</item>
/// </list>
/// <para>
/// A blank is a space or a tab. Nothing is allocated but the strings the targets get: a segment is a
/// pair of indexes into the text.
/// </para>
/// </remarks>
public struct TemplateCursor
{
	string text;
	bool caseless;

	/// <summary>Whether <c>parse pull</c> found its input ended, or <c>parse arg</c> no such argument (<see cref="Pulled"/>): every target is then null.</summary>
	bool ended;

	/// <summary>Where the previous match started and ended; a positional pattern matches an empty span.</summary>
	int matchStart, matchEnd;

	/// <summary>The current segment, and where its next word is looked for.</summary>
	int word, segmentEnd;

	/// <summary>
	/// A cursor over <paramref name="text"/>, which reads as <c>""</c> when it is null (§5).
	/// <paramref name="upper"/> and <paramref name="lower"/> change its case first, with the invariant
	/// culture's rules; <paramref name="caseless"/> makes literal patterns match without regard to case.
	/// </summary>
	public static TemplateCursor Start(string? text, bool upper, bool lower, bool caseless)
	{
		text ??= "";
		if (upper)
			text = text.ToUpperInvariant();
		else if (lower)
			text = text.ToLowerInvariant();
		return new TemplateCursor { text = text, caseless = caseless, segmentEnd = text.Length };
	}

	/// <summary>
	/// A cursor over the line <c>parse pull</c> read, or an argument <c>parse arg</c> takes, as <see cref="Start"/>; a null
	/// <paramref name="line"/> is the end of the input or an argument that was not passed, not an empty one: every
	/// target is then null, a typed one as when no word is left for it (RQ1012 unless it is nullable), so a loop can stop on it (language design §7, <i>Parsing text</i>).
	/// </summary>
	public static TemplateCursor Pulled(string? line, bool upper, bool lower, bool caseless)
	{
		var cursor = Start(line, upper, lower, caseless);
		cursor.ended = line is null;
		return cursor;
	}

	/// <summary>The source of <c>parse arg</c> with one template: the arguments joined with single blanks, as Rexx's one argument string; null when there are none.</summary>
	public static string? Joined(string[] arguments) => arguments.Length == 0 ? null : string.Join(' ', arguments);

	/// <summary>The source of the template at <paramref name="index"/> in <c>parse arg a, b</c>: that argument, or null past the last.</summary>
	public static string? Argument(string[] arguments, int index) => (uint)index < (uint)arguments.Length ? arguments[index] : null;

	/// <summary>A literal or variable pattern: <c>","</c>, <c>(separator)</c>. A null one reads as <c>""</c>, which is never found.</summary>
	public void Literal(string? pattern)
	{
		var found = string.IsNullOrEmpty(pattern)
			? -1
			: text.AsSpan(matchEnd).IndexOf(pattern, caseless ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
		word = matchEnd;
		if (found < 0)
		{
			segmentEnd = matchStart = matchEnd = text.Length;
			return;
		}

		segmentEnd = matchStart = matchEnd + found;
		matchEnd = matchStart + pattern!.Length;
	}

	/// <summary>An absolute positional pattern: <c>10</c>, <c>=10</c>, <c>=(column)</c>, a column from 0, as an index into the text is (Rexx counts from 1).</summary>
	public void Absolute(int column) => MoveTo(column);

	/// <summary>A relative positional pattern forward: <c>+5</c>, <c>+(n)</c>, from where the previous match started.</summary>
	public void Relative(int offset) => MoveTo((long)matchStart + offset);

	/// <summary>A relative positional pattern back: <c>-3</c>, <c>-(n)</c>, from where the previous match started.</summary>
	public void Back(int offset) => MoveTo((long)matchStart - offset);

	void MoveTo(long target)
	{
		var position = (int)Math.Clamp(target, 0, text.Length);
		word = matchEnd;
		segmentEnd = position <= matchStart ? text.Length : Math.Max(position, matchEnd);
		matchStart = matchEnd = position;
	}

	/// <summary>The segment after the last pattern: from the end of the previous match to the end of the text.</summary>
	public void Last()
	{
		word = matchEnd;
		segmentEnd = text.Length;
	}

	/// <summary>The next word of the segment, for a target that is not its last; <c>""</c> when none is left, null when the input ended (<see cref="Pulled"/>).</summary>
	public string? Word()
	{
		var (start, end) = NextWord();
		return ended ? null : text[start..end];
	}

	/// <summary>
	/// The next word of the segment read as <typeparamref name="T"/> in <paramref name="culture"/>, for a typed
	/// target that is not its last (<c>count as int</c>): RQ1012 when none is left or its type cannot read it.
	/// <paramref name="name"/> and <paramref name="type"/> are the target as written, for the message.
	/// </summary>
	public T Word<T>(CultureInfo culture, string name, string type) where T : ISpanParsable<T>
	{
		var (start, end) = NextWord();
		return Read<T>(text.AsSpan(start, end - start), culture, name, type);
	}

	/// <summary>What is left of the segment read as <typeparamref name="T"/>, for a typed last target; as <see cref="Word{T}"/>.</summary>
	public T Rest<T>(CultureInfo culture, string name, string type) where T : ISpanParsable<T>
	{
		var rest = text.AsSpan(word, segmentEnd - word);
		word = segmentEnd;
		return Read<T>(rest, culture, name, type);
	}

	/// <summary>As <see cref="Word{T}"/>, for a nullable target (<c>count as int?</c>): null when no word is left.</summary>
	public T? WordOrNull<T>(CultureInfo culture, string name, string type) where T : struct, ISpanParsable<T>
	{
		var (start, end) = NextWord();
		return start == end ? null : Read<T>(text.AsSpan(start, end - start), culture, name, type);
	}

	/// <summary>As <see cref="Rest{T}"/>, for a nullable last target: null when only blanks are left.</summary>
	public T? RestOrNull<T>(CultureInfo culture, string name, string type) where T : struct, ISpanParsable<T>
	{
		var rest = text.AsSpan(word, segmentEnd - word).Trim(Blanks);
		word = segmentEnd;
		return rest.IsEmpty ? null : Read<T>(rest, culture, name, type);
	}

	/// <summary>As <see cref="WordOrNull{T}"/>, for a nullable target of a reference type (<c>address as IPAddress?</c>).</summary>
	public T? WordOrNullReference<T>(CultureInfo culture, string name, string type) where T : class, ISpanParsable<T>
	{
		var (start, end) = NextWord();
		return start == end ? null : Read<T>(text.AsSpan(start, end - start), culture, name, type);
	}

	/// <summary>As <see cref="RestOrNull{T}"/>, for a nullable last target of a reference type.</summary>
	public T? RestOrNullReference<T>(CultureInfo culture, string name, string type) where T : class, ISpanParsable<T>
	{
		var rest = text.AsSpan(word, segmentEnd - word).Trim(Blanks);
		word = segmentEnd;
		return rest.IsEmpty ? null : Read<T>(rest, culture, name, type);
	}

	/// <summary>
	/// The next word of the segment read as a member's name of the enum <typeparamref name="T"/>, for a typed target
	/// that is not its last (<c>day as DayOfWeek</c>): RQ1012 when none is left or no member has that name. A name
	/// only: a number is not read, even one a member has, nor several names joined by commas. The name's case must
	/// match, unless the parse is <c>caseless</c>. <paramref name="culture"/> is not used, as a name has none; it is
	/// there so that every typed reader is called alike.
	/// </summary>
	public T EnumWord<T>(CultureInfo culture, string name, string type) where T : struct, Enum
	{
		var (start, end) = NextWord();
		return ReadEnum<T>(text.AsSpan(start, end - start), name, type);
	}

	/// <summary>What is left of the segment read as an enum member's name, for a typed last target; as <see cref="EnumWord{T}"/>.</summary>
	public T EnumRest<T>(CultureInfo culture, string name, string type) where T : struct, Enum
	{
		var rest = text.AsSpan(word, segmentEnd - word);
		word = segmentEnd;
		return ReadEnum<T>(rest, name, type);
	}

	/// <summary>As <see cref="EnumWord{T}"/>, for a nullable target (<c>day as DayOfWeek?</c>): null when no word is left.</summary>
	public T? EnumWordOrNull<T>(CultureInfo culture, string name, string type) where T : struct, Enum
	{
		var (start, end) = NextWord();
		return start == end ? null : ReadEnum<T>(text.AsSpan(start, end - start), name, type);
	}

	/// <summary>As <see cref="EnumRest{T}"/>, for a nullable last target: null when only blanks are left.</summary>
	public T? EnumRestOrNull<T>(CultureInfo culture, string name, string type) where T : struct, Enum
	{
		var rest = text.AsSpan(word, segmentEnd - word).Trim(Blanks);
		word = segmentEnd;
		return rest.IsEmpty ? null : ReadEnum<T>(rest, name, type);
	}

	/// <summary>
	/// <paramref name="word"/>, trimmed of blanks, as a member's name of <typeparamref name="T"/>. <c>Enum.TryParse</c>
	/// also reads a number, any number, and names joined by commas, after trimming every kind of white space; so a
	/// word is refused before it is asked when it starts with white space (<c>"\n3"</c> would otherwise read as 3) or
	/// as a number does to .NET (a digit, <c>+</c> or <c>-</c>), or when it holds a comma. Any other first character
	/// is left to the names, which may start with a letter number (<c>Ⅰ</c>) as well as a letter or <c>_</c>. White
	/// space after the name, as a CRLF line's <c>\r</c>, is trimmed by <c>Enum.TryParse</c> and ignored, as a number's is.
	/// </summary>
	T ReadEnum<T>(ReadOnlySpan<char> word, string name, string type) where T : struct, Enum
	{
		word = word.Trim(Blanks);
		if (word.IsEmpty)
			throw ReqqErrors.NoWordFor(name, type);
		var first = word[0];
		if (char.IsWhiteSpace(first) || char.IsAsciiDigit(first) || first is '+' or '-' || word.Contains(',') || !Enum.TryParse<T>(word, caseless, out var value))
			throw ReqqErrors.WordNotRead(word.ToString(), name, type);
		return value;
	}

	/// <summary>A space or a tab: what a word ends at, and what a typed target's text is trimmed of.</summary>
	const string Blanks = " \t";

	/// <summary>
	/// <paramref name="word"/>, trimmed of blanks, read by the type's own parser straight from the span, with no
	/// string made of it. <c>TryParse</c>, not <c>Parse</c>, so a word the type cannot read costs no .NET
	/// exception before Reqq's own. The value must start the word, as an enum's name must (<see cref="ReadEnum{T}"/>):
	/// a word splits at blanks only, and .NET's parsers skip other white space before a value, so <c>"\n3"</c> would
	/// otherwise read as 3. White space after the value, as a CRLF line's <c>\r</c>, is trimmed here and ignored for
	/// every type, not only for those whose parser allows it (a <c>char</c>'s does not).
	/// </summary>
	static T Read<T>(ReadOnlySpan<char> word, CultureInfo culture, string name, string type) where T : ISpanParsable<T>
	{
		word = word.Trim(Blanks);
		if (word.IsEmpty)
			throw ReqqErrors.NoWordFor(name, type);
		return !char.IsWhiteSpace(word[0]) && T.TryParse(word.TrimEnd(), culture, out var value)
			? value
			: throw ReqqErrors.WordNotRead(word.ToString(), name, type);
	}

	/// <summary>Skips the next word of the segment, for a <c>.</c> that is not its last target.</summary>
	public void SkipWord() => NextWord();

	/// <summary>As <see cref="Word()"/>, for a target with a default (<c>dir or "."</c>), which is used for null: null when no word is left.</summary>
	public string? WordOrNull()
	{
		var (start, end) = NextWord();
		return start == end ? null : text[start..end];
	}

	/// <summary>As <see cref="Rest()"/>, for a last target with a default: null when only blanks are left, and else blanks and all.</summary>
	public string? RestOrNull()
	{
		var rest = text.AsSpan(word, segmentEnd - word);
		word = segmentEnd;
		return rest.IndexOfAnyExcept(' ', '\t') < 0 ? null : rest.ToString();
	}

	/// <summary>What is left of the segment, for its last target, blanks and all; null when the input ended (<see cref="Pulled"/>).</summary>
	public string? Rest()
	{
		var rest = text[word..segmentEnd];
		word = segmentEnd;
		return ended ? null : rest;
	}

	(int Start, int End) NextWord()
	{
		var segment = text.AsSpan(word, segmentEnd - word);
		var skipped = segment.IndexOfAnyExcept(' ', '\t');
		if (skipped < 0)
		{
			word = segmentEnd;
			return (segmentEnd, segmentEnd);
		}

		var start = word + skipped;
		var length = segment[skipped..].IndexOfAny(' ', '\t');
		var end = length < 0 ? segmentEnd : start + length;
		// The blank that ended the word goes with it, so the last target's rest starts after it.
		word = end < segmentEnd ? end + 1 : end;
		return (start, end);
	}
}
