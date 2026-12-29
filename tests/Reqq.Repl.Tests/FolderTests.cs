using Reqq.Hosting;

namespace Reqq.Repl.Tests;

/// <summary>What <c>#cd</c> asks of its host (<see cref="ReplLoop.ChangeFolder"/>, language design §13), which the transcript <c>cd.repl</c> can't show, and an entry that changes the folder itself.</summary>
/// <remarks>The host of these tests only notes the paths, and goes nowhere on the disk: the process's folder is every test's.</remarks>
public class FolderTests
{
	/// <summary>
	/// The path reaches the host as it was typed, blanks in it and its quotes off, but for a <c>~</c> that is the whole path or its first folder: that is a shell's
	/// to replace, and .NET would look for a folder of that name. One inside a name, as Windows' short names have, stays.
	/// </summary>
	[Test]
	[Arguments("two words", "two words")]
	[Arguments("\"two words\"", "two words")]
	[Arguments("~", "{home}")]
	[Arguments("~/src", "{home}/src")]
	[Arguments("~src", "~src")]
	[Arguments("PROGRA~1", "PROGRA~1")]
	public async Task A_path_goes_to_the_host_as_typed_but_for_the_home_folder(string typed, string expected)
	{
		var asked = new List<string>();
		var loop = new ReplLoop(new ReqqSession(new ReqqEngine { Output = TextWriter.Null }), new StringReader($"#cd {typed}"), TextWriter.Null, prompts: null)
		{
			Folder = Path.GetTempPath,
			ChangeFolder = path =>
			{
				asked.Add(path);
				return null;
			},
		};

		loop.Run();

		await Assert.That(asked).IsEquivalentTo([expected.Replace("{home}", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))]);
	}

	/// <summary>
	/// An entry that changes the folder itself, as <c>Directory.SetCurrentDirectory</c> does, moves the <c>requires</c> after it as a <c>#cd</c> would: there is one
	/// folder, not one of the REPL's and one of the process's.
	/// </summary>
	/// <remarks>The <c>address</c> environment stands for such a call. The resolver finds nothing, and notes where it was asked from: nowhere in the first folder, which is its own.</remarks>
	[Test]
	public async Task An_entry_that_changes_the_folder_moves_requires_too()
	{
		var other = Path.GetTempPath();
		var now = Path.GetPathRoot(other)!;
		var asked = new List<string>();
		var engine = new ReqqEngine
		{
			Output = TextWriter.Null,
			Modules = (_, requiredBy) =>
			{
				asked.Add(requiredBy);
				return null;
			},
		};
		engine.Address("go", (FormattableString _) => now = other);
		var loop = new ReplLoop(new ReqqSession(engine), new StringReader("requires \"a\"\naddress go \"\"\nrequires \"a\""), TextWriter.Null, prompts: null) { Folder = () => now };

		loop.Run();

		await Assert.That(asked).IsEquivalentTo(["", other]);
	}
}
