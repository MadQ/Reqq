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
	/// <c>largest.reqq</c> lists the largest files first, of the folders below too, no more than it was asked for, and ends with the
	/// size and number of all of them. The sizes are on both sides of where one unit goes over into the next, 1023 and 1024
	/// bytes, and two are equal, which the name decides. A count that is no number is a usage error, and so is no folder at all.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Largest_lists_the_largest_first(ExecutionTier tier)
	{
		using var folder = new TemporaryFolder();
		Directory.CreateDirectory(Path.Combine(folder.Path, "sub"));
		foreach (var (name, size) in new[] { ("small.txt", 1023), ("b.bin", 1024), (Path.Combine("sub", "large.bin"), 1536), ("a.bin", 1024) })
			File.WriteAllBytes(Path.Combine(folder.Path, name), new byte[size]);

		var (three, exit) = RunSample("largest.reqq", tier, [folder.Path, "3"], null, Allow);
		var (all, _) = RunSample("largest.reqq", tier, [folder.Path], null, Allow);
		var (_, wordExit) = RunSample("largest.reqq", tier, [folder.Path, "many"], null, Allow);
		var (_, noneExit) = RunSample("largest.reqq", tier, [], null, Allow);

		await Assert.That(three).IsEqualTo($"    1.5 KB  {Path.Combine("sub", "large.bin")}\n    1.0 KB  a.bin\n    1.0 KB  b.bin\n    4.5 KB  in 4 files\n");
		await Assert.That(exit).IsNull();
		await Assert.That(all).Contains("    1023 B  small.txt\n");
		await Assert.That(wordExit).IsEqualTo(2);
		await Assert.That(noneExit).IsEqualTo(2);

		static void Allow(ReqqEngine engine) =>
			engine.Allow(typeof(Directory), typeof(DirectoryInfo), typeof(FileInfo), typeof(Path), typeof(EnumerationOptions), typeof(FileAttributes));
	}

	/// <summary>
	/// <c>duplicates.reqq</c> lists the files that are the same byte for byte: three copies, one of them in a folder below, as one
	/// group, largest first. Two files of one size that differ in a byte are no copies, which comparing sizes alone would say,
	/// and nor are empty files. Every file is still there afterwards. A folder without copies says so,
	/// but not when a file could not be read: here one of the two that are equal is held open, as Windows alone refuses.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Duplicates_are_the_same_in_every_byte(ExecutionTier tier)
	{
		using var folder = new TemporaryFolder();
		Directory.CreateDirectory(Path.Combine(folder.Path, "sub"));
		(string Name, string Content)[] files =
			[("a.txt", "same"), ("b.txt", "same"), (Path.Combine("sub", "c.txt"), "same"), ("d.txt", "sane"), ("e", ""), ("f", ""), ("x", "longer"), ("y", "longer")];
		foreach (var (name, content) in files)
			File.WriteAllText(Path.Combine(folder.Path, name), content);

		var (listed, exit) = RunSample("duplicates.reqq", tier, [folder.Path], null, Allow);
		var (none, _) = RunSample("duplicates.reqq", tier, [Path.Combine(folder.Path, "sub")], null, Allow);

		await Assert.That(listed).IsEqualTo($"6 bytes each:\n    x\n    y\n4 bytes each:\n    a.txt\n    b.txt\n    {Path.Combine("sub", "c.txt")}\nCopies: 3, which take 14 bytes.\n");
		await Assert.That(exit).IsNull();
		await Assert.That(none).IsEqualTo("No two files are the same.\n");
		if (OperatingSystem.IsWindows())
			using (new FileStream(Path.Combine(folder.Path, "sub", "c.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
			{
				File.WriteAllText(Path.Combine(folder.Path, "sub", "c2.txt"), "same");
				var (held, _) = RunSample("duplicates.reqq", tier, [Path.Combine(folder.Path, "sub")], null, Allow);
				await Assert.That(held).EndsWith("No copies among the files that could be read.\n");
			}
		await Assert.That(files.All(file => File.ReadAllText(Path.Combine(folder.Path, file.Name)) == file.Content)).IsTrue();

		static void Allow(ReqqEngine engine) =>
			engine.Allow(typeof(Directory), typeof(DirectoryInfo), typeof(File), typeof(FileInfo), typeof(Path), typeof(EnumerationOptions), typeof(FileAttributes),
				typeof(IOException), typeof(UnauthorizedAccessException), typeof(System.Security.Cryptography.SHA256));
	}

	/// <summary>
	/// <c>sales.reqq</c> adds up a CSV file by region and month, with its columns in another order than its header shows and one it
	/// doesn't know. A value in quotes keeps its comma and its doubled quote. A line whose amount is no number is left out and
	/// makes the exit code 1, so that a wrong total is not taken for a right one; so does one whose amount has a comma without quotes
	/// around it, which gives the line a value too many, and would be read as 1, and one that .NET would read as another amount without a
	/// word: <c>12,50</c> as 1250, as it takes a thousands separator anywhere. A file without the columns is refused.
	/// The same file gives the same table where numbers are written with a decimal comma and where the calendar's year is another:
	/// .NET's own parsing would take <c>1250.50</c> as 125,050 in Belgium, and write 2026 as 2569 in Thailand.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Sales_adds_up_a_csv_file(ExecutionTier tier)
	{
		const string Csv = """"
			region,amount,product,date
			"North, ""old""",1250.50,Tea,2026-01-15
			South,80,Mug,2026-01-20

			South,10.25,Tea,2026-02-03
			South,1,"Tea, green",2026-02-04
			"""";

		var (table, exit) = RunSample("sales.reqq", tier, [], Csv, _ => { });
		var (withBad, badExit) = RunSample("sales.reqq", tier, [], Csv + "\nSouth,oops,Tea,2026-02-05\n", _ => { });
		var (_, commaExit) = RunSample("sales.reqq", tier, [], Csv + "\nSouth,1,200.75,Tea,2026-02-05\n", _ => { });
		var (_, columnsExit) = RunSample("sales.reqq", tier, [], "a,b\n1,2\n", _ => { });

		const string Expected = """
			Region           2026-01     2026-02       Total
			North, "old"    1,250.50        0.00    1,250.50
			South              80.00       11.25       91.25

			""";
		await Assert.That(table).IsEqualTo(Expected.Replace("\r\n", "\n"));
		await Assert.That(exit).IsNull();
		await Assert.That(withBad).IsEqualTo("Line 7 is not a sale: South,oops,Tea,2026-02-05\n" + table);
		await Assert.That(badExit).IsEqualTo(1);
		await Assert.That(commaExit).IsEqualTo(1);
		foreach (var amount in new[] { "\"12,50\"", "\"1,2,3\"", "\"5\"0", "\"1\"250", "", "1.2.3" })
		{
			var (refused, refusedExit) = RunSample("sales.reqq", tier, [], $"date,region,amount\n2026-01-01,A,{amount}\n", _ => { });
			await Assert.That(refused).StartsWith("Line 2 is not a sale:");
			await Assert.That(refusedExit).IsEqualTo(1);
		}
		foreach (var (amount, read) in new[] { ("\"1,200.75\"", "1,200.75"), ("\"1,200\"", "1,200.00"), ("-5", "-5.00") })
		{
			var (taken, takenExit) = RunSample("sales.reqq", tier, [], $"date,region,amount\n2026-01-01,A,{amount}\n", _ => { });
			await Assert.That(taken).EndsWith($"{read,12}{read,12}\n");
			await Assert.That(takenExit).IsNull();
		}
		await Assert.That(columnsExit).IsEqualTo(1);

		var own = CultureInfo.CurrentCulture;
		try
		{
			foreach (var name in new[] { "nl-BE", "th-TH" })
			{
				var culture = CultureInfo.GetCultureInfo(name);
				CultureInfo.CurrentCulture = culture;
				var (there, _) = RunSample("sales.reqq", tier, [], Csv, engine => engine.Culture = culture);
				await Assert.That(there).IsEqualTo(table);
			}
		}
		finally
		{
			CultureInfo.CurrentCulture = own;
		}
	}

	/// <summary>
	/// <c>settings.reqq</c> lists a JSON file, reads a value and changes one. What it did not change stays as it was, down to the
	/// zero in <c>1.50</c>, which reading it as a number would lose, and a letter outside ASCII, which .NET escapes unless told not to. A
	/// value that is JSON is written as that, any other as a text. Objects on the way to a new value are made, but a value that is there is not
	/// thrown away to make one. A file with comments is refused, as they would be lost, and one with a name twice, of which one value would be; the file is then the
	/// same, byte for byte. No new file is left beside it, not when replacing it fails either.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Settings_changes_one_value(ExecutionTier tier)
	{
		using var folder = new TemporaryFolder();
		var file = Path.Combine(folder.Path, "s.json");
		File.WriteAllText(file, """{"name":"é","servers":[{"port":1.50}],"empty":{},"none":null}""");

		await Assert.That(Settings(file)).IsEqualTo(("name = é\nservers.0.port = 1.50\nempty = {}\nnone = null\n", null));
		await Assert.That(Settings(file, "servers.0.port")).IsEqualTo(("1.50\n", null));
		await Assert.That(Settings(file, "servers.1").Exit).IsEqualTo(1);
		await Assert.That(Settings(file, "none", "false")).IsEqualTo(("none was null and is false\n", null));
		await Assert.That(Settings(file, "log.level", "two words")).IsEqualTo(("log.level was nothing and is two words\n", null));
		foreach (var path in new[] { "name.first", "servers.1", "servers.x.port" })
			await Assert.That(Settings(file, path, "1").Exit).IsEqualTo(1);
		await Assert.That(File.ReadAllText(file).ReplaceLineEndings("\n")).IsEqualTo("""
			{
			  "name": "é",
			  "servers": [
			    {
			      "port": 1.50
			    }
			  ],
			  "empty": {},
			  "none": false,
			  "log": {
			    "level": "two words"
			  }
			}

			""".ReplaceLineEndings("\n"));

		foreach (var refused in new[] { "{ // why\n\"a\": 1 }", "{\"a\": 1, \"a\": 2}" })
		{
			File.WriteAllText(file, refused);
			await Assert.That(Settings(file, "a", "2").Exit).IsEqualTo(1);
			await Assert.That(File.ReadAllText(file)).IsEqualTo(refused);
		}

		File.WriteAllText(file, "{}");
		File.SetAttributes(file, FileAttributes.ReadOnly);
		if (OperatingSystem.IsWindows()) // elsewhere the folder decides whether a file may be replaced
			await Assert.That(Settings(file, "a", "2").Exit).IsEqualTo(1);
		File.SetAttributes(file, FileAttributes.Normal);
		await Assert.That(Directory.GetFiles(folder.Path).Length).IsEqualTo(1);

		(string Output, object? Exit) Settings(params string[] arguments) => RunSample("settings.reqq", tier, arguments, null, engine =>
		{
			engine.Allow(typeof(File), typeof(IOException), typeof(UnauthorizedAccessException), typeof(System.Text.Encodings.Web.JavaScriptEncoder));
			engine.AllowNamespace("System.Text.Json", typeof(System.Text.Json.JsonDocument).Assembly);
			engine.AllowNamespace("System.Text.Json.Nodes", typeof(System.Text.Json.JsonDocument).Assembly);
		});
	}

	/// <summary>
	/// <c>backup.reqq</c> packs a folder and then deletes the oldest of its own backups, and nothing else: not a file whose name only
	/// starts the same, a backup of another folder, one with the same last name included, or a folder. A backup that fails deletes nothing, however many there are, and leaves no
	/// half-written file; here a file held open makes it fail, as Windows alone refuses. Backups in the folder itself are refused, since each
	/// would hold those before it. The backups that are there have dates in the past, but for one from a clock that was wrong: the
	/// backup just made stays all the same.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Backup_deletes_only_its_own(ExecutionTier tier)
	{
		using var folder = new TemporaryFolder();
		var photos = Path.Combine(folder.Path, "photos");
		var backups = Path.Combine(folder.Path, "backups");
		var own = photos.Replace("%", "%25").Replace("+", "%2B").Replace(@":\", "+").Replace(Path.DirectorySeparatorChar, '+');
		Directory.CreateDirectory(Path.Combine(photos, "sub"));
		Directory.CreateDirectory(Path.Combine(backups, own + "-2020-01-01-000004.zip"));
		File.WriteAllText(Path.Combine(photos, "sub", "a.txt"), "content");
		string[] others = [own + "-2020-01-01-000000.zip.txt", own + "-old-2020-01-01-000000.zip", "my" + own + "-2020-01-01-000000.zip", own + "-2020-01-01.zip", "E+photos-2020-01-01-000000.zip", "photos-2020-01-01-000000.zip"];
		string[] old = [own + "-2020-01-01-000001.zip", own + "-2020-01-01-000002.zip", own + "-2020-01-01-000003.zip"];
		foreach (var name in others.Concat(old))
			File.WriteAllText(Path.Combine(backups, name), "");

		if (OperatingSystem.IsWindows())
			using (new FileStream(Path.Combine(photos, "sub", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
			{
				var before = Directory.GetFiles(backups);
				await Assert.That(Backup(photos, backups, "1").Exit).IsEqualTo(1);
				await Assert.That(Directory.GetFiles(backups)).IsEquivalentTo(before);
			}

		var (said, exit) = Backup(photos + Path.DirectorySeparatorChar, backups, "2");
		await Assert.That(exit).IsNull();
		await Assert.That(said).EndsWith($"deleted {old[1]}\ndeleted {old[0]}\n");
		var left = Directory.GetFiles(backups).Select(path => Path.GetFileName(path)!).ToArray();
		await Assert.That(left.Length).IsEqualTo(others.Length + 2);
		await Assert.That(left).Contains(old[2]);
		var made = left.Except(others).Except(old).Single();
		using (var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(backups, made)))
			await Assert.That(zip.Entries.Single(entry => entry.Length > 0).FullName).IsEqualTo("sub/a.txt");

		// A name of a later date, from a clock that was wrong: the backup just made stays.
		// (The first backup makes room, as one more in the same second would have its name.)
		File.Delete(Path.Combine(backups, made));
		File.WriteAllText(Path.Combine(backups, own + "-2099-01-01-000000.zip"), "");
		var again = Backup(photos, Path.Combine(folder.Path, "backups"), "1").Output.Split(".zip")[0] + ".zip";
		await Assert.That(File.Exists(again)).IsTrue();

		foreach (var inside in new[] { photos, Path.Combine(photos, "sub"), Path.Combine(photos, "new") })
			await Assert.That(Backup(photos, inside).Exit).IsEqualTo(2);
		await Assert.That(Backup(photos, backups, "-1").Exit).IsEqualTo(2);
		await Assert.That(Backup(Path.Combine(folder.Path, "nowhere"), backups).Exit).IsEqualTo(1);

		(string Output, object? Exit) Backup(params string[] arguments) => RunSample("backup.reqq", tier, arguments, null, engine =>
		{
			engine.Allow(typeof(System.IO.Compression.ZipFile), typeof(UnauthorizedAccessException));
			engine.AllowNamespace("System.IO");
		});
	}

	/// <summary>
	/// <c>each.reqq</c> puts each line in its place as one argument, blanks and quotes included, and gives the output in the order of the
	/// lines, though the first line's program is the slowest. No more programs run at once than it was told, and that many do. One that
	/// fails and one that can't start are counted, and the others still run. Each gets an empty input: with the script's own, a program that
	/// reads its input would swallow the lines that are left.
	/// </summary>
	/// <remarks>
	/// The <c>capture</c> environment stands in for the <c>reqq</c> command's: its answer is the words of the command, each in brackets, after a
	/// wait that is longest for the line "slow one". The first two to start wait for each other, so a script that ran one at a time would end in
	/// the wait's time limit, a failure, rather than pass by luck.
	/// </remarks>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Each_runs_a_program_for_a_line(ExecutionTier tier)
	{
		int running = 0, most = 0;
		var two = new TaskCompletionSource();

		var (said, exit) = RunSample("each.reqq", tier, ["-j", "2", "prog", "-x", "<{}>"], "slow one\n\nb\"c\nbad\nmissing\n", Configure);
		await Assert.That(said).IsEqualTo("""
			== slow one
			[prog][-x][<slow one>]
			== b"c
			[prog][-x][<b"c>]
			== bad failed with 3
			== missing failed with -1
			not found
			4 run, 2 failed

			""".ReplaceLineEndings("\n"));
		await Assert.That(exit).IsEqualTo(1);
		await Assert.That(most).IsEqualTo(2);

		var (last, lastExit) = RunSample("each.reqq", tier, ["prog", "-x"], "a\nb\n", Configure);
		await Assert.That(last).IsEqualTo("== a\n[prog][-x][a]\n== b\n[prog][-x][b]\n2 run, 0 failed\n");
		await Assert.That(lastExit).IsNull();
		foreach (var wrong in new string[][] { [], ["-j"], ["-j", "0", "prog"], ["-j", "x", "prog"], ["-j", "2"] })
			await Assert.That(RunSample("each.reqq", tier, wrong, "a\n", Configure).Exit).IsEqualTo(2);

		void Configure(ReqqEngine engine)
		{
			engine.Allow(typeof(System.ComponentModel.Win32Exception));
			engine.AllowNamespace("System.Threading.Tasks");
			engine.Address<Task<(int code, string output)>>("capture", Capture);
		}

		async Task<(int code, string output)> Capture(FormattableString command, string? input, CancellationToken cancellationToken)
		{
			if (input != "")
				throw new InvalidOperationException("The program would read the script's lines.");
			var words = ((IEnumerable<string>)command.GetArgument(0)!).ToArray();
			var now = Interlocked.Increment(ref running);
			InterlockedMax(ref most, now);
			if (now == 2)
				two.TrySetResult();
			try
			{
				await two.Task.WaitAsync(TimeSpan.FromSeconds(30));
				await Task.Delay(words[^1].Contains("slow") ? 60 : 1);
				return words[^1] switch
				{
					"<bad>" => (3, ""),
					"<missing>" => throw new System.ComponentModel.Win32Exception("not found"),
					_ => (0, string.Concat(words.Select(word => $"[{word}]"))),
				};
			}
			finally
			{
				Interlocked.Decrement(ref running);
			}
		}

		static void InterlockedMax(ref int most, int value)
		{
			for (var seen = Volatile.Read(ref most); value > seen; seen = Volatile.Read(ref most))
				Interlocked.CompareExchange(ref most, value, seen);
		}
	}

	/// <summary>
	/// <c>releases.reqq</c> asks for each project's latest release and writes them in the order they were given. A project that isn't there and a
	/// server that refuses are said for that project alone, and make the exit code 1. A name that is no project's is refused before anything is
	/// asked, as it would change the address.
	/// </summary>
	/// <remarks>
	/// It asks a small web server of the test's own, on this machine: the test puts its address in place of GitHub's in the script's text, so
	/// nothing depends on the network. The server refuses who does not say who they are, as GitHub does.
	/// </remarks>
	[Test]
	[MethodDataSource(nameof(Tiers))]
	public async Task Releases_asks_the_api(ExecutionTier tier)
	{
		using var server = Listen(out var address);
		var serving = Serve();
		const string GitHub = "https://api.github.com";
		var source = File.ReadAllText(Path.Combine(SamplesRoot, "releases.reqq"));
		await Assert.That(source).Contains(GitHub);
		source = source.Replace(GitHub, address);

		var (good, exit) = Run(source, tier, ["me/tool", "me/longer-name"], null, Allow);
		var (mixed, mixedExit) = Run(source, tier, ["me/gone", "me/tool", "me/broken"], null, Allow);
		var (_, wrongExit) = Run(source, tier, ["me/tool/../../x"], null, Allow);
		var (_, dotsExit) = Run(source, tier, ["../.."], null, Allow);
		var (_, noneExit) = Run(source, tier, [], null, Allow);
		server.Stop();
		await serving;

		await Assert.That(good).IsEqualTo("me/tool        v1.2  2026-03-04\nme/longer-name v1.2  2026-03-04\n");
		await Assert.That(exit).IsNull();
		await Assert.That(mixed).StartsWith("me/gone   no such project, or it has no releases\nme/tool   v1.2  2026-03-04\nme/broken ");
		await Assert.That(mixed).Contains("500");
		await Assert.That(mixedExit).IsEqualTo(1);
		await Assert.That(wrongExit).IsEqualTo(2);
		await Assert.That(dotsExit).IsEqualTo(2);
		await Assert.That(noneExit).IsEqualTo(2);

		static void Allow(ReqqEngine engine)
		{
			engine.Allow(typeof(System.Net.HttpStatusCode), typeof(System.Net.Http.Headers.HttpRequestHeaders), typeof(TaskCanceledException));
			engine.AllowNamespace("System.Text.Json", typeof(System.Text.Json.JsonDocument).Assembly);
			engine.AllowNamespace("System.Net.Http", typeof(HttpClient).Assembly);
		}

		// At a port that was free a moment ago. Another tier's test, which runs at the same time, can be given the same one and be first: then the next.
		static System.Net.HttpListener Listen(out string address)
		{
			for (var tries = 1; ; tries++)
			{
				using (var probe = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp))
				{
					probe.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
					address = $"http://localhost:{((System.Net.IPEndPoint)probe.LocalEndPoint!).Port}";
				}

				var listener = new System.Net.HttpListener();
				listener.Prefixes.Add(address + "/");
				try
				{
					listener.Start();
					return listener;
				}
				catch (System.Net.HttpListenerException) when (tries < 10)
				{
					listener.Close();
				}
			}
		}

		async Task Serve()
		{
			while (true)
			{
				System.Net.HttpListenerContext context;
				try
				{
					context = await server.GetContextAsync();
				}
				catch (Exception e) when (e is System.Net.HttpListenerException or ObjectDisposedException)
				{
					return; // stopped
				}

				var path = context.Request.Url!.AbsolutePath;
				context.Response.StatusCode = string.IsNullOrEmpty(context.Request.UserAgent) ? 403 : path switch
				{
					"/repos/me/tool/releases/latest" or "/repos/me/longer-name/releases/latest" => 200,
					"/repos/me/broken/releases/latest" => 500,
					_ => 404,
				};
				var body = """{"tag_name":"v1.2","published_at":"2026-03-04T05:06:07Z"}"""u8.ToArray();
				await context.Response.OutputStream.WriteAsync(body);
				context.Response.Close();
			}
		}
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
