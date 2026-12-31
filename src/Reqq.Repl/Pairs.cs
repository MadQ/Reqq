using Reqq.Hosting;

namespace Reqq.Repl;

/// <summary>
/// The brackets and quotes the REPL's editor closes as they are typed (language design §13): <c>(</c> becomes <c>(|)</c>, with <c>|</c> for the caret,
/// the closing one is typed over, and Backspace in an empty pair takes both. A <c>{</c> in a string that is still empty brings the <c>$</c> it needs.
/// </summary>
/// <remarks>
/// Nothing is remembered between keys: what is a pair is read from the text, so an entry from the history or the clipboard is edited as one typed here.
/// What is a string or a comment, <see cref="ReqqSession.Classify"/> says.
/// </remarks>
sealed class Pairs(ReqqSession session)
{
	/// <summary>What <paramref name="text"/> becomes, now that the character before <paramref name="caret"/> has been typed, and where the caret goes.</summary>
	public (string Text, int Caret) Typed(string text, int caret)
	{
		if (caret < 1 || caret > text.Length)
			return (text, caret);
		var typed = text[caret - 1];
		if (typed is not ('(' or '[' or '{' or ')' or ']' or '}' or '"' or '\''))
			return (text, caret);
		var before = text.Remove(caret - 1, 1);
		var at = caret - 1;
		var next = at < before.Length ? before[at] : '\0';
		switch (typed)
		{
			case '(' or '[':
				return (EndsHere(next) && !IsText(before, at) ? text.Insert(caret, typed == '(' ? ")" : "]") : text, caret);
			case '{':
				// The first thing in a string: one with a value in it, which takes a '$'.
				if (KindOfAll(before, at - 1, 2) && before[at - 1] == '"' && next == '"')
					return (text.Insert(caret, "}").Insert(at - 1, "$"), caret + 1);
				return ((next == '"' || EndsHere(next)) && OpensHole(before, at) ? text.Insert(caret, "}") : text, caret);
			case ')' or ']':
				return (next == typed && !IsText(before, at) && IsClosed(before, typed == ')' ? '(' : '[', typed) ? text.Remove(caret, 1) : text, caret);
			case '}':
				// Over the one that ends a value or its format, which is no text. In the text of a string with a '$' two are typed, and one is there: over it goes the second.
				return (next == typed && (KindAt(before, at) is not (ScriptTextKind.String or ScriptTextKind.Comment) || before[at - 1] == '}' && OpensHole(before, at)) ? text.Remove(caret, 1) : text, caret);
			default:
				// Over the quote that ends the string, which one after a '\' doesn't.
				if (next == typed && EndsText(before, at))
					return (text.Remove(caret, 1), caret);
				// Not after a word, as in "it's", nor after a quote: three start a raw string.
				var previous = at > 0 ? before[at - 1] : '\0';
				return (EndsHere(next) && !char.IsLetterOrDigit(previous) && previous is not ('_' or '"' or '\'') && !IsText(before, at) ? text.Insert(caret, typed.ToString()) : text, caret);
		}
	}

	/// <summary>What <paramref name="after"/> becomes, now that Backspace has taken the character before <paramref name="caret"/> from <paramref name="before"/>.</summary>
	public string Erased(string before, int caret, string after)
	{
		if (caret < 1 || caret >= before.Length || after != before.Remove(caret - 1, 1))
			return after;
		var isPair = (before[caret - 1], before[caret]) switch
		{
			('(', ')') or ('[', ']') => !IsText(before, caret - 1),
			('{', '}') => OpensHole(before, caret - 1),
			('"', '"') or ('\'', '\'') => !IsText(before, caret - 1) && EndsText(before, caret),
			_ => false,
		};
		return isPair ? after.Remove(caret - 1, 1) : after;
	}

	/// <summary>Whether a pair can be put in before <paramref name="next"/>: not when that is part of what the user is about to put in brackets or quotes.</summary>
	static bool EndsHere(char next) => next is '\0' or ' ' or '\t' or '\r' or '\n' or ')' or ']' or '}' or ',' or ';' or '.';

