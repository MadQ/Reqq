namespace Reqq.Cli.Tests;

/// <summary>
/// The question <c>reqq</c> asks at a console for the grants a script needs, and the answers it remembers (language design
/// §12, the <c>reqq</c> command).
/// </summary>
/// <remarks>
/// The command asks only when its input and its error output are a console, which a test's process has not, so the two
/// parts are tested by themselves: the question with a text as its input, and the remembered grants on a file in a
/// temporary folder, never the user's own. That the command does not ask without a console is a test of the command itself.
/// </remarks>
public class GrantTests
{
	/// <summary>
	/// Only a clear yes is one. Enter alone, no, and the end of the input are no; a word that is no answer asks again, and
	/// the next line counts. Case and blanks around a word do not matter.
	/// </summary>
	/// <remarks>
	/// The question decides what a script may do to the user's files, so what is not understood must never be a yes:
	/// <c>yes</c> and <c>y</c> are such words on purpose, as they do not say for how long. In the last rows, the end of the
	/// input after a word that is no answer must be a no too, not a loop.
	/// </remarks>
	[Test]
	[Arguments("o\n", "Once")]
	[Arguments(" ONCE \n", "Once")]
	[Arguments("a\n", "Always")]
	[Arguments("always\n", "Always")]
	[Arguments("\n", "No")]
	[Arguments("n\n", "No")]
	[Arguments("No\n", "No")]
	[Arguments("", "No")]
	[Arguments("what?\nonce\n", "Once")]
	[Arguments("y\n", "No")]
	[Arguments("yes\n\n", "No")]
	public async Task Only_a_clear_yes_grants(string typed, string answer)
	{
		var asked = GrantPrompt.Ask(new StringReader(typed), new StringWriter(), "s.reqq", ["System.IO.File"], shell: false, onlyOnce: null);

		await Assert.That(asked.ToString()).IsEqualTo(answer);
	}

