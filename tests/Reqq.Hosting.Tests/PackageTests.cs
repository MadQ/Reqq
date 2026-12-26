namespace Reqq.Hosting.Tests;

/// <summary>
/// The packages a script requires (docs/design/packages.md), as a host sees them: what its resolver is asked, how often, and what comes of each answer. What the
/// language makes of them is in the conformance cases (<c>cases/packages</c>), and fetching in <c>Reqq.Packages.Tests</c>.
/// </summary>
/// <remarks>The packages are made of the libraries that <c>Libraries.targets</c> puts beside the cases, which nothing here refers to.</remarks>
public class PackageTests
{
	static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "cases", "libraries", "lib");

	const string Uses = "requires package \"Acme.Widgets\" \"1.2\"\nuse Acme.Widgets\nsay Widget(\"a\", 2)";

	static PackageFiles[] Widgets => [new("Acme.Widgets", "1.2.0", [Path.Combine(Folder, "Acme.Widgets.dll")]), new("Acme.Gears", "1.0.0", [Path.Combine(Folder, "Acme.Gears.dll")])];

	/// <summary>Runs <paramref name="source"/> and gives its diagnostics, then what it wrote.</summary>
	static string Run(ReqqEngine engine, string source)
	{
		var output = new StringWriter { NewLine = "\n" };
		engine.Output = output;
		var result = engine.Run(source, "main.reqq");
		return string.Join("\n", [.. result.Diagnostics.Select(d => $"{d.Id} {d.Line} {d.Message}"), output.ToString().TrimEnd()]).Trim();
	}

	/// <summary>A host that sets no resolver loads no package: RQ0056 at the clause, and the script does not run.</summary>
	/// <remarks>This is the sandbox's default, as for libraries: a package's code can do anything the process can.</remarks>
	[Test]
	public async Task Without_a_resolver_no_package_is_loaded() =>
		await Assert.That(Run(new ReqqEngine(), "requires package \"Acme.Widgets\" \"1.2.0\"\nsay \"ran\""))
			.IsEqualTo("RQ0056 1 No package can be loaded here: the host loads no packages (it sets no package resolver).");

	/// <summary>
	/// The resolver is asked once for all the packages of a script and its modules, each once, with the version in full and the file that has it first.
	/// </summary>
	/// <remarks>The module requires the script's package again, in other capitals and with a version written out, which is the same package to NuGet.</remarks>
	[Test]
	public async Task All_packages_are_asked_for_together()
	{
		List<string> asked = [];
		var engine = new ReqqEngine
		{
			Modules = (name, _) => new ScriptModule(name, "requires package \"ACME.widgets\" \"1.2.0.0\"; requires package \"Acme.Gears\" \"01.0-Beta+5\""),
			Packages = packages =>
			{
				asked.Add(string.Join(" ", packages.Select(p => $"{p.Id}@{p.Version}:{p.RequiredBy}")));
				return new(PackageProblem.NotFound(packages[1].Id, "it is lost"), PackageProblem.Refuse(packages[0].Id, "nobody likes it"));
			},
		};

		var run = Run(engine, "requires package \"Acme.Widgets\" \"1.2\"\nrequires \"m\"");

		await Assert.That(asked[0].Split(' ').Order()).IsEquivalentTo(["Acme.Gears@1.0.0-Beta:m", "Acme.Widgets@1.2.0:main.reqq"]);
		await Assert.That(run.Split('\n').Order()).IsEquivalentTo(["RQ0057 1 The package 'Acme.Gears' can't be loaded: it is lost.", "RQ0058 1 The package 'Acme.Widgets' is not loaded: nobody likes it."]);
	}

	/// <summary>
	/// The engine keeps a compiled script while its resolver gives the same answer: a refusal turns into a run at once when the host changes its mind, and back.
	/// </summary>
	/// <remarks>The <c>reqq</c> command depends on it: it asks after a refusal, and then runs the same text again.</remarks>
	[Test]
	public async Task An_answer_holds_until_it_changes()
	{
		var found = new ScriptPackages(Widgets);
		var allowed = false;
		var engine = new ReqqEngine { Packages = _ => allowed ? found : new(PackageProblem.Refuse("Acme.Widgets", "not yet")) };

		await Assert.That(Run(engine, Uses)).StartsWith("RQ0058");
		allowed = true;
		await Assert.That(Run(engine, Uses)).IsEqualTo("a (2)");
		await Assert.That(Run(engine, Uses)).IsEqualTo("a (2)");
		allowed = false;
		await Assert.That(Run(engine, Uses)).StartsWith("RQ0058");
	}

	/// <summary>
	/// A package's library is apart from one the host has loaded itself, by the same name: the script's types are the package's. With a host's own way to load, they are what that gives.
	/// </summary>
	/// <remarks>The host's copy is loaded first, where .NET would find it for anyone who asks by name.</remarks>
	[Test]
	public async Task Packages_are_apart_from_the_hosts_libraries()
	{
		var own = System.Reflection.Assembly.LoadFrom(Path.Combine(Folder, "Acme.Widgets.dll"));
		const string script = "requires package \"Acme.Widgets\" \"1.2.0\"\nuse Acme.Widgets\nreturn Widget(\"a\", 2)";

		var apart = new ReqqEngine { Packages = _ => new(Widgets) }.Run(script, "main.reqq").ExitValue!;
		var shared = new ReqqEngine { Packages = _ => new(Widgets, System.Reflection.Assembly.LoadFrom) }.Run(script, "main.reqq").ExitValue!;

		await Assert.That(apart.GetType().Assembly == own).IsFalse();
		await Assert.That(apart.GetType().Assembly.FullName).IsEqualTo(own.FullName);
		await Assert.That(shared.GetType().Assembly == own).IsTrue();
	}

	/// <summary>
	/// What .NET has itself is not loaded from a package that brings a copy: the script's types are .NET's, and with them every value that is passed around.
	/// </summary>
	/// <remarks>The copy is .NET's own file under a temporary folder, as packages for an older .NET have one. Its own namespace needs the grant that .NET's types need.</remarks>
	[Test]
	public async Task What_dotnet_has_is_not_loaded_from_a_package()
	{
		var folder = Directory.CreateTempSubdirectory("reqq-").FullName;
		try
		{
			var json = typeof(System.Text.Json.JsonDocument).Assembly.Location;
			var copy = Path.Combine(folder, Path.GetFileName(json));
			File.Copy(json, copy);
			var engine = new ReqqEngine { Packages = _ => new([new PackageFiles("System.Text.Json", "9.0.0", [copy])]) };

			var value = engine.Run("requires package \"System.Text.Json\" \"9.0.0\"\nuse System.Text.Json.JsonDocument\nreturn JsonDocument.Parse(\"1\")", "main.reqq").ExitValue;

			await Assert.That(value is System.Text.Json.JsonDocument).IsTrue();
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	/// <summary>A program can't be built when a package's file of native code has the name of a .NET library that the program needs, as both would lie in one folder: RQ0227 names the two.</summary>
	/// <remarks>The native file need not exist: nothing is copied before <see cref="BuildResult.WriteTo"/>. A run is not affected, as the two are in folders of their own there.</remarks>
	[Test]
	public async Task Native_code_with_the_name_of_a_library_is_a_clash()
	{
		var native = Path.Combine(Folder, "native", "Acme.Widgets.dll");
		var engine = new ReqqEngine { Packages = _ => new([new PackageFiles("Acme.Widgets", "1.2.0", [Path.Combine(Folder, "Acme.Widgets.dll")], [native])]) };

		var built = engine.Build("requires package \"Acme.Widgets\" \"1.2.0\"\nuse Acme.Widgets\nsay Widget(\"a\", 2)", "main.reqq", "main");

		await Assert.That(string.Join(' ', built.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0227");
		await Assert.That(built.Diagnostics[0].Message).Contains($"'{native}' have one name");
	}

	/// <summary>A file of a package that can't be loaded, and a package that the resolver has no files for, are RQ0057 at the clause, not an exception out of the engine.</summary>
	[Test]
	public async Task What_a_resolver_leaves_out_is_an_error_of_the_script()
	{
		var engine = new ReqqEngine { Packages = _ => new([new PackageFiles("Acme.Traps", "1.0.0", [Path.Combine(Folder, "no.such.dll")])]) };

		await Assert.That(Run(engine, "requires package \"Acme.Traps\" \"1.0.0\"")).StartsWith("RQ0057 1 The package 'Acme.Traps' can't be loaded: its library 'no.such.dll' can't be loaded (");
		await Assert.That(Run(engine, "requires package \"Acme.Widgets\" \"1.0.0\"")).IsEqualTo("RQ0057 1 The package 'Acme.Widgets' can't be loaded: the host does not say where its files are.");
	}

	/// <summary>
	/// A session's later entries have an earlier one's packages, can require them again, and can add others, while a value made before keeps its type. The resolver is asked for all of them together, the new
	/// one last, and not for one the session has. Another version of one of those is RQ0059.
	/// </summary>
	[Test]
	public async Task A_session_can_add_packages()
	{
		var output = new StringWriter { NewLine = "\n" };
		List<string> asked = [];
		var session = new ReqqSession(new ReqqEngine
		{
			Output = output,
			Packages = packages =>
			{
				asked.Add(string.Join(' ', packages.Select(p => p.Id)));
				return new(packages.Count == 1 ? [Widgets[0]] : Widgets);
			},
		});
		string Run(string entry) => string.Join(" ", session.Run(entry).Diagnostics.Select(d => d.Id));

		await Assert.That(Run("requires package \"Acme.Widgets\" \"1.2.0\"\nuse Acme.Widgets\nw = Widget(\"a\", 2)")).IsEqualTo("");
		await Assert.That(Run("requires package \"Acme.Widgets\" \"1.2\"; say w")).IsEqualTo("");
		await Assert.That(Run("requires package \"Acme.Widgets\" \"1.3\"")).IsEqualTo("RQ0059");
		// An entry that fails adds nothing.
		await Assert.That(Run("requires package \"Acme.Gears\" \"1.0.0\"\nsay unknown()")).IsEqualTo("RQ0110");
		await Assert.That(Run("requires package \"Acme.Gears\" \"1.0.0\"\nuse Acme.Gears\nw = Widget(\"b\", 3)\nsay Gear(4).Teeth")).IsEqualTo("");
		await Assert.That(Run("say w; say Gear(5).Teeth")).IsEqualTo("");

		await Assert.That(asked).IsEquivalentTo(["Acme.Widgets", "Acme.Widgets Acme.Gears", "Acme.Widgets Acme.Gears"]);
		await Assert.That(output.ToString()).IsEqualTo("a (2)\n4\nb (3)\n5\n");
	}

	/// <summary>
	/// Native code that a later entry of a session brings is found for the library of an earlier one that calls it, also when that has looked for it in vain before. An entry that is refused brings
	/// nothing, and neither does another session's.
	/// </summary>
	/// <remarks>
	/// The two sessions get one and the same <see cref="ScriptPackages"/>, as a resolver that keeps its answers gives it, and each still has a copy of the library to itself.
	/// .NET asks the load context that the library is in, which was made before that code was known. <see cref="System.Runtime.InteropServices.NativeLibrary"/> asks it as a call of the library's would. The file is a
	/// copy of one of .NET's under a name of this test's own, as Windows finds a loaded DLL by its name for the whole process.
	/// </remarks>
	[Test]
	public async Task A_later_entry_can_bring_the_native_code()
	{
		var own = Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*System.IO.Compression.Native.*").First(file => Path.GetExtension(file) is ".dll" or ".so" or ".dylib");
		// Not beside the library, where .NET looks by itself.
		var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "alone", "native")).FullName;
		var native = Path.Combine(folder, "acme_later" + Path.GetExtension(own));
		File.Copy(own, native, overwrite: true);
		// A copy, which only this test loads, to find it again.
		var copy = Path.Combine(Path.GetDirectoryName(folder)!, "Acme.Widgets.dll");
		File.Copy(Path.Combine(Folder, "Acme.Widgets.dll"), copy, overwrite: true);
		PackageFiles widgets = new("Acme.Widgets", "1.2.0", [copy]);
		ScriptPackages alone = new([widgets]), both = new([widgets, new("Acme.Later", "1.0.0", [], [native])]);
		var engine = new ReqqEngine { Output = TextWriter.Null, Packages = packages => packages.Count == 1 ? alone : both };
		ReqqSession session = new(engine), other = new(engine);
		System.Reflection.Assembly[] Loaded() => [.. AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.Location == copy)];
		session.Run("requires package \"Acme.Widgets\" \"1.2.0\"");
		var library = Loaded().Single();
		other.Run("requires package \"Acme.Widgets\" \"1.2.0\"");
		var others = Loaded().Single(a => a != library);
		bool IsFound(System.Reflection.Assembly by) => System.Runtime.InteropServices.NativeLibrary.TryLoad("acme_later", by, null, out _);

		session.Run("requires package \"Acme.Later\" \"1.0.0\"\nsay unknown()");
		await Assert.That(IsFound(library)).IsFalse();
		session.Run("requires package \"Acme.Later\" \"1.0.0\"");
		// Before the other, as Windows finds what is loaded already for anyone.
		await Assert.That(IsFound(others)).IsFalse();
		await Assert.That(IsFound(library)).IsTrue();
	}

	/// <summary>
	/// Makes two libraries: <c>Acme.Doors</c>, whose one method, <c>Door.Open()</c>, gives a type of the other, called <paramref name="needed"/>. Any that the suite has as a file, another
	/// test may have loaded, and .NET would find it.
	/// </summary>
	static (PackageFiles Doors, PackageFiles Needed) Doors(string needed)
	{
		System.Reflection.Emit.PersistedAssemblyBuilder Library(string name) => new(new(name) { Version = new(1, 0) }, typeof(object).Assembly);
		const System.Reflection.TypeAttributes shown = System.Reflection.TypeAttributes.Public;
		var other = Library(needed);
		var key = other.DefineDynamicModule(needed).DefineType(needed + ".Key", shown);
		key.CreateType();
		var door = Library("Acme.Doors");
		var type = door.DefineDynamicModule("Acme.Doors").DefineType("Acme.Doors.Door", shown);
		var code = type.DefineMethod("Open", System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static, key, []).GetILGenerator();
		code.Emit(System.Reflection.Emit.OpCodes.Ldnull);
		code.Emit(System.Reflection.Emit.OpCodes.Ret);
		type.CreateType();
		PackageFiles Saved(System.Reflection.Emit.PersistedAssemblyBuilder library, string name)
		{
			// A folder for each, or .NET could find one beside the other.
			var file = Path.Combine(Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "alone", needed, name)).FullName, name + ".dll");
			library.Save(file);
			return new(name, "1.0.0", [file]);
		}
		return (Saved(door, "Acme.Doors"), Saved(other, needed));
	}

	/// <summary>When a package that an entry adds needs a library that no package has, the error names that package, not one of an earlier entry's, which are asked for with it and come first.</summary>
	[Test]
	public async Task A_sessions_error_names_the_package_that_was_added()
	{
		var (doors, _) = Doors("Acme.Lost");
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null, Packages = packages => new(packages.Count == 1 ? Widgets : [.. Widgets, doors]) });
		session.Run("requires package \"Acme.Widgets\" \"1.2.0\"");

		var error = session.Run("requires package \"Acme.Doors\" \"1.0.0\"\nuse Acme.Doors\nsay Door.Open()").Diagnostics.Single();

		await Assert.That($"{error.Id} {error.Line} {error.Message}").IsEqualTo("RQ0057 1 The package 'Acme.Doors' can't be loaded: the library 'Acme.Lost' is needed, and no package of the script's has it.");
	}

	/// <summary>A library that a package needs and does not say so can come from a package that a later entry requires: from the entry after that on, the first package's types find it.</summary>
	/// <remarks>
	/// Not in the entry that requires it: that may still be refused, and what a refused entry brings must not reach the session. NuGet gets what a package says it needs along with it, so this is for packages
	/// that leave it out.
	/// </remarks>
	[Test]
	public async Task A_later_entry_can_bring_a_library_that_was_missing()
	{
		var (doors, found) = Doors("Acme.Found");
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null, Packages = packages => new(packages.Count == 1 ? [doors] : [doors, found]) });
		string Run(string entry) => string.Join(' ', session.Run(entry).Diagnostics.Select(d => d.Id));

		await Assert.That(Run("requires package \"Acme.Doors\" \"1.0.0\"\nuse Acme.Doors")).IsEqualTo("");
		await Assert.That(Run("requires package \"Acme.Found\" \"1.0.0\"\nuse Acme.Found")).IsEqualTo("");
		await Assert.That(Run("k = Door.Open()\nk = Key()")).IsEqualTo("");
	}

	/// <summary>
	/// What a session has loaded stays, so a later package with which one of those would have to be another version is RQ0057, whose message names it, both versions, and what to do. The session
	/// goes on with what it has.
	/// </summary>
	/// <remarks>The resolver gives the two answers NuGet would: <c>Acme.Gears</c> 1.0.0 as what <c>Acme.Widgets</c> needs, and 2.0.0 once another package wants that.</remarks>
	[Test]
	public async Task A_session_does_not_change_a_loaded_package()
	{
		var output = new StringWriter { NewLine = "\n" };
		var session = new ReqqSession(new ReqqEngine
		{
			Output = output,
			Packages = packages => new(packages.Count == 1 ? Widgets : [Widgets[0], new("Acme.Gears", "2.0.0", Widgets[1].Libraries), new("Acme.Traps", "1.0.0", [Path.Combine(Folder, "Acme.Traps.dll")])]),
		});
		session.Run("requires package \"Acme.Widgets\" \"1.2.0\"\nuse Acme.Widgets");

		var added = session.Run("requires package \"Acme.Traps\" \"1.0.0\"").Diagnostics.Single();
		session.Run("say Widget(\"a\", 2)");

		await Assert.That($"{added.Id} {added.Message}").IsEqualTo("RQ0057 The package 'Acme.Traps' can't be loaded: it needs the package 'Acme.Gears' in version 2.0.0, and this session has loaded 1.0.0, which stays: start a new session, and require it first.");
		await Assert.That(output.ToString()).IsEqualTo("a (2)\n");
	}
}
