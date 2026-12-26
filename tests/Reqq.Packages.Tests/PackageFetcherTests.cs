using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Reqq.Hosting;

namespace Reqq.Packages.Tests;

/// <summary>
/// <see cref="PackageFetcher"/> (docs/design/packages.md, <i>Fetching</i>): NuGet's restore in a process of its own, seen from an engine that it is the resolver of.
/// </summary>
/// <remarks>
/// The packages come from a feed in a folder (<see cref="Feed"/>), which only the script's folder names, so nearly every fetcher here allows the sources. NuGet's own work, such as which version it
/// picks, is not tested; what this library makes of it is.
/// </remarks>
public class PackageFetcherTests
{
	const string Widgets = "requires package \"Acme.Widgets\" \"1.2.0\"\nuse Acme.Widgets\nsay Widget(\"a\", 2)";

	/// <summary>Runs <paramref name="source"/> with <paramref name="fetcher"/>'s packages, and gives its errors, then what it wrote.</summary>
	static string Run(PackageFetcher fetcher, string source)
	{
		var output = new StringWriter { NewLine = "\n" };
		var result = new ReqqEngine { Output = output, Packages = fetcher.Resolve }.Run(source, "main.reqq");
		return string.Join("\n", [.. result.Diagnostics.Select(d => $"{d.Id} {d.Line} {d.Message}"), output.ToString().TrimEnd()]).Trim();
	}

	/// <summary>
	/// The packages are fetched, with what they need, and the script runs. Another fetcher that keeps its answers in the same folder, as the next run of <c>reqq</c> does, fetches nothing and
	/// runs the script though the feed is gone.
	/// </summary>
	/// <remarks>That nothing is fetched is seen by <see cref="PackageFetcher.Fetching"/>, and by the feed: NuGet would fail without it.</remarks>
	[Test]
	public async Task A_second_run_needs_no_NuGet()
	{
		using var feed = new Feed();
		var kept = Path.Combine(feed.Folder, "kept");
		List<string> fetching = [];
		PackageFetcher Fetcher() => new(feed.Scripts, kept) { AllowSources = _ => true, Fetching = packages => fetching.AddRange(packages.Select(p => $"{p.Id} {p.Version}")) };

		await Assert.That(Run(Fetcher(), Widgets)).IsEqualTo("a (2)");
		Directory.Move(feed.Source, feed.Source + "-away");
		await Assert.That(Run(Fetcher(), Widgets)).IsEqualTo("a (2)");
		await Assert.That(fetching).IsEquivalentTo(["Acme.Widgets 1.2.0"]);

		// A list whose files are gone counts for nothing, nor does one that is damaged.
		var list = Directory.GetFiles(kept).Single();
		File.WriteAllText(list, File.ReadAllText(list).Replace("Acme.Gears.dll", "Acme.Gone.dll"));
		Run(Fetcher(), Widgets);
		File.WriteAllText(list, "{");
		Run(Fetcher(), Widgets);
		await Assert.That(fetching.Count).IsEqualTo(3);
	}

	/// <summary>
	/// What an editor asks: <see cref="PackageFetcher.Find"/> gives the libraries of packages that were fetched before, by another fetcher that keeps its answers in the same folder, and null for others. It
	/// neither fetches nor asks the host anything.
	/// </summary>
	/// <remarks>The two hooks throw, so a call of one fails the test: an editor asks while a script is typed, when no question can be put to anybody.</remarks>
	[Test]
	public async Task What_was_fetched_is_found_without_a_question()
	{
		using var feed = new Feed();
		var kept = Path.Combine(feed.Folder, "kept");
		var editor = new PackageFetcher(feed.Scripts, kept) { Fetching = _ => throw new InvalidOperationException("It fetches."), Refuse = _ => throw new InvalidOperationException("It asks.") };
		string Check(string script) => string.Join('\n', new ReqqEngine { Packages = asked => editor.Find(asked) ?? new(PackageProblem.NotFound(asked[0].Id, "not fetched")) }.Check(script, "main.reqq").Diagnostics
			.Where(d => d.Id != "RQ0101").Select(d => d.Message).Take(1));

		await Assert.That(Check(Widgets)).IsEqualTo("The package 'Acme.Widgets' can't be loaded: not fetched.");
		await Assert.That(Run(new(feed.Scripts, kept) { AllowSources = _ => true }, Widgets)).IsEqualTo("a (2)");
		await Assert.That(Check(Widgets)).IsEqualTo("");
		await Assert.That(Check(Widgets.Replace("1.2.0", "1.2.1"))).IsEqualTo("The package 'Acme.Widgets' can't be loaded: not fetched.");
	}

