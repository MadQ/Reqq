using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Reqq.Sdk.Tests;

/// <summary>
/// The other packages, <c>Reqq.Hosting</c>, <c>Reqq.Packages</c> and <c>Reqq.Cli</c>, as they would be published (language design §14): packed, and
/// then installed from a folder as their users would from nuget.org. The solution's own projects use each other's output, so nothing else
/// notices when a package lacks a file. They are here, as the tests of <c>Reqq.Sdk</c> have the folder with a source of packages.
/// </summary>
/// <remarks>One after another: each packs and builds for some seconds on several cores, and tests elsewhere have to be on time.</remarks>
[NotInParallel(nameof(PublishedPackageTests))]
public partial class PublishedPackageTests
{
	const string Project = """
		<Project Sdk="Microsoft.NET.Sdk">
			<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
			<ItemGroup><PackageReference Include="{0}" Version="{1}" /></ItemGroup>
		</Project>
		""";

	/// <summary>
	/// The program on the page of <c>Reqq.Hosting</c>, its <c>README.md</c>, builds with the package as its only reference and writes what the page shows. A second
	/// program then runs a script on every tier, with a <c>dynamic</c> value, which needs every one of the assemblies in the package at some point, and catches an
	/// exception of <c>Reqq.Runtime</c>, the one other assembly whose types a host may name. A third names a type of the binder, which must not compile: those
	/// assemblies are in the package to run, and a host that used them would break with any version.
	/// </summary>
	[Test]
	public async Task A_program_hosts_scripts_with_the_package()
	{
		using var folder = new ProjectFolder();
		var packed = folder.Pack("Reqq.Hosting");
		await Assert.That(packed.Code).IsEqualTo(0).Because(packed.Output);
		folder.Write("app/app.csproj", string.Format(Project, "Reqq.Hosting", ProjectFolder.Version));
		var (code, output) = Sample("Reqq.Hosting");
		folder.Write("app/Program.cs", code);
		await Assert.That(folder.Dotnet("run", "--project", "app")).IsEqualTo(new Run(0, output));

		folder.Write("app/Program.cs", """
			using Reqq.Hosting;
			using Reqq.Runtime;

			foreach (var tier in Enum.GetValues<ExecutionTier>())
				try
				{
					new ReqqEngine { Tier = tier }.Run("d as dynamic = 20\nsay d + 1\nsay deep(1)\nprocedure deep(n as int) as int\n\treturn deep(n + 1)\nend");
				}
				catch (ReqqException e)
				{
					Console.WriteLine(tier + " " + e.Id);
				}
			""");
		await Assert.That(folder.Dotnet("run", "--project", "app").Output).IsEqualTo("21\nTiered RQ1003\n21\nInterpreter RQ1003\n21\nCompiled RQ1003\n");

		folder.Write("app/Program.cs", "Console.WriteLine(typeof(Reqq.Semantics.Binding.Binder));");
		await Assert.That(folder.Dotnet("build", "app").Output).Contains("error CS0234");
	}

	/// <summary>
	/// The program on the page of <c>Reqq.Packages</c>, but with the package <c>Acme.Parts</c> of the folder's own source in the script's place of the one the page names,
	/// so that no test needs the network: the C# is the page's. It fetches the package, which takes <c>reqq-fetch</c> and the rest of the folder
	/// <c>nuget</c>, that the package has to put beside the program. That is so for a published program too, which runs again from where it was published.
	/// </summary>
	[Test]
	public async Task A_program_fetches_packages_with_the_package()
	{
		using var folder = new ProjectFolder();
		folder.AddPackage();
		foreach (var name in (string[])["Reqq.Hosting", "Reqq.Packages"])
		{
			var packed = folder.Pack(name);
			await Assert.That(packed.Code).IsEqualTo(0).Because(packed.Output);
		}

		folder.Write("app/app.csproj", string.Format(Project, "Reqq.Packages", ProjectFolder.Version));
		var page = Sample("Reqq.Packages").Code;
		var code = page.Replace("\"Humanizer.Core\" \"2.14.1\"", "\"Acme.Parts\" \"1.0.0\"").Replace("use Humanizer", "use Acme")
			.Replace("\"the_kettle_is_on\".Humanize()", "Bolt(4).Length").Replace("new PackageFetcher()", "new PackageFetcher(args[0]) { AllowSources = _ => true }");
		await Assert.That(code.Split('\n').Except(page.Split('\n')).Count()).IsEqualTo(4);
		folder.Write("app/Program.cs", code);

		var published = folder.Dotnet("publish", "app", "--output", "out");
		await Assert.That(published.Code).IsEqualTo(0).Because(published.Output);
		await Assert.That(folder.Program("out/app", folder.Root)).IsEqualTo(new Run(0, "4\n"));
	}

