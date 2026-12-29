using Reqq.Hosting;

namespace Reqq.Repl.Tests;

/// <summary>
/// When the REPL's completion menu opens and closes by itself (<see cref="CompletionMenu"/>, language design §13). The editor that draws it needs a console, which a test
/// has not, so its questions are asked here as the editor does: after a key, with the entry and <c>|</c> for the caret. What Enter and Tab do is the editor's, and not tested.
/// </summary>
/// <remarks>No mocks: a real session with a variable and a procedure says what can complete a word.</remarks>
public class CompletionMenuTests
{
	/// <summary>A menu for a session that has <c>total</c>, and <c>twice</c>, which takes something.</summary>
	static CompletionMenu Menu()
	{
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null });
		session.Run("total = 5");
		session.Run("procedure twice(n as int) as int\n\treturn n * 2\nend");
		return new(session);
	}

	static (string Text, int Caret) At(string entry) => (entry.Remove(entry.IndexOf('|'), 1), entry.IndexOf('|'));

	/// <summary>Whether <paramref name="menu"/> opens in <paramref name="entry"/>, whose character before the caret was just typed.</summary>
	static bool Opens(CompletionMenu menu, string entry)
	{
		var (text, caret) = At(entry);
		return menu.OpensAt(text, caret, text[caret - 1]);
	}

	/// <summary>
	/// It opens at the first letter, where something goes on with the word. It would only be in the way of a name that is being declared, in a text or a number, for a whole
	/// word that starts no other (<c>exit</c>), and in the middle of a word, where picking would complete the first half and leave the second.
	/// </summary>
	[Test]
	[Arguments("t|", true)]
	[Arguments("say to|", true)]
	[Arguments("say f(t|)", true)]
	[Arguments("say $\"{to|}\"", true)]
	[Arguments("total.|", true)]
	[Arguments("say total|", false)]
	[Arguments("exit|", false)]
	[Arguments("say zz|", false)]
	[Arguments("procedure t|", false)]
	[Arguments("constant t|", false)]
	[Arguments("say \"t|\"", false)]
	[Arguments("say \"the end.|\"", false)]
	[Arguments("-- t|", false)]
	[Arguments("say 0x1f|", false)]
	[Arguments("say t|otal", false)]
	[Arguments("say (|", false)]
	[Arguments("say |", false)]
	public async Task It_opens_at_a_letter_that_starts_something(string entry, bool expected) =>
		await Assert.That(Opens(Menu(), entry)).IsEqualTo(expected);

	/// <summary><c>#complete off</c> leaves the dot, which is how it was before the menu opened by itself.</summary>
	[Test]
	public async Task Turned_off_it_opens_after_a_dot_alone()
	{
		var menu = Menu();
		menu.AsYouType = false;
		await Assert.That(Opens(menu, "t|")).IsFalse();
		await Assert.That(Opens(menu, "total.|")).IsTrue();
	}

	/// <summary>
	/// Esc says it is not wanted for this word, so the next letter doesn't open it again. The next word is another matter, and so are the members after a dot, and the same
	/// place in the next entry.
	/// </summary>
	[Test]
	public async Task Closed_by_the_user_it_stays_closed_for_the_word()
	{
		var menu = Menu();
		menu.Dismiss("say t", 5);
		await Assert.That(Opens(menu, "say to|")).IsFalse();
		await Assert.That(Opens(menu, "say to t|")).IsTrue();

		menu.Dismiss("say t", 5);
		await Assert.That(Opens(menu, "say total.|")).IsTrue();

		menu.Dismiss("say t", 5);
		menu.Reset();
		await Assert.That(Opens(menu, "say to|")).IsTrue();
	}

	/// <summary>
	/// The word Esc was for is over once it is erased, so another word in the same place opens the menu again; a word that is only cut back is still the same one. After a dot
	/// Esc comes before the word has a letter, and the empty word there must not count as erased, or the first letter would bring the menu back.
	/// </summary>
	[Test]
	public async Task An_erased_word_is_not_the_closed_one_any_more()
	{
		var menu = Menu();
		menu.Dismiss("say ex", 6);
		menu.BeforeKey("say e", 5);
		await Assert.That(Opens(menu, "say en|")).IsFalse();
		menu.BeforeKey("say ", 4);
		await Assert.That(Opens(menu, "say t|")).IsTrue();

		menu.Dismiss("total.", 6);
		menu.BeforeKey("total.", 6);
		await Assert.That(Opens(menu, "total.C|")).IsFalse();
	}
	/// <summary>
	/// An open menu closes when it has nothing left to say: the word is whole, matches nothing, or was deleted. After a dot no letter is needed. One longer name is
	/// enough to stay: <c>tot</c> after <c>total</c> was typed and cut back.
	/// </summary>
	[Test]
	[Arguments("say tot|", true)]
	[Arguments("say total|", false)]
	[Arguments("say totem|", false)]
	[Arguments("say |", false)]
	[Arguments("|", false)]
	[Arguments("total.|", true)]
	[Arguments("total.Comp|", true)]
	[Arguments("total.CompareTo|", false)]
	public async Task Open_it_closes_when_there_is_nothing_to_pick(string entry, bool expected)
	{
		var (text, caret) = At(entry);
		await Assert.That(Menu().Helps(text, caret)).IsEqualTo(expected);
	}

	/// <summary>
	/// A typed <c>(</c> picks the marked item only for the start of a name: a whole one needs no picking, and would become the longer one that is marked, and a name the
	/// session doesn't know is the user's to spell.
	/// </summary>
	[Test]
	[Arguments("say twi|", true)]
	[Arguments("say twice|", false)]
	[Arguments("say zz|", false)]
	[Arguments("total.|", false)]
	public async Task A_bracket_picks_for_the_start_of_a_name(string entry, bool expected)
	{
		var (text, caret) = At(entry);
		await Assert.That(Menu().PicksByBracket(text, caret)).IsEqualTo(expected);
	}

	/// <summary>The answer for an entry is kept, as one key asks several times; a new entry asks the session again, which has another variable by then.</summary>
	[Test]
	public async Task A_new_entry_sees_what_the_last_one_made()
	{
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null });
		var menu = new CompletionMenu(session);
		await Assert.That(menu.Items("zeb", 3)).IsEmpty();
		session.Run("zebra = 1");
		menu.Reset();
		await Assert.That(menu.Items("zeb", 3).Single().Text).IsEqualTo("zebra");
	}
}
