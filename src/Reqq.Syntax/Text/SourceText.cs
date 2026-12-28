using System.Buffers;
using System.Text;

namespace Reqq.Syntax.Text;

/// <summary>A Reqq source text: its UTF-8 bytes, and where it came from.</summary>
/// <remarks>
/// Everything in the front end works on UTF-8 bytes; text is decoded only when something asks
/// for a string. Line positions are computed the first time one is asked for.
/// </remarks>
public sealed class SourceText
{
	static readonly SearchValues<byte> newlines = SearchValues.Create("\r\n"u8);

	int[]? lineStarts;

	/// <summary>The parts placed as texts of their own (see <see cref="GetPlace"/>), in the order of their starts; null for none.</summary>
	readonly (int Start, string Path)[]? parts;

	SourceText(string path, ReadOnlyMemory<byte> utf8, (int Start, string Path)[]? parts = null)
	{
		Path = path;
		Utf8 = utf8;
		this.parts = parts;
	}

	/// <summary>The file the text came from, or an empty string.</summary>
	public string Path { get; }

	/// <summary>The text as UTF-8 bytes.</summary>
	public ReadOnlyMemory<byte> Utf8 { get; }

	/// <summary>The length in bytes.</summary>
	public int Length => Utf8.Length;

	/// <summary>Creates a source text from a string.</summary>
	public static SourceText From(string text, string path = "") => new(path, Encoding.UTF8.GetBytes(text));

	/// <summary>
	/// Creates a source text from a string, with <paramref name="parts"/> placed as texts of their own
	/// (<see cref="GetPlace"/>): each from its start, a byte offset at the start of a line, to the next.
	/// A REPL appends the procedures of earlier entries to an entry so, each placed by its name.
	/// </summary>
	public static SourceText From(string text, string path, IReadOnlyList<(int Start, string Path)> parts) =>
		new(path, Encoding.UTF8.GetBytes(text), parts.Count == 0 ? null : [.. parts]);

	/// <summary>A source text of UTF-8 bytes with <paramref name="parts"/> placed as texts of their own: a script and its modules (<see cref="Parsing.Modules"/>).</summary>
	internal static SourceText FromParts(string path, byte[] utf8, (int Start, string Path)[] parts) =>
		new(path, utf8, parts.Length == 0 ? null : parts);

	/// <summary>The parts placed as texts of their own (<see cref="GetPlace"/>), in the order of their starts; empty for none.</summary>
	internal ReadOnlySpan<(int Start, string Path)> Parts => parts;

	/// <summary>The text of the file <paramref name="path"/>, the script's or a module's (<see cref="Parsing.Modules"/>), without the line break that joins it to the next; empty for no such file.</summary>
	public ReadOnlyMemory<byte> GetText(string path)
	{
		if (path == Path)
			return parts is null ? Utf8 : Utf8[..(parts[0].Start - 1)];
		for (var i = 0; i < Parts.Length; i++)
			if (parts![i].Path == path)
				return Utf8[parts[i].Start..(i + 1 < parts.Length ? parts[i + 1].Start - 1 : Length)];
		return default;
	}

	/// <summary>Where the text of the file <paramref name="path"/> starts, the script's or a module's, as <see cref="GetText"/> finds it, in bytes; -1 for no such file.</summary>
	public int StartOf(string path)
	{
		if (path == Path)
			return 0;
		foreach (var part in Parts)
			if (part.Path == path)
				return part.Start;
		return -1;
	}

	/// <summary>Creates a source text from UTF-8 bytes, without copying them.</summary>
	public static SourceText FromUtf8(ReadOnlyMemory<byte> utf8, string path = "") => new(path, utf8);

	/// <summary>The bytes of a span.</summary>
	public ReadOnlySpan<byte> this[TextSpan span] => Utf8.Span.Slice(span.Start, span.Length);

	/// <summary>Decodes a span to a string.</summary>
	public string ToString(TextSpan span) => Encoding.UTF8.GetString(this[span]);

	/// <inheritdoc/>
	public override string ToString() => Encoding.UTF8.GetString(Utf8.Span);

	/// <summary>The line and character of a byte offset.</summary>
	/// <remarks>
	/// The character counts UTF-16 code units from the start of the line, which is what editors
	/// and the language server protocol expect.
	/// </remarks>
	public LinePosition GetLinePosition(int offset)
	{
		// Two threads may both compute the table; they compute the same one, so the race is harmless.
		var starts = lineStarts ??= ComputeLineStarts(Utf8.Span);
		var line = Array.BinarySearch(starts, offset);
		if (line < 0)
			line = ~line - 1;

		var lineText = Utf8.Span[starts[line]..offset];
		return new(line, Encoding.UTF8.GetCharCount(lineText));
	}

	/// <summary>
	/// The path and the line and character of a byte offset, as a host shows them: <see cref="Path"/> and
	/// <see cref="GetLinePosition"/>, except in a part placed as a text of its own, whose path it has
	/// and whose lines it counts from the part's first.
	/// </summary>
	public (string Path, LinePosition Position) GetPlace(int offset)
	{
		var position = GetLinePosition(offset);
		if (parts is null || offset < parts[0].Start)
			return (Path, position);

		var part = parts.Length - 1;
		while (parts[part].Start > offset)
			part--;
		var first = GetLinePosition(parts[part].Start).Line;
		return (parts[part].Path, position with { Line = position.Line - first });
	}

	static int[] ComputeLineStarts(ReadOnlySpan<byte> text)
	{
		var starts = new List<int> { 0 };
		var position = 0;
		while (true)
		{
			var n = text[position..].IndexOfAny(newlines);
			if (n < 0)
				return [.. starts];

			position += n;
			position += text[position] == '\r' && position + 1 < text.Length && text[position + 1] == '\n' ? 2 : 1;
			starts.Add(position);
		}
	}
}

/// <summary>A zero-based line and character in a <see cref="SourceText"/>.</summary>
/// <param name="Line">The zero-based line.</param>
/// <param name="Character">The zero-based character in the line, in UTF-16 code units.</param>
public readonly record struct LinePosition(int Line, int Character)
{
	/// <summary>Formats the position one-based, as compilers report it: <c>(3,14)</c>.</summary>
	public override string ToString() => $"({Line + 1},{Character + 1})";
}
