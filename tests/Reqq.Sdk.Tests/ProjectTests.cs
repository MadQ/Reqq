using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace Reqq.Sdk.Tests;

/// <summary>
/// <c>.rqproj</c> projects (docs/design/visual-studio.md), each built by <c>dotnet build</c> with the package as it would be published. What the compiler
/// makes of a script is tested elsewhere; here is what a build adds: when it compiles, what lies beside the program, and what it says.
/// </summary>
/// <remarks>A build takes seconds, so a test here goes through several steps with one project.</remarks>
public class ProjectTests
{
	static readonly string Project = $"""<Project Sdk="Reqq.Sdk/{ProjectFolder.Version}" />""";

	/// <summary>
	/// The smallest project makes a program called as the project, for a debugger in the configuration <c>Debug</c> alone. A second build compiles nothing; one after a
	/// change of a module does, though the module is outside the project's folder, where nothing but the script says it is.
	/// </summary>
	/// <remarks>
	/// Then the script does something with a <c>dynamic</c> value, for which it needs two more libraries of Reqq's: .NET finds them only if the build
	/// wrote them to <c>kettle.deps.json</c> as well, which it would not do by itself, as no project file changed. Publishing has a file of its own for that,
	/// and <c>--no-build</c> a way of its own there, without the compile that the libraries are otherwise added after. At the end a module goes away and comes back as it was:
	/// nothing is newer than the last program then, and still the build that failed between them must not count as one that need not be done again.
	/// </remarks>
	[Test]
	public async Task A_project_is_built_when_something_of_it_changed()
	{
		using var folder = new ProjectFolder();
		folder.Write("kettle/kettle.rqproj", Project);
		folder.Write("kettle/main.reqq", "requires \"../shared/times.reqq\"\nparse arg word\nsay word times(21)");
		folder.Write("shared/times.reqq", "procedure times(n as int) as int\n\treturn n * 2\nend");
		const string Built = "kettle/bin/Debug/net11.0/kettle";

		await Assert.That(folder.Dotnet("build", "kettle").Output).Contains(" 0 Warning(s)\n    0 Error(s)");
		await Assert.That(folder.Program(Built, "é")).IsEqualTo(new Run(0, "é 42\n"));
		await Assert.That(IsForDebugger(folder.At(Built + ".dll"))).IsTrue();

		var compiled = File.GetLastWriteTimeUtc(folder.At("kettle/obj/Debug/net11.0/kettle.dll"));
		await Assert.That(folder.Dotnet("build", "kettle").Code).IsEqualTo(0);
		await Assert.That(File.GetLastWriteTimeUtc(folder.At("kettle/obj/Debug/net11.0/kettle.dll"))).IsEqualTo(compiled);

		folder.Write("shared/times.reqq", "procedure times(n as int) as int\n\td as dynamic = n\n\treturn d * 3\nend");
		await Assert.That(folder.Dotnet("build", "kettle").Code).IsEqualTo(0);
		await Assert.That(folder.Program(Built, "é")).IsEqualTo(new Run(0, "é 63\n"));

		await Assert.That(folder.Dotnet("publish", "kettle", "--output", "out").Code).IsEqualTo(0);
		await Assert.That(folder.Program("out/kettle", "é")).IsEqualTo(new Run(0, "é 63\n"));
		await Assert.That(IsForDebugger(folder.At("out/kettle.dll"))).IsFalse();

		await Assert.That(folder.Dotnet("publish", "kettle", "--no-build", "--output", "again").Code).IsEqualTo(0);
		await Assert.That(folder.Program("again/kettle", "é")).IsEqualTo(new Run(0, "é 63\n"));

		File.Move(folder.At("shared/times.reqq"), folder.At("shared/away"));
		await Assert.That(folder.Dotnet("build", "kettle").Code).IsEqualTo(1);
		File.Move(folder.At("shared/away"), folder.At("shared/times.reqq"));
		await Assert.That(folder.Dotnet("build", "kettle").Code).IsEqualTo(0);
		await Assert.That(folder.Program(Built, "é")).IsEqualTo(new Run(0, "é 63\n"));
	}

