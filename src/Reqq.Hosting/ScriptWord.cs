using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>A piece of a script's text, by its lines and columns, as editors count them.</summary>
public sealed class ScriptRange
{
	ScriptRange(string path, LinePosition start, LinePosition end)
	{
		Path = path;
		Line = start.Line + 1;
		Column = start.Character + 1;
		EndLine = end.Line + 1;
		EndColumn = end.Character + 1;
	}

	/// <summary>The path of the file it is in: a module's, or the path given with the script, which may be empty.</summary>
	public string Path { get; }

	/// <summary>The line it starts on, from 1.</summary>
	public int Line { get; }

	/// <summary>The column it starts at, from 1, in UTF-16 characters.</summary>
	public int Column { get; }

	/// <summary>The line it ends on, from 1.</summary>
	public int EndLine { get; }

	/// <summary>The column after its last character, from 1, in UTF-16 characters.</summary>
	public int EndColumn { get; }

	/// <summary>The form compilers use, which editors and build logs link to the place: <c>hello.reqq(3,5)</c>.</summary>
	public override string ToString() => $"{Path}({Line},{Column})";

	/// <summary>The same place, with the file's path spelled as <paramref name="path"/>.</summary>
	internal ScriptRange In(string path) => path == Path ? this : new(path, new(Line - 1, Column - 1), new(EndLine - 1, EndColumn - 1));

	internal static ScriptRange Of(SourceText source, TextSpan span)
	{
		var (path, start) = source.GetPlace(span.Start);
		// One that ends where its file does ends where the next begins, when that one is a module's.
		var end = source.GetPlace(span.End) is var (endPath, at) && endPath == path && at.Line >= start.Line ? at : start;
		return new(path, start, end);
	}
}

/// <summary>What a word of a script means (<see cref="ReqqEngine.Describe"/>).</summary>
public sealed class ScriptWord
{
	internal ScriptWord(ScriptRange place, string detail, ScriptRange? definition)
	{
		Place = place;
		Detail = detail;
		Definition = definition;
	}

	/// <summary>Where the word is.</summary>
	public ScriptRange Place { get; }

	/// <summary>
	/// What it means, in one line, as Reqq would write it: <c>total as int</c>, the first line of a procedure or a constant,
	/// <c>string.ToUpper() as string (+1 overload)</c>, <c>class System.Text.StringBuilder</c>.
	/// </summary>
	public string Detail { get; }

	/// <summary>
	/// The name where the script, or a module of it, declares it. For a variable, that is the first place that gives it a value.
	/// <see langword="null"/> for what no script declares: a type, a namespace, a member, or a name the host exposes.
	/// </summary>
	public ScriptRange? Definition { get; }
}

/// <summary>Every place a script, its modules and the others given with it name one variable, constant, procedure, parameter or label (<see cref="ReqqEngine.FindReferences"/>).</summary>
public sealed class ScriptReferences
{
	internal ScriptReferences(IEnumerable<ScriptRange> places, ScriptRange? definition)
	{
		Places = [.. places];
		Definition = definition;
	}

	/// <summary>Where the name is, the one that declares it included: those in the script first, then those in each other file, each in the order of its text.</summary>
	public IReadOnlyList<ScriptRange> Places { get; }

	/// <summary>
	/// The place that declares it, as <see cref="ScriptWord.Definition"/>. <see langword="null"/> for a variable that is exposed and that nothing gives a
	/// value, which is an error.
	/// </summary>
	public ScriptRange? Definition { get; }
}

/// <summary>A procedure or a constant in the outline of a script (<see cref="ReqqEngine.Outline"/>).</summary>
public sealed class ScriptOutlineItem
{
	internal ScriptOutlineItem(string name, ScriptTextKind kind, string detail, ScriptRange place, ScriptRange namePlace, IReadOnlyList<ScriptOutlineItem> items)
	{
		Name = name;
		Kind = kind;
		Detail = detail;
		Place = place;
		NamePlace = namePlace;
		Items = items;
	}

	/// <summary>Its name.</summary>
	public string Name { get; }

	/// <summary><see cref="ScriptTextKind.Procedure"/> or <see cref="ScriptTextKind.Constant"/>.</summary>
	public ScriptTextKind Kind { get; }

	/// <summary>The first line of it: <c>procedure add(a as int, b as int) as int</c>.</summary>
	public string Detail { get; }

	/// <summary>Where the whole of it is, a procedure with its <c>end</c>.</summary>
	public ScriptRange Place { get; }

	/// <summary>Where its name is.</summary>
	public ScriptRange NamePlace { get; }

	/// <summary>The procedures and constants in it, in the order they are written.</summary>
	public IReadOnlyList<ScriptOutlineItem> Items { get; }
}