	/// <summary>
	/// Nothing comes from a source that only the script's folder names unless the host allows it, and the host is asked about that very source. The feed of this test would give the package.
	/// </summary>
	/// <remarks>What is fetched lands in a folder that the user's other programs share, so a stranger's <c>nuget.config</c> must not decide alone what goes there.</remarks>
	[Test]
	public async Task A_source_of_the_scripts_own_has_to_be_allowed()
	{
		using var feed = new Feed();
		List<string> asked = [];

		await Assert.That(Run(new(feed.Scripts), Widgets)).StartsWith($"RQ0058 1 The package 'Acme.Widgets' is not loaded: packages may come from {feed.Source}, which only a nuget.config beside the script or above it names, and it was not allowed.");
		await Assert.That(Run(new(feed.Scripts) { AllowSources = sources => { asked.AddRange(sources); return false; } }, Widgets)).StartsWith("RQ0058");
		await Assert.That(asked).IsEquivalentTo([feed.Source]);
	}

	/// <summary>
	/// The host can refuse a package before it is fetched, by its name and version, and after, when it is known what it brings: its version, its source, and all it needs. The fingerprint is the
	/// same each time, or <i>always</i> would never hold, and another for another package.
	/// </summary>
	[Test]
	public async Task A_host_can_refuse_before_and_after_fetching()
	{
		using var feed = new Feed();
		var fetched = false;
		var before = new PackageFetcher(feed.Scripts) { AllowSources = _ => true, Fetching = _ => fetched = true, RefuseToFetch = package => $"{package.Id} {package.Version} is not wanted" };
		await Assert.That(Run(before, Widgets)).StartsWith("RQ0058 1 The package 'Acme.Widgets' is not loaded: Acme.Widgets 1.2.0 is not wanted.");
		await Assert.That(fetched).IsFalse();

		List<FetchedPackage> seen = [];
		PackageFetcher After() => new(feed.Scripts) { AllowSources = _ => true, Refuse = package => { seen.Add(package); return "no"; } };
		await Assert.That(Run(After(), Widgets)).StartsWith("RQ0058 1 The package 'Acme.Widgets' is not loaded: no.");
		Run(After(), Widgets + "\n");
		Run(After(), "requires package \"Acme.Gears\" \"1.0.0\"");

		await Assert.That($"{seen[0].Id} {seen[0].Version} needs {string.Join(", ", seen[0].Needs)}").IsEqualTo("Acme.Widgets 1.2.0 needs Acme.Gears 1.0.0");
		// Of this test's feed or of another's, whichever test had NuGet fetch it first.
		await Assert.That(seen[0].Source).EndsWith(Path.DirectorySeparatorChar + "feed");
		await Assert.That(seen[0].Vulnerabilities).IsEmpty();
		var prints = seen.Select(p => $"{p.Id} {p.Fingerprint}").Distinct().ToArray(); // counted, then compared
		await Assert.That(prints.Length).IsEqualTo(2);
		await Assert.That(seen[^1].Fingerprint).IsNotEqualTo(seen[0].Fingerprint);
	}

