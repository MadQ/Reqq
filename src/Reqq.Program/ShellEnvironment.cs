using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Unicode;

namespace Reqq.Programs;

/// <summary>
/// The <c>reqq</c> command's address environments <c>shell</c> and <c>capture</c> (language design §12, #23, #28),
/// granted together with <c>--address shell</c> or the REPL's <c>#address shell</c>: a command runs a program, directly,
/// and its value is the program's exit code, with the program's output as text for <c>capture</c>. A program built with
/// <c>--build</c> has both.
/// </summary>
/// <remarks>
/// The command's text is split into words at blanks, a word in double quotes keeping its blanks; the first word is
/// the program and the others its arguments, passed one by one. A hole of <c>$"…"</c> is part of one word and is never
/// split or read for quotes, so its value cannot become a second argument, a pipe or a <c>;</c>: no platform shell
/// reads the command, which is what keeps §8's rule that a value cannot change what a command says. The program
/// shares the command's standard input, output and error, but for the output <c>capture</c> reads and the input a command
/// gives <c>with input</c>.
/// </remarks>
public static class ShellEnvironment
{
	/// <summary>The environment's name, as <c>address shell</c> and <c>--address shell</c> write it.</summary>
	public const string Name = "shell";

	/// <summary>The name of the environment that gives a program's output too. It runs what <c>shell</c> runs, so the one grant is for both.</summary>
	public const string CaptureName = "capture";

	/// <summary>The handler of the environment <paramref name="name"/>, as a run is given it; null for any other name.</summary>
	public static Delegate? Find(string name) => name switch
	{
		Name => new Func<FormattableString, string?, CancellationToken, Task<int>>(Run),
		CaptureName => new Func<FormattableString, string?, CancellationToken, Task<(int code, string output)>>(Capture),
		_ => null,
	};

	/// <summary>
	/// Runs <paramref name="command"/>'s program and gives its exit code when it ends. A program that cannot be started
	/// fails the task with .NET's exception, which the script may catch, as any handler's failure (§8).
	/// </summary>
	/// <remarks>
	/// A task, which the command waits for as <c>await</c> does (§8): when <paramref name="cancellationToken"/>, the run's,
	/// is cancelled (Ctrl+C, or a host's cancel), that wait ends the run with RQ1010, as for any command, and this kills
	/// the program and everything it started. A synchronous handler could only kill it from a callback on the token,
	/// where a failure to kill would throw into whoever cancelled it.
	/// </remarks>
	public static Task<int> Run(FormattableString command, string? input, CancellationToken cancellationToken) => Run(command, input, output: null, cancellationToken);

	/// <summary>
	/// Runs <paramref name="command"/>'s program as <c>shell</c> does, and gives its exit code and what it wrote to its
	/// standard output, without the line break at the end. The script sees the elements by these names.
	/// </summary>
	public static async Task<(int code, string output)> Capture(FormattableString command, string? input, CancellationToken cancellationToken)
	{
		using var output = new MemoryStream();
		var code = await Run(command, input, output, cancellationToken).ConfigureAwait(false);
		return (code, Text(output.GetBuffer().AsSpan(0, (int)output.Length)));
	}

	/// <summary>
	/// A program's output as text: UTF-8, without a BOM, or what the console's code page makes of it when it is not valid
	/// UTF-8, as many Windows programs write in that. One line break at the end is the last line's end, not part of the text.
	/// </summary>
	static string Text(ReadOnlySpan<byte> output)
	{
		if (output.StartsWith(Encoding.UTF8.Preamble))
			output = output[Encoding.UTF8.Preamble.Length..];
		if (output.EndsWith("\n"u8))
			output = output[..^(output.EndsWith("\r\n"u8) ? 2 : 1)];
		return (Utf8.IsValid(output) ? Encoding.UTF8 : Console.OutputEncoding).GetString(output);
	}

