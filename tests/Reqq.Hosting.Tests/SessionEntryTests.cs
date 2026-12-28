namespace Reqq.Hosting.Tests;

/// <summary>When the REPL runs what is typed, and when it asks for another line, where the parser alone can't tell (<see cref="ReqqSession.IsComplete"/>).</summary>
public class SessionEntryTests
{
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
