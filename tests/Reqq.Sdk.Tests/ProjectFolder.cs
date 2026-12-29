using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace Reqq.Sdk.Tests;

/// <summary>What a process did: its exit code and what it wrote, with <c>\n</c> for every line end.</summary>
record Run(int Code, string Output);

/// <summary>
/// A folder outside the repository, whose settings would else count, for projects that a test writes and builds. Its
/// <c>nuget.config</c> names one source, a folder with the SDK's package as this build packed it, so no test needs the network.
/// </summary>
/// <remarks>
/// Packages are unpacked into a folder of the test's own, not the user's shared one: that would keep this version of the SDK and give it to later
/// tests, however it changed. No process is left running that could hold a file or remember one: MSBuild's nodes would.
/// </remarks>
sealed class ProjectFolder : IDisposable
{
	/// <summary>The repository's <c>artifacts</c> folder, and the configuration this was built in, as <c>artifacts/bin/Reqq.Sdk.Tests/debug</c> has them.</summary>
	static readonly string artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
	static readonly string configuration = Path.GetFileName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));

	/// <summary>The version of the packages, which <c>Directory.Build.props</c> gives this assembly too: <see cref="ProjectTests.Every_place_names_the_same_version"/> has the other places that a new one is written in.</summary>
	public static readonly string Version = typeof(ProjectFolder).Assembly.GetName().Version!.ToString(3);

	public string Root { get; } = Directory.CreateTempSubdirectory("reqq-sdk-").FullName is var path && path.StartsWith("/var/") && OperatingSystem.IsMacOS() ? "/private" + path : path; // where macOS's /var leads, as a program in it is told

	public ProjectFolder()
	{
		Directory.CreateDirectory(At("feed"));
		var package = Path.Combine(artifacts, "package", configuration, $"Reqq.Sdk.{Version}.nupkg");
		File.Copy(package, At($"feed/Reqq.Sdk.{Version}.nupkg"));
		Write("nuget.config", """<configuration><packageSources><clear /><add key="here" value="feed" /></packageSources></configuration>""");
	}

	public string At(string path) => Path.Combine(Root, path.Replace('/', Path.DirectorySeparatorChar));

	public void Write(string path, string text)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
		File.WriteAllText(At(path), text);
	}

	/// <summary>
	/// Puts a package <c>Acme.Parts</c> 1.0.0 with the libraries <c>Acme.Widgets</c> and <c>Acme.Gears</c> in the source. It has each twice, as packages may:
	/// in <c>lib</c> to run, and in <c>ref</c> to compile against, with no code in it.
	/// </summary>
	public void AddPackage()
	{
		using var package = ZipFile.Open(At("feed/Acme.Parts.1.0.0.nupkg"), ZipArchiveMode.Create);
		using (var text = new StreamWriter(package.CreateEntry("Acme.Parts.nuspec").Open()))
			text.Write("""
				<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata>
				<id>Acme.Parts</id><version>1.0.0</version><authors>Acme</authors><description>Parts.</description>
				<dependencies><group targetFramework="net11.0" /></dependencies>
				</metadata></package>
				""");
		foreach (var library in (string[])["Acme.Widgets", "Acme.Gears"])
		{
			package.CreateEntryFromFile(Path.Combine(artifacts, "bin", library, configuration, library + ".dll"), $"lib/net11.0/{library}.dll");
			package.CreateEntryFromFile(Path.Combine(artifacts, "obj", library, configuration, "ref", library + ".dll"), $"ref/net11.0/{library}.dll");
		}
	}

	/// <summary>Packs the project <paramref name="name"/> of <c>src/</c> into the source, from what is built already: a build here would wait for the one that runs the tests, or change it.</summary>
	public Run Pack(string name) => Dotnet("pack", Source(name), "--no-build", "--configuration", configuration, "--output", At("feed"));

	/// <summary>The folder of the project <paramref name="name"/> of <c>src/</c>.</summary>
	public static string Source(string name) => Path.Combine(artifacts, "..", "src", name);

	public Run Dotnet(params string[] args) => Start("dotnet", args);

	/// <summary>Runs the program a build made: <paramref name="path"/> is without <c>.exe</c>, which only Windows has.</summary>
	public Run Program(string path, params string[] args) => Start(At(path) + (OperatingSystem.IsWindows() ? ".exe" : ""), args);

	Run Start(string program, string[] args)
	{
		var start = new ProcessStartInfo(program, args)
		{
			WorkingDirectory = Root,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8,
			CreateNoWindow = true,
		};
		// What the 'dotnet test' that runs this set for itself is not for another build.
		foreach (var name in start.Environment.Keys.Where(name => name.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToArray()) // it is removed from
			start.Environment.Remove(name);
		start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
		start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
		start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
		start.Environment["NUGET_PACKAGES"] = At("packages");
		start.Environment["XDG_STATE_HOME"] = At("state"); // where reqq keeps things, but on Windows: see Dispose

		using var process = Process.Start(start)!;
		var output = process.StandardOutput.ReadToEndAsync();
		var error = process.StandardError.ReadToEndAsync();
		if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
		{
			process.Kill(entireProcessTree: true);
			throw new TimeoutException($"{program} {string.Join(' ', args)} did not end within two minutes.");
		}

		return new(process.ExitCode, (output.Result + error.Result).ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// Deletes the folder: again for two seconds, as Windows may hold a file of a program a moment longer than its process lives. And the lists of
	/// packages in it that <c>reqq</c> keeps in the user's own folder on Windows, as the tests of <c>Reqq.Packages</c> do.
	/// </summary>
	public void Dispose()
	{
		var kept = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ".reqq", "packages");
		if (OperatingSystem.IsWindows() && Directory.Exists(kept))
			foreach (var list in Directory.EnumerateFiles(kept, "*.json"))
				try
				{
					if (File.ReadAllText(list).Contains(Path.GetFileName(Root), StringComparison.Ordinal))
						File.Delete(list);
				}
				catch (IOException)
				{
					// Another test's, whose reqq writes it now: this test's have ended.
				}

		for (var tries = 20; ; tries--)
			try
			{
				Directory.Delete(Root, recursive: true);
				return;
			}
			catch (Exception e) when (tries > 0 && e is IOException or UnauthorizedAccessException)
			{
				Thread.Sleep(100);
			}
	}
}
