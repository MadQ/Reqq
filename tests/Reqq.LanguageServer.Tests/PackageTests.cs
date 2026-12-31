using System.Text.Json.Nodes;
using Reqq.Hosting;

namespace Reqq.LanguageServer.Tests;

/// <summary>
/// The NuGet packages that scripts require, in an editor (docs/design/packages.md, <i>In editors</i>). An editor's server fetches nothing and asks nothing, as nobody can be asked there: it shows what a run, or
/// <c>reqq --fetch</c>, has fetched, and has to notice when that is there.
/// </summary>
/// <remarks>
/// What was fetched is given by the tests, of the libraries of <c>tests/libraries</c>: fetching itself is what <c>Reqq.Packages.Tests</c> are for, where a real <c>reqq</c> does both. <see cref="Kept"/> stands for the folder
/// where <c>reqq</c> keeps its lists: a file coming into it is all the server sees of a fetch.
/// </remarks>
public sealed class PackageTests : IDisposable
{
	static readonly string Built = Path.Combine(AppContext.BaseDirectory, "cases", "libraries", "lib");

	readonly string folder = Directory.CreateTempSubdirectory("reqq-ls-").FullName;

	public void Dispose() => Directory.Delete(folder, recursive: true);

	/// <summary>Not made here: on a new computer it is not there before the first fetch.</summary>
	string Kept => Path.Combine(folder, "kept");

	string Uri => FileUris.FromPath(Path.Combine(folder, "a.reqq"));

	const string Text = "requires package \"Acme.Widgets\" \"1.2.0\"\nuse Acme.Widgets\nw = Widget(\"a\", 2)\nsay w.Gear";

	/// <summary>
	/// A script whose package is not fetched has the error RQ0057 at the package, which says what to do. Once it is fetched, the errors go away by themselves, without a change of the text, and colors, hover and completion know the
	/// package's types, and the types of what it needs.
	/// </summary>
	/// <remarks>The file is written after the answer is there, as a fetch does. That the folder is new at that moment is part of the test.</remarks>
	[Test]
	public async Task A_fetched_package_is_known_by_itself()
	{
		ScriptPackages? fetched = null;
		List<string> asked = [];
		using var editor = new Editor(looksAtFiles: true, packages: new(Kept, (script, packages) =>
		{
			asked.Add($"{Path.GetFileName(script)} {string.Join(' ', packages.Select(p => $"{p.Id}@{p.Version}"))}");
			return Volatile.Read(ref fetched);
		}));

		editor.Open(Uri, Text);
		var message = (string?)editor.Published().Diagnostics[0]!["message"];
		await Assert.That(message).IsEqualTo("The package 'Acme.Widgets' can't be loaded: the script's packages are not fetched yet: run it, or choose 'Fetch Packages' in the editor.");

		Volatile.Write(ref fetched, new([new PackageFiles("Acme.Widgets", "1.2.0", [Path.Combine(Built, "Acme.Widgets.dll")]), new PackageFiles("Acme.Gears", "1.0.0", [Path.Combine(Built, "Acme.Gears.dll")])]));
		Directory.CreateDirectory(Kept);
		File.WriteAllText(Path.Combine(Kept, "a.json"), "");
		await Assert.That(editor.Published().Problems).IsEmpty();

		await Assert.That(editor.Colors(Uri, Text)).Contains("Widget type");
		JsonNode? Ask(string method, int line, int character) => editor.Request(method, new() { ["textDocument"] = new JsonObject { ["uri"] = Uri }, ["position"] = new JsonObject { ["line"] = line, ["character"] = character } })["result"];
		await Assert.That(Ask("textDocument/hover", 3, 7)!.ToJsonString()).Contains("Widget.Gear as Gear");
		await Assert.That(Ask("textDocument/completion", 3, 6)!.AsArray().Select(item => (string?)item!["label"])).Contains("Gear");
		await Assert.That(asked.Distinct()).IsEquivalentTo(["a.reqq Acme.Widgets@1.2.0"]);
	}

	/// <summary>
	/// The error at a package that is not fetched has a quick fix, which is the extensions' own command <i>Fetch Packages</i>. An editor without that command is offered nothing. Visual Studio Code
	/// runs the command itself, and must not hear of it from the server as well, as a second command of the name is an error there. Visual Studio sends every command to the server, which then tells the
	/// extension with a message.
	/// </summary>
	/// <param name="option">What the extension says of itself: <c>command</c> is Visual Studio Code's, <c>message</c> Visual Studio's, and the empty one stands for another editor.</param>
	[Test]
	[Arguments("command")]
	[Arguments("message")]
	[Arguments("")]
	public async Task Packages_can_be_fetched_from_the_error(string option)
	{
		using var editor = new Editor(initialize: false, packages: new(Kept, (_, _) => null));
		var capabilities = editor.Request("initialize", new() { ["capabilities"] = new JsonObject(), ["initializationOptions"] = new JsonObject { ["fetchPackages"] = option } })["result"]!["capabilities"]!;
		await Assert.That(capabilities["executeCommandProvider"]?.ToJsonString()).IsEqualTo(option == "message" ? """{"commands":["reqq.fetchPackages"]}""" : null);
		editor.Open(Uri, Text);
		editor.Published();

		var everywhere = new JsonObject { ["start"] = new JsonObject { ["line"] = 0, ["character"] = 0 }, ["end"] = new JsonObject { ["line"] = 0, ["character"] = 30 } };
		var fixes = editor.Request("textDocument/codeAction", new() { ["textDocument"] = new JsonObject { ["uri"] = Uri }, ["range"] = everywhere, ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() } })["result"]!.AsArray();
		await Assert.That(fixes.Select(f => $"{f!["title"]}: {f["command"]?["command"]} {f["edit"]}")).IsEquivalentTo(option == "" ? [] : new[] { "Fetch the script's packages: reqq.fetchPackages " });

