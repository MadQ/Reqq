using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using PrettyPrompt.Consoles;

namespace Reqq.Repl;

/// <summary>
/// PrettyPrompt's console, which can also ask the terminal for its background color. The answer comes as if it were typed, so it
/// is taken out of the keys here, and what the user typed meanwhile is passed on.
/// </summary>
sealed class AskingConsole : SystemConsole, IConsole
{
	readonly TerminalAnswers answers = new();
	bool isWaiting;

	/// <summary>The terminal's background; null when it didn't say, and then no shade is safe to guess: nobody here knows what its text can be read on.</summary>
	public TerminalBackground? Background { get; private set; }

	/// <summary>Asks for <see cref="Background"/>, where the terminal shows colors of 24 bits: the shades are nothing else.</summary>
	/// <remarks>
	/// The question is OSC 11, which many terminals answer and the others ignore. So one that all of them answer follows it, the
	/// device attributes: once that answer is here, no other is coming, and there is no need to wait. A terminal that
	/// answers neither costs the half second. One that answers later, over a slow connection, is heard when the prompt reads keys.
	/// </remarks>
	public void Ask()
	{
		// Every console of Windows 10 and later has 24 bits, Terminal or not. Elsewhere a terminal says so here.
		if (Console.IsInputRedirected || Console.IsOutputRedirected || !OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("COLORTERM") is not ("truecolor" or "24bit"))
			return;
		Write("\e]11;?\e\\\e[c");
		isWaiting = true;
		var started = Stopwatch.GetTimestamp();
		while (isWaiting && Stopwatch.GetElapsedTime(started) < TimeSpan.FromMilliseconds(500))
			if (base.KeyAvailable)
				Take();
			else
				Thread.Sleep(5);
		answers.Release();
	}

	/// <inheritdoc/>
	public new bool KeyAvailable => answers.Typed.Count > 0 || base.KeyAvailable;

	/// <inheritdoc/>
	public override ConsoleKeyInfo ReadKey(bool intercept)
	{
		while (answers.Typed.Count == 0)
		{
			if (!isWaiting)
				return base.ReadKey(intercept);
			Take();
			// The user's own Esc starts as an answer does, but nothing comes right behind it.
			if (answers.IsInside && !SpinWait.SpinUntil(() => base.KeyAvailable, 50))
				answers.Release();
		}

		return answers.Typed.Dequeue();
	}

	void Take()
	{
		answers.Add(base.ReadKey(intercept: true));
		Background ??= answers.Background;
		isWaiting = !answers.IsComplete;
	}
}

/// <summary>Tells a terminal's answers from the keys a user types: to OSC 11, and to the device attributes, the last one.</summary>
sealed partial class TerminalAnswers
{
	readonly List<ConsoleKeyInfo> held = [];
	readonly StringBuilder text = new();

	/// <summary>The keys that are the user's, in order.</summary>
	public Queue<ConsoleKeyInfo> Typed { get; } = new();

	/// <summary>The color of the answer to OSC 11.</summary>
	public TerminalBackground? Background { get; private set; }

	/// <summary>Whether the last answer is here.</summary>
	public bool IsComplete { get; private set; }

	/// <summary>Whether the keys so far end in what may be the start of an answer.</summary>
	public bool IsInside => held.Count > 0;

	/// <summary>Takes the next key.</summary>
	public void Add(ConsoleKeyInfo key)
	{
		var start = text.Length;
		// .NET reads an escape and a character as Alt with that character, except on Windows.
		if (key.Modifiers.HasFlag(ConsoleModifiers.Alt) && key.KeyChar is ']' or '[' or '\\')
			text.Append('\e');
		text.Append(key.KeyChar);
		if (!Start().IsMatch(text.ToString()) && start > 0)
		{
			// What was held is not an answer, but this key may start one.
			Release();
			Add(key);
			return;
		}

		held.Add(key);
		if (Whole().Match(text.ToString()) is { Success: true } answer)
		{
			Background ??= TerminalBackground.Parse(answer.Value);
			IsComplete |= answer.Value.EndsWith('c');
			held.Clear();
			text.Clear();
		}
		else if (!Start().IsMatch(text.ToString()))
			Release();
	}

	/// <summary>Gives back what was held for the start of an answer.</summary>
	public void Release()
	{
		held.ForEach(Typed.Enqueue);
		held.Clear();
		text.Clear();
	}

	[GeneratedRegex(@"^\e(\]11;[^\a\e]*(\a|\e\\)|\[\?[0-9;]*c)$")]
	private static partial Regex Whole();

	/// <summary>Any start of <see cref="Whole"/>, and all of it.</summary>
	[GeneratedRegex(@"^\e($|\]($|1($|1($|;[^\a\e]*(\a|\e\\?)?$)))|\[($|\?[0-9;]*c?$))")]
	private static partial Regex Start();
}
