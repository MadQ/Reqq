using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json.Nodes;

namespace Reqq.LanguageServer.Tests;

/// <summary>
/// The .NET libraries that scripts require, in an editor (.NET interop §1, <i>Libraries of a script's own</i>): a script is checked
/// against a library's types with no question asked, which is safe only while none of the library's code runs, and an editor is open for
/// days, so the library must be free to change.
/// </summary>
/// <remarks>
/// <c>Acme.Traps</c> and <c>Acme.Widgets</c> are built from <c>tests/libraries</c> and copied beside the tests (<c>Libraries.targets</c>). The
/// libraries that change are written by the tests themselves (<see cref="Write"/>), with one empty class each.
/// </remarks>
public sealed class LibraryTests : IDisposable
{
	static readonly string Built = Path.Combine(AppContext.BaseDirectory, "cases", "libraries", "lib");

	readonly string folder = Directory.CreateTempSubdirectory("reqq-ls-").FullName;

	public void Dispose() => Directory.Delete(folder, recursive: true);

	/// <summary>The URI of a script in the test's folder, which need not be on disk.</summary>
	string Script(string name) => FileUris.FromPath(Path.Combine(folder, name));

	/// <summary>Writes a library with one public class <c>Acme.Tools.<paramref name="type"/></c>, whatever the file is called: its own name is <paramref name="name"/>.</summary>
	void Write(string file, string type, string name = "Acme.Tools")
	{
		var library = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
		library.DefineDynamicModule("Acme.Tools").DefineType($"Acme.Tools.{type}", TypeAttributes.Public | TypeAttributes.Class).CreateType();
		var path = Path.Combine(folder, file);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		library.Save(path + ".new");
		File.Move(path + ".new", path, overwrite: true);
	}

	/// <summary>Writes a file whole at once, as a server that looks at files must not see half of it here: it would answer twice.</summary>
	static void WriteAtOnce(string path, params string[] lines)
	{
		File.WriteAllLines(path + ".new", lines);
		File.Move(path + ".new", path, overwrite: true);
	}

	/// <summary>
	/// Nothing of a library runs for a check, colors, completion or a hover, whatever the script does with it: no constructor, static
	/// one, module initializer, attribute, operator or computed default value. This is what lets the server load a library without asking.
	/// </summary>
	/// <remarks>
	/// Every piece of code in <c>Acme.Traps</c> writes its name to the process's data, which the test reads. That the traps work is
	/// seen at the end, by making one of its structs from the file as it is; made from what the server loaded, it sets off none, as that has no code.
	/// Two traps went off in a check before the code was taken out: the default value that <c>Take()</c> leaves out, which .NET has an attribute of
	/// the library's compute, and the module initializer, which .NET runs when a value of an enum is made (<c>Coin.Dime</c>).
	/// </remarks>
	[Test]
	public async Task Nothing_of_a_library_runs()
	{
		const string text = """
			requires library "Acme.Traps.dll"
			use Acme.Traps
			money as Money
			money = money + Money()
			money = 5
			say money.Cents Money.Rate Money.Fee
			purse = Purse of int()
			other = Purse of Coin(4, Coin.Dime)
			say purse.Size purse[1] purse.Take() purse.TakeAll(1, 2, 3) "abc".Counted()
			purse.Size = 4
			purse.Add(3)
			do coin over purse
				say coin
			end
			row as Row = [1, 2]
			say Coin.Penny Coins.Made row
			loose as dynamic = purse
			say loose.Take()
			if loose is Purse of Coin then
				say other
			""";
		using var editor = new Editor();
		var uri = FileUris.FromPath(Path.Combine(Built, "traps.reqq"));
		editor.Open(uri, text);
		var (_, problems, diagnostics) = editor.Published();
		await Assert.That(problems).IsEmpty().Because(diagnostics.ToJsonString());
		await Assert.That(editor.Colors(uri, text)).Contains("Purse type");
		var lines = text.ReplaceLineEndings("\n").Split('\n');
		for (var line = 0; line < lines.Length; line++)
			for (var character = 0; character <= lines[line].Length; character += 2)
				foreach (var method in (string[])["textDocument/hover", "textDocument/completion"])
					editor.Request(method, new() { ["textDocument"] = new JsonObject { ["uri"] = uri }, ["position"] = new JsonObject { ["line"] = line, ["character"] = character } });

		Activator.CreateInstance(new DocumentLibraries().Load(Path.Combine(Built, "Acme.Traps.dll")).GetType("Acme.Traps.Money")!);
		await Assert.That(AppDomain.CurrentDomain.GetData("Acme.Traps")).IsNull();

		var traps = System.Reflection.Assembly.Load(File.ReadAllBytes(Path.Combine(Built, "Acme.Traps.dll")));
		Activator.CreateInstance(traps.GetType("Acme.Traps.Money")!);
		await Assert.That((string?)AppDomain.CurrentDomain.GetData("Acme.Traps")).StartsWith("module");
	}

