namespace Reqq.Runtime.Tests;

/// <summary>
/// The edges of <see cref="TemplateCursor"/>, the run time behind <c>parse</c>, that a Reqq program
/// reaches only with extreme values: the conformance cases in <c>cases/parse/</c> pin Rexx's rules
/// for ordinary templates on both tiers, and these pin what happens at the limits of <c>int</c> and
/// with a null pattern, where a careless cursor would overflow, throw, or loop. Each test drives the
/// cursor as the binder's lowering does: <see cref="TemplateCursor.Start"/>, a pattern call, then the
/// target reads of the segment it set.
/// </summary>
public class TemplateCursorTests
{
	/// <summary>
	/// A relative move by <see cref="int.MaxValue"/> from a match that did not start at column 0
	/// would overflow <c>int</c> if the cursor added in <c>int</c>. It must instead land at the end
	/// of the text: the segment before it is everything after the previous match ("cdef" after the
	/// move to column 2), and nothing is left after it. Column 2 is chosen so that the start of the
	/// previous match is not 0, which is what makes the sum overflow.
	/// </summary>
	[Test]
	public async Task A_huge_relative_move_ends_at_the_end_of_the_text()
	{
		var cursor = TemplateCursor.Start("abcdef", upper: false, lower: false, caseless: false);
		cursor.Absolute(2);
		cursor.Relative(int.MaxValue);
		var before = cursor.Rest();
		cursor.Last();
		var after = cursor.Rest();

		await Assert.That(before).IsEqualTo("cdef");
		await Assert.That(after).IsEqualTo("");
	}

	/// <summary>
	/// Moves before column 0, by <c>-(int.MaxValue)</c> or to the column <see cref="int.MinValue"/>,
	/// are taken as column 0 rather than throwing or wrapping round to a large column. Column 0 is at
	/// or before the previous match, so by Rexx's rule the targets before the move get the rest of the
	/// text ("def" after the match at column 3), and the targets after it read from column 0 again
	/// (the whole text).
	/// </summary>
	[Test]
	public async Task A_move_before_the_first_column_is_column_zero()
	{
		var cursor = TemplateCursor.Start("abcdef", upper: false, lower: false, caseless: false);
		cursor.Absolute(3);
		cursor.Back(int.MaxValue);
		var before = cursor.Rest();
		cursor.Absolute(int.MinValue);
		cursor.Last();
		var after = cursor.Rest();

		await Assert.That(before).IsEqualTo("def");
		await Assert.That(after).IsEqualTo("abcdef");
	}

	/// <summary>
	/// A variable pattern whose value is null or "" (<c>parse var s a (sep) b</c> with an unset
	/// <c>sep</c>) is never found, as Rexx treats an empty pattern: the targets before it share the
	/// whole rest of the text, and the ones after it get "". Without the check, <c>IndexOf("")</c>
	/// would find the empty string at once and split nothing off.
	/// </summary>
	[Test]
	[Arguments(null)]
	[Arguments("")]
	public async Task An_empty_pattern_is_never_found(string? pattern)
	{
		var cursor = TemplateCursor.Start("a b", upper: false, lower: false, caseless: false);
		cursor.Literal(pattern);
		var first = cursor.Word();
		var second = cursor.Rest();
		cursor.Last();
		var after = cursor.Rest();

		await Assert.That(first).IsEqualTo("a");
		await Assert.That(second).IsEqualTo("b");
		await Assert.That(after).IsEqualTo("");
	}

	/// <summary>
	/// Words are read only up to the end of their segment, never across the pattern that ended it:
	/// in "ab cd,ef" split at ",", the two words of the first segment are "ab" and "cd", and a third
	/// target there gets "" rather than "ef". This is the cursor's bound check on a segment that
	/// ends inside the text, which a template with a target per word never reaches.
	/// </summary>
	[Test]
	public async Task Words_stop_at_the_end_of_their_segment()
	{
		var cursor = TemplateCursor.Start("ab cd,ef", upper: false, lower: false, caseless: false);
		cursor.Literal(",");
		var first = cursor.Word();
		var second = cursor.Word();
		var third = cursor.Rest();

		await Assert.That(first).IsEqualTo("ab");
		await Assert.That(second).IsEqualTo("cd");
		await Assert.That(third).IsEqualTo("");
	}
}
