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

	SourceText(string path, ReadOnlyMemory<byte> utf8)
	{
		Path = path;
		Utf8 = utf8;
	}

	/// <summary>The file the text came from, or an empty string.</summary>
	public string Path { get; }

	/// <summary>The text as UTF-8 bytes.</summary>
	public ReadOnlyMemory<byte> Utf8 { get; }

	/// <summary>The length in bytes.</summary>
	public int Length => Utf8.Length;

	/// <summary>Creates a source text from a string.</summary>
	public static SourceText From(string text, string path = "") => new(path, Encoding.UTF8.GetBytes(text));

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
