using Reqq.Hosting;

namespace Reqq.Repl.Tests;

/// <summary>
/// The brackets and quotes the REPL's editor closes by itself (<see cref="Pairs"/>, language design §13). The editor needs a console, which a test has not, so what it does
/// with a key is tested here as text: the entry before the key, the key, and the entry after it, each with <c>|</c> for the caret.
/// </summary>
/// <remarks>No mocks: a real session says what is a string.</remarks>
public class PairsTests
{
	static readonly Pairs pairs = new(new ReqqSession(new ReqqEngine { Output = TextWriter.Null }));

	/// <summary><paramref name="entry"/> after each of <paramref name="keys"/> is typed in it, as the editor does it: it puts the character in, then asks what the text becomes.</summary>
	static string Type(string entry, string keys)
	{
		var caret = entry.IndexOf('|');
		var text = entry.Remove(caret, 1);
		foreach (var key in keys)
		{
			caret++;
			(text, caret) = pairs.Typed(text.Insert(caret - 1, key.ToString()), caret);
		}

		return text.Insert(caret, "|");
	}

	/// <summary>
	/// A bracket or a quote brings the closing one, which is then typed over: whoever types both gets the same text as without this, so nobody has to unlearn anything.
	/// That is the most important of these, and what the second half of the rows is about.
	/// </summary>
	[Test]
	[Arguments("say twice|", "(", "say twice(|)")]
	[Arguments("x = |", "[", "x = [|]")]
	[Arguments("say |", "\"", "say \"|\"")]
	[Arguments("c = |", "'", "c = '|'")]
	[Arguments("say int.TryParse(|)", "\"", "say int.TryParse(\"|\")")]
	[Arguments("say $|", "\"", "say $\"|\"")]
	[Arguments("say $\"{|}\"", "twice(", "say $\"{twice(|)}\"")]
	[Arguments("say |", "int.TryParse(\"5\")", "say int.TryParse(\"5\")|")]
	[Arguments("|", "x = [f(1), (2)]", "x = [f(1), (2)]|")]
	[Arguments("say |", "\"\" 'a' \"it's (\"", "say \"\" 'a' \"it's (\"|")]
	[Arguments("say |", "\"a\\\"b\"", "say \"a\\\"b\"|")]
	[Arguments("say |", "@\"C:\\\"", "say @\"C:\\\"|")]
	[Arguments("say |", "$\"{x}\"", "say $\"{x}\"|")]
	[Arguments("say |", "$\"{f(\"a\")}\"", "say $\"{f(\"a\")}\"|")]
	[Arguments("say |", "\"\"\"a \"b\" c\"\"\"", "say \"\"\"a \"b\" c\"\"\"|")]
	public async Task A_pair_is_closed_and_the_closing_one_typed_over(string entry, string keys, string expected) =>
		await Assert.That(Type(entry, keys)).IsEqualTo(expected);

	/// <summary>
	/// A <c>{</c> as the first thing in a string is for a value, which needs a <c>$</c> before the string: it comes by itself. With anything in the string already, the user
	/// has begun a text, which can have a brace of its own (<c>"a {"</c>), and a <c>$</c> would break it. In a string with a <c>$</c> it is closed, and <c>{{</c>, which is a brace
	/// of the text, ends with as many as are typed.
	/// </summary>
	[Test]
	[Arguments("say int.TryParse(\"|\")", "{", "say int.TryParse($\"{|}\")")]
	[Arguments("say |", "\"{x}\"", "say $\"{x}\"|")]
	[Arguments("say $\"|\"", "{", "say $\"{|}\"")]
	[Arguments("say $\"a |\"", "{x} {y:N2}", "say $\"a {x} {y:N2}|\"")]
	[Arguments("say \"a{\" $\"|\"", "{x}", "say \"a{\" $\"{x}|\"")]
	[Arguments("say \"a}\" $\"|\"", "{{x}}", "say \"a}\" $\"{{x}}|\"")]
	[Arguments("say \"a}|}\"", "}", "say \"a}}|}\"")]
	[Arguments("say |", "$\"{{x}}\"", "say $\"{{x}}\"|")]
	[Arguments("say |", "$$\"\"\"{{x}}\"\"\"", "say $$\"\"\"{{x}}\"\"\"|")]
	[Arguments("say \"a|\"", "{", "say \"a{|\"")]
	[Arguments("say \"|a\"", "{", "say \"{|a\"")]
	[Arguments("say @\"|\"", "{", "say @\"{|\"")]
	[Arguments("-- \"|\"", "{", "-- \"{|\"")]
	[Arguments("say \"a\"|\"b\"", "{", "say \"a\"{|}\"b\"")]
	public async Task A_brace_in_an_empty_string_brings_the_dollar(string entry, string keys, string expected) =>
		await Assert.That(Type(entry, keys)).IsEqualTo(expected);
	/// <summary>
	/// Where a closing one would be in the way, only what is typed goes in: in a string or a comment, where a bracket is text; before a word that is to go in the brackets;
	/// after a word, where a quote is an apostrophe. And a <c>)</c> is not typed over when it closes another bracket, which would leave one open.
	/// </summary>
	[Test]
	[Arguments("say \"a |\"", "(", "say \"a (|\"")]
	[Arguments("-- see |", "(", "-- see (|")]
	[Arguments("-- it|", "'", "-- it'|")]
	[Arguments("say |x", "(", "say (|x")]
	[Arguments("say |x", "\"", "say \"|x")]
	[Arguments("say |\"b\"", "\"", "say \"|\"b\"")]
	[Arguments("say f(g(1|)", ")", "say f(g(1)|)")]
	[Arguments("say f(\")\", g(1|)", ")", "say f(\")\", g(1)|)")]
	[Arguments("say \"(|)\"", ")", "say \"()|)\"")]
	public async Task Elsewhere_only_what_is_typed_goes_in(string entry, string keys, string expected) =>
		await Assert.That(Type(entry, keys)).IsEqualTo(expected);

