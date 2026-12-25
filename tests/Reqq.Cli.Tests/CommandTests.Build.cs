namespace Reqq.Cli.Tests;

// 'reqq --build' (docs/design/compiler.md), and the programs it makes, each run by 'dotnet' as a process of its own. That a program
// computes what the script does is the conformance suite's to say, which runs every case that can be built as one too, inside
// its own process. What is here is what that can't see: the files, the exit code, the console, and a machine without the script.
public partial class CommandTests
{
	/// <summary>
	/// A program does around its script what <c>reqq</c> does: its arguments, its input, a command to the shell, an error stream of its own, UTF-8 without a BOM when
	/// redirected, and a run-time error with its place and the exit code 1. It is the same script run both ways, and
	/// the two runs must be the same but for the line that says there is no sandbox.
	/// </summary>
	/// <remarks>
	/// The <c>é</c> and the <c>ü</c> would come out as other bytes, or as <c>?</c>, in a console's code page. The file's own path is in
	/// the error as it was given to <c>--build</c>. The expected text is written out as well, so that the two can't be wrong together.
	/// </remarks>
	[Test]
	public async Task A_built_program_does_what_reqq_does()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("main.reqq", """
			parse arg first, rest
			say "é" first rest
			parse pull line
			say "read" line
			code = address shell "dotnet --version" -- any program that is there
			say code
			warn "careful"
			numbers = [1, 2]
			i = 5
			say numbers[i]
			""");

		var program = Build(script);
		var built = Launch("ü\n", null, ["a", "two words"], program);
		var interpreted = ReqqWithInput("ü\n", "--dangerously-grant-all", script, "a", "two words");

