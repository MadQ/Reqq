using System.Diagnostics;
using System.Text;

namespace Reqq.Packages.Tests;

/// <summary>
/// Scripts with packages run and built by the <c>reqq</c> command, each time as a process of its own: what it asks for on its command line, says on its error output, and leaves in the folders.
/// </summary>
/// <remarks>
/// A test's process is no console, so <c>reqq</c> can't ask here, which is a case of its own; the question's text is tested in <c>GrantTests</c> of <c>Reqq.Cli.Tests</c>. Each test has
/// its feed and its folder for what NuGet fetches (<see cref="Feed"/>).
/// </remarks>
public class CommandTests
{
	const string Widgets = "requires package \"Acme.Widgets\" \"1.2.0\"\nuse Acme.Widgets\nsay Widget(\"a\", 2)";

	/// <summary>
	/// Where it can't ask, <c>reqq</c> refuses before anything is fetched, and ends with the option that allows the package; then, with it, with the one for the source, which works too as it is written. With both the script
	/// runs, and says that it fetches the first time only.
	/// </summary>
	[Test]
	public async Task A_package_is_fetched_once_it_is_allowed()
	{
		using var feed = new Feed();
		var script = feed.Script("widgets.reqq", Widgets);
		const string getting = "reqq: getting Acme.Widgets 1.2.0 from NuGet (Ctrl+C stops)\n";

		var refused = Reqq(feed, "--sandbox", script);
		await Assert.That((refused.Code, refused.Output)).IsEqualTo((1, ""));
		await Assert.That(refused.Error).StartsWith($"{script}(1,18): error RQ0058: The package 'Acme.Widgets' is not loaded: its code can do anything you can, and it was not allowed to run.\n");
		await Assert.That(refused.Error).EndsWith("\nreqq: to grant what the script needs, run it with --allow package:Acme.Widgets@1.2.0\n");

		var source = Reqq(feed, "--sandbox", "--allow", "package:Acme.Widgets@1.2.0", script);
		await Assert.That(source.Error).StartsWith(getting + $"{script}(1,18): error RQ0058: ");
		await Assert.That(source.Error).EndsWith($"\nreqq: to grant what the script needs, run it with --allow \"feed:{feed.Source}\"\n");
		await Assert.That(Directory.Exists(feed.Fetched)).IsFalse();

		string[] both = ["--sandbox", "--allow", "package:acme.widgets@1.2", "--allow", "feed:" + feed.Source, script];
		await Assert.That(Reqq(feed, both)).IsEqualTo(new Run(0, "a (2)\n", getting));
		await Assert.That(Reqq(feed, both)).IsEqualTo(new Run(0, "a (2)\n", ""));
	}

	/// <summary>With the sandbox off a script's packages, and the sources beside it, need no option. A name that is no package in one version is refused before the script is looked at.</summary>
	[Test]
	public async Task Without_a_sandbox_nothing_has_to_be_allowed()
	{
		using var feed = new Feed();
		var script = feed.Script("widgets.reqq", Widgets);

		await Assert.That(Reqq(feed, "--dangerously-grant-all", script).Output).IsEqualTo("a (2)\n");
		await Assert.That(Reqq(feed, "--allow", "package:Acme.Widgets", script)).IsEqualTo(new Run(1, "", "reqq: error RQ9002: 'package:Acme.Widgets' names no package in one version, as 'package:Dapper@2.1.35' does\n"));
	}

