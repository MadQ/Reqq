using System.Diagnostics;
using System.Text.RegularExpressions;
using Reqq.Hosting;
using Reqq.Runtime;

namespace Reqq.Repl;

/// <summary>
/// The REPL's loop (language design §13): reads an entry, from a <see cref="ReplEditor"/> at a console
/// or a line at a time until it is whole (<see cref="ReqqSession.IsComplete"/>), runs it in a
/// <see cref="ReqqSession"/> and reports its errors, until the input ends or an entry runs <c>exit</c>.
/// A line that starts with <c>#</c> and a meta-command's name (<c>#allow</c>, <c>#load</c>,
/// <c>#help</c>, and <c>#address</c> when the host offers it) is run by the loop, not the session, and so is one that starts with <c>!</c>, a command
/// for the platform's shell, when the host runs those (<see cref="Shell"/>).
/// </summary>
/// <remarks>
/// What the entries say goes to the session's engine's <see cref="ReqqEngine.Output"/>. Errors go to the
/// errors writer, as the <c>reqq</c> command writes a script's (<c>(line,column): error ID: message</c>),
/// placed in the entry; a meta-command's are <c>error RQ9001: message</c> and up. <c>#help</c> writes
/// there too: it is the REPL's own text, not what an entry says. Prompts go to the prompts writer, or
/// nowhere when it is null, as for input that is not typed; the editor draws its own.
/// </remarks>
public sealed partial class ReplLoop
{
	readonly ReqqSession session;
	readonly TextWriter errors;
	readonly TextReader? input;
	readonly TextWriter? prompts;
	readonly ReplEditor? editor;

	/// <summary>
	/// What stops the entry or <c>#load</c> that is running (<see cref="CancelEntry"/>); null between them.
	/// Never disposed: a source with no timer holds nothing to free, and a host's Ctrl+C handler may
	/// still be cancelling it on another thread as the entry ends.
	/// </summary>
	CancellationTokenSource? running;

	/// <summary>A loop that reads its entries a line at a time from <paramref name="input"/>.</summary>
	/// <param name="session">The session the entries run in.</param>
	/// <param name="input">Where the entries are read from, a line at a time.</param>
	/// <param name="errors">Where compile-time and run-time errors are written.</param>
	/// <param name="prompts">Where the prompts are written; null for none.</param>
	public ReplLoop(ReqqSession session, TextReader input, TextWriter errors, TextWriter? prompts)
	{
		ArgumentNullException.ThrowIfNull(session);
		ArgumentNullException.ThrowIfNull(input);
		ArgumentNullException.ThrowIfNull(errors);
		this.session = session;
		this.input = input;
		this.errors = errors;
		this.prompts = prompts;
	}

	/// <summary>A loop that reads its entries from <paramref name="editor"/>.</summary>
	/// <param name="session">The session the entries run in.</param>
	/// <param name="editor">The line editor the entries are typed in.</param>
	/// <param name="errors">Where compile-time and run-time errors are written.</param>
	public ReplLoop(ReqqSession session, ReplEditor editor, TextWriter errors)
	{
		ArgumentNullException.ThrowIfNull(session);
		ArgumentNullException.ThrowIfNull(editor);
		ArgumentNullException.ThrowIfNull(errors);
		this.session = session;
		this.editor = editor;
		this.errors = errors;
	}

	/// <summary>
	/// The prompt for the first line of an entry read a line at a time. A loop that reads from a
	/// <see cref="ReplEditor"/> does not use it: the editor's prompt is given to its constructor.
	/// </summary>
	public string Prompt { get; init; } = "reqq> ";

	/// <summary>The prompt for each line after the first, while the entry is not whole; not used with a <see cref="ReplEditor"/> either.</summary>
	public string ContinuationPrompt { get; init; } = "  ... ";

