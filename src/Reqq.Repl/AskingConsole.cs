using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using PrettyPrompt.Consoles;

namespace Reqq.Repl;

/// <summary>
/// PrettyPrompt's console, which can also ask the terminal for its background color. The answer comes as if it were typed, so it
/// is taken out of the keys here, and what the user typed meanwhile is passed on. It can also type Ctrl+Space itself when the user pauses, for a completion
/// list that opens after a delay.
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
		// Half an answer may be here. The rest comes to KeyAvailable or ReadKey.
	}

	/// <summary>Whether the user has typed a key: an answer is none, and who reads one after this said true would wait for the next.</summary>
	public new bool KeyAvailable
	{
		get
		{
			while (isWaiting && base.KeyAvailable)
				Take();
			return answers.Typed.Count > 0 || !isWaiting && base.KeyAvailable;
		}
	}

	/// <summary>The pause after which the next <see cref="ReadKey"/> gives Ctrl+Space; null for none.</summary>
	TimeSpan? pause;

	/// <summary>
	/// Has the next <see cref="ReadKey"/> give Ctrl+Space when the user types nothing for <paramref name="delay"/>. The wait is there, and not where the list opens, as
	/// PrettyPrompt draws a typed letter only after it has asked whether to open the list, and before it reads the next key.
	/// </summary>
	public void AskForListAfter(TimeSpan delay) => pause = delay;

	/// <inheritdoc/>
	public override ConsoleKeyInfo ReadKey(bool intercept)
	{
		if (pause is { } delay)
		{
			pause = null;
			var started = Stopwatch.GetTimestamp();
			while (!KeyAvailable)
			{
				if (Stopwatch.GetElapsedTime(started) >= delay)
					return new(' ', ConsoleKey.Spacebar, shift: false, alt: false, control: true);
				Thread.Sleep(10);
			}
		}

		while (answers.Typed.Count == 0)
		{
			// The user's own Esc starts as an answer does, but nothing comes right behind it. More than that is an answer on its way.
			if (answers.Held > 0 && !SpinWait.SpinUntil(() => base.KeyAvailable, answers.Held == 1 ? 50 : 500))
				answers.Release();
			else if (isWaiting)
				Take();
			else
				return base.ReadKey(intercept);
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

	/// <summary>How many of the last keys may be the start of an answer.</summary>
	public int Held => held.Count;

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
