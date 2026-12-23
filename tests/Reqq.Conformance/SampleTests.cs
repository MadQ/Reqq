using System.Globalization;
using Reqq.Hosting;

namespace Reqq.Conformance;

/// <summary>
/// The scripts of <c>samples/</c>, run through the hosting API on every execution tier with the grants their
/// <c>samples/README.md</c> gives. They are the longest Reqq programs there are and what a reader copies first, so a change
/// to the language that breaks one must fail here. Each test gives a script what it reads from outside (files in a folder of
/// the test's own, a program with canned answers), so the result is the same on every machine.
/// </summary>
public class SampleTests
{
	/// <summary>The tiers, each of which every test runs on: a sample must give the same on all.</summary>
	public static IEnumerable<ExecutionTier> Tiers() => Enum.GetValues<ExecutionTier>();

	static readonly Type[] PathTypes =
		[typeof(Uri), typeof(Environment), typeof(Path), typeof(Directory), typeof(IOException), typeof(UnauthorizedAccessException)];

	/// <summary>
	/// <c>windowsPath</c> of <c>lib/paths.reqq</c> translates each notation its comment lists, and leaves alone what only looks
	/// like one. It reads no disk, so this runs on every system. The rows were checked against <c>fp.exe</c>, the C# program the
	/// sample is a port of; the ones that are easy to get wrong are a server's name after <c>file:</c>, which only the number of
	/// slashes tells from a folder's, a drive's colon, which does not start a line number, and a folder <c>/mnt/cd</c>, which is
	/// no drive's mount.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Paths_translates_every_notation(ExecutionTier tier)
	{
		(string Given, string Expected)[] rows =
		[
			(@"E:/some\thing//here.txt", @"E:\some\thing\here.txt"),
			("\"C:\\two words\"", @"C:\two words"),
			("file:///C:/a%20b", @"C:\a b"),
			("FILE:///C|/a", @"C:\a"),
			("file://server/share/x", @"\\server\share\x"),
			("file:///home/me", @"\home\me"),
			("file://LocalHost/c:/x", @"c:\x"),
			("file://localhost/home/me", @"\home\me"),
			("file://localhosts/share", @"\\localhosts\share"),
			("//server/share//x", @"\\server\share\x"),
			(@"\\?\C:\x", @"C:\x"),
			(@"\\?\UNC\server\share\x", @"\\server\share\x"),
			(@"\??\C:\x", @"C:\x"),
			(@"\\.\pipe\x", @"\\.\pipe\x"),
			("/mnt/c/x/y", @"C:\x\y"),
			("/mnt/c", @"C:\"),
			("/cygdrive/D/x", @"D:\x"),
			("/mnt/cd/x", @"\mnt\cd\x"),
			("/c/x", @"\c\x"),
			("~", @"C:\home"),
			("~/x", @"C:\home\x"),
			("~x", "~x"),
			(@"C:\x.cs:12:5", @"C:\x.cs"),
			("x.cs:12", "x.cs"),
			("x", "x"),
		];
		const string Script = """
			requires "lib/paths.reqq"
			do forever
				parse pull line
				if line is null then leave
				say windowsPath(line, "C:\\home")
			end
			""";

		var (output, _) = Run(Script, tier, [], string.Join('\n', rows.Select(row => row.Given)), engine => engine.Allow(PathTypes));

		await Assert.That(output).IsEqualTo(string.Concat(rows.Select(row => row.Expected + "\n")));
	}

	/// <summary>
	/// <c>fp.reqq</c> spells each part of a path as the disk does, and for one that is not all there gives its best guess, the
	/// part that is there spelled right and the rest as given, and exits with 1. The folder and file are made with capitals and
	/// asked for without. An empty input line gives nothing. A
	/// <c>&gt;</c>, which Windows takes as a wildcard when it lists a folder, does not find the file it would match. Windows only, as the paths it gives are.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Fp_spells_a_path_as_the_disk_does(ExecutionTier tier)
	{
		if (!OperatingSystem.IsWindows())
			return;
		using var folder = new TemporaryFolder();
		Directory.CreateDirectory(Path.Combine(folder.Path, "Some Folder"));
		File.WriteAllText(Path.Combine(folder.Path, "Some Folder", "ReadMe.TXT"), "");
		var there = Path.Combine(folder.Path, "some folder", "readme.txt").Replace('\\', '/');
		var gone = Path.Combine(folder.Path, "some folder", "nope", "x.txt");
		var wild = Path.Combine(folder.Path, "some folder", "readm>.txt");
		var root = Run("""
			requires "lib/paths.reqq"
			parse arg text
			say resolve(text).path
			""", tier, [folder.Path], null, engine => engine.Allow(PathTypes)).Output.TrimEnd('\n');

		var (named, namedExit) = RunSample("fp.reqq", tier, ["-q", there], null, AllowFp);
		var (read, readExit) = RunSample("fp.reqq", tier, ["-q"], $"{there}:12\n\n{gone}\n{wild}\n", AllowFp);

		await Assert.That(root).IsEqualTo(folder.Path).IgnoringCase();
		await Assert.That(named).IsEqualTo($@"{root}\Some Folder\ReadMe.TXT" + "\n");
		await Assert.That(namedExit).IsNull();
		await Assert.That(read).IsEqualTo($"{root}\\Some Folder\\ReadMe.TXT\n{root}\\Some Folder\\nope\\x.txt\n{root}\\Some Folder\\readm>.txt\n");
		await Assert.That(readExit).IsEqualTo(1);

		static void AllowFp(ReqqEngine engine) => engine.Allow(PathTypes);
	}

	/// <summary>
	/// <c>logsummary.reqq</c> counts by level and hour, takes two errors that differ only in a number as one, counts a stack
	/// trace's line apart, and skips an empty one. An error needs no source before a colon to be counted with its like. The log
	/// comes in as the script's input, so it needs no grant, and gets none here. A log with no such lines is an exit of 1.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Logsummary_counts_a_log(ExecutionTier tier)
	{
		const string Log = """
			2026-12-15 10:32:07 ERROR Payments: card declined for order 1234
			   at Payments.Charge()
			2026-12-15 10:40:00 ERROR Payments: card declined for order 77
			2026-12-15 11:00:00 ERROR disk 12 full

			2026-12-15 11:01:00 ERROR disk 13 full
			2026-12-15 11:02:00 ERROR disk 14 full
			2026-12-15 11:03:00 INFO Web: started
			2026-12-15 11:04:00 INFO Web: ready
			2026-12-15 11:04:01 INFO Web: open
			2026-12-15 11:04:02 INFO Web: busy
			2026-12-15 11:05:00 FATAL Web: failed: no memory
			""";

		var (summary, exit) = RunSample("logsummary.reqq", tier, ["2"], Log, _ => { });
		var (_, noLogExit) = RunSample("logsummary.reqq", tier, [], "no log\n", _ => { });

		await Assert.That(summary).IsEqualTo("""
			10 entries, 1 more lines

			      5    50 %  ERROR
			      4    40 %  INFO
			      1    10 %  FATAL

			Busiest hours
			      8  2026-12-15 11:00  ##############################
			      2  2026-12-15 10:00  #######

			Most frequent errors
			      3  disk # full
			      2  Payments: card declined for order #

			""".Replace("\r\n", "\n"));
		await Assert.That(exit).IsNull();
		await Assert.That(noLogExit).IsEqualTo(1);
	}

	/// <summary>
	/// <c>rename.reqq</c> renames nothing without <c>-go</c>, and nothing at all when one new name is taken, by a file or a folder, or wanted twice, or
	/// would leave the folder, or ends in a dot, which Windows drops, or is Windows' name for a device: a file moved to <c>NUL</c> is gone, without an error. A forgotten replacement is not an empty one. A file lost or overwritten is what a rename script must never do. The folder's names are
	/// checked after each run, not only what the script says.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Rename_loses_no_file(ExecutionTier tier)
	{
		using var folder = new TemporaryFolder();
		string[] before = ["IMG_1.jpg", "IMG_2.jpg", "notes.txt"];
		foreach (var name in before)
			File.WriteAllText(Path.Combine(folder.Path, name), name);
		Directory.CreateDirectory(Path.Combine(folder.Path, "album"));

		foreach (var (pattern, replacement, says) in new[] { ("^IMG_1.jpg$", "notes.txt", "(taken)"), ("^IMG_2.jpg$", "Album", "(taken)"), (@"IMG_\d", "x", "(wanted twice)"), ("^IMG", "../IMG", "(not a file's name)"), ("^IMG_1.jpg$", "notes.txt.", "(not a file's name)") })
		{
			var (refused, refusedExit) = RunSample("rename.reqq", tier, ["-go", folder.Path, pattern, replacement], null, Allow);
			await Assert.That(refused).Contains(says);
			await Assert.That(refusedExit).IsEqualTo(1);
			await Assert.That(Names()).IsEquivalentTo(before);
		}

		// Elsewhere NUL is a name like another.
		if (OperatingSystem.IsWindows())
		{
			var (device, deviceExit) = RunSample("rename.reqq", tier, ["-go", folder.Path, "^IMG_1.jpg$", "nul"], null, Allow);
			await Assert.That(device).Contains("(not a file's name)");
			await Assert.That(deviceExit).IsEqualTo(1);
			await Assert.That(Names()).IsEquivalentTo(before);
		}

		var (usage, usageExit) = RunSample("rename.reqq", tier, ["-go", folder.Path, "^IMG_"], null, Allow);
		await Assert.That(usage).StartsWith("usage:");
		await Assert.That(usageExit).IsEqualTo(2);
		await Assert.That(Names()).IsEquivalentTo(before);

		var (shown, _) = RunSample("rename.reqq", tier, [folder.Path, @"^IMG_(\d+)", "holiday-$1"], null, Allow);
		await Assert.That(shown).IsEqualTo("IMG_1.jpg -> holiday-1.jpg\nIMG_2.jpg -> holiday-2.jpg\n2 to rename: -go does it.\n");
		await Assert.That(Names()).IsEquivalentTo(before);

		var (done, exit) = RunSample("rename.reqq", tier, ["-go", folder.Path, @"^IMG_(\d+)", "holiday-$1"], null, Allow);
		await Assert.That(done).EndsWith("2 renamed.\n");
		await Assert.That(exit).IsNull();
		await Assert.That(Names()).IsEquivalentTo(["holiday-1.jpg", "holiday-2.jpg", "notes.txt"]);
		await Assert.That(File.ReadAllText(Path.Combine(folder.Path, "holiday-2.jpg"))).IsEqualTo("IMG_2.jpg");

		string[] Names() => [.. Directory.GetFiles(folder.Path).Select(file => Path.GetFileName(file))];

		static void Allow(ReqqEngine engine) =>
			engine.Allow(typeof(Directory), typeof(File), typeof(Path), typeof(IOException), typeof(UnauthorizedAccessException));
	}

	/// <summary>
	/// <c>guess.reqq</c> with a player who tries 1, 2, 3 and so on: whatever the number is, each try before it is too low and
	/// the last is right, so the count it gives must be one more than the times it said so. A word is no guess, and an
	/// empty line gives up.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Guess_ends_at_the_number(ExecutionTier tier)
	{
		var (played, _) = RunSample("guess.reqq", tier, [], string.Join('\n', Enumerable.Range(1, 100)), engine => engine.Allow(typeof(Random)));
		var (stopped, _) = RunSample("guess.reqq", tier, [], "many\n\n", engine => engine.Allow(typeof(Random)));

		var tooLow = played.Split('\n').Count(line => line == "Higher.");
		await Assert.That(played).EndsWith($"Yes! Tries: {tooLow + 1}\n");
		await Assert.That(stopped).Contains("That is not a number I know.\nIt was ");
	}

	/// <summary>
	/// The example host (<c>samples/Host</c>) prices its orders by its rules: each discount that applies, the shop's own check
	/// caught by the script it refused, a rule that needs a type the shop did not grant reported with its place, and one that
	/// never ends stopped, and left out of the next order. 20 x 4.50 + 2 x 8 is 106; off it go 5%, two teas and a fifth of the
	/// mugs, 5.30 + 9 + 3.20. It picks no tier, as a host would not, so it runs once. The rules get 5 seconds, so that a busy
	/// machine stops only the endless one.
	/// </summary>
	[Test]
	public async Task Host_prices_orders_by_its_rules()
	{
		var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };

		await Samples.Host.Shop.RunAsync(output, Path.Combine(SamplesRoot, "Host", "rules"), ruleTime: TimeSpan.FromSeconds(5));

		await Assert.That(output.ToString()).IsEqualTo("""
			Ada's order
			5% for 7 years with us
			2 free tea
			20% off mug, 340 on hand
			  ! 5-nosy.reqq(3,5): error RQ0133: 'System.IO.File' is not granted to this script; the host decides which .NET types a script may use.
			  ! 6-endless.reqq was stopped after 5 s, and is not tried again
			  106.00 - 17.50 = 88.50

			Grace's order
			Not that generous
			  ! 5-nosy.reqq(3,5): error RQ0133: 'System.IO.File' is not granted to this script; the host decides which .NET types a script may use.
			  6.75 - 0.00 = 6.75


			""".Replace("\r\n", "\n"));
	}

