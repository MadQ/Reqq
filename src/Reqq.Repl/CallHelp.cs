using Reqq.Hosting;

namespace Reqq.Repl;

/// <summary>
/// Help with a call's arguments in the REPL's editor (language design §13): which overloads PrettyPrompt's pane shows, and in what order. What they are,
/// <see cref="ReqqSession.DescribeCall"/> says.
/// </summary>
/// <remarks>
/// The pane can't be told which overload to mark. It opens with the first of those it is given, asks for them again at every key while it is open, and then shows the one at the
/// same index as before. So the index is followed here, and the overloads are given in an order, theirs but from another start, that has the right one at it.
/// </remarks>
sealed class CallHelp(ReqqSession session)
{
	/// <summary>The index the pane shows.</summary>
	int index;

	/// <summary>The place among the overloads of the first that the pane is given.</summary>
	int first;

	/// <summary>Whether the user went to the overload that is shown, and which call's it is: then it stays while they type on in it.</summary>
	bool isPicked;
	string names = "";

	/// <summary>How far the pane goes on after it has asked, for the key that is handled.</summary>
	int move;

	/// <summary>Whether the pane is open, as far as is known: it asked at the last key, and got something.</summary>
	bool isOpen;

	/// <summary>Whether the user sees it.</summary>
	public bool IsOpen => isOpen;
	/// <summary>The last answer, as one key may ask twice.</summary>
	(string Text, int Caret, ScriptCall? Call)? last;

	/// <summary>For a new entry, for which the session may have changed.</summary>
	public void Reset()
	{
		Close();
		last = null;
	}

	void Close() => (index, isPicked, move, isOpen) = (0, false, 0, false);

	/// <summary>Before each key: <paramref name="move"/> is 1 for one that goes to the next overload, -1 to the one before, else 0, and <paramref name="closes"/> whether it closes the pane.</summary>
	public void BeforeKey(int move, bool closes)
	{
		if (!isOpen || closes)
			Close();
		else
			this.move = move;
		isOpen = false;
	}

	/// <summary>The overloads of the call around <paramref name="caret"/>, in the order the pane needs; none closes it.</summary>
	public IReadOnlyList<ScriptSignature> Items(string text, int caret)
	{
		if (last is not { } known || known.Caret != caret || known.Text != text)
			last = known = (text, caret, session.DescribeCall(text, caret));
		if (known.Call is not { Signatures: var signatures } call)
		{
			Close();
			return [];
		}

		isOpen = true;
		var count = signatures.Count;
		// As the pane does.
		if (index >= count)
			index = 0;
		// By the names, as a generic method's types are known only once an argument is there.
		var names = string.Join('\n', signatures.Select(s => $"{s.Text.AsSpan(0, s.Text.IndexOf('('))}({string.Join(", ", s.Parameters.Select(p => p.Name))})"));
		if (!isPicked || names != this.names || signatures[(first + index) % count].Current is null && move == 0)
			(first, isPicked) = ((call.Current - index + count) % count, false);
		this.names = names;
		if (move != 0)
			(index, isPicked, move) = ((index + move + count) % count, true, 0);
		return first == 0 ? signatures : [.. signatures.Skip(first), .. signatures.Take(first)];
	}
}