	/// <summary>
	/// A program that <c>--build</c> makes has the libraries of its packages, those they need too, and runs without NuGet, the feed and the fetched files: all three are gone. The code of an <c>interpret</c> in it
	/// has the packages as well.
	/// </summary>
	/// <remarks>Building asks nothing, but takes nothing from a source of the script's own either, unless an option allows it.</remarks>
	[Test]
	public async Task A_program_has_the_libraries_of_its_packages()
	{
		using var feed = new Feed();
		var script = feed.Script("widgets.reqq", Widgets + "\ninterpret \"\"\"requires package \"Acme.Widgets\" \"1.2.0\"; use Acme.Widgets; say Widget(\"b\", 3)\"\"\"\nsay Widget(\"c\").Gear is null");
		var folder = Path.Combine(feed.Folder, "program");

		await Assert.That(Reqq(feed, "--build", script, "--output", folder).Error).EndsWith($"\nreqq: to grant what the script needs, run it with --allow \"feed:{feed.Source}\"\n");
		var built = Reqq(feed, "--build", "--allow", "feed:" + feed.Source, script, "--output", folder);
		await Assert.That(built.Code).IsEqualTo(0).Because(built.Error);
		Directory.Delete(feed.Source, recursive: true);
		Directory.Delete(feed.Fetched, recursive: true);
		Directory.Delete(feed.Scripts, recursive: true);

		await Assert.That(Directory.GetFiles(folder, "Acme.*").Select(file => Path.GetFileName(file))).IsEquivalentTo(["Acme.Widgets.dll", "Acme.Gears.dll"]);
		await Assert.That(Launch(feed, "dotnet", Path.Combine(folder, "widgets.dll"))).IsEqualTo(new Run(0, "a (2)\nb (3)\nFalse\n", ""));
	}

	/// <summary>
	/// A program has the native code of its packages beside it, where .NET finds it, and runs once what was fetched is gone. A script whose program would have the name of that code's file can't be built, as one
	/// would overwrite the other.
	/// </summary>
	[Test]
	public async Task A_program_has_the_native_code_of_its_packages()
	{
		using var feed = new Feed();
		var script = feed.Script("check.reqq", "requires package \"Acme.Native\" \"1.0.0\"\nuse Acme.Native\nsay Checksum.Of(\"hello\")");
		var folder = Path.Combine(feed.Folder, "program");

		var built = Reqq(feed, "--build", "--allow", "feed:" + feed.Source, script, "--output", folder);
		await Assert.That(built.Code).IsEqualTo(0).Because(built.Error);
		if (OperatingSystem.IsWindows())
		{
			var clash = Reqq(feed, "--build", "--allow", "feed:" + feed.Source, script, "--name", "Acme_CRC", "--output", folder + "2");
			await Assert.That(clash.Error).Contains("error RQ0227: ").And.Contains("the program and the native library '");
		}

		Directory.Delete(feed.Fetched, recursive: true);
		await Assert.That(Launch(feed, "dotnet", Path.Combine(folder, "check.dll"))).IsEqualTo(new Run(0, "907060870\n", ""));
	}

	/// <summary>
	/// In the build of a project, which passes its packages' libraries with <c>--reference</c>, a <c>requires package</c> is one of those, in that version, and nothing is fetched; another version is an
	/// error that names the project's <c>PackageReference</c>.
	/// </summary>
	/// <remarks>The paths are those of a folder as NuGet lays it out, which is what a project's build passes. <c>--inputs</c> is what tells such a build from another.</remarks>
	[Test]
	public async Task A_projects_script_has_its_projects_packages()
	{
		using var feed = new Feed();
		string Library(string id, string version)
		{
			var path = Path.Combine(feed.Folder, "packages", id.ToLowerInvariant(), version, "lib", "net10.0", id + ".dll");
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.Copy(Path.Combine(AppContext.BaseDirectory, "cases", "libraries", "lib", id + ".dll"), path);
			return path;
		}

		var folder = Path.Combine(feed.Folder, "program");
		string[] options = ["--reference", Library("Acme.Widgets", "1.2.0"), "--reference", Library("Acme.Gears", "1.0.0"), "--output", folder, "--inputs", Path.Combine(feed.Folder, "inputs.txt")];

		var built = Reqq(feed, ["--build", feed.Script("widgets.reqq", Widgets), .. options]);
		await Assert.That((built.Code, built.Error)).IsEqualTo((0, ""));
		await Assert.That(Launch(feed, "dotnet", Path.Combine(folder, "widgets.dll")).Output).IsEqualTo("a (2)\n");

		var other = Reqq(feed, ["--build", feed.Script("other.reqq", Widgets.Replace("1.2.0", "1.3.0")), .. options]);
		await Assert.That(other.Error).Contains("(1,18): error RQ0057: The package 'Acme.Widgets' can't be loaded: a project has its own packages, and this one has no PackageReference to version 1.3.0 of it.");
		await Assert.That(Directory.Exists(feed.Fetched)).IsFalse();
	}

