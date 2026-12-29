namespace Reqq.Repl.Tests;

/// <summary>
/// What the REPL's <c>#complete</c> takes, and the file that remembers it (<see cref="CompletionSetting"/>, <see cref="SettingsFile"/>, language design §13). The command itself needs
/// the editor, and so a console, which a test has not; the pause is waited for in a console's key reading, and is tried by hand.
/// </summary>
public class CompletionSettingTests
{
	/// <summary>
	/// The ways to write a pause mean the same one, and it is said back in milliseconds. A command without one says so (null), as it must leave the last pause alone, which zero
	/// would take away. Zero is said as plain <c>on</c>: it is how the REPL starts.
	/// </summary>
	[Test]
	[Arguments("on", true, null, "#complete on")]
	[Arguments("off", false, null, "#complete off")]
	[Arguments("on 400ms", true, 400, "#complete on 400ms")]
	[Arguments("on 400", true, 400, "#complete on 400ms")]
	[Arguments("on  400 ms", true, 400, "#complete on 400ms")]
	[Arguments("on 0.4s", true, 400, "#complete on 400ms")]
	[Arguments("on 5s", true, 5000, "#complete on 5000ms")]
	[Arguments("on 0", true, 0, "#complete on")]
	public async Task It_is_on_or_off_with_a_pause(string argument, bool asYouType, int? milliseconds, string said)
	{
		var setting = CompletionSetting.Parse(argument);
		await Assert.That(setting).IsEqualTo(new CompletionSetting(asYouType, milliseconds is { } pause ? TimeSpan.FromMilliseconds(pause) : null));
		await Assert.That(setting.ToString()).IsEqualTo(said);
	}

	/// <summary>
	/// Anything else is an error, and not a guess: a unit it doesn't know, a pause of more than five seconds (likely <c>ms</c> meant as <c>s</c>), a number too big for any
	/// time, a pause for <c>off</c>, which has none, and a comma, which some languages write for the point.
	/// </summary>
	[Test]
	[Arguments("")]
	[Arguments("maybe")]
	[Arguments("On")]
	[Arguments("on400ms")]
	[Arguments("on 400m")]
	[Arguments("on -1")]
	[Arguments("on 0,4s")]
	[Arguments("on 6s")]
	[Arguments("on 99999999999999999999999999999999")]
	[Arguments("off 400ms")]
	public async Task Anything_else_is_not_understood(string argument) =>
		await Assert.That(CompletionSetting.Parse(argument)).IsNull();

	/// <summary>
	/// The next session starts as the last one was left. That a list that is off comes back with its pause is the point of the file: <c>#complete off</c> and a later
	/// <c>#complete on</c>, with a session's end between them or not, wait as long as before.
	/// </summary>
	[Test]
	[Arguments(true, 400)]
	[Arguments(false, 400)]
	[Arguments(true, 0)]
	[Arguments(false, 0)]
	public async Task The_next_session_has_what_the_last_one_set(bool asYouType, int milliseconds)
	{
		using var folder = new Folder();
		var setting = new CompletionSetting(asYouType, TimeSpan.FromMilliseconds(milliseconds));
		// Twice, as the second must take the place of the first and not come after it.
		new SettingsFile(folder.File).Write(new(!asYouType, TimeSpan.FromSeconds(1)));
		new SettingsFile(folder.File).Write(setting);
		await Assert.That(new SettingsFile(folder.File).Read(Start)).IsEqualTo(setting);
	}

	/// <summary>
	/// The file is the user's to edit, and a later version's to add to: what is not understood is skipped when it is read, and still there after a write. Only lines of this
	/// command are replaced, and <c>#completely</c> is another word.
	/// </summary>
	[Test]
	public async Task Other_lines_are_skipped_and_kept()
	{
		using var folder = new Folder();
		File.WriteAllLines(folder.File, ["-- mine", "  #complete on 250ms  ", "#complete on forever", "#completely else"]);
		var settings = new SettingsFile(folder.File);
		await Assert.That(settings.Read(Start)).IsEqualTo(new CompletionSetting(true, TimeSpan.FromMilliseconds(250)));

		settings.Write(new(false, TimeSpan.FromMilliseconds(100)));
		await Assert.That(string.Join('|', File.ReadAllLines(folder.File))).IsEqualTo("-- mine|#completely else|#complete on 100ms|#complete off");
	}

	/// <summary>A file that isn't there, as before the first <c>#complete</c>, or can't be read, a folder of its name here, leaves the REPL as it starts, and doesn't keep it from starting.</summary>
	[Test]
	public async Task Without_a_readable_file_it_is_as_it_starts()
	{
		using var folder = new Folder();
		await Assert.That(new SettingsFile(folder.File).Read(Start)).IsEqualTo(Start);
		Directory.CreateDirectory(folder.File);
		await Assert.That(new SettingsFile(folder.File).Read(Start)).IsEqualTo(Start);
	}

	/// <summary>How an editor starts: on, with no pause.</summary>
	static readonly CompletionSetting Start = new(true, TimeSpan.Zero);

	/// <summary>A temporary folder for one test, and the settings file's path in it.</summary>
	sealed class Folder : IDisposable
	{
		readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("reqq-settings-");

		public string File => Path.Combine(folder.FullName, "settings");

		public void Dispose() => folder.Delete(recursive: true);
	}
}
