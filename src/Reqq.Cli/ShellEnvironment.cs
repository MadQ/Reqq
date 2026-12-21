using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

/// <summary>
/// The <c>reqq</c> command's address environment <c>shell</c> (language design §12, #23), granted with
/// <c>--address shell</c> or the REPL's <c>#address shell</c>: a command runs a program, directly, and its value is
/// the program's exit code.
/// </summary>
/// <remarks>
/// The command's text is split into words at blanks, a word in double quotes keeping its blanks; the first word is
/// the program and the others its arguments, passed one by one. A hole of <c>$"…"</c> is part of one word and is never
/// split or read for quotes, so its value cannot become a second argument, a pipe or a <c>;</c>: no platform shell
/// reads the command, which is what keeps §8's rule that a value cannot change what a command says. The program
/// shares the command's standard input, output and error.
/// </remarks>
static class ShellEnvironment
{
	/// <summary>The environment's name, as <c>address shell</c> and <c>--address shell</c> write it.</summary>
	public const string Name = "shell";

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
	public static async Task<int> Run(FormattableString command, CancellationToken cancellationToken)
	{
		var words = Words(command);
		if (words.Count == 0)
			throw new ArgumentException("A shell command names the program to run, and its arguments after it: address shell \"git status\".");

		var start = new ProcessStartInfo(ProgramPath(words[0])) { UseShellExecute = false };
		for (var i = 1; i < words.Count; i++)
			start.ArgumentList.Add(words[i]);

		// Output written before the program starts must reach the stream first. Console.Out flushes at every write
		// when redirected; at a console nothing is held.
		Console.Out.Flush();
		Console.Error.Flush();
		using var process = Process.Start(start)!;
		try
		{
			await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			Kill(process);
			throw;
		}

		return process.ExitCode;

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
	/// that holds a hole is a word even when its value is empty, as <c>-m {message}</c> passes an empty message.
	/// </summary>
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
