using PrettyPrompt;
using PrettyPrompt.Consoles;
using PrettyPrompt.Completion;
using PrettyPrompt.Documents;
using PrettyPrompt.Highlighting;
using Reqq.Hosting;

namespace Reqq.Repl;

/// <summary>
/// The REPL's line editor at a console (language design §13): PrettyPrompt, with an entry edited
/// whole. Enter runs the entry when it is whole (<see cref="ReqqSession.IsComplete"/>) and adds a
/// line otherwise; Shift+Enter always adds one. The history recalls whole entries and is kept in
/// <c>historyPath</c> between sessions (PrettyPrompt keeps the last 500). The entry is colored as it is typed
/// (<see cref="ReqqSession.Classify"/>), unless the <c>NO_COLOR</c> environment variable is set to anything.
/// A completion list (<see cref="ReqqSession.Complete"/>) opens after a dot, on Ctrl+Space, and on Tab after part
/// of a word; Tab elsewhere indents.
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

		/// <summary>
		/// Enter on an entry that is not whole adds a line, as Shift+Enter does. Tab after part of a word opens the
		/// completion list, as Ctrl+Space does; elsewhere it indents. Neither while the list is open: there both pick
		/// the item.
		/// </summary>
		protected override Task<KeyPress> TransformKeyPressAsync(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			if (completionOpen)
				return Task.FromResult(keyPress);
			if (keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Enter, Modifiers: 0 } && !session.IsComplete(text))
				keyPress = new(new ConsoleKeyInfo('\r', ConsoleKey.Enter, shift: true, alt: false, control: false), null);
			else if (keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Tab, Modifiers: 0 } && caret > 0 && IsWordChar(text[caret - 1]))
				keyPress = new(new ConsoleKeyInfo(' ', ConsoleKey.Spacebar, shift: false, alt: false, control: true), null);
			return Task.FromResult(keyPress);
		}

		// ── Completion ───────────────────────────────────────────────────────────────

		/// <summary>Whether the completion list is open, which changes what Enter and Tab do.</summary>
		bool completionOpen;

		protected override Task CompletionWindowOpenedAsync(string text, int caret, CancellationToken cancellationToken)
		{
			completionOpen = true;
			return Task.CompletedTask;
		}

		protected override Task CompletionWindowClosedAsync(string text, int caret, CancellationToken cancellationToken)
		{
			completionOpen = false;
			return Task.CompletedTask;
		}

		/// <summary>
		/// The list opens by itself after a dot, and on Ctrl+Space (or Tab after part of a word, which becomes it); not
		/// on every letter, which would cover the line while the user types words they know. Nor after a dot in a string
		/// or a comment, a full stop in a sentence: Classify says where those are, without binding anything.
		/// </summary>
		protected override Task<bool> ShouldOpenCompletionWindowAsync(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			if (keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Spacebar, Modifiers: ConsoleModifiers.Control })
				return Task.FromResult(true);
			if (keyPress.ConsoleKeyInfo.KeyChar != '.')
				return Task.FromResult(false);
			// Whether the dot is in the text yet or not, an unclosed string or a comment reaches the caret.
			foreach (var span in session.Classify(text))
				if (span.Kind is ScriptTextKind.String or ScriptTextKind.Comment && span.Start < caret && caret <= span.Start + span.Length)
					return Task.FromResult(false);
			return Task.FromResult(true);
		}

		/// <summary>
		/// The word before the caret, by the rule <see cref="ReqqSession.Complete"/> uses to find it: worked out here,
		/// as PrettyPrompt asks for it as the user types, and Complete binds.
		/// </summary>
		protected override Task<TextSpan> GetSpanToReplaceByCompletionAsync(string text, int caret, CancellationToken cancellationToken)
		{
			var start = caret;
			while (start > 0 && IsWordChar(text[start - 1]))
				start--;
			return Task.FromResult(TextSpan.FromBounds(start, caret));
		}

		static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || char.IsSurrogate(c);

		protected override Task<IReadOnlyList<CompletionItem>> GetCompletionItemsAsync(string text, int caret, TextSpan spanToBeReplaced, CancellationToken cancellationToken)
		{
			var items = new List<CompletionItem>();
			foreach (var item in session.Complete(text, caret).Items)
			{
				FormattedString detail = item.Detail;
				items.Add(new CompletionItem(item.Text, item.Text, getExtendedDescription: _ => Task.FromResult(detail)));
			}
			return Task.FromResult<IReadOnlyList<CompletionItem>>(items);
		}
	}
}