	/// <summary>
	/// Whether an error's ID is written as a link to its page (<see cref="ScriptDiagnostic.HelpLink"/>), with the escape sequence OSC 8:
	/// for a console alone. A terminal that knows no links shows the ID as it is. False by default.
	/// </summary>
	public bool Links { get; init; }
	/// <summary>
	/// Called with the .NET types an entry needs that the engine does not grant, and the namespaces its
	/// <c>use</c> asks for that the engine did not grant as namespaces (<see cref="RunResult.MissingNamespaces"/>),
	/// after its errors are written: a host says there how to grant them (the <c>reqq</c> command names
	/// <c>#allow</c>). Null for nothing.
	/// </summary>
	public Action<IReadOnlyList<Type>, IReadOnlyList<string>>? MissingGrants { get; init; }

	/// <summary>
	/// Called with the errors of an entry or a <c>#load</c>, a line each as they were written, after <see cref="MissingGrants"/>: a host
	/// can say what else would help (the <c>reqq</c> command, how to allow a library). Null for nothing.
	/// </summary>
	public Action<string>? Failed { get; init; }

	/// <summary>
	/// Grants the .NET type or namespace a <c>#allow</c> names, or what else the host lets it name (the <c>reqq</c> command, a library's path), by the name as typed: returns null when it is granted,
	/// or why it cannot be. Null, the default, when the REPL may grant nothing: what its entries may use
	/// is then its host's alone to say, and <c>#allow</c> is an error (RQ9002).
	/// </summary>
	public Func<string, string?>? Allow { get; init; }

	/// <summary>
	/// Adds the address environment a <c>#address</c> names, as the host offers it (the <c>reqq</c> command's
	/// <c>shell</c>): returns null when it is added, or why it cannot be, an error RQ9001. Null, the default, when
	/// the host offers none: <c>#address</c> is then no meta-command, and <c>#help</c> does not list it.
	/// </summary>
	public Func<string, string?>? Address { get; init; }

	/// <summary>
	/// Goes to the folder a <c>#cd</c> names, as typed but for a <c>~</c> at its start, which is the user's own folder: returns null when
	/// <see cref="Folder"/> is that one now, or why not, an error RQ9012. Null, the default, when the host's folder is not the user's to change, as it is a whole
	/// process's: <c>#cd</c> is then no meta-command, and <c>#help</c> does not list it. It takes <see cref="Folder"/> too.
	/// </summary>
	public Func<string, string?>? ChangeFolder { get; init; }

	/// <summary>
	/// The full path of the folder the user is in, asked before each entry, as one may change it too: a <c>#load</c>'s path and the entries' <c>requires</c>
	/// count from it (<see cref="ReqqSession.Folder"/>). The engine's resolvers must have been made for the one it gives first. Null, the default, for the
	/// process's current folder in a <c>#load</c>, and the resolvers' own in a <c>requires</c>.
	/// </summary>
	public Func<string>? Folder { get; init; }

	/// <summary>Where the user was when the loop started, and is now, of <see cref="Folder"/>; null without it.</summary>
	string? startFolder, folder;

	/// <summary>
	/// Runs the command after a <c>!</c> (<c>!git status</c>), the rest of the line as typed, in the platform's shell, and gives its exit code when it has ended; or gives
	/// null and runs nothing while the user has not allowed commands, an error RQ9011. The token is cancelled by <see cref="CancelEntry"/>. Null, the default, when the
	/// host runs none: <c>!</c> then means nothing, and <c>#help</c> does not list it.
	/// </summary>
	public Func<string, CancellationToken, int?>? Shell { get; init; }

	/// <summary>
	/// Whether a Ctrl+C that comes now is for a command of a <c>!</c>. A console gives the key to the command as well, which may go on after it, as an interpreter or an editor
	/// does: so a host's Ctrl+C handler leaves it to the command then, and does not call <see cref="CancelEntry"/>, which would end it. True for a moment after the command
	/// has ended too, until something else runs: the key may have ended it before the host hears of the key.
	/// </summary>
	public bool IsInCommand =>
		Volatile.Read(ref isInCommand) || Volatile.Read(ref running) is null && Volatile.Read(ref commandEnded) is not 0 and var ended && Stopwatch.GetElapsedTime(ended) < TimeSpan.FromSeconds(1);

