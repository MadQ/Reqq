using System.IO.Compression;

namespace Reqq.Packages.Tests;

/// <summary>What is done once for all tests.</summary>
public static class Hooks
{
	/// <summary>Has this process's fetchers keep NuGet's packages elsewhere than in the user's own folder.</summary>
	[Before(Assembly)]
	public static void KeepPackagesApart() => Environment.SetEnvironmentVariable(Feed.NuGetPackages, Feed.Shared);

	/// <summary>Deletes that folder, but for libraries that a test's script has loaded, which Windows doesn't let go.</summary>
	[After(Assembly)]
	public static void DeletePackages()
	{
		foreach (var folder in Directory.EnumerateDirectories(Feed.Shared))
			try
			{
				Directory.Delete(folder, recursive: true);
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
			}
	}
}

/// <summary>
/// A temporary folder with a script's place, <see cref="Scripts"/>, and a feed of packages in a folder beside it, which the <c>nuget.config</c> there names as the only source. No test
/// needs the network.
/// </summary>
/// <remarks>
/// The feed has, made of the libraries of <c>tests/libraries</c>:
/// <list type="bullet">
/// <item><c>Acme.Widgets</c> 1.2.0, which needs <c>Acme.Gears</c> 1.0.0 or newer, and <c>Acme.Gears</c> 1.0.0;</item>
/// <item><c>Acme.Modern</c> 1.0.0, which needs <c>Acme.Gears</c> 2.0.0 or newer, and <c>Acme.Gears</c> 2.0.0;</item>
/// <item><c>Acme.Native</c>, whose library calls native code, and <c>Acme.Native.Lib</c>, which it needs, with that code and nothing else, as SQLite's packages are made. The code is a copy of a library of
/// .NET's own by another name, so it works on each system the tests run on; the files for the two other systems are none;</item>
/// <item><c>Acme.All</c>, which has nothing and needs <c>Acme.Widgets</c>, by way of <c>Acme.Most</c>, which has nothing either;</item>
/// <item><c>Acme.Tools</c>, which has only a build script.</item>
/// </list>
/// NuGet keeps what it fetches in <see cref="Fetched"/>, not in the user's own folder: an environment variable of NuGet's says so to the fetcher, which each <c>reqq</c> passes on.
/// </remarks>
sealed class Feed : IDisposable
{
	public const string NuGetPackages = "NUGET_PACKAGES";

	/// <summary>Where NuGet keeps what this process's own fetchers get, for all tests: the variable is the process's.</summary>
	public static string Shared { get; } = Directory.CreateTempSubdirectory("reqq-nuget-").FullName;

	public Feed()
	{
		Directory.CreateDirectory(Scripts);
		Directory.CreateDirectory(Source);
		File.WriteAllText(Path.Combine(Scripts, "nuget.config"), """<configuration><packageSources><clear/><add key="test" value="../feed"/></packageSources></configuration>""");
		var gears = ("lib/net10.0/Acme.Gears.dll", Library("Acme.Gears"));
		Add("Acme.Gears", "1.0.0", [], gears);
		Add("Acme.Gears", "2.0.0", [], gears);
		Add("Acme.Widgets", "1.2.0", [("Acme.Gears", "1.0.0")], ("lib/net10.0/Acme.Widgets.dll", Library("Acme.Widgets")));
		Add("Acme.Modern", "1.0.0", [("Acme.Gears", "2.0.0")], ("lib/net10.0/Acme.Traps.dll", Library("Acme.Traps")));
		Add("Acme.Native", "1.0.0", [("Acme.Native.Lib", "1.0.0")], ("lib/net10.0/Acme.Native.dll", Library("Acme.Native")));
		Add("Acme.Native.Lib", "1.0.0", [], ("runtimes/win/native/acme_crc.dll", Native(".dll")), ("runtimes/linux/native/libacme_crc.so", Native(".so")), ("runtimes/osx/native/libacme_crc.dylib", Native(".dylib")));
		Add("Acme.All", "1.0.0", [("Acme.Most", "1.0.0")], ("lib/net10.0/_._", []));
		Add("Acme.Most", "1.0.0", [("Acme.Widgets", "1.2.0")]);
		Add("Acme.Tools", "1.0.0", [], ("build/Acme.Tools.targets", "<Project/>"u8.ToArray()));
	}

	public string Folder { get; } = Directory.CreateTempSubdirectory("reqq-packages-").FullName;

	/// <summary>Where a test's scripts are, with the <c>nuget.config</c>.</summary>
	public string Scripts => Path.Combine(Folder, "scripts");

	/// <summary>The feed.</summary>
	public string Source => Path.Combine(Folder, "feed");

	/// <summary>Where a <c>reqq</c> that a test starts has NuGet keep what it fetches.</summary>
	public string Fetched => Path.Combine(Folder, "fetched");

	static byte[] Library(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "cases", "libraries", "lib", name + ".dll"));

	/// <summary>A library of .NET's with native code, where it is for this system, whose files end in <paramref name="extension"/>; else a file that is none.</summary>
	static byte[] Native(string extension)
	{
		var name = (extension == ".dll" ? "" : "lib") + "System.IO.Compression.Native" + extension;
		var file = Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), name);
		return File.Exists(file) ? File.ReadAllBytes(file) : [1];
	}
	void Add(string id, string version, (string Id, string Version)[] needs, params (string Path, byte[] Content)[] files)
	{
		using var package = ZipFile.Open(Path.Combine(Source, $"{id}.{version}.nupkg"), ZipArchiveMode.Create);
		using (var spec = new StreamWriter(package.CreateEntry(id + ".nuspec").Open()))
			spec.Write($"""
				<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>{id}</id><version>{version}</version><authors>tests</authors><description>A package of the tests.</description>
				<dependencies><group targetFramework="net10.0">{string.Concat(needs.Select(n => $"""<dependency id="{n.Id}" version="{n.Version}"/>"""))}</group></dependencies></metadata></package>
				""");
		foreach (var (path, content) in files)
		{
			using var entry = package.CreateEntry(path).Open();
			entry.Write(content);
		}
	}

	/// <summary>Writes a script and gives its path.</summary>
	public string Script(string name, string text)
	{
		var path = Path.Combine(Scripts, name);
		File.WriteAllText(path, text);
		return path;
	}

	/// <summary>Deletes the folder, and the lists of files in it that <c>reqq</c> keeps in the user's own folder.</summary>
	public void Dispose()
	{
		var kept = OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ".reqq", "packages") : Path.Combine(Folder, "state", "reqq", "packages");
		if (Directory.Exists(kept))
			foreach (var list in Directory.EnumerateFiles(kept, "*.json"))
				try
				{
					if (File.ReadAllText(list).Contains(Path.GetFileName(Folder), StringComparison.Ordinal))
						File.Delete(list);
				}
				catch (IOException)
				{
					// Another test's, whose reqq writes it now: this test's have ended.
				}

		try
		{
			Directory.Delete(Folder, recursive: true);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// A library that this process has loaded can't be deleted on Windows. It is among the temporary files.
		}
	}
}
