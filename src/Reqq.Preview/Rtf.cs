using System.Globalization;
using System.Text;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Preview;

/// <summary>
/// A script as rich text, which Windows' own text control shows: the colors come from the parser, so a word is colored as a
/// keyword only where Reqq reads it as one.
/// </summary>
static class Rtf
{
	/// <summary>The longest text that is shown, in UTF-16 characters; the pane is for a look at a file, and must not hang on a large one.</summary>
	public const int Longest = 1_000_000;

	/// <summary>The background of a color scheme.</summary>
	public static int Background(Scheme scheme) => scheme == Scheme.Dark ? 0x1E1E1E : 0xFFFFFF;

	/// <summary>The colors by <see cref="TextKind"/>, after the text's own: those Visual Studio Code has by default.</summary>
	static ReadOnlySpan<int> Light => [0x000000, 0x0000FF, 0x000000, 0x267F99, 0x098658, 0xA31515, 0x008000, 0xAF00DB, 0x000000];

	static ReadOnlySpan<int> Dark => [0xD4D4D4, 0x569CD6, 0xD4D4D4, 0x4EC9B0, 0xB5CEA8, 0xCE9178, 0x6A9955, 0xC586C0, 0xD4D4D4];

	/// <summary>The text of a file, read as <c>reqq</c> reads a script: UTF-8, unless it starts with the mark of another encoding.</summary>
	public static string Decode(byte[] file)
	{
		using var reader = new StreamReader(new MemoryStream(file), Encoding.UTF8);
		return reader.ReadToEnd();
	}

	/// <summary>The rich text of <paramref name="text"/>, all of it ASCII; in <see cref="Scheme.System"/> it has no colors of its own.</summary>
	public static string Of(string text, Scheme scheme)
	{
		var cut = text.Length > Longest;
		if (cut)
			text = text[..(char.IsHighSurrogate(text[Longest - 1]) ? Longest - 1 : Longest)];

		var rtf = new StringBuilder(text.Length * 2 + 512);
		// A tab is four characters of 10-point Consolas (5.5 points each) wide.
		rtf.Append(@"{\rtf1\ansi\deff0\deftab440{\fonttbl{\f0\fmodern Consolas;}}");
		if (scheme != Scheme.System)
		{
			rtf.Append(@"{\colortbl ;");
			foreach (var color in scheme == Scheme.Dark ? Dark : Light)
				rtf.Append(CultureInfo.InvariantCulture, $@"\red{color >> 16}\green{color >> 8 & 0xFF}\blue{color & 0xFF};");
			rtf.Append('}');
		}

		rtf.Append(@"\f0\fs20").Append(scheme == Scheme.System ? " " : @"\cf1 ");
		var at = 0;
		if (scheme != Scheme.System)
			foreach (var piece in TextClassifier.Classify(Parser.Parse(SourceText.From(text))))
			{
				Escape(rtf, text.AsSpan(at, piece.Start - at));
				rtf.Append(CultureInfo.InvariantCulture, $@"\cf{(int)piece.Kind + 2} ");
				Escape(rtf, text.AsSpan(piece.Start, piece.Length));
				rtf.Append(@"\cf1 ");
				at = piece.Start + piece.Length;
			}

		Escape(rtf, text.AsSpan(at));
		if (cut)
			rtf.Append(@"\par\par ... the rest of the file is not shown");
		return rtf.Append('}').ToString();
	}

	static void Escape(StringBuilder rtf, ReadOnlySpan<char> text)
	{
		for (var i = 0; i < text.Length; i++)
			switch (text[i])
			{
				case '\\' or '{' or '}':
					rtf.Append('\\').Append(text[i]);
					break;
				case '\r' when i + 1 < text.Length && text[i + 1] == '\n':
					break;
				case '\n' or '\r':
					rtf.Append(@"\par ");
					break;
				case '\t':
					rtf.Append(@"\tab ");
					break;
				case >= ' ' and < '\x7F':
					rtf.Append(text[i]);
					break;
				case < ' ' or '\x7F':
					rtf.Append(' ');
					break;
				default:
					// A signed number of 16 bits; '?' is what a reader without Unicode would show.
					rtf.Append(CultureInfo.InvariantCulture, $@"\u{(short)text[i]}?");
					break;
			}
	}
}

/// <summary>The colors of the preview: Windows' setting for apps, or its own system colors in a contrast theme.</summary>
enum Scheme
{
	Light,
	Dark,
	System,
}
