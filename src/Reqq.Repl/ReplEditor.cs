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
/// A completion list (<see cref="ReqqSession.Complete"/>) opens as a word is typed (<see cref="CompletesAsYouType"/>), after a dot, on Ctrl+Space, and on Tab after part
/// of a word; in a call whose help is open Tab goes on to the next place (<see cref="Pairs.NextPlace"/>), and on an empty prompt it brings the last entry put right (<see cref="Suggest"/>);
/// elsewhere it indents. A bracket or a quote is closed as it is typed (<see cref="Pairs"/>). A call's <c>(</c> and <c>,</c> open help with its arguments
/// (<see cref="ReqqSession.DescribeCall"/>).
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
	readonly SettingsFile? settings;
	readonly bool colors;
	int disposed;

	/// <summary>Starts an editor for <paramref name="session"/>'s entries.</summary>
	/// <param name="session">The session whose <see cref="ReqqSession.IsComplete"/> says when an entry is whole.</param>
	/// <param name="historyPath">The file the history is kept in; null for none kept.</param>
	/// <param name="promptText">The prompt before an entry.</param>
	/// <param name="settingsPath">The text file that keeps what the user sets with <c>#complete</c>, read here; null for none kept.</param>
	public ReplEditor(ReqqSession session, string? historyPath, string promptText = "reqq> ", string? settingsPath = null)
	{
		ArgumentNullException.ThrowIfNull(session);
		colors = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));
		var console = new AskingConsole();
		callbacks = new Callbacks(session, colors, console);
		if (settingsPath is not null)
		{
			settings = new(settingsPath);
			Completion = settings.Read(Completion);
		}

		prompt = new Prompt(historyPath, callbacks, console, new PromptConfiguration(
			// Not Enter, which would then never be asked about: see TransformKeyPressAsync.
			keyBindings: new KeyBindings(commitCompletion: new([new(ConsoleKey.Tab)]), triggerOverloadList: new([new('('), new(',')])), prompt: promptText));
		// After PrettyPrompt has set the console up, and before it reads a key.
		if (colors)
			console.Ask();
	}

	/// <summary>
	/// Whether the completion list opens at the first letter of a word; true by default. Enter then runs the entry though the list is open, unless the user moved in
	/// it. When false, the list opens after a dot and when it is asked for, and Enter picks the marked item. The loop's <c>#complete</c> sets it.
	/// </summary>
	public bool CompletesAsYouType
	{
		get => callbacks.Menu.AsYouType;
		set => callbacks.Menu.AsYouType = value;
	}

	/// <summary>
	/// How long the user pauses in a word before the list opens by itself; zero, for at once, by default. After a dot it opens at once whatever this is, and an open
	/// list follows the typing without a delay. The loop's <c>#complete on 400ms</c> sets it.
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">It is negative, or longer than five seconds.</exception>
	public TimeSpan CompletionDelay
	{
		get => callbacks.Menu.Delay;
		set
		{
			ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
			ArgumentOutOfRangeException.ThrowIfGreaterThan(value, CompletionSetting.Longest);
			callbacks.Menu.Delay = value;
		}
	}

	/// <summary>Whether a text is a command for the platform's shell (<see cref="ReplLoop.Shell"/>): no Reqq, so it is not colored, completed or closed, and Enter runs it as it is.</summary>
	internal Func<string, bool> IsCommand { set => callbacks.IsCommand = value; }

	/// <summary>Both together, as <c>#complete</c> says and sets them; one without a delay leaves that as it is.</summary>
	internal CompletionSetting Completion
	{
		get => new(CompletesAsYouType, CompletionDelay);
		set => (CompletesAsYouType, CompletionDelay) = (value.AsYouType, value.Delay ?? CompletionDelay);
	}

	/// <summary>Keeps what the user set for the next session, where the host gave a file for it.</summary>
	/// <returns>Why it could not be kept; null when it was, or there is no file.</returns>
	internal string? KeepSettings()
	{
		try
		{
			settings?.Write(Completion);
			return null;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return e.Message;
		}
	}

	/// <summary>
	/// Lets Tab put <paramref name="entry"/> on the next prompt while it is empty, for the user to run or change; a line above the prompt says so. For a host that knows what an entry
	/// that did not run lacks, from within the loop's <see cref="ReplLoop.Failed"/>: the <c>reqq</c> command gives the <c>#allow</c>.
	/// </summary>
	/// <param name="entry">The whole entry, or meta-command. It is shown as it is, so it must not hold what a stranger wrote.</param>
	public void Suggest(string entry)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(entry);
		Suggestions.Add(FirstLine(entry), entry);
	}

	/// <summary>What Tab puts on the empty prompt. The loop clears it before each entry.</summary>
	internal Suggestions Suggestions => callbacks.Suggestions;

	/// <summary><paramref name="text"/> in the color of a comment, for a line that is no error; as it is under <c>NO_COLOR</c>.</summary>
	internal string Dim(string text) => colors ? $"\e[90m{text}\e[39m" : text;

	internal static string FirstLine(string entry) => entry.IndexOf('\n') is var end and >= 0 ? entry[..end].TrimEnd() + " …" : entry;

	/// <summary>The next entry: <c>""</c> when the user cleared it with Ctrl+C, null when the input ended.</summary>
	public string? ReadEntry()
	{
		// No list is open when a read starts, whether or not PrettyPrompt said the last one closed (Ctrl+C with it open).
		callbacks.CompletionOpen = false;
		callbacks.Menu.Reset();
		callbacks.Help.Reset();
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
		/// <summary>As the editor's.</summary>
		public Func<string, bool> IsCommand { get; set; } = _ => false;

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
			if (!colors || IsCommand(text))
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

		/// <summary>What Tab makes of the entry in place of the blanks PrettyPrompt puts in, for <see cref="FormatInput"/>, which comes after them; null for the blanks.</summary>
		(string Text, int Caret)? tabbed;

		/// <summary>As the editor's.</summary>
		public Suggestions Suggestions { get; } = new();
		/// <summary>Closes a bracket or a quote that was typed, types over the closing one, and takes the closing one of an empty pair with the other. Nothing of a paste.</summary>
		protected override Task<(string Text, int Caret)> FormatInput(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			if (tabbed is { } instead)
			{
				tabbed = null;
				return Task.FromResult(instead);
			}

			if (IsCommand(text))
				return Task.FromResult((text, caret));
			var key = keyPress.ConsoleKeyInfo;
			var formatted = text;
			if (key is { Key: ConsoleKey.Backspace, Modifiers: 0 })
				formatted = Guarded(() => pairs.Erased(before.Text, before.Caret, text), text);
			else if (keyPress.PastedText is null && caret > 0 && !char.IsControl(key.KeyChar) && text[caret - 1] == key.KeyChar)
				return Task.FromResult(Guarded(() => pairs.Typed(text, caret), (text, caret)));
			return Task.FromResult((formatted, caret));
		}

		/// <summary>
		/// Enter on an entry that is not whole adds a line, as Shift+Enter does, and so does one in the empty brackets of a list. Tab after part of a word that something
		/// can complete opens the completion list, as Ctrl+Space does; elsewhere, in a string, a comment or a number
		/// included, it indents, but for an empty prompt with something to suggest, and a call whose help is open. While the list is open Tab picks the item, and PrettyPrompt doesn't ask here. Enter does if the user moved in the list, or had to
		/// ask for it; a list that opened by itself doesn't change what Enter means.
		/// </summary>
		protected override Task<KeyPress> TransformKeyPressAsync(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			before = (text, caret);
			seen = before;
			tabbed = null;
			var isTab = !CompletionOpen && keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Tab, Modifiers: 0 } && keyPress.PastedText is null;
			var isHelpOpen = Help.IsOpen;
			Menu.BeforeKey(text, caret);
			// The open list has these keys before the help does.
			Help.BeforeKey(CompletionOpen ? 0 : keyPress.ConsoleKeyInfo switch
			{
				{ Key: ConsoleKey.DownArrow, Modifiers: 0 } or { Key: ConsoleKey.N, Modifiers: ConsoleModifiers.Control } => 1,
				{ Key: ConsoleKey.UpArrow, Modifiers: 0 } or { Key: ConsoleKey.P, Modifiers: ConsoleModifiers.Control } => -1,
				_ => 0,
			}, closes: !CompletionOpen && keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Escape, Modifiers: 0 });
			if (CompletionOpen)
			{
				var key = keyPress.ConsoleKeyInfo;
				if (key is not { Key: ConsoleKey.Enter, Modifiers: 0 })
				{
					moved = key is { Key: ConsoleKey.UpArrow or ConsoleKey.DownArrow, Modifiers: 0 } or { Key: ConsoleKey.P or ConsoleKey.N, Modifiers: ConsoleModifiers.Control };
					if (key.Key == ConsoleKey.Escape)
						Menu.Dismiss(text, caret);
					return Task.FromResult(keyPress);
				}

				if (moved || !Menu.AsYouType)
					return Task.FromResult(new KeyPress(new ConsoleKeyInfo('\t', ConsoleKey.Tab, shift: false, alt: false, control: false), null));
			}

			if (isTab && Suggestions.Next(text) is { } suggested)
			{
				tabbed = (suggested, suggested.Length);
				return Task.FromResult(keyPress);
			}

			if (IsCommand(text))
				return Task.FromResult(keyPress);

			// Unparsable to the point of throwing: Enter submits, and running the entry reports what is wrong.
			if (keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Enter, Modifiers: 0 }
				&& Guarded(() => pairs.IsInEmptyList(text, caret) || !session.IsComplete(text), false))
				keyPress = new(new ConsoleKeyInfo('\r', ConsoleKey.Enter, shift: true, alt: false, control: false), null);
			else if (isTab && ReqqSession.WordStart(text, caret) < caret
				// Complete binds, but only on Tab; it says where nothing is to be completed better than a look at the text. In a call a whole word is done with.
				&& Guarded(() => isHelpOpen ? Menu.Helps(text, caret) : Menu.Items(text, caret).Count > 0, false))
				keyPress = new(new ConsoleKeyInfo(' ', ConsoleKey.Spacebar, shift: false, alt: false, control: true), null);
			else if (isTab && isHelpOpen && Guarded(() => pairs.NextPlace(text, caret), null) is { } next)
				tabbed = (text, next);
			return Task.FromResult(keyPress);
		}

		// ── Help with a call ─────────────────────────────────────────────────────────

		/// <summary>Which overloads the help shows.</summary>
		public CallHelp Help { get; } = new(session);

		/// <summary>What the call at the caret takes, with the parameter marked that the argument is for; nothing when that throws (see <see cref="Guarded"/>).</summary>
		protected override Task<(IReadOnlyList<OverloadItem>, int ArgumentIndex)> GetOverloadsAsync(string text, int caret, CancellationToken cancellationToken) =>
			Task.FromResult(Guarded<(IReadOnlyList<OverloadItem>, int)>(() => (IsCommand(text) ? [] : [.. Help.Items(text, caret).Select(Shown)], 0), ([], 0)));

		/// <summary>Bold and underlined, which is no color, so <c>NO_COLOR</c> keeps it.</summary>
		static OverloadItem Shown(ScriptSignature signature)
		{
			var text = signature.Current is { } current && signature.Parameters[current] is var parameter
				? new FormattedString(signature.Text, new FormatSpan(parameter.Start, parameter.Length, new ConsoleFormat(Bold: true, Underline: true)))
				: new FormattedString(signature.Text);
			return new(text, FormattedString.Empty, FormattedString.Empty, []);
		}

		// ── Completion ───────────────────────────────────────────────────────────────

		/// <summary>Whether the completion list is open, which changes what Enter and Tab do. Cleared at each read too (<see cref="ReadEntry"/>).</summary>
		public bool CompletionOpen { get; set; }

		/// <summary>When the list opens by itself and closes again.</summary>
		public CompletionMenu Menu { get; } = new(session);

		/// <summary>Whether the last key moved in the open list, so that Enter picks what the user went to.</summary>
		bool moved;

		/// <summary>The entry when <see cref="GetSpanToReplaceByCompletionAsync"/> was last asked, or the key came: with another, the key has changed it, or moved the caret.</summary>
		(string Text, int Caret) seen = ("", 0);

		/// <summary>Whether the open list is to close: the next items it asks for are none.</summary>
		bool closes;

		/// <summary>The word before the key changed the entry.</summary>
		TextSpan wordBefore;

		protected override Task CompletionWindowOpenedAsync(string text, int caret, CancellationToken cancellationToken)
		{
			CompletionOpen = true;
			moved = closes = false;
			seen = (text, caret);
			return Task.CompletedTask;
		}

		protected override Task CompletionWindowClosedAsync(string text, int caret, CancellationToken cancellationToken)
		{
			CompletionOpen = false;
			return Task.CompletedTask;
		}

		/// <summary>
		/// The list opens on Ctrl+Space (or Tab after part of a word, which becomes it), and by itself where <see cref="CompletionMenu.OpensAt"/> says.
		/// </summary>
		protected override Task<bool> ShouldOpenCompletionWindowAsync(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			if (IsCommand(text))
				return Task.FromResult(false);
			if (keyPress.ConsoleKeyInfo is { Key: ConsoleKey.Spacebar, Modifiers: ConsoleModifiers.Control })
				return Task.FromResult(true);
			var typed = keyPress.ConsoleKeyInfo.KeyChar;
			var opens = Guarded(() => Menu.OpensAt(text, caret, typed), false);
			if (opens && typed != '.' && Menu.Delay > TimeSpan.Zero)
			{
				console.AskForListAfter(Menu.Delay);
				return Task.FromResult(false);
			}

			return Task.FromResult(opens);
		}

		/// <summary>
		/// The word before the caret, the one <see cref="ReqqSession.Complete"/> replaces: from
		/// <see cref="ReqqSession.WordStart"/>, which neither parses nor binds.
		/// </summary>
		/// <remarks>
		/// PrettyPrompt asks before a key and after it while the list is open, and what it does with the two answers is the only say there is in the open list. It closes
		/// the list when both ends of the span differ, and it asks for the items again when the ones it has are none, which the list it was given can become; when it gets
		/// none, it closes too. Without this it would keep the items that don't match any more, below those that do, and a dot would close the list instead of listing
		/// the members.
		/// </remarks>
		protected override Task<TextSpan> GetSpanToReplaceByCompletionAsync(string text, int caret, CancellationToken cancellationToken)
		{
			var word = TextSpan.FromBounds(ReqqSession.WordStart(text, caret), caret);
			if (seen == (text, caret))
			{
				wordBefore = word;
				return Task.FromResult(word);
			}

			var isEdited = text != seen.Text;
			seen = (text, caret);
			if (isEdited && word.IsEmpty && caret > 0 && text[caret - 1] == '.' && Guarded(() => Menu.OpensAt(text, caret, '.'), false))
			{
				listed.Clear();
				// From where the last one started, so that the list stays open; Item knows what the word is.
				return Task.FromResult(TextSpan.FromBounds(Math.Min(wordBefore.Start, caret), caret));
			}

			if (isEdited && word.Start == wordBefore.Start && Guarded(() => Menu.Helps(text, caret), false))
			{
				listed.Clear();
				return Task.FromResult(word);
			}

			listed.Clear();
			closes = true;
			return Task.FromResult(word);
		}

		/// <summary>What PrettyPrompt was given last, and goes on using: emptied, it is asked for again.</summary>
		List<CompletionItem> listed = [];

		/// <summary>Whether a typed <c>(</c> picks the item: the editor puts it in after the name, so the name comes without its brackets.</summary>
		bool pickedByBracket;

		/// <summary>Tab always picks the marked item. A <c>(</c> does when what is typed is the start of a name offered; after a whole name, or one the list doesn't have, it is only the bracket.</summary>
		protected override Task<bool> ConfirmCompletionCommit(string text, int caret, KeyPress keyPress, CancellationToken cancellationToken)
		{
			pickedByBracket = keyPress.ConsoleKeyInfo.KeyChar == '(';
			return Task.FromResult(!pickedByBracket || Guarded(() => Menu.PicksByBracket(text, caret), false));
		}

		static readonly ImmutableArray<CharacterSetModificationRule> bracketPicks = [new(CharacterSetModificationKind.Add, ['('])];

		/// <summary>An item ranked by the word before the caret, and not by the span PrettyPrompt was given, which after a dot is longer (<see cref="GetSpanToReplaceByCompletionAsync"/>).</summary>
		sealed class Item(string text, CompletionItem.GetExtendedDescriptionHandler detail, CompletionItem.GetComplexTextEditHandler edit, ImmutableArray<CharacterSetModificationRule> rules)
			: CompletionItem(text, text, getExtendedDescription: detail, commitCharacterRules: rules, getComplexTextEdit: edit)
		{
			public override int GetCompletionItemPriority(string text, int caret, TextSpan spanToBeReplaced) =>
				base.GetCompletionItemPriority(text, caret, TextSpan.FromBounds(ReqqSession.WordStart(text, caret), caret));
		}

		/// <summary>What can complete the word; nothing when completion throws (see <see cref="Guarded"/>).</summary>
		protected override Task<IReadOnlyList<CompletionItem>> GetCompletionItemsAsync(string text, int caret, TextSpan spanToBeReplaced, CancellationToken cancellationToken) =>
			Task.FromResult(Guarded<IReadOnlyList<CompletionItem>>(() =>
			{
				var items = listed = [];
				if (closes || IsCommand(text))
					return items;
				foreach (var item in Menu.Items(text, caret))
				{
					FormattedString detail = item.Detail;
					items.Add(new Item(item.Text, _ => Task.FromResult(detail),
						(now, at, _) =>
						{
							var start = ReqqSession.WordStart(now, at);
							var (inserted, caretIn) = pickedByBracket ? (item.Text, item.Text.Length) : item.TextAt(now, at);
							return Task.FromResult(new CompletionEdit(TextSpan.FromBounds(start, at), inserted, newCaret: start + caretIn));
						},
						item.Kind is ScriptCompletionKind.Method or ScriptCompletionKind.Procedure ? bracketPicks : default));
				}
				return items;
			}, []));
	}
}
