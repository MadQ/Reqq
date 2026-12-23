using System.Text.RegularExpressions;
using Reqq.Preview;

/// <summary>
/// The rich text Explorer's preview pane shows for a script. A mistake in it shows a wrong or an empty preview and no error, so
/// the text is read back here with a small reader of the few control words it uses. That Windows loads the previewer, and what
/// it looks like, is a check by hand: it needs the native library and the user's registry.
/// </summary>
public class RtfTests
{
	/// <summary>
	/// The text comes through whole: RTF's own characters (<c>\</c>, <c>{</c>, <c>}</c>), tabs, line ends of both kinds, and
	/// characters outside ASCII, one of them above U+FFFF, which is two UTF-16 characters, and one from U+8000 up, whose number is negative in RTF.
	/// </summary>
	/// <remarks>Digits, blanks and minus signs follow the escapes, as a reader takes those for a part of a control word when the blank that ends it is missing.</remarks>
	[Test]
	[Arguments("say 1")]
	[Arguments("say \"{a}\\\\b\"")]
	[Arguments("x = 1\r\n\t2\n\n -3")]
	[Arguments("say \"é1 日本 語 🏴 豈\" -- à")]
	public async Task The_text_comes_through(string text)
	{
		foreach (var scheme in Enum.GetValues<Scheme>())
			await Assert.That(Read(Rtf.Of(text, scheme)).Text).IsEqualTo(text.Replace("\r\n", "\n"));
	}

	/// <summary>
	/// Each piece has its kind's color, from the parser: the first <c>say</c> is a keyword, and the second a variable's name.
	/// The colors are Visual Studio Code's, light and dark, so a table that is one entry off, which colors everything
	/// wrongly, fails this. A comment after characters outside ASCII checks that the pieces' places are counted in the same unit as the text.
	/// </summary>
	[Test]
	[Arguments("Light", 0x0000FF, 0x000000, 0xA31515, 0x008000)]
	[Arguments("Dark", 0x569CD6, 0xD4D4D4, 0xCE9178, 0x6A9955)]
	public async Task Pieces_have_their_colors(string scheme, int keyword, int name, int text, int comment)
	{
		var (shown, colors) = Read(Rtf.Of("say = 2\nsay say \"é🏴\" -- hi", Enum.Parse<Scheme>(scheme)));

		await Assert.That(colors[shown.IndexOf("say", StringComparison.Ordinal)]).IsEqualTo(name);
		await Assert.That(colors[shown.IndexOf("say say", StringComparison.Ordinal)]).IsEqualTo(keyword);
		await Assert.That(colors[shown.IndexOf("say \"", StringComparison.Ordinal)]).IsEqualTo(name);
		await Assert.That(colors[shown.IndexOf('"')]).IsEqualTo(text);
		await Assert.That(colors[shown.IndexOf("--", StringComparison.Ordinal)]).IsEqualTo(comment);
		await Assert.That(colors[^1]).IsEqualTo(comment);
	}

	/// <summary>
	/// A script reads the same in the pane as it does to <c>reqq</c>, whichever encoding an editor or a shell saved it in:
	/// Windows PowerShell's <c>&gt;</c> writes UTF-16, which read as UTF-8 is a blank between every two letters. The mark at the
	/// start is not a part of the text.
	/// </summary>
	[Test]
	[Arguments("utf-8", false)]
	[Arguments("utf-8", true)]
	[Arguments("utf-16", true)]
	[Arguments("utf-16BE", true)]
	public async Task A_file_is_read_in_its_encoding(string encoding, bool mark)
	{
		var its = System.Text.Encoding.GetEncoding(encoding);

		await Assert.That(Rtf.Decode([.. mark ? its.GetPreamble() : [], .. its.GetBytes("say \"é🏴\"")])).IsEqualTo("say \"é🏴\"");
	}

	/// <summary>
	/// In a contrast theme there are no colors at all, so that Windows' own, which the user chose to be able to read, are used.
	/// </summary>
	[Test]
	public async Task A_contrast_theme_keeps_its_colors()
	{
		var rtf = Rtf.Of("say 1 -- one", Scheme.System);

		await Assert.That(rtf).DoesNotContain(@"\cf").And.DoesNotContain("colortbl");
	}

	/// <summary>
	/// A text over the limit is cut, and says so, and is not cut in the middle of a character of two UTF-16 ones, which would
	/// show as a broken one. The pirate flag's first half is the last that would fit.
	/// </summary>
	[Test]
	public async Task A_long_text_is_cut()
	{
		var text = Read(Rtf.Of("--" + new string('x', Rtf.Longest - 3) + "🏴 end", Scheme.Dark)).Text;

		await Assert.That(text.Length).IsLessThan(Rtf.Longest + 100);
		await Assert.That(text).EndsWith("x\n\n... the rest of the file is not shown");
	}

	/// <summary>
	/// Reads the RTF as a reader does: the text, and each character's color. Knows only what <see cref="Rtf"/> writes: a header
	/// of two groups, control words that end with one blank or a semicolon, and escaped characters.
	/// </summary>
	static (string Text, List<int> Colors) Read(string rtf)
	{
		var table = Regex.Matches(rtf, @"\\red(\d+)\\green(\d+)\\blue(\d+);")
			.Select(color => int.Parse(color.Groups[1].Value) << 16 | int.Parse(color.Groups[2].Value) << 8 | int.Parse(color.Groups[3].Value)).ToArray();
		var body = rtf[rtf.IndexOf(@"\f0\fs20", StringComparison.Ordinal)..];
		var text = new System.Text.StringBuilder();
		List<int> colors = [];
		var current = -1;
		foreach (Match piece in Regex.Matches(body, @"\\u(?<code>-?\d+)\?|\\(?<word>[a-z]+)(?<number>-?\d+)? ?|\\(?<char>[\\{}])|(?<char>[^\\{}])", RegexOptions.Singleline))
		{
			if (piece.Groups["code"] is { Success: true } code)
				Add((char)short.Parse(code.Value));
			else if (piece.Groups["char"] is { Success: true } plain)
				Add(plain.Value[0]);
			else if (piece.Groups["word"].Value is "par" or "tab")
				Add(piece.Groups["word"].Value is "par" ? '\n' : '\t');
			else if (piece.Groups["word"].Value is "cf")
				current = table[int.Parse(piece.Groups["number"].Value) - 1];
		}
		return (text.ToString(), colors);

		void Add(char c)
		{
			text.Append(c);
			colors.Add(current);
		}
	}
}