	/// <summary>
	/// A package's library finds its native code, though that lies in the folder of another package, which it needs: on both tiers, and from the list that a fetcher keeps for the next run too. A list whose native
	/// file is gone counts for nothing.
	/// </summary>
	/// <remarks>The number is the CRC-32 of <c>hello</c>, as any other program gives it: only the native code computes it.</remarks>
	[Test]
	[Arguments(ExecutionTier.Interpreter)]
	[Arguments(ExecutionTier.Compiled)]
	public async Task A_packages_native_code_is_found(ExecutionTier tier)
	{
		using var feed = new Feed();
		var (kept, fetches) = (Path.Combine(feed.Folder, "kept"), 0);
		string Again()
		{
			var output = new StringWriter { NewLine = "\n" };
			var fetcher = new PackageFetcher(feed.Scripts, kept) { AllowSources = _ => true, Fetching = _ => fetches++ };
			var result = new ReqqEngine { Output = output, Tier = tier, Packages = fetcher.Resolve }.Run("requires package \"Acme.Native\" \"1.0.0\"\nuse Acme.Native\nsay Checksum.Of(\"hello\")", "main.reqq");
			return string.Join("\n", result.Diagnostics) + output;
		}

		await Assert.That(Again()).IsEqualTo("907060870\n");
		await Assert.That(Again()).IsEqualTo("907060870\n");
		await Assert.That(fetches).IsEqualTo(1);

		var list = Directory.GetFiles(kept).Single();
		File.WriteAllText(list, File.ReadAllText(list).Replace("acme_crc", "acme_gone"));
		await Assert.That(Again()).IsEqualTo("907060870\n");
		await Assert.That(fetches).IsEqualTo(2);
	}

