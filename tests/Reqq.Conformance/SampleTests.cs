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

		static void AllowFp(ReqqEngine engine) => engine.Allow([.. PathTypes, typeof(Console), typeof(TextWriter)]);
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
