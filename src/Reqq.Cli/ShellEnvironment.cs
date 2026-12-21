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
	/// Runs <paramref name="command"/>'s program and waits for it to end. <paramref name="cancellationToken"/>, the
	/// run's, kills it and everything it started. A program that cannot be started throws .NET's exception, which
	/// the script may catch, as any handler's failure (§8).
	/// </summary>
	public static int Run(FormattableString command, CancellationToken cancellationToken)
	{
		var words = Words(command);
		if (words.Count == 0)
			throw new ArgumentException("A shell command names the program to run, and its arguments after it: address shell \"git status\".");

		var start = new ProcessStartInfo(words[0]) { UseShellExecute = false };
		for (var i = 1; i < words.Count; i++)
			start.ArgumentList.Add(words[i]);

		// Output written before the program starts must reach the stream first. Console.Out flushes at every write
		// when redirected; at a console nothing is held.
		Console.Out.Flush();
		Console.Error.Flush();
		using var process = Process.Start(start)!;
		using (cancellationToken.Register(() => Kill(process)))
			process.WaitForExit();
		cancellationToken.ThrowIfCancellationRequested();
		return process.ExitCode;

		static void Kill(Process process)
		{
			try
			{
				process.Kill(entireProcessTree: true);
			}
			catch (InvalidOperationException)
			{
				// It ended meanwhile.
			}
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
