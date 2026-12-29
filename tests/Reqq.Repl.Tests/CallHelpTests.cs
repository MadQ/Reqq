using Reqq.Hosting;

namespace Reqq.Repl.Tests;

/// <summary>
/// Which overload the REPL's help with a call shows (<see cref="CallHelp"/>, language design §13). PrettyPrompt's pane, which draws it, needs a console, which a test has not, so
/// <see cref="Pane"/> stands in for it.
/// </summary>
public class CallHelpTests
{
	/// <summary>
	/// What PrettyPrompt 7.0.0's <c>OverloadPane</c> does with a key, and no more: a <c>(</c> or a <c>,</c> opens it at the first overload; while it is open every key asks for
	/// the overloads again and keeps the index, or takes 0 when there are fewer; the arrow keys then move the index, around the ends; Esc, or no overloads, closes it.
	/// </summary>
	sealed class Pane
	{
		readonly CallHelp help = new(new ReqqSession(new ReqqEngine { Output = TextWriter.Null }));
		IReadOnlyList<ScriptSignature>? items;
		int index;

		/// <summary>A key after which the entry is <paramref name="entry"/>, with <c>|</c> for the caret, and what is shown then.</summary>
		public string Key(string entry, int move = 0, bool isEscape = false)
		{
			var caret = entry.IndexOf('|');
			var text = entry.Remove(caret, 1);
			help.BeforeKey(move, isEscape);
			if (isEscape)
				items = null;
			else if (items is null && move == 0 && caret > 0 && text[caret - 1] is '(' or ',')
				Open(0);
			if (items is not null)
			{
				Open(index);
				if (items is not null)
					index = (index + move + items.Count) % items.Count;
			}

			return items is null ? "closed" : items[index].Text;

			void Open(int preferred)
			{
				items = help.Items(text, caret) is { Count: > 0 } found ? found : null;
				index = items is not null && preferred < items.Count ? preferred : 0;
			}
		}
	}

	const string One = "Substring(startIndex as int) as string";
	const string Two = "Substring(startIndex as int, length as int) as string";

	/// <summary>The pane always opens at its first overload, so the one that the arguments fit must come first, and be there again when another argument makes it another one.</summary>
	[Test]
	public async Task The_overload_shown_is_the_one_that_fits()
	{
		var pane = new Pane();
		await Assert.That(pane.Key("\"abc\".Substring(|")).IsEqualTo(One);
		await Assert.That(pane.Key("\"abc\".Substring(1|")).IsEqualTo(One);
		await Assert.That(pane.Key("\"abc\".Substring(1,|")).IsEqualTo(Two);
		await Assert.That(pane.Key("\"abc\".Substring(1|")).IsEqualTo(One);
		await Assert.That(pane.Key("\"abc\".Substring(1)|")).IsEqualTo("closed");
		// Opened by the comma, as after Esc.
		await Assert.That(new Pane().Key("\"abc\".Substring(1,|")).IsEqualTo(Two);
	}

	/// <summary>
	/// The user looks at the overload with two parameters to see what comes next, so it stays while they type the first argument, which fits the other one better. The arrows go
	/// around, as they do in the pane. Esc ends it: opened again, the help is for the arguments that are there.
	/// </summary>
	[Test]
	public async Task The_overload_the_user_went_to_stays()
	{
		var pane = new Pane();
		pane.Key("\"abc\".Substring(|");
		await Assert.That(pane.Key("\"abc\".Substring(|", move: 1)).IsEqualTo(Two);
		await Assert.That(pane.Key("\"abc\".Substring(1|")).IsEqualTo(Two);
		await Assert.That(pane.Key("\"abc\".Substring(12|")).IsEqualTo(Two);
		await Assert.That(pane.Key("\"abc\".Substring(12|", move: 1)).IsEqualTo(One);
		await Assert.That(pane.Key("\"abc\".Substring(12|", move: -1)).IsEqualTo(Two);
		await Assert.That(pane.Key("\"abc\".Substring(12|", isEscape: true)).IsEqualTo("closed");
		await Assert.That(pane.Key("\"abc\".Substring(|")).IsEqualTo(One);
	}

	/// <summary>
	/// An overload that was gone to is that call's. In a call inside it the pane keeps its index, which is another call's now, and the right overload must be at it; and one that has
	/// no parameter for a further argument is of no use any more.
	/// </summary>
	[Test]
	public async Task Another_call_starts_with_its_own()
	{
		var pane = new Pane();
		pane.Key("\"abc\".Substring(|");
		pane.Key("\"abc\".Substring(|", move: 1);
		await Assert.That(pane.Key("\"abc\".Substring(\"b\".PadLeft(|")).IsEqualTo("PadLeft(totalWidth as int) as string");

		pane = new Pane();
		pane.Key("\"abc\".Substring(|");
		pane.Key("\"abc\".Substring(|", move: 1);
		pane.Key("\"abc\".Substring(|", move: 1);
		await Assert.That(pane.Key("\"abc\".Substring(1,|")).IsEqualTo(Two);
	}
}