	bool isInCommand;

	/// <summary>When the last command ended, as <see cref="Stopwatch"/> counts; 0 for none.</summary>
	long commandEnded;

	/// <summary>
	/// Runs <c>#register</c>, given true, and <c>#unregister</c>, given false: whether the platform runs script files with
	/// the host, which says how it went. Null, the default, when the host is no program that could: they are then no
	/// meta-commands, and <c>#help</c> does not list them.
	/// </summary>
	public Action<bool>? Register { get; init; }

	/// <summary>
	/// Stops the entry or <c>#load</c> that is running, from any thread, as a token given to
	/// <see cref="ReqqSession.Run(string, CancellationToken)"/> stops it: it reports RQ1010 where it
	/// stopped, keeps what it assigned, and the loop reads the next entry. For a host's Ctrl+C.
	/// </summary>
	/// <returns>
	/// True when this stopped one; false when none is running, or the one running was already told to
	/// stop and has not, as it waits in a .NET call: a host's Ctrl+C then ends the process.
	/// </returns>
	public bool CancelEntry()
	{
		if (Volatile.Read(ref running) is not { IsCancellationRequested: false } entry)
			return false;
		entry.Cancel();
		return true;
	}

	/// <summary>What <see cref="CancelEntry"/> cancels while an entry or a <c>#load</c> runs, for what a host does for it before its code starts, such as fetching a package; a token that is never cancelled when none runs.</summary>
	public CancellationToken EntryCancellation => Volatile.Read(ref running)?.Token ?? CancellationToken.None;

	/// <summary>Runs entries until the input ends or one runs <c>exit</c> (<see cref="ReqqSession.Ended"/>).</summary>
	/// <returns>The value <c>exit</c> was given; null when there was none, or the input ended.</returns>
	public object? Run()
	{
		if (editor is not null)
			editor.IsCommand = text => ShellCommand(text) is not null;
		startFolder = folder = Folder?.Invoke();
		while (true)
		{
			var text = editor is not null ? editor.ReadEntry() : ReadLines();
			if (text is null)
				return null;
			if (string.IsNullOrWhiteSpace(text))
				continue;
			if (RunEntry(text, out var exitValue))
				return exitValue;
		}
	}

	/// <summary>
	/// The next entry, read a line at a time until it is whole; at the end of the input, what was read of
	/// one, which running reports as unfinished, or null when there is none.
	/// </summary>
	string? ReadLines()
	{
		var entry = new List<string>();
		while (true)
		{
			prompts?.Write(entry.Count == 0 ? Prompt : ContinuationPrompt);
			prompts?.Flush();
			var line = input!.ReadLine();
			if (line is null)
				return entry.Count > 0 ? string.Join('\n', entry) : null;

			entry.Add(line);
			var text = string.Join('\n', entry);
			if (string.IsNullOrWhiteSpace(text))
				return text;

			// A meta-command is a line of its own, whole as it is, and so is a command for the shell.
			if ((entry.Count == 1 && (MetaCommand(text) is not null || ShellCommand(text) is not null)) || session.IsComplete(text))
				return text;
		}
	}

	/// <summary>Runs one entry, or a meta-command, and reports its errors; true when it ran <c>exit</c>.</summary>
	bool RunEntry(string text, out object? exitValue)
	{
		exitValue = null;
		editor?.Suggestions.Clear();
		if (MetaCommand(text) is { } meta)
		{
			RunMetaCommand(meta.Name, meta.Argument, text);
			return false;
		}

		lacking = null;
		FindFolder();
		if (ShellCommand(text) is { } command)
		{
			RunShell(command);
			return false;
		}

		var result = Report(cancellationToken => session.Run(text, cancellationToken));
		SuggestAfter(text, result);
		if (result is null || !session.Ended)
			return false;
		exitValue = result.ExitValue;
		return true;
	}