	/// <summary>
	/// A library compiled ahead of time (ReadyToRun), with native code beside its .NET code, is one the server loads: many packages have such.
	/// </summary>
	/// <remarks>
	/// .NET's own libraries are, so the test takes a copy of one. The script uses nothing of it, as its types would be .NET's again; that there is
	/// no RQ0055 is what counts, since an image whose native code is taken out in a wrong way does not load.
	/// </remarks>
	[Test]
	public async Task A_library_compiled_ahead_of_time_loads()
	{
		File.Copy(typeof(System.Text.RegularExpressions.Regex).Assembly.Location, Path.Combine(folder, "ahead.dll"));
		using var editor = new Editor();
		editor.Open(Script("a.reqq"), "requires library \"ahead.dll\"\nsay 1");
		await Assert.That(editor.Published().Problems).IsEmpty();
	}

	/// <summary>
	/// So does one compiled ahead of time for another system: its .NET code is the same, and a package may have been made on any.
	/// </summary>
	/// <remarks>
	/// Such a file has its processor's number mixed with one for the system (on Linux with 0x7B79, on Windows with nothing). The test turns the
	/// copy of .NET's own library from the one into the other, so it is Linux's on Windows and Windows' on Linux. The first of the two was RQ0055
	/// on every system, on Linux for its own libraries, as .NET takes such a number only for a file that has the native code.
	/// </remarks>
	[Test]
	public async Task A_library_compiled_ahead_of_time_for_another_system_loads()
	{
		var image = File.ReadAllBytes(typeof(System.Text.RegularExpressions.Regex).Assembly.Location);
		using (var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(image)))
		{
			var machine = pe.PEHeaders.CoffHeaderStartOffset;
			image[machine] ^= 0x79;
			image[machine + 1] ^= 0x7B;
		}
		File.WriteAllBytes(Path.Combine(folder, "elsewhere.dll"), image);
		using var editor = new Editor();
		editor.Open(Script("a.reqq"), "requires library \"elsewhere.dll\"\nsay 1");
		await Assert.That(editor.Published().Problems).IsEmpty();
	}

	/// <summary>
	/// A library can be built again while a script that requires it is open, as its file is not locked; and once the editor says that files
	/// changed, the script is checked against the new one.
	/// </summary>
	/// <remarks>The second library lacks the type the script uses and has another, so an answer from the first is told apart both ways.</remarks>
	[Test]
	public async Task A_library_can_be_built_again()
	{
		using var editor = new Editor();
		editor.Open(Script("a.reqq"), "requires library \"tools.dll\"\nuse Acme.Tools.Hammer\nsay Hammer()");
		await Assert.That(editor.Published().Problems).Contains("RQ0054 (0,17)-(0,28)");

		Write("tools.dll", "Hammer");
		editor.Notify("workspace/didChangeWatchedFiles", new() { ["changes"] = new JsonArray() });
		await Assert.That(editor.Published().Problems).IsEmpty();

		File.Delete(Path.Combine(folder, "tools.dll"));
		Write("tools.dll", "Saw");
		editor.Notify("workspace/didChangeWatchedFiles", new() { ["changes"] = new JsonArray() });
		await Assert.That(editor.Published().Problems).IsNotEmpty();
		editor.Change(Script("a.reqq"), "requires library \"tools.dll\"\nuse Acme.Tools.Saw\nsay Saw()");
		await Assert.That(editor.Published().Problems).IsEmpty();
	}

	/// <summary>
	/// Two versions of a library cannot be loaded together, but a script whose path is changed from one to the other has only the new
	/// one, and two scripts may have one each. Only a script that requires both has the error <c>reqq</c> gives (RQ0055).
	/// </summary>
	[Test]
	public async Task Each_document_has_the_version_it_names_now()
	{
		Write("1/tools.dll", "Hammer");
		Write("2/tools.dll", "Saw");
		using var editor = new Editor();
		editor.Open(Script("a.reqq"), "requires library \"1/tools.dll\"\nuse Acme.Tools.Hammer\nsay Hammer()");
		await Assert.That(editor.Published().Problems).IsEmpty();
		editor.Open(Script("b.reqq"), "requires library \"2/tools.dll\"\nuse Acme.Tools.Saw\nsay Saw()");
		await Assert.That(editor.Published().Problems).IsEmpty();

		editor.Change(Script("a.reqq"), "requires library \"2/tools.dll\"\nuse Acme.Tools.Saw\nsay Saw()");
		await Assert.That(editor.Published().Problems).IsEmpty();
		editor.Change(Script("a.reqq"), "requires library \"2/tools.dll\"\nrequires library \"1/tools.dll\"\nuse Acme.Tools.Saw\nsay Saw()");
		await Assert.That(editor.Published().Problems).IsEquivalentTo(["RQ0055 (1,17)-(1,30)"]);
	}

	/// <summary>
	/// A library that another needs is the one beside that other, not one of the same name that an earlier text of the script required:
	/// an error about it would stay for as long as the script is open, and <c>reqq</c> would not have it.
	/// </summary>
	/// <remarks>
	/// The library in <c>old</c> is called <c>Acme.Gears</c>, as the one <c>Acme.Widgets</c> needs, but has no <c>Gear</c>. The script requires it,
	/// and then others: first instead of it, then before it, where the needed one is loaded first and <c>old</c> is the one refused.
	/// </remarks>
	[Test]
	public async Task A_needed_library_is_not_one_of_an_earlier_text()
	{
		foreach (var name in (string[])["Acme.Widgets.dll", "Acme.Gears.dll"])
			File.Copy(Path.Combine(Built, name), Path.Combine(folder, name));
		Write("old/Acme.Gears.dll", "Hammer", "Acme.Gears");
		using var editor = new Editor();
		editor.Open(Script("a.reqq"), "requires library \"old/Acme.Gears.dll\"");
		await Assert.That(editor.Published().Problems).IsEmpty();
		const string widgets = "requires library \"Acme.Widgets.dll\"\n", use = "use Acme.Widgets.Widget\nsay Widget(\"a\", 2).Gear";
		editor.Change(Script("a.reqq"), widgets + use);
		await Assert.That(editor.Published().Problems).IsEmpty();

		editor.Change(Script("a.reqq"), "requires library \"old/Acme.Gears.dll\"");
		await Assert.That(editor.Published().Problems).IsEmpty();
		editor.Change(Script("a.reqq"), widgets + "requires library \"old/Acme.Gears.dll\"\n" + use);
		await Assert.That(editor.Published().Problems).IsEquivalentTo(["RQ0055 (1,17)-(1,37)"]);
	}

	/// <summary>
	/// A library that could not be read, as a build was writing it, is there once it can be: the script then has the errors of a
	/// script opened now.
	/// </summary>
	/// <remarks>
	/// The second library has the first one's name, so it is loaded while the first is half there, and would stay in its way: the
	/// error belongs to the first then, and to the second once the first is whole.
	/// </remarks>
	[Test]
	public async Task A_library_that_was_half_written_is_loaded_once_it_is_whole()
	{
		Write("1/tools.dll", "Hammer");
		Write("2/tools.dll", "Saw");
		var file = Path.Combine(folder, "1", "tools.dll");
		var whole = File.ReadAllBytes(file);
		File.WriteAllBytes(file, whole[..(whole.Length / 2)]);
		using var editor = new Editor();
		editor.Open(Script("a.reqq"), "requires library \"1/tools.dll\"\nrequires library \"2/tools.dll\"");
		await Assert.That(editor.Published().Problems).IsEquivalentTo(["RQ0055 (0,17)-(0,30)"]);

		File.WriteAllBytes(file, whole);
		editor.Notify("workspace/didChangeWatchedFiles", new() { ["changes"] = new JsonArray() });
		await Assert.That(editor.Published().Problems).IsEquivalentTo(["RQ0055 (1,17)-(1,30)"]);
	}

	/// <summary>
	/// A script that does not require a library has none of its types, though the process has loaded it for another document: the
	/// errors are there that <c>reqq</c> would give, whether the <c>use</c> names a type or the namespace.
	/// </summary>
	[Test]
	[Arguments("use Acme.Tools.Hammer\nsay Hammer()")]
	[Arguments("use Acme.Tools\nsay Hammer()")]
	public async Task Another_documents_library_does_not_count(string text)
	{
		Write("tools.dll", "Hammer");
		using var editor = new Editor();
		editor.Open(Script("a.reqq"), "requires library \"tools.dll\"\nuse Acme.Tools.Hammer\nsay Hammer()");
		await Assert.That(editor.Published().Problems).IsEmpty();

		editor.Open(Script("b.reqq"), text);
		await Assert.That(editor.Published().Problems).IsNotEmpty();
	}

	/// <summary>
	/// A script has the libraries that a build of its project listed, with no <c>requires library</c>, for its check, its colors, completion and a hover. Without a list, or with
	/// one whose library is not built, the error at the <c>use</c> says to build. The server sees by itself that either has come or changed: nothing here tells it.
	/// </summary>
	/// <remarks>
	/// The script is in a folder of the project's, and another project above that one has a list too, with a library the script must not get: the nearest counts, and
	/// from when it is there, as the script is open before it is.
	/// The list has a line for a file that is no library, as a package may have one, which must not cost the others. Each <c>Published</c> waits for the server's next look, and the answer to a request comes with nothing before it: that file must not have everything loaded again each time either.
	/// </remarks>
	[Test]
	public async Task A_script_has_its_projects_libraries()
	{
		var project = Path.Combine(folder, "kettle");
		Directory.CreateDirectory(Path.Combine(folder, "obj"));
		Directory.CreateDirectory(Path.Combine(project, "obj"));
		File.WriteAllText(Path.Combine(folder, "outer.rqproj"), "");
		Write("outer.dll", "Saw");
		File.WriteAllLines(Path.Combine(folder, "obj", "outer.rqproj.references.txt"), [Path.Combine(folder, "outer.dll")]);
		File.WriteAllText(Path.Combine(project, "native.dll"), "no library");
		const string text = "use Acme.Tools\nh = Hammer()\nsay h";
		var uri = Script("kettle/parts/a.reqq");
		using var editor = new Editor(looksAtFiles: true);

		// A path that no file can have, which every look at the files meets from here on, and must not end the server.
		editor.Open("file:///c:/a%00b/x.reqq", "say 1");
		editor.Published();

		editor.Open(uri, text);
		await Assert.That(editor.Published().Diagnostics.ToJsonString()).DoesNotContain("kettle.rqproj");

		File.WriteAllText(Path.Combine(project, "kettle.rqproj"), "");
		var (_, problems, diagnostics) = editor.Published();
		// RQ0101, or RQ0177 when another test has made the process load a library with that namespace.
		await Assert.That(problems[0]).EndsWith(" (0,4)-(0,14)");
		await Assert.That((string?)diagnostics[0]!["message"]).EndsWith(" The editor doesn't know the libraries of 'kettle.rqproj' yet: build it once, with 'dotnet build'.");

		WriteAtOnce(Path.Combine(project, "obj", "kettle.rqproj.references.txt"), Path.Combine(project, "native.dll"), Path.Combine(folder, "lib", "tools.dll"));
		(_, _, diagnostics) = editor.Published();
		await Assert.That((string?)diagnostics[0]!["message"]).EndsWith(" 'tools.dll', a library of 'kettle.rqproj', is not there: build the project.");

		Write("lib/tools.dll", "Hammer");
		await Assert.That(editor.Published().Problems).IsEmpty();
		await Assert.That(editor.Colors(uri, text)).Contains("Hammer type");
		JsonNode? Ask(string method) => editor.Request(method, new() { ["textDocument"] = new JsonObject { ["uri"] = uri }, ["position"] = new JsonObject { ["line"] = 1, ["character"] = 6 } })["result"];
		await Assert.That(Ask("textDocument/hover")!.ToJsonString()).Contains("Acme.Tools.Hammer");
		await Assert.That(Ask("textDocument/completion")!.AsArray().Select(item => (string?)item!["label"])).Contains("Hammer");

		Write("lib/tools.dll", "Chisel");
		await Assert.That(editor.Published().Problems).IsNotEmpty();
	}

	/// <summary>
	/// A script in a project needs no <c>use</c> for a type of .NET's, as its build asks for none: the program has no sandbox. Completion and a hover know the type too. The same
	/// text in no project is an error that says what to add, as <c>reqq</c> would refuse to run it, and becomes one again when the project goes.
	/// </summary>
	/// <remarks>The project is not built: what .NET has doesn't depend on that.</remarks>
	[Test]
	public async Task A_projects_script_may_use_every_type()
	{
		const string text = "say File.Exists(\"x\")\nsay System.IO.Path.GetTempPath()";
		var project = Path.Combine(folder, "kettle.rqproj");
		var uri = Script("a.reqq");
		using var editor = new Editor(looksAtFiles: true);
		editor.Open(uri, text);
		var (_, problems, diagnostics) = editor.Published();
		await Assert.That(problems.Select(p => p.Split(' ')[0]).Distinct()).IsEquivalentTo(["RQ0133"]);
		await Assert.That((string?)diagnostics[0]!["message"]).EndsWith("start the script with 'use System.IO.File'.");

		File.WriteAllText(project, "");
		await Assert.That(editor.Published().Problems).IsEmpty();
		await Assert.That(editor.Colors(uri, text)).Contains("File type");
		JsonNode? Ask(string method, int character) => editor.Request(method, new() { ["textDocument"] = new JsonObject { ["uri"] = uri }, ["position"] = new JsonObject { ["line"] = 0, ["character"] = character } })["result"];
		await Assert.That(Ask("textDocument/hover", 5)!.ToJsonString()).Contains("System.IO.File");
		await Assert.That(Ask("textDocument/completion", 12)!.AsArray().Select(item => (string?)item!["label"])).Contains("Exists");

		File.Delete(project);
		await Assert.That(editor.Published().Problems).IsNotEmpty();
	}

	/// <summary>
	/// Everything a project's script may use does not include what another open script has: each has a copy of its libraries, all in one process. So a script whose project lacks a
	/// library gets the error its build would give, whether it names the type in a <c>use</c>, by its full name or by the namespace; and in one project, a
	/// second script's library is its own copy, so a value of one type of it fits a parameter of another's.
	/// </summary>
	/// <remarks>
	/// The scripts of the project name <c>Gear</c> in full, and get one from a member of <c>Widget</c>, which is their own copy's: were the named one from another script's copy, they would
	/// be different types, and the assignment an error.
	/// </remarks>
	[Test]
	public async Task A_projects_script_has_its_own_copies_only()
	{
		var (with, without) = (Path.Combine(folder, "with"), Path.Combine(folder, "without"));
		Directory.CreateDirectory(Path.Combine(with, "obj"));
		Directory.CreateDirectory(without);
		File.WriteAllText(Path.Combine(with, "with.rqproj"), "");
		File.WriteAllText(Path.Combine(without, "without.rqproj"), "");
		Write("tools.dll", "Hammer");
		File.WriteAllLines(Path.Combine(with, "obj", "with.rqproj.references.txt"), [Path.Combine(folder, "tools.dll"), Path.Combine(Built, "Acme.Widgets.dll")]);
		using var editor = new Editor();
		const string text = "use Acme.Tools, Acme.Widgets\nsay Hammer()\ng as Acme.Gears.Gear = Widget(\"a\", 2).Gear\nsay g.Teeth";
		foreach (var name in (string[])["with/a.reqq", "with/b.reqq", "with/c.reqq"])
		{
			editor.Open(Script(name), text);
			await Assert.That(editor.Published().Problems).IsEmpty();
		}

		foreach (var lacking in (string[])["use Acme.Tools.Hammer\nsay Hammer()", "say Acme.Tools.Hammer()", "use Acme.Tools\nsay Hammer()",
			"say Acme.Widgets.Widget.Finish.Painted", "f as Acme.Widgets.Widget.Finish? = null\nsay f", "b as Acme.Widgets.Box of int? = null\nsay b"])
		{
			editor.Open(Script("without/a.reqq"), lacking);
			var problems = editor.Published().Problems;
			await Assert.That(problems).IsNotEmpty().Because(lacking);
			// Its advice, a 'use', would be of no help.
			await Assert.That(string.Join(", ", problems)).DoesNotContain("RQ0133").Because(lacking);
		}
	}

	/// <summary>
	/// A project from anywhere can list what it likes, so a library on a network share is not looked at unless the project is on that share: opening a file there tells another
	/// computer who the user is, and here it would happen when a script is opened.
	/// </summary>
	/// <remarks><c>\\?\</c> before a path is another way to write it, which counts as a share too, as some shares are written so. The test then needs no network, and the library would load if it were tried.</remarks>
	[Test]
	public async Task A_listed_library_on_a_share_is_left_alone()
	{
		if (!OperatingSystem.IsWindows())
			return; // a share is a folder like any other
		Directory.CreateDirectory(Path.Combine(folder, "obj"));
		File.WriteAllText(Path.Combine(folder, "kettle.rqproj"), "");
		Write("tools.dll", "Hammer");
		File.WriteAllLines(Path.Combine(folder, "obj", "kettle.rqproj.references.txt"), [@"\\?\" + Path.Combine(folder, "tools.dll")]);
		using var editor = new Editor();
		editor.Open(Script("a.reqq"), "use Acme.Tools.Hammer");
		await Assert.That(editor.Published().Problems).IsNotEmpty();
	}

	/// <summary>
	/// A module, or a library a script requires, that comes or changes has the script checked again, though the editor doesn't say that files changed: Visual Studio doesn't while a project is open.
	/// </summary>
	[Test]
	public async Task Files_that_come_and_change_are_noticed()
	{
		using var editor = new Editor(looksAtFiles: true);
		editor.Open(Script("a.reqq"), "requires \"b.reqq\"\nrequires library \"tools.dll\"\nsay twice(2)");
		await Assert.That(editor.Published().Problems).Contains("RQ0054 (1,17)-(1,28)");

		Write("tools.dll", "Hammer");
		await Assert.That(editor.Published().Problems).DoesNotContain("RQ0054 (1,17)-(1,28)");

		WriteAtOnce(Path.Combine(folder, "b.reqq"), "procedure twice(n as int) as int", "\treturn n * 2", "end");
		await Assert.That(editor.Published().Problems).IsEmpty();

		WriteAtOnce(Path.Combine(folder, "b.reqq"), "procedure thrice(n as int) as int", "\treturn n * 3", "end");
		await Assert.That(editor.Published().Problems).IsNotEmpty();
	}

	/// <summary>
	/// What a library needs is found beside it: a member whose type is in another library has that type's members. The other library's
	/// types are not the script's to name, which is RQ0226 as in a run, though nothing used one before.
	/// </summary>
	[Test]
	public async Task A_library_that_another_needs_is_found_beside_it()
	{
		using var editor = new Editor();
		var uri = FileUris.FromPath(Path.Combine(Built, "needed.reqq"));
		editor.Open(uri, "requires library \"Acme.Widgets.dll\"\nuse Acme.Widgets, Acme.Gears\nsay Widget(\"a\", 2)");
		await Assert.That(editor.Published().Problems).IsEquivalentTo(["RQ0226 (1,18)-(1,28)"]);
	}
}
