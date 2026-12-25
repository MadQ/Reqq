using Reqq.Hosting;

namespace Reqq.Repl.Tests;

/// <summary>
/// The links an error's ID gets at a console (<see cref="ReplLoop.Links"/>, language design §13). A terminal shows them, which a test
/// can't look at, so what is written for it is pinned here.
/// </summary>
/// <remarks>No mocks: a real session runs one line from a string, and its errors go to a string.</remarks>
public class LinkTests
{
	/// <summary>What the loop writes for <paramref name="line"/>, with Esc as <c>^</c> and the pages' folder as <c>~</c>, so that a test can be read.</summary>
	static string Errors(string line, bool links)
	{
		var errors = new StringWriter { NewLine = "\n" };
		new ReplLoop(new ReqqSession(new ReqqEngine { Output = TextWriter.Null }), new StringReader(line), errors, prompts: null) { Links = links }.Run();
		return errors.ToString().Replace('\e', '^').Replace(ScriptDiagnostic.HelpLink("").Replace(".md", ""), "~");
	}

	/// <summary>
	/// The ID alone is the link, whoever found the error: the compiler (RQ0100), the run (RQ1001) or the loop itself (RQ9001). An
	/// <c>interpret</c>'s error lists those of its code, and theirs are links too. An ID in the user's own text, here a .NET
	/// exception's message, is text: no page need exist for it.
	/// </summary>
	/// <remarks>A link starts with <c>Esc ] 8 ; ; address Esc \</c> and ends with the same without an address.</remarks>
	[Test]
	[Arguments("say missing", "(1,5): error ^]8;;~RQ0100.md^\\RQ0100^]8;;^\\: ")]
	[Arguments("#allow", "error ^]8;;~RQ9001.md^\\RQ9001^]8;;^\\: ")]
	[Arguments("interpret \"say missing\"", "error ^]8;;~RQ1009.md^\\RQ1009^]8;;^\\: ")]
	[Arguments("interpret \"say missing\"", "(1,5) ^]8;;~RQ0100.md^\\RQ0100^]8;;^\\: ")]
	public async Task An_errors_ID_is_a_link_to_its_page(string line, string expected) =>
		await Assert.That(Errors(line, links: true)).Contains(expected);

	/// <summary>Without <see cref="ReplLoop.Links"/>, as when the errors go to a file, no escape sequence is written; nor for an ID that is not where an error has its own.</summary>
	[Test]
	[Arguments("say missing", false)]
	[Arguments("raise InvalidOperationException(\"see RQ0100: it\")", true)]
	public async Task Nothing_else_is_a_link(string line, bool links) =>
		await Assert.That(Errors(line, links)).Contains("RQ0100: ").And.DoesNotContain("^");
}