	/// <summary>The last entry when it did not run for want of an <c>#allow</c>, for the user to run once that is given; else null.</summary>
	string? lacking;

	/// <summary>
	/// Lets Tab bring <paramref name="entry"/> back put right, and says so, when <paramref name="result"/> has errors that can be. Only for one that did not run: again, it would do again
	/// what it did, so one with a warning gets none.
	/// </summary>
	void SuggestAfter(string entry, RunResult? result)
	{
		if (editor is null)
			return;
		if (result is null || result.Ran)
		{
			editor.Suggestions.Clear();
			return;
		}

		if (result.MissingGrants.Count + result.MissingNamespaces.Count > 0 || result.Diagnostics.Any(d => d.Id is "RQ0055" or "RQ0058"))
			lacking = entry;
		editor.Suggestions.AddFixes(entry, result.Diagnostics);
		SaySuggestion();
	}

	void SaySuggestion()
	{
		if (!editor!.Suggestions.IsEmpty)
			errors.WriteLine(Links ? editor.Dim(editor.Suggestions.ToString()) : editor.Suggestions.ToString());
	}
	/// <summary>
	/// Runs <paramref name="run"/> and reports its errors: its diagnostics, or the run-time error it
	/// threw, each where it happened; null when it threw.
	/// </summary>
	RunResult? Report(Func<CancellationToken, RunResult> run)
	{
		RunResult result;
		var cancel = new CancellationTokenSource();
		Volatile.Write(ref running, cancel);
		try
		{
			result = run(cancel.Token);
		}
		catch (Exception e)
		{
			// Reqq's own errors by their ID, a .NET exception by its type's name, each where it happened.
			var (id, message) = e switch
			{
				ReqqException reqq => (reqq.Id, reqq.Description),
				ReqqCanceledException canceled => (canceled.Id, canceled.Description),
				_ => (e.GetType().Name, e.Message),
			};
			var error = ScriptPlace.Of(e) is { } place ? $"{place}: error {id}: {message}" : $"error {id}: {message}";
			WriteError(error);
			if (e is ReqqException failed && failed.MissingGrants.Count + failed.MissingNamespaces.Count > 0)
				MissingGrants?.Invoke(failed.MissingGrants, failed.MissingNamespaces);
			Failed?.Invoke(error);
			return null;
		}
		finally
		{
			Volatile.Write(ref running, null);
		}

		foreach (var diagnostic in result.Diagnostics)
			WriteError(diagnostic.ToString());
		if (result.MissingGrants.Count + result.MissingNamespaces.Count > 0)
			MissingGrants?.Invoke(result.MissingGrants, result.MissingNamespaces);
		if (Failed is not null && !result.Ran)
			Failed(string.Join('\n', result.Diagnostics.Where(d => d.Severity == ScriptSeverity.Error)));
		return result;
	}

	/// <summary>An ID where an error has it: <c>error RQ0100:</c>, and <c>(1,5) RQ0100:</c> in the message of an <c>interpret</c>'s, for the errors of its code.</summary>
	[GeneratedRegex(@"(?<=\b(?:error|warning|info) |\(\d+,\d+\) )RQ\d{4}(?=:)")]
	private static partial Regex IdPattern();

	/// <summary>Writes <paramref name="text"/>, an error or a warning, to the errors writer, with its IDs as links where the host asks for them.</summary>
	void WriteError(string text) =>
		errors.WriteLine(Links ? IdPattern().Replace(text, id => $"\e]8;;{ScriptDiagnostic.HelpLink(id.Value)}\e\\{id.Value}\e]8;;\e\\") : text);

	// ── Meta-commands ───────────────────────────────────────────────────────────

	static readonly string[] metaCommands = ["allow", "load", "help"];

