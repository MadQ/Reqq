namespace Reqq.Hosting;

/// <summary>What a piece of a script's text is, for coloring it (<see cref="ReqqSession.Classify"/>).</summary>
public enum ScriptTextKind
{
	/// <summary>
	/// A word the parser read as a keyword (<c>say</c>, <c>do</c>, <c>as</c>, <c>and</c>), or <c>true</c>,
	/// <c>false</c> or <c>null</c>. Reqq's keywords are not reserved, so a word that is a keyword elsewhere is a
	/// <see cref="Name"/> where it names a variable.
	/// </summary>
	Keyword,

	/// <summary>A name that is not in a type's place: a variable, a constant, a procedure, a member, a label.</summary>
	Name,

	/// <summary>A name in a type's place: after <c>as</c>, in <c>List of int</c> or <c>int?</c>, after <c>is</c>, in <c>use</c>.</summary>
	Type,

	/// <summary>A number.</summary>
	Number,

	/// <summary>A string of any kind, a character, or the text of an interpolated string around its holes.</summary>
	String,

	/// <summary>A comment, <c>--</c> to the end of the line or <c>/* … */</c>.</summary>
	Comment,

	/// <summary>A directive line, <c>#abutment</c>, <c>#checked</c>, <c>#culture</c> or <c>#dijkstra</c>.</summary>
	Directive,

	/// <summary>An operator written with symbols, <c>+</c>, <c>||</c>, <c>=</c>, <c>&lt;=</c>.</summary>
	Operator,
}

/// <summary>A piece of a script's text and what it is (<see cref="ReqqSession.Classify"/>).</summary>
/// <remarks>
/// <see cref="Start"/> and <see cref="Length"/> count UTF-16 characters, as a <see cref="string"/> and editors do.
/// </remarks>
public readonly struct ScriptTextSpan
{
	/// <summary>A piece of <paramref name="length"/> characters from <paramref name="start"/>, which is a <paramref name="kind"/>.</summary>
	public ScriptTextSpan(int start, int length, ScriptTextKind kind)
	{
		Start = start;
		Length = length;
		Kind = kind;
	}

	/// <summary>Where the piece starts, from 0, in UTF-16 characters.</summary>
	public int Start { get; }

	/// <summary>How long the piece is, in UTF-16 characters.</summary>
	public int Length { get; }

	/// <summary>What the piece is.</summary>
	public ScriptTextKind Kind { get; }

	/// <summary>The piece as <c>Keyword 0..3</c>, for a test's message or a debugger.</summary>
	public override string ToString() => $"{Kind} {Start}..{Start + Length}";
}

/// <summary>A group of a condition in a script's text (<see cref="ReqqSession.Groups"/>).</summary>
/// <remarks>
/// <see cref="Start"/> and <see cref="Length"/> count UTF-16 characters, as a <see cref="string"/> and editors do.
/// </remarks>
public readonly struct ScriptTextGroup
{
	/// <summary>A group of <paramref name="length"/> characters from <paramref name="start"/>, inside <paramref name="depth"/> others.</summary>
	public ScriptTextGroup(int start, int length, int depth)
	{
		Start = start;
		Length = length;
		Depth = depth;
	}

	/// <summary>Where the group starts, from 0, in UTF-16 characters.</summary>
	public int Start { get; }

	/// <summary>How long the group is, in UTF-16 characters.</summary>
	public int Length { get; }

	/// <summary>How many other groups it is inside of: 0 for an outermost one.</summary>
	public int Depth { get; }

	/// <summary>The group as <c>0..12 depth 0</c>, for a test's message or a debugger.</summary>
	public override string ToString() => $"{Start}..{Start + Length} depth {Depth}";
}
