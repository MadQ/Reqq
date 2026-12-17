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
