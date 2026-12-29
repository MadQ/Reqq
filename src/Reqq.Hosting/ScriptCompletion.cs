namespace Reqq.Hosting;

/// <summary>What a <see cref="ScriptCompletion"/> names.</summary>
public enum ScriptCompletionKind
{
	/// <summary>A variable of the session.</summary>
	Variable,

	/// <summary>A constant of the session.</summary>
	Constant,

	/// <summary>A procedure of the session.</summary>
	Procedure,

	/// <summary>A keyword: <c>say</c>, <c>do</c>, <c>parse</c>.</summary>
	Keyword,

	/// <summary>A .NET type the script may use: a keyword type such as <c>int</c>, a granted type, or a type nested in one.</summary>
	Type,

	/// <summary>A namespace that holds a type the script may use.</summary>
	Namespace,

	/// <summary>A method, with all its overloads.</summary>
	Method,

	/// <summary>A property.</summary>
	Property,

	/// <summary>A field, a constant of a type or a value of an enum.</summary>
	Field,
}

/// <summary>The brackets that follow the name of a method or a procedure when it is picked.</summary>
enum CallBrackets
{
	/// <summary>None: nothing to call, or a place where it is named and not called.</summary>
	None,

	/// <summary>There is nothing to pass: <c>ToArray()</c>, with the caret after them.</summary>
	Empty,

	/// <summary>The caret goes between them.</summary>
	Arguments,
}

/// <summary>One thing a REPL can offer to complete a word with (<see cref="ReqqSession.Complete"/>).</summary>
/// <param name="text">The word that replaces the one typed.</param>
/// <param name="kind">What it names.</param>
/// <param name="detail">One line about it, as Reqq writes it: a variable's type, a member's signature.</param>
public readonly struct ScriptCompletion(string text, ScriptCompletionKind kind, string detail)
{
	/// <summary>The word that replaces the one typed: a name, without the brackets of a call.</summary>
	public string Text { get; } = text;

	/// <summary>What it names.</summary>
	public ScriptCompletionKind Kind { get; } = kind;

	/// <summary>
	/// One line about it, as Reqq writes it: <c>total as int</c> for a variable, <c>Trim() as string</c> for a method,
	/// with the number of its other overloads, <c>class System.Text.StringBuilder</c> for a type.
	/// </summary>
	public string Detail { get; } = detail;

	/// <summary>
	/// Whether a blank is to follow when the word is picked: after a keyword that something comes after, as in <c>say </c> or <c>default </c>. Not after one that can
	/// end its line, such as <c>end</c> or <c>do</c>, or is a value or a type, such as <c>null</c>.
	/// </summary>
	/// <remarks>
	/// An editor whose list is open as one types takes Enter for a new line only when the item would change nothing: a blank after <c>do</c> would be put in instead.
	/// </remarks>
	public bool TakesBlank => Kind == ScriptCompletionKind.Keyword && !EndsLine
		&& Text is not ("catch" or "do" or "else" or "end" or "exit" or "finally" or "forever" or "iterate" or "leave" or "nop" or "raise" or "return" or "select" or "then" or "trace" or "try" or "warn"
			or "true" or "false" or "null" or "dynamic");

	/// <summary>Whether it can end its line at this place, though elsewhere it doesn't: <c>default</c> in a <c>select</c>, whose clause may be on the next line.</summary>
	internal bool EndsLine { get; init; }

	/// <summary>The brackets it brings where it was offered.</summary>
	internal CallBrackets Brackets { get; init; }

	/// <summary>
	/// What to put in place of the word typed before <paramref name="caret"/> in <paramref name="text"/>, and where the caret goes in it: the word, with its blank
	/// (<see cref="TakesBlank"/>) or the brackets of its call where none are there yet. The caret goes between the brackets, as in <c>TryParse(|)</c>, or after them when there is
	/// nothing to pass, as in <c>ToArray()|</c>.
	/// </summary>
	/// <remarks>
	/// There are no brackets where a method is named and not called: after <c>call</c>, before an <c>of</c>, for a method that needs one, such as <c>OfType</c>, and where a function is
	/// wanted, as in <c>words.Select(int.Parse)</c>.
	/// </remarks>
	/// <param name="text">The text it is picked in.</param>
	/// <param name="caret">Where the caret is, in UTF-16 characters.</param>
	/// <returns>The text, and the caret's place in it, in UTF-16 characters from its start.</returns>
	public (string Text, int Caret) TextAt(string text, int caret)
	{
		ArgumentNullException.ThrowIfNull(text);
		ArgumentOutOfRangeException.ThrowIfNegative(caret);
		// Nor in the middle of a word, whose rest would be cut off.
		var rest = text.AsSpan(Math.Min(caret, text.Length));
		if (rest is ['_', ..] || rest.Length > 0 && char.IsLetterOrDigit(rest[0]))
			return (Text, Text.Length);
		if (TakesBlank && rest is not [' ' or '\t', ..])
			return (Text + " ", Text.Length + 1);
		if (Brackets != CallBrackets.None && rest is not ['(', ..] && !StartsWithOf(rest))
			return (Text + "()", Text.Length + (Brackets == CallBrackets.Arguments ? 1 : 2));
		return (Text, Text.Length);

		// 'xs.Cast of int()'
		static bool StartsWithOf(ReadOnlySpan<char> rest) =>
			rest.TrimStart(" \t") is var word && word.Length < rest.Length && word is ['o', 'f', ..] && (word.Length == 2 || word[2] != '_' && !char.IsLetterOrDigit(word[2]));
	}

	/// <inheritdoc/>
	public override string ToString() => $"{Kind} {Text}: {Detail}";
}

/// <summary>
/// What <see cref="ReqqSession.Complete"/> offers: the word to replace, and what it may be replaced with.
/// </summary>
public sealed class ScriptCompletions
{
	internal ScriptCompletions(int start, int length, IReadOnlyList<ScriptCompletion> items)
	{
		Start = start;
		Length = length;
		Items = items;
	}

	/// <summary>Where the word to replace starts, in UTF-16 characters from the start of the text.</summary>
	public int Start { get; }

	/// <summary>The length of the word to replace, in UTF-16 characters: the part of it before the caret. 0 when none is typed yet.</summary>
	public int Length { get; }

	/// <summary>
	/// What the word may be replaced with, each name once, those that start with the part typed, ignoring case.
	/// Empty where nothing is to be completed: in a string or a comment, in a number, or after a dot whose left side
	/// has no type the script may use.
	/// </summary>
	public IReadOnlyList<ScriptCompletion> Items { get; }
}
