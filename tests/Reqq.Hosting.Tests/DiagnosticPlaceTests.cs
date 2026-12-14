namespace Reqq.Hosting.Tests;

/// <summary>
/// Where <see cref="RunResult.Diagnostics"/> says a problem is (language design §12): the place a
/// host shows its user, which the conformance suite, comparing IDs only, never looks at.
/// </summary>
public class DiagnosticPlaceTests
{
	/// <summary>
	/// A diagnostic's column counts the UTF-16 characters before it on its line, as editors do, not
	/// the UTF-8 bytes the compiler keeps its spans in; its line counts from 1; its path is the one
	/// the script was run with; and its text is the form compilers use.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The compiler works on UTF-8, so a span's start is a byte offset. A host that turned it into a
	/// column by bytes would point past the error on any line with non-ASCII text before it, which is
	/// the mistake this guards against. The second line is
	/// <c>say "é€😀" nope</c>: <c>nope</c> is undeclared (RQ0100) and starts after
	/// <c>say "</c> (5 characters), <c>é</c> and <c>€</c> (1 each), <c>😀</c> (2, a surrogate pair)
	/// and <c>" </c> (2), so at column 12. Counted in bytes (2 + 3 + 4 for the three) it would be 17.
	/// The first line, <c>say 1</c>, is there so that the line is 2, not 1, and a line counted from 0
	/// shows.
	/// </para>
	/// <para>
	/// The text is checked whole, because editors and build logs recognise
	/// <c>path(line,column): error ID: message</c> by its exact shape. The message is the
	/// diagnostic's own; the test takes it from the result rather than repeating its wording, which
	/// may change without the place changing.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_diagnostic_is_placed_by_line_and_UTF16_column_in_the_compilers_form()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		var result = engine.Run("say 1\nsay \"é€😀\" nope", "greet.reqq");

		await Assert.That(result.Ran).IsFalse();
		var diagnostic = result.Diagnostics.Single();
		await Assert.That(diagnostic.Id).IsEqualTo("RQ0100");
		await Assert.That((diagnostic.Path, diagnostic.Line, diagnostic.Column)).IsEqualTo(("greet.reqq", 2, 12));
		await Assert.That(diagnostic.ToString()).IsEqualTo($"greet.reqq(2,12): error RQ0100: {diagnostic.Message}");
	}
}