	/// <summary>
	/// A package with no library of its own is a name for those it needs, so a script that requires it may use their types. It goes no further: what a package with a library needs is still to be
	/// required (RQ0226), here <c>Acme.Gears</c>.
	/// </summary>
	/// <remarks><c>Microsoft.Data.Sqlite</c> is made so: without this, a script that requires it had none of its types.</remarks>
	[Test]
	public async Task A_package_without_a_library_stands_for_those_it_needs()
	{
		using var feed = new Feed();
		const string all = "requires package \"Acme.All\" \"1.0.0\"\nuse Acme.Widgets\nsay Widget(\"a\", 2)";

		await Assert.That(Run(new(feed.Scripts) { AllowSources = _ => true }, all)).IsEqualTo("a (2)");
		await Assert.That(Run(new(feed.Scripts) { AllowSources = _ => true }, all + ".Gear.Teeth")).StartsWith("RQ0226 3 ");
	}
	/// <summary>What can't be had is RQ0057 at its own clause, with a reason that a user of a script understands, and none of the packages is loaded.</summary>
	/// <remarks>
	/// The first is a pair that NuGet itself lets pass with a warning: the script's exact version is older than what its other package was made for.
	/// </remarks>
	[Test]
	[Arguments("Acme.Gears 1.0.0, Acme.Modern 1.0.0", "1 The package 'Acme.Gears' can't be loaded: 1.0.0 is too old for the package 'Acme.Modern' 1.0.0, which needs 2.0.0 or newer.")]
	[Arguments("Acme.Tools 1.0.0", "1 The package 'Acme.Tools' can't be loaded: it has no library for .NET 11.")]
	[Arguments("Acme.Gears 1.0.0, Acme.Gears.Extra 1.0.0", "2 The package 'Acme.Gears.Extra' can't be loaded: no source has a package of that name.")]
	[Arguments("Acme.Gears 3.0.0", "1 The package 'Acme.Gears' can't be loaded: no source has that version of it.")]
	public async Task What_cannot_be_had_says_why(string packages, string error)
	{
		using var feed = new Feed();
		var script = string.Join('\n', packages.Split(", ").Select(package => $"requires package \"{package.Replace(" ", "\" \"")}\""));

		await Assert.That(Run(new(feed.Scripts) { AllowSources = _ => true }, script)).IsEqualTo("RQ0057 " + error);
	}

	/// <summary>
	/// The files a package has for Linux are found for a .NET that a distribution built itself, which calls the system by the distribution's name, and Alpine's for musl: else a native library
	/// would go unnoticed, and the script fail in the middle of a run.
	/// </summary>
	/// <remarks>
	/// The fetcher is started as <see cref="PackageFetcher"/> does, but with the system's name of the test, as this .NET has only its own. <c>Acme.Native.Lib</c> has a file for
	/// <c>linux</c>, and one for <c>osx</c>, which a version in the name must not hide. The last rows are systems it has none for, and which are not Linux: nothing is left of the package then, which is an error.
	/// </remarks>
	[Test]
	[Arguments("linux-x64", "libacme_crc.so")]
	[Arguments("ubuntu.24.04-x64", "libacme_crc.so")]
	[Arguments("alpine.3.22-arm64", "libacme_crc.so")]
	[Arguments("linux-musl-x64", "libacme_crc.so")]
	[Arguments("osx.15-arm64", "libacme_crc.dylib")]
	[Arguments("freebsd.14-x64", "")]
	[Arguments("illumos-x64", "")]
	public async Task A_systems_longer_name_leads_to_its_files(string runtime, string file)
	{
		using var feed = new Feed();
		var work = Directory.CreateDirectory(Path.Combine(feed.Folder, "work")).FullName;
		var start = new System.Diagnostics.ProcessStartInfo("dotnet", ["exec", Path.Combine(AppContext.BaseDirectory, "nuget", "reqq-fetch.dll")]) { RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true };
		using var process = System.Diagnostics.Process.Start(start)!;
		using (process.StandardInput)
			process.StandardInput.Write(System.Text.Json.JsonSerializer.Serialize(new FetchRequest("net11.0", runtime, feed.Scripts, work, [new("Acme.Native.Lib", "1.0.0")], [feed.Source]), FetchJson.Default.FetchRequest));
		var answer = System.Text.Json.JsonSerializer.Deserialize(await process.StandardOutput.ReadToEndAsync(), FetchJson.Default.FetchAnswer)!;
		await process.WaitForExitAsync();

		await Assert.That(string.Join(' ', answer.Packages.SelectMany(p => p.Natives).Select(path => Path.GetFileName(path)))).IsEqualTo(file);
		await Assert.That(string.Join(' ', answer.Errors.Select(e => e.Reason))).IsEqualTo(file.Length > 0 ? "" : "it has no library for .NET 11");
	}

	/// <summary>A fetch that waits for a source ends as soon as it is cancelled, with an <see cref="OperationCanceledException"/> to the caller of the run, and so does the process that fetched.</summary>
	/// <remarks>
	/// The source is a socket that takes the connection and never answers. NuGet would try for a long time, 17 seconds and more, and connect again for each try: that none did
	/// tells a fetch that was stopped from one that gave up, however busy the computer is. That the process has ended is seen at the other end of the connection, which only
	/// it had: reading there ends.
	/// </remarks>
	[Test]
	public async Task A_fetch_can_be_stopped()
	{
		using var feed = new Feed();
		using var silent = new TcpListener(IPAddress.Loopback, 0);
		silent.Start();
		var source = $"https://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}/index.json";
		File.WriteAllText(Path.Combine(feed.Scripts, "nuget.config"), $"""<configuration><packageSources><clear/><add key="test" value="{source}"/></packageSources></configuration>""");
		using var stop = new CancellationTokenSource();
		var fetcher = new PackageFetcher(feed.Scripts) { AllowSources = _ => true, Cancellation = stop.Token };

		// A name that no other test fetches, or NuGet would have it already.
		var run = Task.Run(() => Run(fetcher, "requires package \"Acme.Silent\" \"1.0.0\""));
		using var connection = await silent.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(30));
		stop.Cancel();

		await Assert.That(async () => await run).Throws<OperationCanceledException>();
		await Assert.That(silent.Pending()).IsFalse();
		var ended = Task.Run(() =>
		{
			try
			{
				while (connection.GetStream().ReadByte() >= 0) ;
			}
			catch (IOException)
			{
				// How the end of a process that is killed looks.
			}
		});
		await ended.WaitAsync(TimeSpan.FromSeconds(10));
	}
}
