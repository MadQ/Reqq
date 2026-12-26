using Reqq.Packages;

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
	/// A library is asked for by its full path, with what loading it means; "always" says that it ends when the library changes.
	/// </summary>
	[Test]
	public async Task The_question_says_what_a_library_can_do()
	{
		var output = new StringWriter { NewLine = "\n" };

		var answer = GrantPrompt.Ask(new StringReader("a\n"), output, "/s.reqq", [], shell: false, onlyOnce: null, changed: ["/lib/a.dll"], libraries: ["/lib/a.dll"]);

		await Assert.That(answer).IsEqualTo(GrantPrompt.Answer.Always);
		await Assert.That(output.ToString()).IsEqualTo("""
			reqq: /s.reqq asks for more than a script may use by default:
			  to load the library /lib/a.dll, whose code can do anything you can
			Changed since it was always allowed: /lib/a.dll
			Allow it? [o]nce, [a]lways for this script, until the library changes, [N]o: 
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// A package is asked for with its version, what it brings along, where it came from and what is known to be wrong with it: nuget.org by that name, any other source as it is
	/// written, with nothing in it that a console would act on.
	/// </summary>
	/// <remarks>The second one stands for a stranger's: its source comes from a <c>nuget.config</c> that lay beside the script.</remarks>
	[Test]
	public async Task The_question_says_what_a_package_brings()
	{
		var output = new StringWriter { NewLine = "\n" };

		var answer = GrantPrompt.Ask(new StringReader("o\n"), output, "/s.reqq", [], shell: false, onlyOnce: null, packages:
		[
			Package("Acme.Widgets", "1.2.0", "https://api.nuget.org/v3/index.json", needs: ["Acme.Gears 1.0.0", "Acme.Bolts 2.0.0"], ["Acme.Bolts 2.0.0: high severity, https://github.com/advisories/x"]),
			Package("Other", "1.0.0", "https://elsewhere/\e[2J"),
		]);

		await Assert.That(answer).IsEqualTo(GrantPrompt.Answer.Once);
		await Assert.That(output.ToString()).StartsWith("""
			reqq: /s.reqq asks for more than a script may use by default:
			  to load the package Acme.Widgets 1.2.0 from nuget.org, and 2 it needs, whose code can do anything you can
			    with a known vulnerability in Acme.Bolts 2.0.0: high severity, https://github.com/advisories/x
			  to load the package Other 1.0.0 from https://elsewhere/?[2J, whose code can do anything you can

			""".ReplaceLineEndings("\n"));
	}

	/// <summary>A source that only the script's folder names is used after a <c>y</c> alone; nothing, no, and the end of the input are no.</summary>
	/// <remarks>What comes from there stays for the user's other programs, so nothing unclear may count as a yes.</remarks>
	[Test]
	[Arguments("y\n", true)]
	[Arguments(" Yes \n", true)]
	[Arguments("\n", false)]
	[Arguments("a\n", false)]
	[Arguments("", false)]
	public async Task Only_yes_allows_a_source(string typed, bool allowed)
	{
		var output = new StringWriter();

		await Assert.That(GrantPrompt.AskSources(new StringReader(typed), output, ["https://elsewhere/\e[2J"])).IsEqualTo(allowed);

		await Assert.That(output.ToString()).Contains("may come from https://elsewhere/?[2J, which");
	}

	/// <summary>
	/// An allowed package is allowed in its version, with the content it had, by a remembered line; other content asks again and is said to have changed, and another version asks
	/// again. The new line takes the place of the package's old one and leaves the others. One that the command line names is allowed whatever its content is.
	/// </summary>
	/// <remarks>
	/// Each <see cref="PackageGrants"/> stands for a run. The name is written in other capitals once, as NuGet does not tell them apart, and the command line has <c>1.2</c> for <c>1.2.0</c>, which are one version.
	/// </remarks>
	[Test]
	public async Task A_package_is_allowed_in_one_version_with_its_content()
	{
		var package = Package("Acme.Widgets", "1.2.0", "");
		var first = new PackageGrants();
		await Assert.That(first.Refuse(package)).IsEqualTo(LibraryGrants.NotAllowed);
		await Assert.That(first.MissingNames).IsEquivalentTo(["package:Acme.Widgets@1.2.0"]);
		await Assert.That(first.Changed).IsEmpty();
		var lines = first.AllowMissing();
		await Assert.That(first.Refuse(package)).IsNull();
		await Assert.That(lines).IsEquivalentTo(["package print Acme.Widgets@1.2.0"]);

		var later = new PackageGrants();
		later.AllowLine(lines[0]);
		await Assert.That(later.Refuse(Package("acme.widgets", "1.2.0", ""))).IsNull();
		await Assert.That(later.Refuse(Package("Acme.Widgets", "1.3.0", ""))).IsNotNull();
		await Assert.That(later.Changed).IsEmpty();
		var newer = later.AllowMissing();
		await Assert.That(PackageGrants.Without(["System.IO.File", "package other Acme.Gears@1.0.0", .. lines], newer)).IsEquivalentTo(["System.IO.File", "package other Acme.Gears@1.0.0"]);
		await Assert.That(later.Refuse(Package("Acme.Widgets", "1.2.0", "", print: "other"))).IsNotNull();
		await Assert.That(later.Changed).IsEquivalentTo(["the package Acme.Widgets@1.2.0"]);

		var named = new PackageGrants();
		await Assert.That(named.Allow("package:Acme.Widgets")).IsNotNull();
		await Assert.That(named.Allow("package:acme.widgets@1.2")).IsNull();
		await Assert.That(named.Refuse(package)).IsNull();
	}

	/// <summary>A package as it was fetched; <paramref name="print"/> stands for its content and that of what it needs.</summary>
	static FetchedPackage Package(string id, string version, string source, string[]? needs = null, string[]? vulnerabilities = null, string print = "print") =>
		new() { Id = id, Version = version, Source = source, Fingerprint = print, Needs = needs ?? [], Vulnerabilities = vulnerabilities ?? [] };

	/// <summary>
	/// A library is allowed as the file it was when the user was asked. The remembered line allows it in later runs, until the
	/// file changes: then it is refused, and said to have changed; allowed again, its new line takes the old one's place among
	/// the script's lines and leaves the others.
	/// </summary>
	/// <remarks>
	/// Each <see cref="LibraryGrants"/> stands for a run. What the file holds does not matter here, as nothing loads it. One the
	/// command line names (<see cref="LibraryGrants.Allow"/>) is allowed whatever it holds: the user names it anew each run.
	/// </remarks>
	[Test]
	public async Task Always_ends_when_the_library_changes()
	{
		var folder = Directory.CreateTempSubdirectory("reqq-grants-");
		try
		{
			var path = Path.Combine(folder.FullName, "a b.dll");
			File.WriteAllText(path, "one");
			var first = new LibraryGrants();
			await Assert.That(first.Refuse(path)).IsEqualTo(LibraryGrants.NotAllowed);
			await Assert.That(first.Missing).IsEquivalentTo([path]);
			await Assert.That(first.Changed).IsEmpty();
			var line = first.AllowMissing().Single();
			await Assert.That(first.Refuse(path)).IsNull();

			var second = new LibraryGrants();
			second.AllowLine(line);
			await Assert.That(second.Refuse(path)).IsNull();
			File.WriteAllText(path, "two");
			await Assert.That(second.Refuse(path)).IsEqualTo(LibraryGrants.NotAllowed);
			await Assert.That(second.Changed).IsEquivalentTo([path]);
			var newer = second.AllowMissing();
			await Assert.That(LibraryGrants.Without(["System.IO.File", line], newer)).IsEquivalentTo(["System.IO.File"]);
			await Assert.That(newer.Single()).IsNotEqualTo(line);

			var named = new LibraryGrants();
			named.Allow(path);
			File.WriteAllText(path, "three");
			await Assert.That(named.Refuse(path)).IsNull();
		}
		finally
		{
			folder.Delete(recursive: true);
		}
	}

	/// <summary>
	/// Footgun mode is off until it is turned on, stays on for the runs after that, and is off again when it is turned off;
	/// turning on what is on, or off what is off, is no error. The same holds for the file the user's is, in a folder that
	/// need not be there, and, on Windows, for the registry, where the machine's is.
	/// </summary>
	/// <remarks>
	/// On two places of the test's own, never the real ones: the real mode would take the sandbox from every script of
	/// whoever runs the tests, and the command's own <c>--footgun-mode on</c> is tested by nothing for that reason. That
	/// turning it off leaves the rest of the key alone matters, as the answers of elevated runs are below it.
	/// </remarks>
	[Test]
	public async Task Footgun_mode_is_kept()
	{
		using var folder = new TemporaryFolder();
		await Check(() => new FootgunFile(Path.Combine(folder.Path, "reqq", "footgun-mode")));

		if (!OperatingSystem.IsWindows())
			return;
		var key = $@"Software\Reqq.Tests.{Guid.NewGuid():N}";
		try
		{
			await Check(() => new FootgunRegistry(Microsoft.Win32.RegistryHive.CurrentUser, key));
			using var left = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key);
			await Assert.That(left).IsNotNull();
		}
		finally
		{
			Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
		}

		// A new object each time, as each run of the command has.
		static async Task Check(Func<FootgunMode> mode)
		{
			mode().Set(false);
			await Assert.That(mode().IsOn).IsFalse();
			mode().Set(true);
			mode().Set(true);
			await Assert.That(mode().IsOn).IsTrue();
			mode().Set(false);
			await Assert.That(mode().IsOn).IsFalse();
		}
	}

	/// <summary>
	/// A script gets what was remembered for it and nothing of another's, though one path starts as the other does. A new
	/// answer replaces the old one, and forgetting one leaves the others as they were. The same holds in the text file a
	/// user's answers are in and, on Windows, in the registry, where the administrators' are.
	/// </summary>
	/// <remarks>
	/// The three paths are chosen to be confused by a comparison that forgets where a path ends: <c>a.reqq</c> is the start
	/// of <c>a.reqq.bak</c>, and <c>b/a.reqq</c> ends as it does. That an answer replaces is what takes a grant back from a
	/// script that changed and no longer asks for it. The registry's key is one of the test's own under the current user,
	/// never the real one, which only an administrator could write.
	/// </remarks>
	[Test]
	public async Task Grants_are_remembered_by_script()
	{
		using var folder = new TemporaryFolder();
		await Check(() => new GrantFile(Path.Combine(folder.Path, "grants")));

		if (!OperatingSystem.IsWindows())
			return;
		var key = $@"Software\Reqq.Tests.{Guid.NewGuid():N}";
		try
		{
			await Check(() => new GrantRegistry(Microsoft.Win32.RegistryHive.CurrentUser, key));
		}
		finally
		{
			Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
		}

		// A new object each time, as each run of the command has.
		async Task Check(Func<RememberedGrants> grants)
		{
			string script = Path.Combine(folder.Path, "a.reqq"), longer = script + ".bak", other = Path.Combine(folder.Path, "b", "a.reqq");
			await Assert.That(grants().Of(script)).IsEmpty();
			await Assert.That(grants().Forget(script)).IsFalse();

			grants().Set(script, ["System.IO.File", RememberedGrants.Shell]);
			grants().Set(longer, ["System.Uri, System.Private.Uri"]);
			await Assert.That(grants().Of(script)).IsEquivalentTo(["System.IO.File", RememberedGrants.Shell]);
			await Assert.That(grants().Of(other)).IsEmpty();

			grants().Set(script, ["System.IO.Path"]);
			await Assert.That(grants().Of(script)).IsEquivalentTo(["System.IO.Path"]);

			await Assert.That(grants().Forget(script)).IsTrue();
			await Assert.That(grants().Of(script)).IsEmpty();
			await Assert.That(grants().Of(longer)).IsEquivalentTo(["System.Uri, System.Private.Uri"]);
		}
	}

	/// <summary>
	/// A path with a line break or a tab in it is refused, not written: outside Windows a file may be called so, and its
	/// name could then hold a whole line, which would grant something to another script.
	/// </summary>
	[Test]
	public async Task A_path_cannot_write_a_line_of_its_own()
	{
		using var folder = new TemporaryFolder();
		var grants = new GrantFile(Path.Combine(folder.Path, "grants"));

		await Assert.That(() => grants.Set("/x\n/home/me/other.reqq\tSystem.IO.File", ["System.Uri"])).Throws<IOException>();
		await Assert.That(() => grants.Set("/x\taddress shell", ["System.Uri"])).Throws<IOException>();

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
	/// script's grant is written after it. No file but the one is left behind.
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

		await Assert.That(new GrantFile(file).Of("/x.reqq")).IsEquivalentTo(["System.Uri"]);
		new GrantFile(file).Set("/y.reqq", ["System.Random"]);

		await Assert.That(new GrantFile(file).Of("/x.reqq")).IsEquivalentTo(["System.Uri"]);
		await Assert.That(Directory.GetFiles(folder.Path)).IsEquivalentTo([file]);
	}

	/// <summary>
	/// An elevated run's "always" holds while the script and its modules are what they were. A change to either, a module
	/// that is gone, and lines that do not name the script give the files to ask about again, and leave the run to load what
	/// it likes, as it then has no grants.
	/// </summary>
	/// <remarks>
	/// This is what stands between an administrator's yes and a program that edits the script afterwards. The module is a
	/// file on disk, as the check before the run reads it there; the script's text is the one read for the run.
	/// </remarks>
	[Test]
	public async Task An_elevated_answer_ends_with_a_change()
	{
		using var folder = new TemporaryFolder();
		string script = Path.Combine(folder.Path, "s.reqq"), module = Path.Combine(folder.Path, "m.reqq");
		File.WriteAllText(module, "say 1");
		var disk = Reqq.Hosting.ModuleResolvers.Files(folder.Path);
		var first = Loaded("requires \"m.reqq\"");
		first.Resolver(disk)("m.reqq", script);
		string[] lines = ["System.IO.File", .. first.Lines];

		await Assert.That(Loaded("requires \"m.reqq\"").Approve(lines, script)).IsEmpty();
		await Assert.That(Loaded("something else").Approve(lines, script)).IsEquivalentTo([script]);
		await Assert.That(Loaded("requires \"m.reqq\"").Approve(["System.IO.File"], script)).IsEquivalentTo([script]);

		File.WriteAllText(module, "say 2");
		var changed = Loaded("requires \"m.reqq\"");
		await Assert.That(changed.Approve(lines, script)).IsEquivalentTo([module]);
		await Assert.That(changed.Resolver(disk)("m.reqq", script)!.Source).IsEqualTo("say 2");

		File.Delete(module);
		await Assert.That(Loaded("requires \"m.reqq\"").Approve(lines, script)).IsEquivalentTo([module]);

		ApprovedFiles Loaded(string text)
		{
			var files = new ApprovedFiles();
			files.Add(script, text);
			return files;
		}
	}

	/// <summary>
	/// After the answer, a module the engine is given is the one that was there when it was asked: one that changed since is
	/// refused, after "once" and "always" alike. One nobody has seen, as an <c>interpret</c> may require halfway through the
	/// run, is refused after "always", and may load after "once", which is for whatever this run does.
	/// </summary>
	/// <remarks>
	/// The resolver is the test's own, so the text can change between the two loads without a clock's or a file's help: the
	/// moment between the question and the run, in which a file could be put in another's place.
	/// </remarks>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task A_module_cannot_change_after_the_answer(bool always)
	{
		var text = "say 1";
		var files = new ApprovedFiles();
		var resolve = files.Resolver((name, _) => new Reqq.Hosting.ScriptModule("/" + name, text));
		files.Add("/s.reqq", "requires \"m\"");
		resolve("m", "/s.reqq");
		files.Approve(strict: always);

		await Assert.That(resolve("m", "/s.reqq")!.Source).IsEqualTo("say 1");
		if (always)
			await Assert.That(() => resolve("new", "/s.reqq")).Throws<UnapprovedModuleException>();
		else
			await Assert.That(resolve("new", "/s.reqq")!.Source).IsEqualTo("say 1");

		text = "say 2";
		await Assert.That(() => resolve("m", "/s.reqq")).Throws<UnapprovedModuleException>();
	}

	/// <summary>A folder for a test's file, deleted with everything in it.</summary>
	sealed class TemporaryFolder : IDisposable
	{
		public string Path { get; } = Directory.CreateTempSubdirectory("reqq-grants-").FullName;

		public void Dispose() => Directory.Delete(Path, recursive: true);
	}
}
