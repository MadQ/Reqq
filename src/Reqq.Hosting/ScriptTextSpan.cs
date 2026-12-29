using Reqq.Syntax.Parsing;

namespace Reqq.Hosting;

/// <summary>
/// What a piece of a script's text is, for coloring it. The kinds after <see cref="Operator"/> take knowing what the names mean, so
/// only <see cref="ReqqEngine.Classify"/> gives them; to
/// <see cref="ReqqSession.Classify"/> all of them are a <see cref="Name"/>.
/// </summary>
public enum ScriptTextKind
{
	/// <summary>
	/// A word the parser read as a keyword (<c>say</c>, <c>do</c>, <c>as</c>, <c>and</c>), or <c>true</c>,
	/// <c>false</c> or <c>null</c>. Reqq's keywords are not reserved, so a word that is a keyword elsewhere is a
	/// <see cref="Name"/> where it names a variable.
	/// </summary>
	Keyword,

	/// <summary>A name that is not in a type's place: a variable, a parameter, a label, and any of which nothing more is known.</summary>
	Name,

	/// <summary>A name in a type's place: after <c>as</c>, in <c>List of int</c> or <c>int?</c>, after <c>is</c>, in <c>use</c>.</summary>
	Type,

	/// <summary>A number.</summary>
	Number,

	/// <summary>A string of any kind, a character, or the text of an interpolated string around its holes.</summary>
	String,

	/// <summary>A comment, <c>--</c> to the end of the line or <c>/* … */</c>.</summary>
	Comment,

	/// <summary>A directive line, <c>#abutment</c>, <c>#checked</c>, <c>#culture</c>, <c>#dijkstra</c> or <c>#warn</c>.</summary>
	Directive,

	/// <summary>An operator written with symbols, <c>+</c>, <c>||</c>, <c>=</c>, <c>&lt;=</c>.</summary>
	Operator,

	/// <summary>The name of a constant, where it is declared and used.</summary>
	Constant,

	/// <summary>The name of a procedure, where it is declared and used.</summary>
	Procedure,

	/// <summary>The name of a .NET method that is called, <c>Max</c> in <c>Math.Max(1, 2)</c>.</summary>
	Method,

	/// <summary>The name of any other member: a property, a field, an event, a value of an enum.</summary>
	Member,

	/// <summary>A namespace, or a part of one: <c>System</c> in <c>System.Math.Max(1, 2)</c>, <c>System.IO</c> in <c>use System.IO</c>.</summary>
	Namespace,
}

/// <summary>
/// A piece of a script's text and what it is (<see cref="ReqqSession.Classify"/>,
/// <see cref="ReqqEngine.Classify"/>).
/// </summary>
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

	/// <summary>The first <paramref name="count"/> of <paramref name="pieces"/>, as the hosting API has them.</summary>
	internal static ScriptTextSpan[] From(List<TextPiece> pieces, int count)
	{
		var spans = new ScriptTextSpan[count];
		for (var i = 0; i < spans.Length; i++)
			spans[i] = new(pieces[i].Start, pieces[i].Length, Of(pieces[i].Kind));
		return spans;

		static ScriptTextKind Of(TextKind kind) => kind switch
		{
			TextKind.Keyword => ScriptTextKind.Keyword,
			TextKind.Name => ScriptTextKind.Name,
			TextKind.Type => ScriptTextKind.Type,
			TextKind.Number => ScriptTextKind.Number,
			TextKind.String => ScriptTextKind.String,
			TextKind.Comment => ScriptTextKind.Comment,
			TextKind.Directive => ScriptTextKind.Directive,
			TextKind.Operator => ScriptTextKind.Operator,
			TextKind.Constant => ScriptTextKind.Constant,
			TextKind.Procedure => ScriptTextKind.Procedure,
			TextKind.Method => ScriptTextKind.Method,
			TextKind.Member => ScriptTextKind.Member,
			TextKind.Namespace => ScriptTextKind.Namespace,
			_ => throw new InvalidOperationException($"No kind for {kind}."),
		};
	}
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
