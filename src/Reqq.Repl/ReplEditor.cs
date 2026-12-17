using PrettyPrompt;
using PrettyPrompt.Consoles;
using PrettyPrompt.Highlighting;
using Reqq.Hosting;

namespace Reqq.Repl;

/// <summary>
/// The REPL's line editor at a console (language design §13): PrettyPrompt, with an entry edited
/// whole. Enter runs the entry when it is whole (<see cref="ReqqSession.IsComplete"/>) and adds a
/// line otherwise; Shift+Enter always adds one. The history recalls whole entries and is kept in
/// <c>historyPath</c> between sessions (PrettyPrompt keeps the last 500). The entry is colored as it is typed
/// (<see cref="ReqqSession.Classify"/>), unless the <c>NO_COLOR</c> environment variable is set to anything.
/// </summary>
/// <remarks>
/// For a console whose standard input and output are not redirected: PrettyPrompt draws on standard
/// output. Ctrl+C at the prompt clears the entry; Ctrl+D, or Ctrl+Z on Windows, at an empty prompt
/// ends the input.
/// <para>
/// Ctrl+C while an entry runs is the host's to decide. PrettyPrompt adds a
/// <see cref="Console.CancelKeyPress"/> handler that cancels it (for a cancellation token it signals,
/// which nothing in Reqq reads yet), and keeps it for the life of the process, after
/// <see cref="Dispose"/> too. A host that wants Ctrl+C to end the process, as the <c>reqq</c> command
/// does, adds a handler of its own after creating the editor: handlers run in the order they were
/// added, so the last one's <see cref="ConsoleCancelEventArgs.Cancel"/> decides.
/// </para>
/// </remarks>
public sealed class ReplEditor : IDisposable
{
	readonly Prompt prompt;
	int disposed;

	/// <summary>Starts an editor for <paramref name="session"/>'s entries.</summary>
	/// <param name="session">The session whose <see cref="ReqqSession.IsComplete"/> says when an entry is whole.</param>
	/// <param name="historyPath">The file the history is kept in; null for none kept.</param>
	/// <param name="promptText">The prompt before an entry.</param>
	public ReplEditor(ReqqSession session, string? historyPath, string promptText = "reqq> ")
	{
		ArgumentNullException.ThrowIfNull(session);
		var colors = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));
		prompt = new Prompt(historyPath, new Callbacks(session, colors), console: null, new PromptConfiguration(prompt: promptText));
	}

	/// <summary>The next entry: <c>""</c> when the user cleared it with Ctrl+C, null when the input ended.</summary>
	public string? ReadEntry()
	{
		var result = prompt.ReadLineAsync().GetAwaiter().GetResult();
		if (result is EndOfInput)
			return null;
		return result.IsSuccess ? result.Text : "";
	}

	/// <summary>
	/// Gives the console back as PrettyPrompt found it, and saves the history. Once only: a host may
	/// call it from its Ctrl+C handler, before the process ends, as well as when the loop is done.
	/// </summary>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref disposed, 1) == 0)
			prompt.DisposeAsync().AsTask().GetAwaiter().GetResult();
	}

	/// <summary>The result of Ctrl+D or Ctrl+Z at an empty prompt.</summary>
	sealed class EndOfInput() : KeyPressCallbackResult("", null);

	sealed class Callbacks(ReqqSession session, bool colors) : PromptCallbacks
	{
		/// <summary>
		/// Each kind's color, by <see cref="ScriptTextKind"/>; null for none. The terminal's sixteen colors, not fixed
		/// ones, so the user's theme decides what they look like, on a dark background or a light one; yellow, which a
		/// light one washes out, is not used. Names and operators keep the text's own color.
		/// </summary>
		static readonly AnsiColor?[] palette =
		[
			AnsiColor.BrightBlue,       // Keyword
			null,                       // Name
			AnsiColor.Cyan,             // Type
			AnsiColor.Magenta,          // Number
			AnsiColor.Green,            // String
			AnsiColor.BrightBlack,      // Comment
			AnsiColor.BrightMagenta,    // Directive
			null,                       // Operator
		];

		protected override Task<IReadOnlyCollection<FormatSpan>> HighlightCallbackAsync(string text, CancellationToken cancellationToken)
		{
			if (!colors)
				return Task.FromResult<IReadOnlyCollection<FormatSpan>>([]);
			var spans = new List<FormatSpan>();
			foreach (var span in session.Classify(text))
				if ((int)span.Kind < palette.Length && palette[(int)span.Kind] is { } color)
					spans.Add(new FormatSpan(span.Start, span.Length, color));
			return Task.FromResult<IReadOnlyCollection<FormatSpan>>(spans);
		}

		protected override IEnumerable<(KeyPressPattern Pattern, KeyPressCallbackAsync Callback)> GetKeyPressCallbacks()
		{
			yield return (new(ConsoleModifiers.Control, ConsoleKey.D), End);
			if (OperatingSystem.IsWindows())
				yield return (new(ConsoleModifiers.Control, ConsoleKey.Z), End);
		}

		/// <summary>Ends the input at an empty prompt, as the end of a file does; elsewhere the key does nothing.</summary>
		static Task<KeyPressCallbackResult?> End(string text, int caret, CancellationToken cancellationToken) =>
			Task.FromResult<KeyPressCallbackResult?>(text.Length == 0 ? new EndOfInput() : null);

		/// <summary>Enter on an entry that is not whole adds a line, as Shift+Enter does.</summary>
		protected override Task<KeyPress> TransformKeyPressAsync(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			if (keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Enter, Modifiers: 0 } && !session.IsComplete(text))
				keyPress = new(new ConsoleKeyInfo('\r', ConsoleKey.Enter, shift: true, alt: false, control: false), null);
			return Task.FromResult(keyPress);
		}
	}
}