	/// <summary>Whether what is typed at <paramref name="at"/> goes into a string, a character or a comment.</summary>
	bool IsText(string text, int at) => KindAt(text[..at] + "+", at) is ScriptTextKind.String or ScriptTextKind.Comment;

	/// <summary>Whether a <c>{</c> at <paramref name="at"/> is followed by code: in a string with a <c>$</c>, or in no string. Elsewhere it is text, as the second of two is.</summary>
	bool OpensHole(string text, int at) => !IsText(text[..at] + "{", at + 1);

	/// <summary>Whether the <paramref name="length"/> characters at <paramref name="start"/> are a string and all of it, without a <c>$</c> or an <c>@</c>.</summary>
	bool KindOfAll(string text, int start, int length) => session.Classify(text).Any(span => span.Kind == ScriptTextKind.String && span.Start == start && span.Length == length);
	/// <summary>Whether <paramref name="caret"/> is in the empty brackets of a list, where Enter adds a line though the entry is whole.</summary>
	public bool IsInEmptyList(string text, int caret) => caret > 0 && caret < text.Length && text[caret - 1] == '[' && text[caret] == ']' && !IsText(text, caret - 1);

	/// <summary>
	/// Where Tab takes the caret in a call whose help is open: to the end of the string it is in, else to the end of the argument, else past the comma or the closing bracket after that.
	/// Where it is already when nothing comes after it. Null where Tab is to indent: at the start of a line, and in a comment.
	/// </summary>
	public int? NextPlace(string text, int caret)
	{
		var kind = KindAt(text[..caret] + "+", caret);
		if (caret > 0 && text.AsSpan((text.AsSpan(0, caret).LastIndexOf('\n') + 1)..caret).IsWhiteSpace() || kind == ScriptTextKind.Comment)
			return null;
		if (kind == ScriptTextKind.String)
		{
			for (var end = caret; end < text.Length; end++)
				if (text[end] is '"' or '\'' && EndsText(text, end))
					return end + 1;
			return caret;
		}

		// A bracket or a comma in a string or a comment is none.
		var code = text.ToCharArray();
		foreach (var span in session.Classify(text))
			if (span.Kind is ScriptTextKind.String or ScriptTextKind.Comment)
				code.AsSpan(span.Start, span.Length).Fill('_');
		var depth = 0;
		for (var at = caret; at < code.Length; at++)
		{
			if (code[at] is '(' or '[' or '{')
				depth++;
			else if (depth > 0)
				depth -= code[at] is ')' or ']' or '}' ? 1 : 0;
			else if (code[at] is ',' or ')' or ']' or '}')
			{
				var argument = text.AsSpan(caret..at).TrimEnd().Length;
				if (argument > 0)
					return caret + argument;
				at++;
				if (code[at - 1] == ',')
					while (at < code.Length && char.IsWhiteSpace(code[at]))
						at++;
				return at;
			}
		}

		return text.AsSpan(caret).IsWhiteSpace() ? caret : text.AsSpan().TrimEnd().Length;
	}
	/// <summary>Whether the quote at <paramref name="at"/> ends the string that is there.</summary>
	/// <remarks>Two ways to be in one: after a <c>}</c>, which has no kind, only what would come next is text; after the one character of a <c>char</c>, only what is there.</remarks>
	bool EndsText(string text, int at) => at > 0 && (KindAt(text, at - 1) == ScriptTextKind.String || IsText(text, at)) && !IsText(text, at + 1);

	ScriptTextKind? KindAt(string text, int at)
	{
		foreach (var span in session.Classify(text))
			if (span.Start <= at && at < span.Start + span.Length)
				return span.Kind;
		return null;
	}

	/// <summary>Whether each <paramref name="open"/> of the code, not of its strings and comments, has its <paramref name="close"/>.</summary>
	bool IsClosed(string text, char open, char close)
	{
		var code = text.ToCharArray();
		foreach (var span in session.Classify(text))
			if (span.Kind is ScriptTextKind.String or ScriptTextKind.Comment)
				code.AsSpan(span.Start, span.Length).Clear();
		return code.AsSpan().Count(close) >= code.AsSpan().Count(open);
	}
}