	/// <summary>
	/// The meta-command <paramref name="text"/> starts with, and the rest of its first line; null when it
	/// starts with none. <c>#abutment</c> and any other <c>#</c> word is the language's, for the session, and so is
	/// <c>#address</c> when the host offers no environments (<see cref="Address"/>), <c>#cd</c> when its folder can't be changed (<see cref="ChangeFolder"/>), and <c>#register</c> and
	/// <c>#unregister</c> when it does not register (<see cref="Register"/>), and <c>#complete</c> without an editor.
	/// </summary>
	(string Name, string Argument)? MetaCommand(string text)
	{
		var line = text.AsSpan().TrimStart();
		if (line.Length < 2 || line[0] != '#')
			return null;
		var end = line.IndexOfAny([' ', '\t', '\n', '\r']);
		var name = (end < 0 ? line[1..] : line[1..end]).ToString();
		if (Array.IndexOf(metaCommands, name) < 0 && !(name == "address" && Address is not null)
			&& !(name == "cd" && ChangeFolder is not null && Folder is not null)
			&& !(name is "register" or "unregister" && Register is not null) && !(name == "complete" && editor is not null))
			return null;
		var rest = end < 0 ? ReadOnlySpan<char>.Empty : line[end..];
		var newline = rest.IndexOfAny('\n', '\r');
		return (name, (newline < 0 ? rest : rest[..newline]).Trim().ToString());
	}

	/// <summary>What <paramref name="text"/> has after its <c>!</c>, all its lines; null when it starts with none, or the host runs no commands (<see cref="Shell"/>). No entry of Reqq starts so.</summary>
	string? ShellCommand(string text)
	{
		var line = text.AsSpan().Trim();
		return Shell is not null && line is ['!', .. var command] ? command.Trim().ToString() : null;
	}

	/// <summary>The exit code of a command that Ctrl+C ended: Windows' STATUS_CONTROL_C_EXIT, and elsewhere 128 and the signal's number, SIGINT's 2, as shells have it.</summary>
	static readonly int CtrlC = OperatingSystem.IsWindows() ? unchecked((int)0xC000013A) : 130;
	void RunShell(string command)
	{
		if (command.Length == 0)
		{
			MetaError("RQ9001", "'!' takes the command to run: '!git status'.");
			return;
		}

		if (command.AsSpan().IndexOfAny('\n', '\r') >= 0)
		{
			MetaError("RQ9001", "'!' takes a command of one line: type what follows on a line of its own.");
			return;
		}

		var cancel = new CancellationTokenSource();
		Volatile.Write(ref running, cancel);
		Volatile.Write(ref isInCommand, true);
		try
		{
			if (Shell!(command, cancel.Token) is not { } code)
				MetaError("RQ9011", "'!' runs a command as you, which is not allowed yet: type '#address shell', and then the command again.");
			else if (code == CtrlC)
				// The user knows. Only the line that the console's '^C' is on has to end.
				errors.WriteLine();
			else if (code != 0)
				errors.WriteLine($"exit code {code}");
		}
		catch (OperationCanceledException) when (cancel.IsCancellationRequested)
		{
			MetaError("RQ1010", "The command was stopped.");
		}
		catch (Exception e)
		{
			// Such as a shell that can't be started. The session goes on.
			MetaError(e.GetType().Name, e.Message);
		}
		finally
		{
			Volatile.Write(ref commandEnded, Stopwatch.GetTimestamp());
			Volatile.Write(ref isInCommand, false);
			Volatile.Write(ref running, null);
		}
	}

