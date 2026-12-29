using Reqq.Hosting;

namespace Reqq.Repl;

/// <summary>
/// The brackets and quotes the REPL's editor closes as they are typed (language design §13): <c>(</c> becomes <c>(|)</c>, with <c>|</c> for the caret,
/// the closing one is typed over, and Backspace in an empty pair takes both.
/// </summary>
/// <remarks>
/// Nothing is remembered between keys: what is a pair is read from the text, so an entry from the history or the clipboard is edited as one typed here.
/// What is a string or a comment, <see cref="ReqqSession.Classify"/> says.
/// </remarks>
sealed class Pairs(ReqqSession session)
{
	/// <summary>What <paramref name="text"/> becomes, now that the character before <paramref name="caret"/> has been typed; the caret stays where it is.</summary>
	public string Typed(string text, int caret)
	{
		if (caret < 1 || caret > text.Length)
			return text;
		var typed = text[caret - 1];
		if (typed is not ('(' or '[' or ')' or ']' or '"' or '\''))
			return text;
		var before = text.Remove(caret - 1, 1);
		var at = caret - 1;
		var next = at < before.Length ? before[at] : '\0';
		switch (typed)
		{
			case '(' or '[':
				return EndsHere(next) && !IsText(before, at) ? text.Insert(caret, typed == '(' ? ")" : "]") : text;
			case ')' or ']':
				return next == typed && !IsText(before, at) && IsClosed(before, typed == ')' ? '(' : '[', typed) ? text.Remove(caret, 1) : text;
			default:
				// Over the quote that ends the string, which one after a '\' doesn't.
				if (next == typed && EndsText(before, at))
					return text.Remove(caret, 1);
				// Not after a word, as in "it's", nor after a quote: three start a raw string.
				var previous = at > 0 ? before[at - 1] : '\0';
				return EndsHere(next) && !char.IsLetterOrDigit(previous) && previous is not ('_' or '"' or '\'') && !IsText(before, at) ? text.Insert(caret, typed.ToString()) : text;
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
			('"', '"') or ('\'', '\'') => !IsText(before, caret - 1) && EndsText(before, caret),
			_ => false,
		};
		return isPair ? after.Remove(caret - 1, 1) : after;
	}

	/// <summary>Whether a pair can be put in before <paramref name="next"/>: not when that is part of what the user is about to put in brackets or quotes.</summary>
	static bool EndsHere(char next) => next is '\0' or ' ' or '\t' or '\r' or '\n' or ')' or ']' or '}' or ',' or ';' or '.';

	/// <summary>Whether what is typed at <paramref name="at"/> goes into a string, a character or a comment.</summary>
	bool IsText(string text, int at) => KindAt(text[..at] + "+", at) is ScriptTextKind.String or ScriptTextKind.Comment;

	/// <summary>Whether <paramref name="caret"/> is in the empty brackets of a list, where Enter adds a line though the entry is whole.</summary>
	public bool IsInEmptyList(string text, int caret) => caret > 0 && caret < text.Length && text[caret - 1] == '[' && text[caret] == ']' && !IsText(text, caret - 1);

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
