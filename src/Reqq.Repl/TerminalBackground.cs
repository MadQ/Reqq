using System.Globalization;
using System.Text.RegularExpressions;

namespace Reqq.Repl;

/// <summary>The color behind a terminal's text, and shades of it for the groups of a condition (language design §13).</summary>
readonly partial record struct TerminalBackground(byte Red, byte Green, byte Blue)
{
	/// <summary>The color in a terminal's <paramref name="answer"/> to OSC 11, <c>rgb:1e1e/1e1e/1e1e</c>; null for none.</summary>
	public static TerminalBackground? Parse(string answer)
	{
		return Color.Match(answer) is { Success: true, Groups: var parts } ? new(Part(1), Part(2), Part(3)) : null;

		// One to four hexadecimal digits, of which the largest number is full brightness.
		byte Part(int n) => (byte)(int.Parse(parts[n].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture) * 255 / ((1 << (4 * parts[n].Length)) - 1));
	}

	/// <summary>
	/// The background of a group inside <paramref name="depth"/> others: the terminal's, a step lighter for each where it is dark
	/// and a step darker where it is light. The hue stays, as every part moves the same share of the way to white or
	/// black. Three steps at most: past that the text on it gets hard to read.
	/// </summary>
	/// <remarks>Lighter and darker, not more colorful, as more people can see it (idea 12). A step is a bit larger on a dark background, where the eye tells less apart.</remarks>
	public TerminalBackground Shade(int depth)
	{
		var isDark = 0.299 * Red + 0.587 * Green + 0.114 * Blue < 128;
		var share = Math.Min(depth + 1, 3) * (isDark ? 0.10 : 0.07);
		return new(Toward(Red), Toward(Green), Toward(Blue));

		byte Toward(byte part) => (byte)Math.Round(part + ((isDark ? 255 : 0) - part) * share);
	}

	[GeneratedRegex(@"\]11;rgba?:([0-9a-fA-F]{1,4})/([0-9a-fA-F]{1,4})/([0-9a-fA-F]{1,4})")]
	private static partial Regex Color { get; }
}