	/// <summary>
	/// A script can <c>use</c> what its project references, a package and a C# project, with no <c>requires library</c>: here namespaces of one word too. A library that
	/// the script requires itself is found by the program as well, though no project file names it.
	/// </summary>
	/// <remarks>
	/// The package has reference assemblies, which are there to compile against and have no code: a program with a copy of one would fail. The C# project uses
	/// the package too, and so has a copy of its libraries beside its own, which must not count as a second.
	/// <para>
	/// The list for the language server is there before anything is built, by the target Visual Studio runs when it opens a project, and names the C# project's library,
	/// which is not there then. A build leaves it as it is.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_script_uses_what_its_project_references()
	{
		using var folder = new ProjectFolder();
		folder.AddPackage();
		folder.Write("tally/Tally.csproj", """
			<Project Sdk="Microsoft.NET.Sdk">
				<PropertyGroup><TargetFramework>net11.0</TargetFramework><CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies></PropertyGroup>
				<ItemGroup><PackageReference Include="Acme.Parts" Version="1.0.0" /></ItemGroup>
			</Project>
			""");
		folder.Write("tally/Count.cs", "namespace Tally; public static class Count { public static int Teeth(Acme.Widgets.Widget w) => w.Gear.Teeth; }");
		folder.Write("own/Own.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>""");
		folder.Write("own/Mine.cs", "namespace Own; public static class Mine { public static string Word => \"mine\"; }");
		folder.Write("parts/parts.rqproj", $"""
			<Project Sdk="Reqq.Sdk/{ProjectFolder.Version}">
				<PropertyGroup><MainScript>count.reqq</MainScript></PropertyGroup>
				<ItemGroup>
					<PackageReference Include="Acme.Parts" Version="1.0.0" />
					<ProjectReference Include="../tally/Tally.csproj" />
				</ItemGroup>
			</Project>
			""");
		folder.Write("parts/count.reqq", "requires library \"../own/bin/Debug/net11.0/Own.dll\"\nuse Tally, Acme, Acme.Widgets, Own\nsay Count.Teeth(Widget(\"a\", 2)) Bolt(3).Length Mine.Word");
		// One that the program doesn't have: only what MainScript names is compiled.
		folder.Write("parts/other.reqq", "this is no Reqq (");

		await Assert.That(folder.Dotnet("build", "own").Code).IsEqualTo(0);
		await Assert.That(folder.Dotnet("restore", "parts").Code).IsEqualTo(0);
		await Assert.That(folder.Dotnet("msbuild", "parts", "-t:CompileDesignTime", "-p:DesignTimeBuild=true", "-p:BuildProjectReferences=false").Code).IsEqualTo(0);
		var listed = File.ReadAllLines(folder.At("parts/obj/parts.rqproj.references.txt"));
		await Assert.That(listed.Select(file => Path.GetFileName(file)!)).IsEquivalentTo(["Acme.Widgets.dll", "Acme.Gears.dll", "Tally.dll"]);
		await Assert.That(listed.Where(File.Exists).Count()).IsEqualTo(2);

		var build = folder.Dotnet("build", "parts");

		await Assert.That(File.ReadAllLines(folder.At("parts/obj/parts.rqproj.references.txt"))).IsEquivalentTo(listed);
		await Assert.That(listed.All(File.Exists)).IsTrue();
		await Assert.That(build.Output).Contains(" 0 Warning(s)\n    0 Error(s)");
		await Assert.That(folder.Program("parts/bin/Debug/net11.0/parts")).IsEqualTo(new Run(0, "16 3 mine\n"));

		// A 'requires package', which reqq needs to run the script, is the project's package here, and has to have its version.
		folder.Write("parts/count.reqq", "requires package \"Acme.Parts\" \"1.0\"\nuse Acme\nsay Bolt(4).Length");
		await Assert.That(folder.Dotnet("build", "parts").Output).Contains(" 0 Warning(s)\n    0 Error(s)");
		await Assert.That(folder.Program("parts/bin/Debug/net11.0/parts")).IsEqualTo(new Run(0, "4\n"));
		// NuGet's list of them is passed too, as not every package has a library.
		await Assert.That(File.ReadAllLines(folder.At("parts/obj/Debug/net11.0/reqq.references.txt"))).Contains(Path.GetFullPath(folder.At("parts/obj/project.assets.json")));
		folder.Write("parts/count.reqq", "requires package \"Acme.Parts\" \"2.0.0\"\nsay 1");
		await Assert.That(folder.Dotnet("build", "parts").Output).Contains("error RQ0057: The package 'Acme.Parts' can't be loaded: a project has its own packages, and this one has no PackageReference to version 2.0.0 of it.");
	}