	static string SamplesRoot
	{
		get
		{
			for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
				if (File.Exists(Path.Combine(dir.FullName, "Reqq.slnx")))
					return Path.Combine(dir.FullName, "samples");
			throw new InvalidOperationException("Reqq.slnx not found above " + AppContext.BaseDirectory);
		}
	}

	/// <summary>Runs the sample <paramref name="name"/> as <see cref="Run"/> runs a script.</summary>
	static (string Output, object? Exit) RunSample(string name, ExecutionTier tier, string[] arguments, string? input, Action<ReqqEngine> configure) =>
		Run(File.ReadAllText(Path.Combine(SamplesRoot, name)), tier, arguments, input, configure);

	/// <summary>
	/// Runs <paramref name="source"/> as a script in <c>samples/</c>, so it requires the samples' modules, on an engine that
	/// <paramref name="configure"/> gives its grants, and gives what it wrote and the value it ended with. A script that does not
	/// compile fails the test with its diagnostics.
	/// </summary>
	static (string Output, object? Exit) Run(string source, ExecutionTier tier, string[] arguments, string? input, Action<ReqqEngine> configure)
	{
		var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		var engine = new ReqqEngine
		{
			Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier,
			Input = input is null ? null : new StringReader(input), Modules = ModuleResolvers.Files(SamplesRoot),
		};
		configure(engine);
		var result = engine.Run(source, Path.Combine(SamplesRoot, "sample.reqq"), arguments);
		if (result.Diagnostics.Count > 0)
			throw new InvalidOperationException("The sample does not compile: " + string.Join("; ", result.Diagnostics.Select(d => $"{d.Id} {d.Message}")));
		return (output.ToString(), result.ExitValue);
	}

	/// <summary>An empty folder of the test's own, deleted with what is in it when the test ends.</summary>
	sealed class TemporaryFolder : IDisposable
	{
		public string Path { get; } = Directory.CreateTempSubdirectory("reqq-sample-").FullName;

		public void Dispose() => Directory.Delete(Path, recursive: true);
	}
}
