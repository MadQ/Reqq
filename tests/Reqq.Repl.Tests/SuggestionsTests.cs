using Reqq.Hosting;

namespace Reqq.Repl.Tests;

/// <summary>
/// What Tab brings to the empty prompt after an entry that did not run (language design §13). The fixes themselves are the hosting API's, and tested there; here: which of them an entry gets,
/// what the entry becomes, and what the key does when pressed again. The keys are PrettyPrompt's to read, which needs a console, so the editor asks this class what Tab makes of the text.
/// </summary>
public class SuggestionsTests
{
	/// <summary>The suggestions for <paramref name="entry"/>, run in a session whose engine grants nothing, after the entries of <paramref name="before"/>.</summary>
	static Suggestions After(string entry, params string[] before)
	{
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null, Libraries = LibraryResolvers.Files(AppContext.BaseDirectory) });
		foreach (var one in before)
			session.Run(one);
		var suggestions = new Suggestions();
		suggestions.AddFixes(entry, session.Run(entry).Diagnostics);
		return suggestions;
	}

	/// <summary>Tab on the empty prompt gives the entry with the change made, at any line of it, and the line above the prompt says which.</summary>
	[Test]
	[Arguments("if n == 5 then say n", "Tab: Change '==' to '='", "if n = 5 then say n")]
	[Arguments("do i = 1 to 2\n\tif i == 2 then say \"é\"\nend", "Tab: Change '==' to '='", "do i = 1 to 2\n\tif i = 2 then say \"é\"\nend")]
	public async Task Tab_brings_the_entry_put_right(string entry, string line, string expected)
	{
		var suggestions = After(entry, "n = 5");
		await Assert.That(suggestions.ToString()).IsEqualTo(line);
		await Assert.That(suggestions.Next("")).IsEqualTo(expected);
	}

	/// <summary>
	/// With several, Tab goes from one to the next and starts again after the last, as long as the text is the one it brought. A text the user has changed is theirs, and Tab does there what it
	/// always does; so too when there is only the one.
	/// </summary>
	[Test]
	public async Task Tab_again_brings_the_next_one()
	{
		var suggestions = After("say n == 5\nsay n == 6", "n = 5");
		await Assert.That(suggestions.ToString()).IsEqualTo("Tab: Change '==' to '=' (Tab again: 2 more)");
		var first = suggestions.Next("")!;
		var second = suggestions.Next(first)!;
		var third = suggestions.Next(second)!;
		await Assert.That(new[] { first, second, third }).IsEquivalentTo(["say n = 5\nsay n == 6", "say n = 5\nsay n = 6", "say n == 5\nsay n = 6"]);
		await Assert.That(suggestions.Next(third)).IsEqualTo(first);
		await Assert.That(suggestions.Next(first + " ")).IsNull();

		var one = After("say n == 5", "n = 5");
		await Assert.That(one.Next(one.Next("")!)).IsNull();
	}

	/// <summary>
	/// Nothing is suggested where there is nothing certain; for a warning, whose entry has run, and would run twice; and for a type that is not granted, whose <c>use</c> would be an error of its
	/// own in a session: the host suggests the <c>#allow</c>.
	/// </summary>
	[Test]
	[Arguments("say nothing_of_that_name")]
	[Arguments("n as int = '5'")]
	[Arguments("say File.Exists(\"x\")")]
	public async Task Else_there_is_nothing(string entry)
	{
		var suggestions = After(entry);
		await Assert.That(suggestions.IsEmpty).IsTrue();
		await Assert.That(suggestions.Next("")).IsNull();
	}
}
