using System.Diagnostics;

namespace Reqq.Programs.Tests;

/// <summary>
/// A line for the platform's own shell (<see cref="ShellEnvironment.RunLine"/>, language design §13): the REPL's <c>!</c>, whose loop the transcripts test without running anything.
/// </summary>
/// <remarks>No mocks: the system's cmd.exe or <c>sh</c>. The lines are the ones both understand, or one for each. What a command writes goes to a file, as the test has no console.</remarks>
public class ShellLineTests
{
	/// <summary>
	/// The line reaches a shell, and as it was typed: a redirect and a second command, which no program started directly would understand, quotes around a name with a blank in it,
	/// both at the start of the line, where cmd takes quotes off, and at its end. The exit code is that of the line.
	/// </summary>
	[Test]
	public async Task A_line_is_the_shells()
	{
		var folder = Directory.CreateTempSubdirectory("reqq shell ").FullName;
		try
		{
			var file = Path.Combine(folder, "out file.txt");
			await Assert.That(await ShellEnvironment.RunLine($"echo one> \"{file}\" && echo two>> \"{file}\"", CancellationToken.None)).IsEqualTo(0);
			await Assert.That(File.ReadLines(file).Select(line => line.Trim())).IsEquivalentTo(["one", "two"]);

			var program = Path.Combine(folder, OperatingSystem.IsWindows() ? "three.cmd" : "three");
			// '%~1' is the argument without its quotes; cmd's exit takes a "3" in quotes for 0.
			File.WriteAllText(program, OperatingSystem.IsWindows() ? "@exit /b %~1" : "#!/bin/sh\nexit $1\n");
			if (!OperatingSystem.IsWindows())
				File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			await Assert.That(await ShellEnvironment.RunLine($"\"{program}\" \"3\"", CancellationToken.None)).IsEqualTo(3);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	/// <summary>A host that cancels the command gets its thread back at once, not when the command, here of 30 seconds, has ended.</summary>
	[Test]
	public async Task A_cancelled_line_ends()
	{
		using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
		var started = Stopwatch.GetTimestamp();
		await Assert.That(async () => await ShellEnvironment.RunLine(OperatingSystem.IsWindows() ? "ping -n 30 127.0.0.1 >nul" : "sleep 30", cancel.Token)).Throws<OperationCanceledException>();
		await Assert.That(Stopwatch.GetElapsedTime(started)).IsLessThan(TimeSpan.FromSeconds(20));
	}
}
