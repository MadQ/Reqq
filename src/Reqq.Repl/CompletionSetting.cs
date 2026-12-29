using System.Globalization;
using System.Text.RegularExpressions;

namespace Reqq.Repl;

/// <summary>What <c>#complete</c> sets: whether the completion list opens as a word is typed, and after how long a pause. A null delay is one that was not given, and changes nothing.</summary>
readonly partial record struct CompletionSetting(bool AsYouType, TimeSpan? Delay)
{
	/// <summary>The longest pause: a list that takes longer looks broken, not slow.</summary>
	public static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);

	/// <summary>Reads what follows <c>#complete</c>: <c>on</c>, <c>off</c>, or <c>on</c> and a pause (<c>400ms</c>, <c>0.4s</c>, or <c>400</c>); null when it is none of them.</summary>
	public static CompletionSetting? Parse(string argument)
	{
		if (argument == "off")
			return new(false, null);
		if (Pattern().Match(argument) is not { Success: true } match)
			return null;
		if (!match.Groups["number"].Success)
			return new(true, null);
		var number = double.Parse(match.Groups["number"].ValueSpan, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
		var milliseconds = Math.Round(match.Groups["unit"].ValueSpan is "s" ? number * 1000 : number);
		return milliseconds <= Longest.TotalMilliseconds ? new(true, TimeSpan.FromMilliseconds(milliseconds)) : null;
	}

	/// <summary>The command that sets it.</summary>
	public override string ToString() =>
		!AsYouType ? "#complete off"
		: Delay is { Ticks: > 0 } delay ? string.Create(CultureInfo.InvariantCulture, $"#complete on {delay.TotalMilliseconds:0}ms")
		: "#complete on";

	[GeneratedRegex(@"^on([ \t]+(?<number>[0-9]+(\.[0-9]+)?)[ \t]*(?<unit>ms|s)?)?\z", RegexOptions.ExplicitCapture)]
	private static partial Regex Pattern();
}

/// <summary>
/// The file the editor's settings are kept in between sessions: lines the user could type, run in order when the editor starts. So it can be edited by hand, and a
/// line that is none of them is skipped, as one of a later version would be, and kept.
/// </summary>
sealed class SettingsFile(string path)
{
	const string Command = "#complete";

	/// <summary>The setting the file has, on top of <paramref name="setting"/>; that one when there is no file, or none that can be read.</summary>
	public CompletionSetting Read(CompletionSetting setting)
	{
		try
		{
			foreach (var line in File.Exists(path) ? File.ReadLines(path) : [])
				if (IsCommand(line) && CompletionSetting.Parse(line.Trim()[Command.Length..].Trim()) is { } read)
					setting = new(read.AsYouType, read.Delay ?? setting.Delay);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// The REPL is no worse for it.
		}

		return setting;
	}

	/// <summary>Keeps <paramref name="setting"/>, and the lines that are not its own. A list that is off still has the pause it opens after when it is on again.</summary>
	/// <exception cref="IOException">The file cannot be written.</exception>
	/// <exception cref="UnauthorizedAccessException">The user may not write it.</exception>
	public void Write(CompletionSetting setting)
	{
		List<string> lines = [.. (File.Exists(path) ? File.ReadLines(path) : []).Where(line => !IsCommand(line)), (setting with { AsYouType = true }).ToString()];
		if (!setting.AsYouType)
			lines.Add(setting.ToString());
		File.WriteAllLines(path, lines);
	}

	static bool IsCommand(string line) => line.Trim() is var command && command.StartsWith(Command, StringComparison.Ordinal) && (command.Length == Command.Length || char.IsWhiteSpace(command[Command.Length]));
}