	void RunMetaCommand(string name, string argument, string text)
	{
		// Only the first line is the command: what follows it would be run by no one.
		var newline = text.AsSpan().TrimStart().IndexOfAny('\n', '\r');
		if (newline >= 0 && !text.AsSpan().TrimStart()[newline..].IsWhiteSpace())
		{
			MetaError("RQ9001", $"'#{name}' is a line of its own: type the entry after it on a line of its own.");
			return;
		}

		switch (name)
		{
			case "allow":
				AllowTypes(argument);
				break;
			case "load":
				Load(argument);
				break;
			case "address":
				AddEnvironment(argument);
				break;
			case "cd":
				GoTo(argument);
				break;
			case "complete":
				Complete(argument);
				break;
			case "register" or "unregister":
				if (argument.Length > 0)
					MetaError("RQ9001", $"'#{name}' takes nothing after it.");
				else
					Register!(name == "register");
				break;
			default:
				var help = Address is null ? Help : Help.Replace("  #load", AddressHelp + "  #load");
				if (ChangeFolder is not null && Folder is not null)
					help = help.Replace("  #load", FolderHelp + "  #load");
				if (Shell is not null)
					help = help.Replace("  exit  ", ShellHelp + "  exit  ");
				errors.WriteLine((Register is null ? help : help.Replace("  #help", RegisterHelp + "  #help")) + (editor is null ? "" : EditorKeys));
				break;
		}
	}

	/// <summary>Sets when the completion list opens, for this session and the next ones; says it when <paramref name="argument"/> is empty.</summary>
	void Complete(string argument)
	{
		if (argument.Length == 0)
		{
			errors.WriteLine(editor!.Completion);
			return;
		}

		if (CompletionSetting.Parse(argument) is not { } setting)
		{
			MetaError("RQ9001", "'#complete' takes 'on', 'off', or 'on' and how long a pause opens the completion list, up to 5 seconds: '#complete on 400ms'.");
			return;
		}

		editor!.Completion = setting;
		if (editor.KeepSettings() is { } problem)
			errors.WriteLine($"That is for this session only, as it could not be kept: {problem}");
	}
	void MetaError(string id, string message) => WriteError($"error {id}: {message}");

	void AllowTypes(string argument)
	{
		if (TypeNames(argument) is not { Count: > 0 } names)
		{
			MetaError("RQ9001", "'#allow' takes the full names of the .NET types or namespaces to grant, separated by blanks, a name with a blank in quotes: '#allow System.IO.File'.");
			return;
		}

		if (Allow is null)
		{
			MetaError("RQ9002", "This REPL grants no types: what its entries may use is its host's to say.");
			return;
		}

		var isRefused = false;
		foreach (var typeName in names)
			if (Allow(typeName) is { } refusal)
			{
				MetaError("RQ9002", refusal);
				isRefused = true;
			}

		if (editor is null || lacking is null || isRefused)
			return;
		editor.Suggest(lacking);
		SaySuggestion();
	}

	/// <summary>
	/// The names in <paramref name="argument"/>, separated by blanks; a name in single or double quotes may
	/// hold blanks, as an assembly-qualified one does (<c>'Acme.Tools, Acme'</c>), and is written so in the
	/// hint for a missing grant. Null when a quote is not closed.
	/// </summary>
	static List<string>? TypeNames(string argument)
	{
		var names = new List<string>();
		var rest = argument.AsSpan().Trim();
		while (!rest.IsEmpty)
		{
			int end;
			if (rest[0] is '\'' or '"')
			{
				end = rest[1..].IndexOf(rest[0]);
				if (end < 0)
					return null;
				names.Add(rest.Slice(1, end).ToString());
				end += 2;
			}
			else
			{
				end = rest.IndexOfAny(' ', '\t');
				if (end < 0)
					end = rest.Length;
				names.Add(rest[..end].ToString());
			}

			rest = rest[end..].TrimStart();
		}

		return names;
	}

	void AddEnvironment(string argument)
	{
		if (argument.Length == 0 || argument.AsSpan().IndexOfAny(' ', '\t') >= 0)
		{
			MetaError("RQ9001", "'#address' takes the name of one address environment to add: '#address shell'.");
			return;
		}

		if (Address!(argument) is { } refusal)
			MetaError("RQ9001", refusal);
	}

	/// <summary>Learns where the user is, for what counts from there; where they were when that can't be said, as in a folder that is gone.</summary>
	void FindFolder()
	{
		try
		{
			folder = Folder?.Invoke();
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
		}

		// None while the user never left: the resolvers count from there, and a host's own may know no folders.
		session.Folder = folder is null || folder == startFolder ? "" : folder;
	}