	/// <summary>
	/// Runs <paramref name="command"/>'s program, with <paramref name="input"/> as its standard input when that is not null, and its
	/// standard output copied to <paramref name="output"/> when that is not null.
	/// </summary>
	static async Task<int> Run(FormattableString command, string? input, Stream? output, CancellationToken cancellationToken)
	{
		var words = Words(command);
		if (words.Count == 0)
			throw new ArgumentException("A shell command names the program to run, and its arguments after it: address shell \"git status\".");

		var start = new ProcessStartInfo(ProgramPath(words[0])) { UseShellExecute = false, RedirectStandardInput = input is not null, RedirectStandardOutput = output is not null };
		for (var i = 1; i < words.Count; i++)
			start.ArgumentList.Add(words[i]);
		return await Run(start, input, output, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Runs <paramref name="line"/> in the platform's own shell, cmd.exe or <c>sh</c>, and gives its exit code: the REPL's <c>!</c> (language design §13). So it has
	/// pipes, redirects and the shell's own commands, which a script's <c>address shell</c> has not.
	/// </summary>
	/// <remarks>For a line its user typed, whole, and nothing else: a value put into one could run a command of its own, which is why a script's goes without a shell.</remarks>
	public static Task<int> RunLine(string line, CancellationToken cancellationToken)
	{
		ProcessStartInfo start;
		if (OperatingSystem.IsWindows())
			// '/s' takes the outer quotes off and leaves the rest as it was typed. Not an ArgumentList, whose quoting cmd doesn't read.
			start = new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{line}\"");
		else
			start = new("/bin/sh", ["-c", line]);
		start.UseShellExecute = false;
		return Run(start, input: null, output: null, cancellationToken);
	}

	/// <summary>Starts <paramref name="start"/>, with <paramref name="input"/> and <paramref name="output"/> where it redirects them, and gives its exit code when it ends.</summary>
	static async Task<int> Run(ProcessStartInfo start, string? input, Stream? output, CancellationToken cancellationToken)
	{
		// Output written before the program starts must reach the stream first. Console.Out flushes at every write
		// when redirected; at a console nothing is held.
		Console.Out.Flush();
		Console.Error.Flush();
		using var process = Process.Start(start)!;
		try
		{
			// Written while its output is read, as a program may write before it has read everything. Not waited for: a
			// program may end without reading it all.
			if (input is not null)
				_ = Feed(process, input);
			// Read while the program runs: one that fills the pipe would otherwise wait for a reader, and never end.
			var copied = output is null ? Task.CompletedTask : process.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken);
			var exited = process.WaitForExitAsync(cancellationToken);
			// A copy that fails, as on output too long to hold, leaves nobody reading, so the program would never end: it is looked at first.
			if (await Task.WhenAny(copied, exited).ConfigureAwait(false) == copied)
				await copied.ConfigureAwait(false);
			await exited.ConfigureAwait(false);
			await copied.WaitAsync(cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			// Cancelled, or the output could not be read: nobody waits for the program any more.
			Kill(process);
			throw;
		}

		return process.ExitCode;

		// Never fails: a program that ended, or closed its input, before it read everything is no error, as in a shell's pipe.
		static async Task Feed(Process process, string input)
		{
			try
			{
				// The stream, not the writer: UTF-8 without a BOM, whatever the console's code page is.
				var stream = process.StandardInput.BaseStream;
				await using (stream.ConfigureAwait(false))
					await stream.WriteAsync(Encoding.UTF8.GetBytes(input)).ConfigureAwait(false);
			}
			catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or UnauthorizedAccessException)
			{
			}
		}

		static void Kill(Process process)
		{
			try
			{
				process.Kill(entireProcessTree: true);
			}
			// It ended meanwhile, or a process of its tree could not be ended: nothing more to do for a run that stopped.
			catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException or NotSupportedException)
			{
			}
		}
	}

	/// <summary>
	/// The file the program <paramref name="name"/> is: a name with a folder in it as written, from the current folder
	/// when relative; a bare name from the folders of <c>PATH</c> alone, in their order, as a POSIX shell finds it. On
	/// Windows a bare name is an <c>.exe</c> or a <c>.com</c>, with that extension added when it has none, and a batch
	/// file is refused.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>Process.Start</c> would look in the command's own folder and the current folder before <c>PATH</c> (Windows'
	/// <c>CreateProcess</c>, and .NET's search on Unix), so <c>git</c> in a cloned repository could run the repository's
	/// own <c>git</c>. Given the full path, it runs that file.
	/// </para>
	/// <para>
	/// A <c>.bat</c> or <c>.cmd</c> file runs through cmd.exe, which reads its arguments as cmd's own text, so a hole's
	/// value could run a command there (§8): one is refused, and a script that means it writes <c>cmd /c</c> and the
	/// quoting for cmd itself.
	/// </para>
	/// </remarks>
	static string ProgramPath(string name)
	{
		var path = Path.IsPathRooted(name) || name.AsSpan().IndexOfAny(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) >= 0
			? Path.GetFullPath(name)
			: OnPath(name) ?? throw new Win32Exception(2, $"There is no program '{name}' in the folders of PATH.");
		if (OperatingSystem.IsWindows() && Path.GetExtension(path).ToLowerInvariant() is ".bat" or ".cmd")
			throw new ArgumentException($"'{name}' is a batch file, which cmd.exe runs, reading its arguments as cmd's own text: write 'cmd /c {name} …' if that is meant, and quote for cmd.");
		return path;

		static string? OnPath(string name)
		{
			string[] names = !OperatingSystem.IsWindows() ? [name] : Path.HasExtension(name) ? [name, name + ".exe", name + ".com"] : [name + ".exe", name + ".com"];
			foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
				foreach (var file in names)
				{
					// Windows' PATH may quote a folder with a blank in it.
					var candidate = Path.Combine(folder.Trim('"'), file);
					if (File.Exists(candidate) && (OperatingSystem.IsWindows()
						|| (File.GetUnixFileMode(candidate) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0))
						return candidate;
				}

			return null;
		}
	}

	/// <summary>
	/// The words of <paramref name="command"/>: its format split at blanks and tabs, a word in double quotes keeping
	/// its blanks, with each hole's value, formatted in the invariant culture as the hole says, put in whole. A word
	/// that holds a hole is a word even when its value is empty, as <c>-m {message}</c> passes an empty message. A list, as
	/// in <c>git {args}</c>, is a word for each of its values, none for an empty one, as bash's <c>"$@"</c> is.
	/// </summary>
	/// <exception cref="ArgumentException">A quote is not closed, or a list has text or quotes around it.</exception>
	internal static List<string> Words(FormattableString command)
	{
		var format = command.Format;
		var arguments = command.GetArguments();
		List<string> words = [];
		var word = new StringBuilder();
		bool inWord = false, quoted = false;
		for (var i = 0; i < format.Length; i++)
		{
			var c = format[i];
			if (c is '{' or '}' && i + 1 < format.Length && format[i + 1] == c)
			{
				// A brace the script wrote, doubled in the format.
				word.Append(c);
				inWord = true;
				i++;
			}
			else if (c == '{')
			{
				var end = format.IndexOf('}', i);
				if (ListOf(format.AsSpan(i + 1, end - i - 1), arguments) is { } list)
				{
					// With text around it, which argument that text goes with is anyone's guess.
					if (inWord || quoted || end + 1 < format.Length && format[end + 1] is not (' ' or '\t'))
						throw new ArgumentException($"A list in a shell command gives an argument for each of its values, so it is a word of its own, with blanks around it: {format}");
					foreach (var value in list)
						words.Add(string.Format(CultureInfo.InvariantCulture, "{0}", value));
					i = end;
					continue;
				}

				word.Append(Hole(format.AsSpan(i + 1, end - i - 1), arguments));
				inWord = true;
				i = end;
			}
			else if (c == '"')
			{
				quoted = !quoted;
				inWord = true;
			}
			else if (c is ' ' or '\t' && !quoted)
			{
				if (inWord)
					words.Add(word.ToString());
				word.Clear();
				inWord = false;
			}
			else
			{
				word.Append(c);
				inWord = true;
			}
		}

		if (quoted)
			throw new ArgumentException($"A shell command's quote is not closed: {format}");
		if (inWord)
			words.Add(word.ToString());
		return words;
	}

	/// <summary>The value of the hole <paramref name="hole"/> when it is a list, an array or any other sequence but a string; null when it is one value, or has a format.</summary>
	static System.Collections.IEnumerable? ListOf(ReadOnlySpan<char> hole, object?[] arguments) =>
		int.TryParse(hole, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && arguments[index] is System.Collections.IEnumerable list and not (string or IFormattable) ? list : null;
	/// <summary>The value of the hole <paramref name="hole"/> (<c>0</c>, <c>0,8</c>, <c>0:N2</c>) as text.</summary>
	static string Hole(ReadOnlySpan<char> hole, object?[] arguments)
	{
		var colon = hole.IndexOf(':');
		var spec = colon < 0 ? hole : hole[..colon];
		var comma = spec.IndexOf(',');
		var index = int.Parse(comma < 0 ? spec : spec[..comma], CultureInfo.InvariantCulture);
		var layout = string.Concat("{0", hole[(comma < 0 ? spec.Length : comma)..], "}");
		return string.Format(CultureInfo.InvariantCulture, layout, arguments[index]);
	}
}
