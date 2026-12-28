namespace Reqq.Hosting.Tests;

/// <summary>
/// When the REPL runs what is typed, and when it asks for another line, where the parser alone can't tell (<see cref="ReqqSession.IsComplete"/>); and
/// what it says of a line that is nearly right.
/// </summary>
public class SessionEntryTests
{
	/// <summary>
	/// <c>x = if(n > 1) to 1 else 2</c>, as C# and others write it, calls a procedure <c>if</c>, as no blank is before the bracket, and the message
	/// says that a blank is what is missing: with only "no procedure 'if'" the line looks right to whoever wrote it. It is the first error, before
	/// those of the rest of the line. The conformance suite has only the IDs of errors, so the text is checked here.
	/// </summary>
	[Test]
	public async Task An_if_without_a_blank_says_that_one_is_missing()
	{
		var result = new ReqqEngine { Output = TextWriter.Null }.Run("n = 1\nx = if(n > 1) to 1 else 2");
		await Assert.That(result.Diagnostics[0].Id).IsEqualTo("RQ0110");
		await Assert.That(result.Diagnostics[0].Message).Contains("has a blank after it");
	}

	/// <summary>
	/// <c>x = select</c> is whole to the parser, which takes the word for a variable's name, but whoever types it at the prompt is about to type its
	/// <c>when</c>s. So the session asks for more, unless it has a variable of that name, or the entry has the word in another role: a member, or
	/// the start of a longer line. The first entries are checked in a new session, the last after <c>select = 3</c>.
	/// </summary>
	[Test]
	public async Task A_select_at_the_end_of_an_entry_waits_for_its_whens()
	{
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null });
		await Assert.That(session.IsComplete("x = select")).IsFalse();
		await Assert.That(session.IsComplete("x = select -- by size\n")).IsFalse();
		await Assert.That(session.IsComplete("x = select\n\twhen true to 1")).IsFalse();
		await Assert.That(session.IsComplete("x = select\n\twhen true to 1\nend")).IsTrue();
		await Assert.That(session.IsComplete("say select")).IsFalse();
		await Assert.That(session.IsComplete("total += select")).IsFalse();
		await Assert.That(session.IsComplete("x = 1 + select")).IsFalse();
		await Assert.That(session.IsComplete("warn select")).IsFalse();
		await Assert.That(session.IsComplete("x = y.select")).IsTrue();
		await Assert.That(session.IsComplete("select\n\twhen true then nop\nend select")).IsTrue();
		await Assert.That(session.IsComplete("parse pull select")).IsTrue();
		await Assert.That(session.IsComplete("select = 5; say select")).IsTrue();
		await Assert.That(session.IsComplete("select = 3")).IsTrue();
		await Assert.That(session.IsComplete("")).IsTrue();

		await Assert.That(session.Run("select = 3").Diagnostics.Count).IsEqualTo(0);
		await Assert.That(session.IsComplete("x = select")).IsTrue();
	}
}