	/// <summary>
	/// The question names the script and everything it would get, and says of running programs what that means. Where the
	/// answer cannot be remembered, it says why and does not offer "always", and does not take it: here it asks again, and
	/// the end of the input is a no.
	/// </summary>
	/// <remarks>
	/// The path has an escape sequence in it that would clear the screen, which a file name may hold outside Windows: it
	/// must reach the console as text, or a script could rewrite the question about itself. So must U+202E, which any file
	/// system takes and which shows what follows it from right to left, as another name.
	/// </remarks>
	[Test]
	public async Task The_question_says_what_it_grants()
	{
		var output = new StringWriter { NewLine = "\n" };

		var answer = GrantPrompt.Ask(new StringReader("always\n"), output, "/tmp/\e[2Jx\u202E.reqq", ["System.IO.File", "System.Net"], shell: true, onlyOnce: "no reason");

		await Assert.That(answer).IsEqualTo(GrantPrompt.Answer.No);
		await Assert.That(output.ToString()).IsEqualTo("""
			reqq: /tmp/?[2Jx?.reqq asks for more than a script may use by default:
			  System.IO.File
			  System.Net
			  to run programs (--address shell), which can do anything you can
			Say yes only to a script you trust: with access to files, it can do anything you can.
			The answer is for this run only: no reason.
			Allow it? [o]nce, [N]o: Allow it? [o]nce, [N]o: 

			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// A script gets what was remembered for it and nothing of another's, though one path starts as the other does, and
	/// keeps what it had when more is added. Forgetting one leaves the others as they were.
	/// </summary>
	/// <remarks>
	/// The three paths are chosen to be confused by a comparison that forgets where a path ends: <c>a.reqq</c> is the start
	/// of <c>a.reqq.bak</c>, and <c>b/a.reqq</c> ends as it does. Adding a grant twice must not make two lines, or the file
	/// would grow with each answer. A new object reads the file each time, as each run of the command does.
	/// </remarks>
	[Test]
	public async Task Grants_are_remembered_by_script()
	{
		using var folder = new TemporaryFolder();
		var file = Path.Combine(folder.Path, "grants");
		string script = Path.Combine(folder.Path, "a.reqq"), longer = script + ".bak", other = Path.Combine(folder.Path, "b", "a.reqq");

		await Assert.That(new RememberedGrants(file).Of(script)).IsEmpty();
		await Assert.That(new RememberedGrants(file).Forget(script)).IsEqualTo(0);

		new RememberedGrants(file).Add(script, ["System.IO.File", RememberedGrants.Shell]);
		new RememberedGrants(file).Add(longer, ["System.Uri, System.Private.Uri"]);
		new RememberedGrants(file).Add(script, ["System.IO.File", "System.IO.Path"]);

		await Assert.That(new RememberedGrants(file).Of(script)).IsEquivalentTo(["System.IO.File", RememberedGrants.Shell, "System.IO.Path"]);
		await Assert.That(new RememberedGrants(file).Of(longer)).IsEquivalentTo(["System.Uri, System.Private.Uri"]);
		await Assert.That(new RememberedGrants(file).Of(other)).IsEmpty();

		await Assert.That(new RememberedGrants(file).Forget(script)).IsEqualTo(3);
		await Assert.That(new RememberedGrants(file).Of(script)).IsEmpty();
		await Assert.That(new RememberedGrants(file).Of(longer)).IsEquivalentTo(["System.Uri, System.Private.Uri"]);
	}

	/// <summary>
	/// A path with a line break or a tab in it is refused, not written: outside Windows a file may be called so, and its
	/// name could then hold a whole line, which would grant something to another script.
	/// </summary>
	[Test]
	public async Task A_path_cannot_write_a_line_of_its_own()
	{
		using var folder = new TemporaryFolder();
		var grants = new RememberedGrants(Path.Combine(folder.Path, "grants"));

		await Assert.That(() => grants.Add("/x\n/home/me/other.reqq\tSystem.IO.File", ["System.Uri"])).Throws<IOException>();
		await Assert.That(() => grants.Add("/x\taddress shell", ["System.Uri"])).Throws<IOException>();

		await Assert.That(grants.Of("/home/me/other.reqq")).IsEmpty();
		await Assert.That(grants.Of("/x")).IsEmpty();
	}

	/// <summary>
	/// "Always" is for a path that names one script: not for an open file by its number, which bash passes for
	/// <c>&lt;(curl …)</c>, a device or a pipe, as the next script by that name is another; nor for a name with half a
	/// surrogate pair, which Windows allows and the file, being UTF-8, cannot hold.
	/// </summary>
	/// <remarks>The last two rows are ordinary paths that a check for the others must let through: a folder called <c>dev</c> that is not the root's, and a whole surrogate pair.</remarks>
	[Test]
	[Arguments("/dev/fd/63", false)]
	[Arguments("/dev/stdin", false)]
	[Arguments("/proc/self/fd/3", false)]
	[Arguments(@"\\.\pipe\script", false)]
	[Arguments("C:\\x\uD83D.reqq", false)]
	[Arguments("/home/me/dev/fd/63.reqq", true)]
	[Arguments("C:\\x\U0001F600.reqq", true)]
	public async Task Only_a_path_of_its_own_is_remembered(string path, bool remembered)
	{
		await Assert.That(RememberedGrants.CanHold(path)).IsEqualTo(remembered);
	}

	/// <summary>
	/// A last line cut short, as by a full disk or a lost power, grants nothing, and does not become a line when another
	/// grant is added after it. No file but the one is left behind.
	/// </summary>
	/// <remarks>
	/// The cut turns <c>System.IO.File</c> into <c>System.IO</c>, a grant of the whole namespace, which the user never
	/// gave: the case where reading what is there is worse than reading nothing.
	/// </remarks>
	[Test]
	public async Task A_line_cut_short_grants_nothing()
	{
		using var folder = new TemporaryFolder();
		var file = Path.Combine(folder.Path, "grants");
		File.WriteAllText(file, "/x.reqq\tSystem.Uri\n/x.reqq\tSystem.IO");

		await Assert.That(new RememberedGrants(file).Of("/x.reqq")).IsEquivalentTo(["System.Uri"]);
		new RememberedGrants(file).Add("/x.reqq", ["System.Random"]);

		await Assert.That(new RememberedGrants(file).Of("/x.reqq")).IsEquivalentTo(["System.Uri", "System.Random"]);
		await Assert.That(Directory.GetFiles(folder.Path)).IsEquivalentTo([file]);
	}

	/// <summary>A folder for a test's file, deleted with everything in it.</summary>
	sealed class TemporaryFolder : IDisposable
	{
		public string Path { get; } = Directory.CreateTempSubdirectory("reqq-grants-").FullName;

		public void Dispose() => Directory.Delete(Path, recursive: true);
	}
}
