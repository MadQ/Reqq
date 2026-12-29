using Reqq.Hosting;

namespace Reqq.Repl.Tests;

/// <summary>Whose a Ctrl+C is while the REPL runs a command of a <c>!</c> (<see cref="ReplLoop.IsInCommand"/>, language design §13), and what is said when it ended one. What a <c>!</c> does otherwise, the transcript <c>shell.repl</c> tests.</summary>
public class ShellCommandTests
{
	/// <summary>Reads lines, and calls <paramref name="asked"/> before each: the moment the loop is between two entries.</summary>
	sealed class Lines(string text, Action asked) : StringReader(text)
	{
		public override string? ReadLine()
		{
			asked();
			return base.ReadLine();
		}
	}

	/// <summary>
	/// The console gives the key to the command and to <c>reqq</c>. A command that ends by it may be gone before <c>reqq</c>'s handler asks, which then took the key for its own, with
	/// nothing running, and ended the REPL. So it is still the command's right after it, but not once an entry runs, which Ctrl+C must stop, and not before any command.
	/// </summary>
	/// <remarks>The host here runs no command, but notes the answer in its place; so does the <c>address</c> environment, for an entry. No signal is sent.</remarks>
	[Test]
	public async Task Ctrl_C_is_the_commands_until_something_else_runs()
	{
		var seen = new List<string>();
		ReplLoop loop = null!;
		void Note(string when) => seen.Add($"{when} {loop.IsInCommand}");
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Address("note", (FormattableString _) => Note("entry"));
		loop = new ReplLoop(new ReqqSession(engine), new Lines("!x\naddress note \"\"", () => Note("prompt")), TextWriter.Null, prompts: null)
		{
			Shell = (_, _) =>
			{
				Note("command");
				return 0;
			},
		};
		loop.Run();
		await Assert.That(string.Join(", ", seen.Take(4))).IsEqualTo("prompt False, command True, prompt True, entry False");
	}

	/// <summary>
	/// A command that the user ended with Ctrl+C has an exit code that says so, on Windows the unreadable -1073741510. They pressed the key, so the REPL doesn't tell them; it only ends
	/// the line, on which the console wrote '^C', so that the prompt starts on one of its own. Any other code but 0 is still said, also the one that means Ctrl+C on the other systems.
	/// </summary>
	/// <remarks>The host here runs no command, but gives the code that is the command's text, so both systems' codes are tried on each. No signal is sent.</remarks>
	[Test]
	public async Task A_command_ended_by_Ctrl_C_says_no_exit_code()
	{
		var (own, others) = OperatingSystem.IsWindows() ? (-1073741510, 130) : (130, -1073741510);
		var errors = new StringWriter { NewLine = "\n" };
		var loop = new ReplLoop(new ReqqSession(new ReqqEngine { Output = TextWriter.Null }), new StringReader($"!{own}\n!{others}\n!0"), errors, prompts: null)
		{
			Shell = (command, _) => int.Parse(command),
		};
		loop.Run();
		await Assert.That(errors.ToString()).IsEqualTo($"\nexit code {others}\n");
	}
}
