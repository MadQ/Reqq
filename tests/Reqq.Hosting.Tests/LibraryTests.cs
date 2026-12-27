namespace Reqq.Hosting.Tests;

/// <summary>
/// The libraries a script requires (.NET interop §1, <i>Libraries of a script's own</i>): what the conformance suite cannot
/// see of them, as it always runs with a resolver that loads every one. Here: a host that loads none, one that refuses, what
/// one script's library means for the engine's others and for a session's later entries, and a denied type.
/// </summary>
/// <remarks>
/// The library is <c>tests/libraries/Acme.Widgets</c>, built and copied beside the conformance cases (<c>Libraries.targets</c>).
/// No project refers to it, so only a resolver loads it. The code that uses it is <see cref="Uses"/>, which writes
/// <c>a (2)</c> when it runs.
/// </remarks>
public class LibraryTests
{
	static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "cases", "libraries", "lib");

	const string Uses = """
		requires library "Acme.Widgets.dll"
		use Acme.Widgets
		say Widget("a", 2)
		""";

	/// <summary>Runs <paramref name="source"/> and gives the IDs of its diagnostics, then what it wrote.</summary>
	static string Run(ReqqEngine engine, string source)
	{
		var output = new StringWriter { NewLine = "\n" };
		engine.Output = output;
		var result = engine.Run(source, "main.reqq");
		return string.Join(" ", [.. result.Diagnostics.Select(d => d.Id), output.ToString().TrimEnd()]).Trim();
	}

	/// <summary>
	/// A host that sets no resolver loads no library: RQ0053 at the name, and the script does not run.
	/// </summary>
	/// <remarks>This is the sandbox's default. A library's code can do anything the process can, so a host must say yes to it.</remarks>
	[Test]
	public async Task Without_a_resolver_no_library_is_loaded()
	{
		var ids = Run(new ReqqEngine(), "requires library \"Acme.Widgets.dll\"\nsay \"ran\"");

		await Assert.That(ids).IsEqualTo("RQ0053");
	}

	/// <summary>
	/// A refused library is RQ0055 with the host's reason; and the same script, run again once the host allows it, runs, though
	/// the engine keeps compiled scripts, those with errors too. Refused again, it does not run any more.
	/// </summary>
	/// <remarks>The <c>reqq</c> command depends on this: it asks after a refusal and then runs the same text again.</remarks>
	[Test]
	public async Task A_refusal_gives_its_reason_and_holds_until_the_answer_changes()
	{
		var allowed = false;
		var engine = new ReqqEngine { Libraries = LibraryResolvers.Files(Folder, refuse: _ => allowed ? null : "it is not signed") };

		var refused = engine.Check(Uses, "main.reqq").Diagnostics[0];
		await Assert.That($"{refused.Id} {refused.Line} {refused.Message}").IsEqualTo("RQ0055 1 The library 'Acme.Widgets.dll' is not loaded: it is not signed.");
		await Assert.That(Run(engine, Uses)).StartsWith("RQ0055");
		allowed = true;
		await Assert.That(Run(engine, Uses)).IsEqualTo("a (2)");
		allowed = false;
		await Assert.That(Run(engine, Uses)).StartsWith("RQ0055");
	}

	/// <summary>
	/// A library is the script's that requires it, not the engine's: another script of the same engine, run after it, has none
	/// of its types, though the process has loaded it by then: its <c>use</c> is not granted (RQ0177), and without one the name is unknown (RQ0110).
	/// </summary>
	[Test]
	public async Task A_library_is_only_the_scripts_that_requires_it()
	{
		var engine = new ReqqEngine { Libraries = LibraryResolvers.Files(Folder) };

		await Assert.That(Run(engine, Uses)).IsEqualTo("a (2)");
		await Assert.That(Run(engine, "use Acme.Widgets.Widget\nsay Widget(\"a\")")).IsEqualTo("RQ0177");
		await Assert.That(Run(engine, "say Widget(\"a\")")).IsEqualTo("RQ0110");
	}

	/// <summary>
	/// What an entry of a session required and named in a <c>use</c>, the entries after it have, as they have its procedures: a
	/// type named already, and one of the library that only the later entry names.
	/// </summary>
	[Test]
	public async Task A_sessions_later_entries_have_the_library()
	{
		var output = new StringWriter { NewLine = "\n" };
		var session = new ReqqSession(new ReqqEngine { Output = output, Libraries = LibraryResolvers.Files(Folder) });

		string[] entries = ["requires library \"Acme.Widgets.dll\"\nuse Acme.Widgets.Widget", "w = Widget(\"a\", 2)", "say w", "use Acme.Widgets.Timer\nsay Timer().Ring()", "say w Timer().Ring()"];
		foreach (var entry in entries)
			await Assert.That(string.Join(" ", session.Run(entry).Diagnostics.Select(d => d.Id))).IsEqualTo("").Because(entry);

		await Assert.That(output.ToString()).IsEqualTo("a (2)\nding\na (2) ding\n");
	}

	/// <summary>
	/// A type the host denied stays denied when a library the host allows has it: naming it is RQ0177 and a <c>use</c> of its
	/// namespace leaves it out (RQ0133 where it is used, as for any denied type), while the library's other types work.
	/// </summary>
	/// <remarks>The assembly is one the host loaded itself and hands to the script, which the name in the script says nothing of.</remarks>
	[Test]
	public async Task A_denied_type_of_a_library_stays_denied()
	{
		var library = System.Reflection.Assembly.LoadFrom(Path.Combine(Folder, "Acme.Widgets.dll"));
		var engine = new ReqqEngine { Libraries = (name, _) => name == "widgets" ? new ScriptLibrary(library) : null };
		engine.Deny(library.GetType("Acme.Widgets.Timer", throwOnError: true)!);

		await Assert.That(Run(engine, "requires library \"widgets\"\nuse Acme.Widgets\nsay Widget(\"a\", 2)")).IsEqualTo("a (2)");
		await Assert.That(Run(engine, "requires library \"widgets\"\nuse Acme.Widgets.Timer\nsay Timer().Ring()")).IsEqualTo("RQ0177 RQ0133");
		await Assert.That(Run(engine, "requires library \"widgets\"\nuse Acme.Widgets\nsay Timer().Ring()")).IsEqualTo("RQ0133");
	}

	/// <summary>
	/// Of a type that two libraries have by one full name, the host denied one library's: the other's is then the only one, by either name,
	/// in whichever order the script requires them (<paramref name="first"/>, <paramref name="second"/>).
	/// </summary>
	/// <remarks>Both libraries have <c>Acme.Labels.Label</c>, which is RQ0228 while a script may use both (<c>libraries/same-type-named</c> in the conformance suite).</remarks>
	[Test]
	[Arguments("Acme.Widgets", "Acme.Gears")]
	[Arguments("Acme.Gears", "Acme.Widgets")]
	public async Task A_denied_namesake_is_in_nobodys_way(string first, string second)
	{
		var engine = new ReqqEngine { Libraries = LibraryResolvers.Files(Folder) };
		engine.Deny(System.Reflection.Assembly.LoadFrom(Path.Combine(Folder, "Acme.Gears.dll")).GetType("Acme.Labels.Label", throwOnError: true)!);
		var both = $"requires library \"{first}.dll\"\nrequires library \"{second}.dll\"\n";

		await Assert.That(Run(engine, both + "use Acme.Labels\nsay Label() Acme.Labels.Label()")).IsEqualTo("Acme.Labels.Label Acme.Labels.Label");
		await Assert.That(Run(engine, both + "use Acme.Labels.Label\nsay Label()")).IsEqualTo("Acme.Labels.Label");
	}

	/// <summary>
	/// An exception the host's own resolver throws reaches the caller of <c>Run</c>, for the script's second library as for its first.
	/// </summary>
	/// <remarks>
	/// A <see cref="FileNotFoundException"/>, as .NET throws one too when a library lacks another it needs, which is RQ0055. Only once a
	/// library is loaded can the two be mixed up, so the second is the one that matters here.
	/// </remarks>
	[Test]
	public async Task What_a_resolver_throws_reaches_the_host()
	{
		var files = LibraryResolvers.Files(Folder);
		var engine = new ReqqEngine { Libraries = (name, from) => name == "broken" ? throw new FileNotFoundException("the host's own") : files(name, from) };

		await Assert.That(() => Run(engine, "requires library \"broken\"")).Throws<FileNotFoundException>().WithMessage("the host's own");
		await Assert.That(() => Run(engine, "requires library \"Acme.Widgets.dll\"\nrequires library \"broken\"")).Throws<FileNotFoundException>().WithMessage("the host's own");
	}

	/// <summary>
	/// A network share is not opened for a script that is not on it, whatever <c>refuse</c> would say, as opening one tells the
	/// other computer who the user is: the answer is a refusal, before <c>refuse</c> is asked.
	/// </summary>
	/// <remarks>
	/// The share's name is one that cannot exist (RFC 2606), so a resolver that did open it would find nothing (null). On Windows only:
	/// elsewhere a path that starts with two slashes is one on this computer.
	/// </remarks>
	[Test]
	public async Task A_share_is_not_opened_for_a_script_elsewhere()
	{
		if (!OperatingSystem.IsWindows())
			return;
		var asked = false;
		var resolver = LibraryResolvers.Files(Folder, refuse: _ => { asked = true; return null; });

		await Assert.That(resolver("//reqq.invalid/share/a.dll", "")?.Refused).IsEqualTo("it is on a network share, and the file that requires it is not");
		await Assert.That(asked).IsFalse();
	}
}