	/// <summary>Goes to the folder <paramref name="argument"/> names, and says which that is, as no prompt does; says it when there is none.</summary>
	void GoTo(string argument)
	{
		var path = argument is ['"', .. var quoted, '"'] ? quoted : argument;
		if (path is ['~'] or ['~', '/' or '\\', ..])
			path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
		if (path.Length > 0 && ChangeFolder!(path) is { } refusal)
		{
			MetaError("RQ9012", $"cannot go to '{path}': {refusal}");
			return;
		}

		FindFolder();
		errors.WriteLine(folder);
	}

	void Load(string argument)
	{
		var path = argument is ['"', .. var quoted, '"'] ? quoted : argument;
		if (path.Length == 0)
		{
			MetaError("RQ9001", "'#load' takes the path of the script to run: '#load tools.reqq'.");
			return;
		}

		FindFolder();
		string text;
		try
		{
			// In full once the user went elsewhere: the script's own 'requires' go by its path, and the user may leave again. Else as typed, as its errors name it.
			if (folder != startFolder)
				path = Path.GetFullPath(path, folder!);
			text = File.ReadAllText(folder is null ? path : Path.GetFullPath(path, folder));
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			MetaError("RQ9003", $"cannot read '{path}': {e.Message}");
			return;
		}

		// A script's exit ends the script, so the session goes on whatever it ran.
		Report(cancellationToken => session.RunScript(text, path, cancellationToken));
		// What a host suggested is for an entry.
		editor?.Suggestions.Clear();
	}

	/// <summary>What <c>#help</c> says.</summary>
	const string Help = """
		Type Reqq: an entry runs when it is whole, and an expression says its value.
		  #allow <type> …   grant .NET types or namespaces by their full names, a library (.dll) by its
		                    path, or a package as package:Dapper@2.1.35, as --allow does
		  #load <path>      run a script in the session; its variables and procedures stay
		  #help             this list
		  exit              end the REPL
		""";

	/// <summary>The line <c>#help</c> adds for <c>#address</c>, when the host offers environments.</summary>
	const string AddressHelp = "  #address <name>   add an address environment, as --address does\n";

	/// <summary>The line <c>#help</c> adds for <c>#cd</c>, when the host lets its folder be changed.</summary>
	const string FolderHelp = "  #cd <folder>      go to a folder, for what comes after; '#cd' alone says where you are\n";

	/// <summary>The line <c>#help</c> adds for <c>!</c>, when the host runs commands.</summary>
	const string ShellHelp = "  !<command>        run a command in the system's shell, once '#address shell' allows it\n";

	/// <summary>The line <c>#help</c> adds for <c>#register</c>, when the host registers.</summary>
	const string RegisterHelp = "  #register         run .reqq files by their name, on Windows; #unregister takes it back\n";

	/// <summary>
	/// The editor's keys, which <c>#help</c> adds when there is an editor. What Ctrl+C does while an entry
	/// runs is left out: that is the host's to decide (see <see cref="ReplEditor"/>).
	/// </summary>
	const string EditorKeys = """

		Keys: Enter runs a whole entry and adds a line to one that is not; Shift+Enter adds a line;
		Up and Down recall earlier entries; Ctrl+C clears the entry; Ctrl+D (Ctrl+Z on Windows) at an
		empty prompt ends the REPL.
		What can complete a word is listed as you type it: Tab picks the marked one, Up and Down move,
		and Enter picks what you moved to; Esc closes the list. '#complete on 400ms' waits for a pause
		in your typing; '#complete off' lists it only after a dot, and on Ctrl+Space, or Tab after part
		of a word; Enter then picks too. Both are remembered.
		In the brackets of a call you see what it takes: Up and Down go to its other overloads, and
		Esc closes the help. Tab goes on to the end of the string or the argument you are in, then past it.
		After an error that can be put right, Tab on the empty prompt brings the entry back so, to run
		or to change.
		""";
}
