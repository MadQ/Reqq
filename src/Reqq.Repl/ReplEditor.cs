using System.Collections.Immutable;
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
/// (<see cref="ReqqSession.Classify"/>), with a shade of the terminal's background behind the groups of a condition
/// (<see cref="ReqqSession.Groups"/>) where the terminal says what that is, unless the <c>NO_COLOR</c> environment variable is set to anything.
/// A completion list (<see cref="ReqqSession.Complete"/>) opens after a dot, on Ctrl+Space, and on Tab after part
/// of a word; Tab elsewhere indents. A bracket or a quote is closed as it is typed (<see cref="Pairs"/>).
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
	readonly Callbacks callbacks;
	int disposed;

	/// <summary>Starts an editor for <paramref name="session"/>'s entries.</summary>
	/// <param name="session">The session whose <see cref="ReqqSession.IsComplete"/> says when an entry is whole.</param>
	/// <param name="historyPath">The file the history is kept in; null for none kept.</param>
	/// <param name="promptText">The prompt before an entry.</param>
	public ReplEditor(ReqqSession session, string? historyPath, string promptText = "reqq> ")
	{
		ArgumentNullException.ThrowIfNull(session);
		var colors = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));
		var console = new AskingConsole();
		callbacks = new Callbacks(session, colors, console);
		prompt = new Prompt(historyPath, callbacks, console, new PromptConfiguration(prompt: promptText));
		// After PrettyPrompt has set the console up, and before it reads a key.
		if (colors)
			console.Ask();
	}

	/// <summary>The next entry: <c>""</c> when the user cleared it with Ctrl+C, null when the input ended.</summary>
	public string? ReadEntry()
	{
		// No list is open when a read starts, whether or not PrettyPrompt said the last one closed (Ctrl+C with it open).
		callbacks.CompletionOpen = false;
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

	sealed class Callbacks(ReqqSession session, bool colors, AskingConsole console) : PromptCallbacks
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

		/// <summary>The entry's colors; none when the classifier throws, which would otherwise end the REPL (see <see cref="Guarded"/>).</summary>
		protected override Task<IReadOnlyCollection<FormatSpan>> HighlightCallbackAsync(string text, CancellationToken cancellationToken)
		{
			if (!colors)
				return Task.FromResult<IReadOnlyCollection<FormatSpan>>([]);
			return Task.FromResult(Guarded<IReadOnlyCollection<FormatSpan>>(() =>
			{
				var spans = new List<FormatSpan>();
				var groups = console.Background is null ? [] : session.Groups(text);
				if (groups.Count == 0)
				{
					foreach (var span in session.Classify(text))
						if (ColorOf(span.Kind) is { } color)
							spans.Add(new FormatSpan(span.Start, span.Length, color));
					return spans;
				}

				// PrettyPrompt's spans don't overlap, so a group's background is cut where the text's color changes, and a
				// piece of text where a group starts or ends.
				var colorAt = new AnsiColor?[text.Length];
				foreach (var span in session.Classify(text))
					colorAt.AsSpan(span.Start, span.Length).Fill(ColorOf(span.Kind));
				var behind = new AnsiColor?[text.Length];
				// One inside another comes after it, and is painted over it.
				foreach (var group in groups)
				{
					var shade = console.Background!.Value.Shade(group.Depth);
					behind.AsSpan(group.Start, group.Length).Fill(AnsiColor.Rgb(shade.Red, shade.Green, shade.Blue));
				}

				for (int start = 0, end; start < text.Length; start = end)
				{
					for (end = start + 1; end < text.Length && colorAt[end] == colorAt[start] && behind[end] == behind[start];)
						end++;
					if (colorAt[start] is not null || behind[start] is not null)
						spans.Add(new FormatSpan(start, end - start, new ConsoleFormat(colorAt[start], behind[start])));
				}

				return spans;
			}, []));
		}

		static AnsiColor? ColorOf(ScriptTextKind kind) => (int)kind < palette.Length ? palette[(int)kind] : null;

		/// <summary>
		/// <paramref name="work"/>'s result, or <paramref name="fallback"/> when it throws. An exception in a PrettyPrompt
		/// callback escapes <c>ReadLineAsync</c> and ends the REPL, losing the session's variables; colors and completion
		/// only help the typing, so a bug in them, or reflection that fails on a granted type, costs the help and no more.
		/// </summary>
		static T Guarded<T>(Func<T> work, T fallback)
		{
			try
			{
				return work();
			}
			catch (Exception)
			{
				return fallback;
			}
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

		readonly Pairs pairs = new(session);

		/// <summary>The entry before the key that is being handled, for Backspace: what it took is not in the text any more.</summary>
		(string Text, int Caret) before = ("", 0);

		/// <summary>Closes a bracket or a quote that was typed, types over the closing one, and takes the closing one of an empty pair with the other. Nothing of a paste.</summary>
		protected override Task<(string Text, int Caret)> FormatInput(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			var key = keyPress.ConsoleKeyInfo;
			var formatted = text;
			if (key is { Key: ConsoleKey.Backspace, Modifiers: 0 })
				formatted = Guarded(() => pairs.Erased(before.Text, before.Caret, text), text);
			else if (keyPress.PastedText is null && caret > 0 && !char.IsControl(key.KeyChar) && text[caret - 1] == key.KeyChar)
				formatted = Guarded(() => pairs.Typed(text, caret), text);
			return Task.FromResult((formatted, caret));
		}

		/// <summary>
		/// Enter on an entry that is not whole adds a line, as Shift+Enter does, and so does one in the empty brackets of a list. Tab after part of a word that something
		/// can complete opens the completion list, as Ctrl+Space does; elsewhere, in a string, a comment or a number
		/// included, it indents. Neither while the list is open: there both pick the item.
		/// </summary>
		protected override Task<KeyPress> TransformKeyPressAsync(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			before = (text, caret);
			if (CompletionOpen)
				return Task.FromResult(keyPress);
			// Unparsable to the point of throwing: Enter submits, and running the entry reports what is wrong.
			if (keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Enter, Modifiers: 0 }
				&& (caret > 0 && caret < text.Length && text[caret - 1] == '[' && text[caret] == ']' || Guarded(() => !session.IsComplete(text), false)))
				keyPress = new(new ConsoleKeyInfo('\r', ConsoleKey.Enter, shift: true, alt: false, control: false), null);
			else if (keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Tab, Modifiers: 0 } && ReqqSession.WordStart(text, caret) < caret
				// Complete binds, but only on Tab; it says where nothing is to be completed better than a look at the text.
				&& Guarded(() => session.Complete(text, caret).Items.Count > 0, false))
				keyPress = new(new ConsoleKeyInfo(' ', ConsoleKey.Spacebar, shift: false, alt: false, control: true), null);
			return Task.FromResult(keyPress);
		}

		// ── Completion ───────────────────────────────────────────────────────────────

		/// <summary>Whether the completion list is open, which changes what Enter and Tab do. Cleared at each read too (<see cref="ReadEntry"/>).</summary>
		public bool CompletionOpen { get; set; }

		protected override Task CompletionWindowOpenedAsync(string text, int caret, CancellationToken cancellationToken)
		{
			CompletionOpen = true;
			return Task.CompletedTask;
		}

		protected override Task CompletionWindowClosedAsync(string text, int caret, CancellationToken cancellationToken)
		{
			CompletionOpen = false;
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
			return Task.FromResult(Guarded(() =>
			{
				foreach (var span in session.Classify(text))
					if (span.Kind is ScriptTextKind.String or ScriptTextKind.Comment && span.Start < caret && caret <= span.Start + span.Length)
						return false;
				return true;
			}, false));
		}

		/// <summary>
		/// The word before the caret, the one <see cref="ReqqSession.Complete"/> replaces: from
		/// <see cref="ReqqSession.WordStart"/>, which neither parses nor binds, as PrettyPrompt asks for it as the user types.
		/// </summary>
		protected override Task<TextSpan> GetSpanToReplaceByCompletionAsync(string text, int caret, CancellationToken cancellationToken) =>
			Task.FromResult(TextSpan.FromBounds(ReqqSession.WordStart(text, caret), caret));

		/// <summary>What the list was opened with.</summary>
		IReadOnlyList<ScriptCompletion> offered = [];

		/// <summary>Whether a typed <c>(</c> picks the item: the editor puts it in after the name, so the name comes without its brackets.</summary>
		bool pickedByBracket;

		/// <summary>Tab and Enter always pick the marked item. A <c>(</c> does when what is typed is the start of a name offered; after a whole name, or one the list doesn't have, it is only the bracket.</summary>
		protected override Task<bool> ConfirmCompletionCommit(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			pickedByBracket = keyPress.ConsoleKeyInfo.KeyChar == '(';
			var word = text[ReqqSession.WordStart(text, caret)..caret];
			return Task.FromResult(!pickedByBracket || word.Length > 0 && offered.Any(i => i.Text.StartsWith(word, StringComparison.OrdinalIgnoreCase)) && !offered.Any(i => i.Text == word));
		}

		static readonly ImmutableArray<CharacterSetModificationRule> bracketPicks = [new(CharacterSetModificationKind.Add, ['('])];

		/// <summary>What can complete the word; nothing when completion throws (see <see cref="Guarded"/>).</summary>
		protected override Task<IReadOnlyList<CompletionItem>> GetCompletionItemsAsync(string text, int caret, TextSpan spanToBeReplaced, CancellationToken cancellationToken) =>
			Task.FromResult(Guarded<IReadOnlyList<CompletionItem>>(() =>
			{
				var items = new List<CompletionItem>();
				offered = session.Complete(text, caret).Items;
				foreach (var item in offered)
				{
					FormattedString detail = item.Detail;
					items.Add(new CompletionItem(item.Text, item.Text, getExtendedDescription: _ => Task.FromResult(detail),
						getComplexTextEdit: (now, at, _) =>
						{
							var start = ReqqSession.WordStart(now, at);
							var (inserted, caretIn) = pickedByBracket ? (item.Text, item.Text.Length) : item.TextAt(now, at);
							return Task.FromResult(new CompletionEdit(TextSpan.FromBounds(start, at), inserted, newCaret: start + caretIn));
						},
						commitCharacterRules: item.Kind is ScriptCompletionKind.Method or ScriptCompletionKind.Procedure ? bracketPicks : default));
				}
				return items;
			}, []));
	}
}
