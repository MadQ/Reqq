namespace Reqq.Repl.Tests;

/// <summary>
/// The background a terminal says it has, and the shades of it behind a condition's groups (language design §13). Asking the
/// terminal needs one, which a test has not; what is made of its answer is here.
/// </summary>
public class TerminalBackgroundTests
{
	/// <summary>
	/// The forms terminals answer OSC 11 in: four digits a part (xterm, Windows Terminal), two, an <c>rgba</c>, and the answer to
	/// the question after it behind it. One digit <c>f</c> is full brightness, as <c>ffff</c> is, so digits are a share and
	/// not a number. An answer without a color, from a terminal that knows only the second question, is none.
	/// </summary>
	[Test]
	[Arguments("\e]11;rgb:1e1e/2020/ffff\e\\\e[?61;6;7c", "30 32 255")]
	[Arguments("\e]11;rgb:1E/20/ff\a", "30 32 255")]
	[Arguments("\e]11;rgba:0000/8080/ffff/ffff\e\\", "0 128 255")]
	[Arguments("\e]11;rgb:0/f/8\a", "0 255 136")]
	[Arguments("\e[?61;6;7c", "")]
	[Arguments("", "")]
	public async Task The_answer_is_read_in_every_form(string answer, string expected) =>
		await Assert.That(TerminalBackground.Parse(answer) is { } color ? $"{color.Red} {color.Green} {color.Blue}" : "").IsEqualTo(expected);

	/// <summary>
	/// The answers arrive as keys, among those the user types ahead, and only the answers may be taken: here <c>s</c>, the first
	/// answer, <c>a</c>, an Esc of the user's own, <c>[</c> as typed after it, <c>y</c>, and the last answer. Both ways the keys
	/// come are tried: on Windows the escape is a key of its own, elsewhere .NET makes it Alt with the next character.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task What_is_typed_meanwhile_is_kept(bool escapeIsAlt)
	{
		var answers = new TerminalAnswers();
		foreach (var part in new[] { "s", "\e]11;rgb:1e1e/2020/ffff\e\\", "a", "\e", "[", "y", "\e[?61;6;7c" })
			for (var i = 0; i < part.Length; i++)
			{
				var isAlt = escapeIsAlt && part[i] == '\e' && i + 1 < part.Length;
				if (isAlt)
					i++;
				answers.Add(new ConsoleKeyInfo(part[i], default, shift: false, alt: isAlt, control: false));
			}

		await Assert.That(string.Concat(answers.Typed.Select(key => key.KeyChar))).IsEqualTo("sa\e[y");
		await Assert.That(answers.IsComplete).IsTrue();
		await Assert.That(answers.IsInside).IsFalse();
		await Assert.That(answers.Background).IsEqualTo(new TerminalBackground(30, 32, 255));
	}

	/// <summary>
	/// A shade goes away from the background by what can be seen and text can still be read on: on black, on white and on two
	/// themes' colors, each step differs from the one before, is lighter on a dark background and darker on a light one, and
	/// white text on the dark ones or black text on the light ones keeps a contrast of 7 to 1 (WCAG's AAA) on the first,
	/// which nearly every group has, and of 4.5 to 1 (AA) on the third. Deeper groups than that share its shade.
	/// </summary>
	[Test]
	[Arguments(0, 0, 0)]
	[Arguments(12, 12, 12)]
	[Arguments(0, 43, 54)]
	[Arguments(255, 255, 255)]
	[Arguments(253, 246, 227)]
	public async Task A_shade_is_seen_and_read_on(int red, int green, int blue)
	{
		var background = new TerminalBackground((byte)red, (byte)green, (byte)blue);
		var isDark = red < 128;
		var before = Luminance(background);
		for (var depth = 0; depth < 3; depth++)
		{
			var now = Luminance(background.Shade(depth));
			await Assert.That(isDark ? now > before : now < before).IsTrue().Because($"depth {depth}");
			before = now;
			var contrast = isDark ? 1.05 / (now + 0.05) : (now + 0.05) / 0.05;
			await Assert.That(contrast).IsGreaterThan(depth == 0 ? 7 : 4.5);
		}

		await Assert.That(background.Shade(9)).IsEqualTo(background.Shade(2));

		// WCAG's relative luminance.
		static double Luminance(TerminalBackground color)
		{
			return 0.2126 * Linear(color.Red) + 0.7152 * Linear(color.Green) + 0.0722 * Linear(color.Blue);

			static double Linear(byte part) => part / 255.0 is var c && c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
		}
	}
}