		editor.Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 7, ["method"] = "workspace/executeCommand", ["params"] = new JsonObject { ["command"] = "reqq.fetchPackages" } }.ToJsonString());
		var answer = editor.Read()!;
		if (option == "message")
		{
			await Assert.That((string?)answer["method"]).IsEqualTo("reqq/fetchPackages");
			answer = editor.Read()!;
		}

		await Assert.That((int)answer["id"]!).IsEqualTo(7);
		await Assert.That(answer["error"] is null).IsEqualTo(option == "message");
	}
	/// <summary>Nothing of a package runs, as of a library: what is loaded has no code, so not even the traps that .NET itself would set off.</summary>
	/// <remarks>The traps are explained at <see cref="LibraryTests.Nothing_of_a_library_runs"/>. The assembly is read from this process: the server's is the one that was loaded from no file.</remarks>
	[Test]
	public async Task Nothing_of_a_package_runs()
	{
		const string text = "requires package \"Acme.Traps\" \"1.0.0\"\nuse Acme.Traps\nother = Purse of Coin(4, Coin.Dime)\nsay other.Take()";
		using var editor = new Editor(packages: new(Kept, (_, _) => new([new PackageFiles("Acme.Traps", "1.0.0", [Path.Combine(Built, "Acme.Traps.dll")])])));

		editor.Open(Uri, text);

		await Assert.That(editor.Published().Problems).IsEmpty();
		var loaded = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "Acme.Traps" && a.Location.Length == 0).ToArray();
		await Assert.That(loaded).IsNotEmpty();
		foreach (var body in loaded.SelectMany(a => a.GetTypes()).SelectMany(t => t.GetMethods((System.Reflection.BindingFlags)62)).Select(m => m.GetMethodBody()).OfType<System.Reflection.MethodBody>())
			await Assert.That(body.GetILAsByteArray()!.Length).IsEqualTo(1);
	}

	/// <summary>
	/// In a project a script's packages are the project's, as its build has them (<see cref="ProjectPackages"/>): what was fetched for scripts is not asked. Before the first build the error says to build; a version that the project does
	/// not have is the build's error; and one that only NuGet's list has, as it has no library, is right.
	/// </summary>
	[Test]
	public async Task A_projects_script_has_its_projects_packages()
	{
		var widgets = Path.Combine(folder, "nuget", "acme.widgets", "1.2.0", "lib", "net10.0", "Acme.Widgets.dll");
		Directory.CreateDirectory(Path.GetDirectoryName(widgets)!);
		File.Copy(Path.Combine(Built, "Acme.Widgets.dll"), widgets);
		File.WriteAllText(Path.Combine(folder, "kettle.rqproj"), "");
		using var editor = new Editor(packages: new(Kept, (_, _) => throw new InvalidOperationException("asked for a project's script")));

		editor.Open(Uri, Text);
		await Assert.That((string?)editor.Published().Diagnostics[0]!["message"]).IsEqualTo("The package 'Acme.Widgets' can't be loaded: the editor doesn't know the packages of 'kettle.rqproj' yet: build it once, with 'dotnet build'.");

		Directory.CreateDirectory(Path.Combine(folder, "obj"));
		File.WriteAllLines(Path.Combine(folder, "obj", "kettle.rqproj.references.txt"), [widgets, Path.Combine(Built, "Acme.Gears.dll")]);
		File.WriteAllText(Path.Combine(folder, "obj", "project.assets.json"), """{"version":3,"libraries":{"Acme.All/1.0.0":{"type":"package"}}}""");
		editor.Change(Uri, Text);
		await Assert.That(editor.Published().Problems).IsEmpty();

		editor.Change(Uri, "requires package \"Acme.All\" \"1.0\"\n" + Text);
		await Assert.That(editor.Published().Problems).IsEmpty();

		editor.Change(Uri, Text.Replace("1.2.0", "1.3.0"));
		await Assert.That((string?)editor.Published().Diagnostics[0]!["message"]).Contains("this one has no PackageReference to version 1.3.0 of it");
	}
}
