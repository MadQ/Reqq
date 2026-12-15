using Reqq.Hosting;
using Reqq.Runtime;

namespace Reqq.Repl;

/// <summary>
/// The REPL's loop (language design §13): reads an entry a line at a time until it is whole
/// (<see cref="ReqqSession.IsComplete"/>), runs it in a <see cref="ReqqSession"/> and reports its
/// errors, until the input ends or an entry runs <c>exit</c>.
/// </summary>
/// <remarks>
/// What the entries say goes to the session's engine's <see cref="ReqqEngine.Output"/>. Errors go to
/// <paramref name="errors"/>, as the <c>reqq</c> command writes a script's (<c>(line,column): error ID:
/// message</c>), placed in the entry. Prompts go to <paramref name="prompts"/>, or nowhere when it is
/// null, as for input that is not typed. The line editor, highlighting and completion come later.
/// </remarks>
/// <param name="session">The session the entries run in.</param>
/// <param name="input">Where the entries are read from, a line at a time.</param>
/// <param name="errors">Where compile-time and run-time errors are written.</param>
/// <param name="prompts">Where the prompts are written; null for none.</param>
public sealed class ReplLoop(ReqqSession session, TextReader input, TextWriter errors, TextWriter? prompts)
{
	/// <summary>The prompt for the first line of an entry.</summary>
	public string Prompt { get; init; } = "reqq> ";

	/// <summary>The prompt for each line after it, while the entry is not whole.</summary>
	public string ContinuationPrompt { get; init; } = "  ... ";

	/// <summary>
	/// Called with the .NET types an entry needs that the engine does not grant, after its errors are
	/// written: a host says there how to grant them (the <c>reqq</c> command names its <c>--allow</c>
	/// options). Null for nothing.
	/// </summary>
	public Action<IReadOnlyList<Type>>? MissingGrants { get; init; }

	/// <summary>Runs entries until the input ends or one runs <c>exit</c> (<see cref="ReqqSession.Ended"/>).</summary>
	/// <returns>The value <c>exit</c> was given; null when there was none, or the input ended.</returns>
	public object? Run()
	{
		var entry = new List<string>();
		while (true)
		{
			prompts?.Write(entry.Count == 0 ? Prompt : ContinuationPrompt);
			prompts?.Flush();
			var line = input.ReadLine();
			if (line is null)
			{
				// Input that ends inside an entry still runs it, which reports what it lacks.
				if (entry.Count > 0 && RunEntry(string.Join('\n', entry), out var value))
					return value;
				return null;
			}

			entry.Add(line);
			var text = string.Join('\n', entry);
			if (string.IsNullOrWhiteSpace(text))
			{
				entry.Clear();
				continue;
			}

			if (!session.IsComplete(text))
				continue;

			entry.Clear();
			if (RunEntry(text, out var exitValue))
				return exitValue;
		}
	}

	/// <summary>Runs one entry and reports its errors; true when it ran <c>exit</c>.</summary>
	bool RunEntry(string text, out object? exitValue)
	{
		exitValue = null;
		RunResult result;
		try
		{
			result = session.Run(text);
		}
		catch (Exception e)
		{
			// Reqq's own errors by their ID, a .NET exception by its type's name, each where it happened in the entry.
			var (id, message) = e is ReqqException reqq ? (reqq.Id, reqq.Description) : (e.GetType().Name, e.Message);
			errors.WriteLine(ScriptPlace.Of(e) is { } place ? $"{place}: error {id}: {message}" : $"error {id}: {message}");
			if (e is ReqqException { MissingGrants.Count: > 0 } failed)
				MissingGrants?.Invoke(failed.MissingGrants);
			return false;
		}

		foreach (var diagnostic in result.Diagnostics)
			errors.WriteLine(diagnostic);
		if (result.MissingGrants.Count > 0)
			MissingGrants?.Invoke(result.MissingGrants);
		if (!session.Ended)
			return false;

		exitValue = result.ExitValue;
		return true;
	}
}