	/// <summary>
	/// Tab in a call whose help is open goes to the next place: from in a string to after its quote, even over blanks and brackets in it; from in an argument to its end; from there past
	/// the comma and its blanks, or the closing bracket, whichever call's that is. With nothing after the caret it stays, rather than put blanks in the call. At the start of a line, where
	/// arguments go below each other, and in a comment it is not asked to go anywhere, and Tab indents.
	/// </summary>
	[Test]
	[Arguments("File.AppendText(@\"foo    |\")", "File.AppendText(@\"foo    \"|)")]
	[Arguments("File.AppendText(@\"foo\"|)", "File.AppendText(@\"foo\")|")]
	[Arguments("say f(\"a|, (b\", 2)", "say f(\"a, (b\"|, 2)")]
	[Arguments("say f(\"a\"|, 2)", "say f(\"a\", |2)")]
	[Arguments("say f(to|tal * g(1, 2) , 2)", "say f(total * g(1, 2)| , 2)")]
	[Arguments("say f(g(1|), 2)", "say f(g(1)|, 2)")]
	[Arguments("say f(| \"a, b\", 2)", "say f( \"a, b\"|, 2)")]
	[Arguments("say f(\"a\\\"b|c\\\"\")", "say f(\"a\\\"bc\\\"\"|)")]
	[Arguments("say f($\"{x|}\")", "say f($\"{x}|\")")]
	[Arguments("say f(1|", "say f(1|")]
	[Arguments("say f(\"a|", "say f(\"a|")]
	[Arguments("say f(1,|\n\t2)", "say f(1,\n\t2|)")]
	[Arguments("say f(1,\n|2)", null)]
	[Arguments("say f(1, -- a |\n\t2)", null)]
	public async Task Tab_in_a_call_goes_to_the_next_place(string entry, string? expected)
	{
		var caret = entry.IndexOf('|');
		var text = entry.Remove(caret, 1);
		await Assert.That(pairs.NextPlace(text, caret) is { } next ? text.Insert(next, "|") : null).IsEqualTo(expected);
	}
	/// <summary>Enter in the empty brackets of a list adds a line, for a list written over several, though <c>[]</c> is a whole entry. As text in a string they are no list, and Enter runs the entry.</summary>
	[Test]
	[Arguments("x = [|]", true)]
	[Arguments("x = []|", false)]
	[Arguments("x = |[]", false)]
	[Arguments("say \"[|]\"", false)]
	[Arguments("say 1 -- [|]", false)]
	public async Task Only_a_lists_empty_brackets_are_one(string entry, bool expected) =>
		await Assert.That(pairs.IsInEmptyList(entry.Remove(entry.IndexOf('|'), 1), entry.IndexOf('|'))).IsEqualTo(expected);
	/// <summary>Backspace in an empty pair takes both, so that a bracket typed by mistake costs one key. With something in it, or as text in a string, it takes the one character.</summary>
	[Test]
	[Arguments("say f(|)", "say f|")]
	[Arguments("x = [|]", "x = |")]
	[Arguments("say \"|\"", "say |")]
	[Arguments("say $\"{|}\"", "say $\"|\"")]
	[Arguments("say \"a{|}\"", "say \"a|}\"")]
	[Arguments("say f(1|)", "say f(|)")]
	[Arguments("say f()|", "say f(|")]
	[Arguments("say \"(|)\"", "say \"|)\"")]
	[Arguments("say \"a\"|\"b\"", "say \"a|\"b\"")]
	[Arguments("|()", "|()")]
	public async Task Backspace_takes_an_empty_pair(string entry, string expected)
	{
		var caret = entry.IndexOf('|');
		var before = entry.Remove(caret, 1);
		var at = Math.Max(caret - 1, 0);
		var after = pairs.Erased(before, caret, caret == 0 ? before : before.Remove(at, 1));
		await Assert.That(after.Insert(at, "|")).IsEqualTo(expected);
	}
}
