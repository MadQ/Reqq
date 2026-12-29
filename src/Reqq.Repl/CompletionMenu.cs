using Reqq.Hosting;

namespace Reqq.Repl;

/// <summary>When the REPL's completion menu opens by itself, and when it closes again (language design §13, <em>Completion</em>). What it lists, <see cref="ReqqSession.Complete"/> says.</summary>
sealed class CompletionMenu(ReqqSession session)
{
	/// <summary>Whether it opens at the first letter of a word; otherwise only after a dot, and when it is asked for.</summary>
	public bool AsYouType { get; set; } = true;

	/// <summary>How long the user pauses in a word before it opens; not after a dot, where it is what they typed the dot for.</summary>
	public TimeSpan Delay { get; set; }

	/// <summary>Where the word starts for which the user closed it; -1 for none.</summary>
	int dismissed = -1;

	/// <summary>Whether that word had a letter yet; after a dot, or Ctrl+Space, it need not have one.</summary>
	bool dismissedBegun;

	/// <summary>The last answer, as one key asks several times.</summary>
	(string Text, int Caret, IReadOnlyList<ScriptCompletion> Items)? last;

	/// <summary>For a new entry: the session may have changed, and a word closed in the last one is not this one's.</summary>
	public void Reset()
	{
		dismissed = -1;
		last = null;
	}

	/// <summary>What can complete the word before <paramref name="caret"/>.</summary>
	public IReadOnlyList<ScriptCompletion> Items(string text, int caret)
	{
		if (last is not { } known || known.Caret != caret || known.Text != text)
			last = known = (text, caret, session.Complete(text, caret).Items);
		return known.Items;
	}

	/// <summary>The user closed it: it stays so for the rest of the word.</summary>
	public void Dismiss(string text, int caret)
	{
		dismissed = ReqqSession.WordStart(text, caret);
		dismissedBegun = dismissed < caret;
	}

	/// <summary>Before each key: a closed word that has been erased is over, and what is typed in its place is another one.</summary>
	public void BeforeKey(string text, int caret)
	{
		if (dismissedBegun && dismissed == caret && ReqqSession.WordStart(text, caret) == caret)
			dismissed = -1;
	}

	/// <summary>Whether it opens now that <paramref name="typed"/>, the character before <paramref name="caret"/>, was typed.</summary>
	public bool OpensAt(string text, int caret, char typed)
	{
		if (typed == '.')
		{
			// A full stop in a sentence opens nothing. Classify says where strings and comments are, without binding anything.
			foreach (var span in session.Classify(text))
				if (span.Kind is ScriptTextKind.String or ScriptTextKind.Comment && span.Start < caret && caret <= span.Start + span.Length)
					return false;
			dismissed = -1;
			return true;
		}

		// In the middle of a word it would complete the first half of it.
		if (!AsYouType || !IsWord(typed) || caret < text.Length && IsWord(text[caret]))
			return false;
		if (ReqqSession.WordStart(text, caret) == dismissed)
			return false;
		dismissed = -1;
		return Helps(text, caret);
	}

	/// <summary>Whether there is anything to pick for the word: not when it is whole and starts no other, nor where no word has begun, except after a dot.</summary>
	public bool Helps(string text, int caret)
	{
		var word = text.AsSpan(ReqqSession.WordStart(text, caret)..caret);
		if (word.IsEmpty && (caret == 0 || text[caret - 1] != '.'))
			return false;
		foreach (var item in Items(text, caret))
			if (!word.SequenceEqual(item.Text))
				return true;
		return false;
	}

	/// <summary>Whether a typed <c>(</c> picks the marked item: when the word is the start of a name, and not the whole of one.</summary>
	public bool PicksByBracket(string text, int caret)
	{
		var word = text[ReqqSession.WordStart(text, caret)..caret];
		var items = Items(text, caret);
		return word.Length > 0 && items.Any(i => i.Text.StartsWith(word, StringComparison.OrdinalIgnoreCase)) && !items.Any(i => i.Text == word);
	}

	static bool IsWord(char c) => c == '_' || char.IsLetterOrDigit(c);
}