	/// <summary>
	/// <c>dotnet tool install</c> gives a <c>reqq</c> that runs a script, and one with a package, for which it starts <c>reqq-fetch</c>. The tool goes to a folder of
	/// the test's, as <c>--global</c> would change the user's own.
	/// </summary>
	[Test]
	public async Task The_command_is_installed_as_a_tool()
	{
		using var folder = new ProjectFolder();
		folder.AddPackage();
		var packed = folder.Pack("Reqq.Cli");
		await Assert.That(packed.Code).IsEqualTo(0).Because(packed.Output);
		var installed = folder.Dotnet("tool", "install", "Reqq.Cli", "--tool-path", "tools");
		await Assert.That(installed.Code).IsEqualTo(0).Because(installed.Output);

		folder.Write("hello.reqq", "parse arg name\nsay \"Hello,\" name");
		await Assert.That(folder.Program("tools/reqq", "--sandbox", "hello.reqq", "Ada")).IsEqualTo(new Run(0, "Hello, Ada\n"));
		folder.Write("bolt.reqq", "requires package \"Acme.Parts\" \"1.0.0\"\nuse Acme\nsay Bolt(4).Length");
		await Assert.That(folder.Program("tools/reqq", "--sandbox", "--allow", "package:Acme.Parts@1.0.0", "--allow", "feed:" + folder.At("feed"), "bolt.reqq").Output).StartsWith("4\n");
	}

	/// <summary>
	/// What a package's page on nuget.org shows is in each: a description of its own, where NuGet would say <c>Package Description</c>, the page's text, and the
	/// project's address. (The repository's is that of the clone's <c>origin</c>, so another one in a fork.) Every link of the text is a whole address, as nuget.org has no other files of the repository, and one to a file here is to a file there is.
	/// </summary>
	[Test]
	[Arguments("Reqq.Hosting")]
	[Arguments("Reqq.Packages")]
	[Arguments("Reqq.Cli")]
	[Arguments("Reqq.Sdk")]
	public async Task A_package_has_what_its_page_shows(string name)
	{
		using var folder = new ProjectFolder();
		if (name != "Reqq.Sdk") // which the folder has already
			await Assert.That(folder.Pack(name).Code).IsEqualTo(0);
		using var package = ZipFile.OpenRead(folder.At($"feed/{name}.{ProjectFolder.Version}.nupkg"));
		var about = Text(name + ".nuspec");
		await Assert.That(about).DoesNotContain("Package Description");
		await Assert.That(about).Contains("<readme>README.md</readme>");
		await Assert.That(about).Contains("<projectUrl>https://github.com/MadQ/Reqq</projectUrl>");

		const string Here = "https://github.com/MadQ/Reqq/blob/dev/";
		foreach (Match link in Link().Matches(Text("README.md")))
		{
			var address = link.Groups[1].Value;
			await Assert.That(address).StartsWith("https://");
			if (address.StartsWith(Here, StringComparison.Ordinal))
				await Assert.That(File.Exists(Path.Combine(ProjectFolder.Source(name), "..", "..", address[Here.Length..].Split('#')[0]))).IsTrue().Because(address);
		}

		string Text(string entry)
		{
			using var reader = new StreamReader(package.GetEntry(entry)!.Open());
			return reader.ReadToEnd();
		}
	}

	/// <summary>The C# program on the page of the package <paramref name="name"/>, and what the page says it writes.</summary>
	static (string Code, string Output) Sample(string name)
	{
		var sample = CSharpSample().Match(File.ReadAllText(Path.Combine(ProjectFolder.Source(name), "README.md")).ReplaceLineEndings("\n"));
		return (sample.Groups[1].Value, sample.Groups[2].Value);
	}

	[GeneratedRegex("```csharp\n(.*?)```\n\n```output\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex CSharpSample();

	[GeneratedRegex(@"\]\(([^)]+)\)")]
	private static partial Regex Link();
}