	/// <summary>
	/// An error in a script is the build's error, with its place. What a project asks for that can't be is RQ9010, before
	/// anything else is said: another .NET than the compiler's, something other than a console program, and a program that is not there.
	/// </summary>
	[Test]
	public async Task What_is_wrong_is_the_builds_error()
	{
		using var folder = new ProjectFolder();
		folder.Write("wrong/wrong.rqproj", Project);
		folder.Write("wrong/main.reqq", "say 1\nsay nope");
		var script = folder.Dotnet("build", "wrong");
		await Assert.That(script.Code).IsEqualTo(1);
		await Assert.That(script.Output).Contains("main.reqq(2,5): error RQ0100: ");
		await Assert.That(script.Output).Contains("'main.reqq' could not be built: reqq's errors above say why");

		foreach (var (property, error) in ((string, string)[])[
			("-p:TargetFramework=net10.0", "error RQ9010: this version of Reqq builds for 'net11.0', and the project's TargetFramework is 'net10.0'"),
			("-p:OutputType=Library", "error RQ9010: Reqq builds console programs only, so far: the project's OutputType has to be 'Exe', and is 'Library'"),
			("-p:MainScript=start.reqq", "error RQ9010: the project's program is 'start.reqq', which is not there"),
		])
		{
			var run = folder.Dotnet("build", "wrong", property);
			await Assert.That(run.Code).IsEqualTo(1);
			await Assert.That(run.Output).Contains(error);
			await Assert.That(run.Output).Contains("\n    1 Error(s)");
		}
	}

	/// <summary>
	/// <c>dotnet sln add</c> takes a project, which it would refuse for an extension it doesn't know: the SDK says which kind of project it is.
	/// </summary>
	[Test]
	public async Task A_solution_takes_a_project()
	{
		using var folder = new ProjectFolder();
		folder.Write("kettle/kettle.rqproj", Project);
		folder.Write("all.slnx", "<Solution />");

		await Assert.That(folder.Dotnet("sln", "all.slnx", "add", "kettle").Code).IsEqualTo(0);

		await Assert.That(File.ReadAllText(folder.At("all.slnx"))).Contains("Type=\"13b669be-bb05-4ddf-9536-439f39a36129\"");
	}

	/// <summary>
	/// The package is <c>dotnet new</c>'s too: <c>dotnet new reqq</c> makes a project that builds and runs, called as its folder. It fails when the version that the template names is not
	/// the package's own, which has to be written there by hand.
	/// </summary>
	/// <remarks>The templates are installed for this test alone, in a folder of its own (<c>--debug:custom-hive</c>), not for the user.</remarks>
	[Test]
	public async Task The_template_makes_a_project_that_runs()
	{
		using var folder = new ProjectFolder();
		string[] own = ["--debug:custom-hive", folder.At("hive")];
		await Assert.That(folder.Dotnet(["new", "install", $"feed/Reqq.Sdk.{ProjectFolder.Version}.nupkg", .. own]).Code).IsEqualTo(0);

		await Assert.That(folder.Dotnet(["new", "reqq", "--output", "teapot", .. own]).Code).IsEqualTo(0);

		await Assert.That(folder.Dotnet("build", "teapot").Output).Contains(" 0 Warning(s)\n    0 Error(s)");
		await Assert.That(folder.Program("teapot/bin/Debug/net11.0/teapot")).IsEqualTo(new Run(0, "Ahoy!\n"));
	}