		await Assert.That(built.Code).IsEqualTo(1);
		await Assert.That(built.Output).StartsWith("é a two words\nread ü\n");
		await Assert.That(built.Output).EndsWith("\n0\n");
		await Assert.That(built.Error).IsEqualTo($"careful\n{script}(10,1): error IndexOutOfRangeException: Index was outside the bounds of the array.\n");
		await Assert.That(built.Output).IsEqualTo(interpreted.Output);
		await Assert.That(interpreted.Error).EndsWith(built.Error);
	}

	/// <summary>
	/// The files are those the design names, in <c>bin</c> beside the script unless <c>--output</c> says where, and the last line says where
	/// the program is. An <c>exit</c>'s integer is the exit code, 7 so that no other cause gives it. Building runs nothing: the
	/// script's <c>say</c> is not in the output.
	/// </summary>
	/// <remarks><c>--output</c> is given after the script, as the design writes it, where a script that runs would have its arguments.</remarks>
	[Test]
	public async Task A_program_is_built_beside_its_script_or_where_the_option_says()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("seven.reqq", "say \"hi\"\nexit 7");
		var bin = Path.Combine(folder.Path, "bin");
		var other = Path.Combine(folder.Path, "a", "b");

		await Assert.That(Reqq("--build", script)).IsEqualTo(new Run(0, Path.Combine(bin, "seven.dll") + "\n", ""));
		await Assert.That(Reqq("--build", script, "--output", other)).IsEqualTo(new Run(0, Path.Combine(other, "seven.dll") + "\n", ""));

		string[] files = ["Reqq.Program.dll", "Reqq.Runtime.dll", "seven.dll", "seven.runtimeconfig.json"];
		await Assert.That(Directory.GetFiles(bin).Select(file => Path.GetFileName(file))).IsEquivalentTo(files);
		await Assert.That(Directory.GetFiles(other).Select(file => Path.GetFileName(file))).IsEquivalentTo(files);
		await Assert.That(Launch("", null, [], Path.Combine(bin, "seven.dll"))).IsEqualTo(new Run(7, "hi\n", ""));
	}

	/// <summary>
	/// A program runs where neither its script nor its libraries are: the folder is moved, and the script's folder deleted. It
	/// has the library, and the one that needs, which the script does not name. <c>script.path</c> and <c>script.folder</c> are the
	/// program's own file and folder, in the script and in a module alike, and not paths of the machine it was built on.
	/// </summary>
	[Test]
	public async Task A_program_needs_neither_its_script_nor_the_libraries_files()
	{
		using var elsewhere = new ScriptFolder();
		var moved = Path.Combine(elsewhere.Path, "moved");
		using (var folder = new ScriptFolder())
		{
			CopyLibrary(folder, "Acme.Widgets.dll");
			CopyLibrary(folder, "Acme.Gears.dll");
			folder.Write("where.reqq", "procedure where()\n\treturn script.folder\nend");
			var script = folder.Write("widgets.reqq", """
				requires "where.reqq"
				requires library "Acme.Widgets.dll"
				use Acme.Widgets
				w = Widget("a", 2)
				say w
				g = w.Gear
				say script.path
				say script.folder = where()
				""");
			Directory.Move(Path.GetDirectoryName(Build(script))!, moved);
		}

		await Assert.That(File.Exists(Path.Combine(moved, "Acme.Gears.dll"))).IsTrue();
		var program = Path.Combine(moved, "widgets.dll");
		await Assert.That(Launch("", null, [], program)).IsEqualTo(new Run(0, $"a (2)\n{program}\nTrue\n", ""));
	}

	/// <summary>
	/// A program that does something with a <c>dynamic</c> value has the two libraries of Reqq's that decide it as it runs, and does what the
	/// script does, with a library's types too: their members, a constructor chosen when it runs, and the error for an extension method.
	/// A script without one has neither library, as <c>A_program_is_built_beside_its_script_or_where_the_option_says</c> shows.
	/// </summary>
	/// <remarks>
	/// The conformance suite runs such programs in its own process, where Reqq's libraries are loaded anyway. Here they come from the program's folder.
	/// <c>Boxed</c> is found by the name of its class, which nothing else in the program refers to: the error shows that the name was looked for in
	/// the program's own libraries. <c>1.5</c> is no <c>int</c>, so no constructor takes it.
	/// </remarks>
	[Test]
	public async Task A_program_with_dynamic_values_has_what_decides_them()
	{
		using var folder = new ScriptFolder();
		CopyLibrary(folder, "Acme.Widgets.dll");
		CopyLibrary(folder, "Acme.Gears.dll");
		var script = folder.Write("late.reqq", """
			requires library "Acme.Widgets.dll"
			use Acme.Widgets
			size as dynamic = 2
			w as dynamic = Widget("a", size)
			w.Size += 1
			say w w.Size * 2
			try
				say Widget("b", size * 0.75)
			catch e
				say e.Message
			end
			say w.Name.Boxed()
			""");

		var program = Build(script);
		var built = Launch("", null, [], program);
		var interpreted = Reqq("--dangerously-grant-all", script);

		await Assert.That(built.Output).StartsWith("a (3) 6\n");
		await Assert.That(built.Output).IsEqualTo(interpreted.Output);
		await Assert.That(built.Code).IsEqualTo(1);
		await Assert.That(built.Error).Contains("the extension method 'Boxed' needs a value whose type is known");
		await Assert.That(interpreted.Error).EndsWith(built.Error);
		await Assert.That(Directory.GetFiles(Path.GetDirectoryName(program)!, "Reqq.*").Select(file => Path.GetFileName(file)))
			.IsEquivalentTo(["Reqq.Program.dll", "Reqq.Runtime.dll", "Reqq.Semantics.dll", "Reqq.Syntax.dll"]);
	}
	/// <summary>
	/// Building runs none of a library's code, not even what .NET runs as it loads one: <c>Acme.Traps</c> is full of code that .NET runs unasked, and its
	/// module initializer runs in the program and nowhere before.
	/// </summary>
	/// <remarks>
	/// The traps write to their process's data, which no other process can see. So this can only show that such a library is built and works; that the
	/// loader the command uses runs nothing is <c>Reqq.LanguageServer.Tests</c>' to show, which has the same loader.
	/// </remarks>
	[Test]
	public async Task A_library_whose_code_runs_unasked_runs_it_in_the_program()
	{
		using var folder = new ScriptFolder();
		CopyLibrary(folder, "Acme.Traps.dll");
		var script = folder.Write("traps.reqq", """
			requires library "Acme.Traps.dll"
			use Acme.Traps, System.AppDomain
			say Money.Fee
			m = Money()
			say (AppDomain.CurrentDomain.GetData("Acme.Traps") is null)
			""");

		await Assert.That(Launch("", null, [], Build(script)).Output).IsEqualTo("1.5\nFalse\n");
	}

	/// <summary>
	/// What a program can't have is an error at its place, each once, in source order, and nothing is written: an
	/// <c>interpret</c> and a <c>trace ?</c>. A plain <c>trace</c> is none.
	/// </summary>
	/// <remarks>The code of a script that traces is compiled twice, traced and not, so a problem in it could be told twice.</remarks>
	[Test]
	public async Task What_cannot_be_built_is_an_error_at_its_place()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("late.reqq", "trace off\nsay 1\ninterpret \"say 1\"\ntrace ?results");

		var run = Reqq("--build", script);

		await Assert.That((run.Code, run.Output)).IsEqualTo((1, ""));
		await Assert.That(run.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line[script.Length..(line.IndexOf("RQ", StringComparison.Ordinal) + 6)]))
			.IsEquivalentTo(["(3,1): error RQ0227", "(4,1): error RQ0227"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(Directory.Exists(Path.Combine(folder.Path, "bin"))).IsFalse();
	}

	/// <summary>
	/// An option that means nothing with <c>--build</c>, or without it, is refused (RQ9005) and not ignored, as is a second script;
	/// a script that is not there is RQ9003, as when it is to run. A folder that can't be made is RQ9009: here a file has its name.
	/// </summary>
	[Test]
	public async Task A_build_that_cannot_be_asked_for_says_why()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("a.reqq", "say 1");

		foreach (var (args, error) in ((string[], string)[])[
			(["--build"], "RQ9005: '--build' needs a script's file"),
			(["--build", "-"], "RQ9005: '--build' needs a script's file"),
			(["--build", script, "x"], "RQ9005: '--build' builds one script, and 'x' is a second"),
			(["--build", script, "--output"], "RQ9005: '--output' needs a value"),
			(["--build", script, "--sandbox"], "RQ9005: '--build' makes a program, which has no sandbox to keep"),
			(["--build", "--trace", "all", script], "RQ9005: '--trace' is for a script that runs: to trace a program, write 'trace' in its script"),
			(["--output", "x", script], "RQ9005: '--output' says where '--build' puts a program, and there is no '--build'"),
			(["--build", script + "x"], $"RQ9003: cannot read '{script}x'"),
			(["--build", script, "--output", script], "RQ9009: the program can't be written: "),
		])
		{
			var run = Reqq(args);
			await Assert.That((run.Code, run.Output)).IsEqualTo((1, "")).Because(error);
			await Assert.That(run.Error).StartsWith("reqq: error " + error);
		}
	}

	/// <summary>Builds <paramref name="script"/> and gives the program's path.</summary>
	static string Build(string script)
	{
		var run = Reqq("--build", script);
		return run.Code == 0 ? run.Output.TrimEnd('\n') : throw new InvalidOperationException($"It was not built:\n{run.Error}");
	}
}