	/// <summary>
	/// A package that only needs others has no library that would tell a project's build of it: NuGet's list of the project's packages does, which the build passes too. The types of those it needs
	/// are the script's to use, as in a run of <c>reqq</c>. A version that is not in the list stays an error.
	/// </summary>
	/// <remarks>The list is cut down to the part that is read. That a real build passes it is seen in the tests of <c>Reqq.Sdk</c>.</remarks>
	[Test]
	[Arguments("1.0", 0)]
	[Arguments("1.1", 1)]
	public async Task A_projects_package_may_have_no_library(string version, int code)
	{
		using var feed = new Feed();
		var list = Path.Combine(feed.Folder, "project.assets.json");
		File.WriteAllText(list, """{"version":3,"libraries":{"Acme.All/1.0.0":{"type":"package"}}}""");

		var built = Reqq(feed, "--build", feed.Script("all.reqq", $"requires package \"acme.all\" \"{version}\"\nuse Acme.Widgets\nsay Widget(\"a\", 2)"), "--reference", list, "--reference", Path.Combine(AppContext.BaseDirectory, "cases", "libraries", "lib", "Acme.Widgets.dll"), "--output", Path.Combine(feed.Folder, "program"), "--inputs", Path.Combine(feed.Folder, "inputs.txt"));

		await Assert.That(built.Code).IsEqualTo(code);
		await Assert.That(built.Error.Contains("RQ0057")).IsEqualTo(code != 0);
	}
	sealed record Run(int Code, string Output, string Error);

	static Run Reqq(Feed feed, params string[] args) => Launch(feed, Executable, "", args);

	static Run Launch(Feed feed, string program, string argument) => Launch(feed, program, "", [argument]);

	/// <summary>Runs <paramref name="program"/> with <paramref name="input"/>, and NuGet's packages in the feed's folder.</summary>
	static Run Launch(Feed feed, string program, string input, params string[] args)
	{
		var start = new ProcessStartInfo(program, args)
		{
			RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
			CreateNoWindow = true, // a console of its own, as in Reqq.Cli.Tests
		};
		start.Environment[Feed.NuGetPackages] = feed.Fetched;
		start.Environment["XDG_STATE_HOME"] = Path.Combine(feed.Folder, "state");
		using var process = Process.Start(start)!;
		var error = process.StandardError.ReadToEndAsync();
		var output = process.StandardOutput.ReadToEndAsync();
		process.StandardInput.Write(input);
		process.StandardInput.Close();
		if (!process.WaitForExit(TimeSpan.FromMinutes(1)))
		{
			process.Kill(entireProcessTree: true);
			throw new TimeoutException($"{program} {string.Join(' ', args)} did not end within a minute.");
		}

		return new(process.ExitCode, output.Result.ReplaceLineEndings("\n"), error.Result.ReplaceLineEndings("\n"));
	}

	/// <summary>The built command: this project's output folder with Reqq.Cli in place of Reqq.Packages.Tests.</summary>
	static readonly string Executable = Path.Combine(
		AppContext.BaseDirectory.Replace($"{Path.DirectorySeparatorChar}Reqq.Packages.Tests{Path.DirectorySeparatorChar}", $"{Path.DirectorySeparatorChar}Reqq.Cli{Path.DirectorySeparatorChar}"),
		OperatingSystem.IsWindows() ? "reqq.exe" : "reqq");
}