	/// <summary>
	/// Reqq has one version, for the packages and the extensions for the editors alike (docs/design/language-design.md, § 14, <i>Packages</i>). <c>Directory.Build.props</c> has it, and gives it to every
	/// assembly, this one's included. The files here can't take it from there, so it is written in them by hand, and forgetting one is easy: an extension that kept its old number would go
	/// on the release beside packages of another, and a page would tell people to use a version that is not the newest.
	/// </summary>
	/// <param name="file">The file, from the repository's folder.</param>
	/// <param name="place">What stands around the version there, with <c>#</c> for the version: so that another number in the file, such as that of a library, doesn't count.</param>
	/// <param name="times">How often the file names it. Without this, a place that is written another way one day would no longer be looked at, and nothing would say so.</param>
	[Test]
	[Arguments("src/Reqq.Sdk/Templates/console/Kettle.rqproj", "\"Reqq.Sdk/#\"", 1)]
	[Arguments("src/Reqq.Sdk/Reqq.Sdk.csproj", "\"Reqq.Sdk/#\"", 1)]
	[Arguments("src/Reqq.Sdk/README.md", "\"Reqq.Sdk/#\"", 1)]
	[Arguments("docs/language/projects.md", "\"Reqq.Sdk/#\"", 3)]
	[Arguments("docs/repl/README.md", "reqq #, the Reqq REPL", 1)]
	[Arguments("editors/README.md", "reqq-vscode-#.vsix", 1)]
	[Arguments("editors/vscode/package.json", "\n\t\"version\": \"#\"", 1)]
	[Arguments("editors/vscode/package-lock.json", "\"name\": \"reqq\",\n\t\"version\": \"#\"", 1)]
	[Arguments("editors/vscode/package-lock.json", "\"name\": \"reqq\",\n\t\t\t\"version\": \"#\"", 1)]
	[Arguments("editors/visualstudio/source.extension.vsixmanifest", "Id=\"Reqq.VisualStudio\" Version=\"#\"", 1)]
	public async Task Every_place_names_the_same_version(string file, string place, int times)
	{
		var text = File.ReadAllText(Path.Combine(ProjectFolder.Source(".."), file)).ReplaceLineEndings("\n");

		var named = Regex.Matches(text, Regex.Escape(place).Replace("\\#", "([0-9][^\" ,]*?)")).Select(match => match.Groups[1].Value);

		await Assert.That(string.Join(' ', named)).IsEqualTo(string.Join(' ', Enumerable.Repeat(ProjectFolder.Version, times)));
	}

	/// <summary>Whether .NET is told not to optimize the library at <paramref name="path"/>: the flag 0x100 of its <c>Debuggable</c> attribute, whose value is a 1 in two bytes, then the flags.</summary>
	static bool IsForDebugger(string path)
	{
		using var pe = new PEReader(File.OpenRead(path));
		var metadata = pe.GetMetadataReader();
		foreach (var handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
		{
			var attribute = metadata.GetCustomAttribute(handle);
			if (attribute.Constructor.Kind == HandleKind.MemberReference
				&& metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } type
				&& metadata.StringComparer.Equals(metadata.GetTypeReference((TypeReferenceHandle)type).Name, "DebuggableAttribute"))
			{
				var value = metadata.GetBlobReader(attribute.Value);
				value.ReadUInt16();
				return (value.ReadInt32() & 0x100) != 0;
			}
		}

		return false;
	}
}
