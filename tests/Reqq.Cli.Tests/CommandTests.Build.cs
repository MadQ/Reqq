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

		var optimized = File.ReadAllBytes(Path.Combine(other, "seven.dll"));
		await Assert.That(Reqq("--build", script, "--debug", "--output", other).Code).IsEqualTo(0);
		await Assert.That(File.ReadAllBytes(Path.Combine(other, "seven.dll")).SequenceEqual(optimized)).IsFalse();

		string[] files = ["Reqq.Program.dll", "Reqq.Runtime.dll", "seven.dll", "seven.pdb", "seven.runtimeconfig.json"];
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
	/// A program with an <c>interpret</c> has all that runs a script, and its code gets what the script's would with <c>reqq</c>: the variables it
	/// lists, a library's type by the simple name the script's <c>use</c> gave it, everything .NET has, <c>address shell</c>, and the script's culture.
	/// Code that doesn't compile is RQ1009, which the script can catch.
	/// </summary>
	/// <remarks>
	/// The conformance suite runs such programs in its own process, where Reqq's libraries are loaded anyway. Here they come from the program's
	/// folder. <c>Widget</c> is in the code alone, so nothing in the program refers to it. The same script is run by <c>reqq</c> too, and the expected text is
	/// written out as well, so that the two can't be wrong together.
	/// </remarks>
	[Test]
	public async Task A_program_with_an_interpret_has_what_runs_its_code()
	{
		using var folder = new ScriptFolder();
		CopyLibrary(folder, "Acme.Widgets.dll");
		CopyLibrary(folder, "Acme.Gears.dll");
		var script = folder.Write("code.reqq", """
			#culture de-DE
			requires library "Acme.Widgets.dll"
			use Acme.Widgets
			total = 1.5
			pair = (count: 2, name: "two")
			interpret "total += pair.count; say total pair.name" expose total using pair
			say total
			interpret "say Widget(\"made\", 5)"
			interpret "requires library \"Acme.Widgets.dll\"; use System.IO; say File.Exists(\"no such file\")"
			interpret "say (address shell \"dotnet --version\")"
			try
				interpret "say nothing"
			catch e as ReqqException
				say e.Id
			end
			interpret "exit 7"
			""");

		var program = Build(script);
		var built = Launch("", null, [], program);
		var interpreted = Reqq("--dangerously-grant-all", script);

		await Assert.That(built.Error).IsEqualTo("");
		await Assert.That(built.Output).StartsWith("3,5 two\n3,5\nmade (5)\nFalse\n");
		await Assert.That(built.Output).EndsWith("\n0\nRQ1009\n");
		await Assert.That(built.Output).IsEqualTo(interpreted.Output);
		await Assert.That(built.Code).IsEqualTo(7);
		await Assert.That(Directory.GetFiles(Path.GetDirectoryName(program)!, "Reqq.*").Select(file => Path.GetFileName(file)))
			.IsEquivalentTo(["Reqq.Emit.dll", "Reqq.Hosting.dll", "Reqq.Interpreter.dll", "Reqq.Program.dll", "Reqq.Runtime.dll", "Reqq.Semantics.dll", "Reqq.Syntax.dll"]);
	}

	/// <summary>
	/// The modules that code requires as a program runs are files beside the program, as <c>script.folder</c> is there: from the program's folder for the script's
	/// own code, and from a folder below it for that of a module that was in such a folder. <c>script.path</c> in the code is the program's file.
	/// </summary>
	/// <remarks>The script's folder is gone when the program runs, so nothing can come from there. Building copies no such module: the code that names it is not known then.</remarks>
	[Test]
	public async Task Interpreted_code_finds_its_modules_beside_the_program()
	{
		using var elsewhere = new ScriptFolder();
		var moved = Path.Combine(elsewhere.Path, "moved");
		using (var folder = new ScriptFolder())
		{
			Directory.CreateDirectory(Path.Combine(folder.Path, "lib"));
			folder.Write("lib/runner.reqq", "procedure run(code as string)\n\tinterpret code\nend");
			var script = folder.Write("finds.reqq", """
				requires "lib/runner.reqq"
				interpret "requires \"beside.reqq\"; say where()"
				run("requires \"beside.reqq\"; say where()")
				interpret "say script.path"
				""");
			Directory.Move(Path.GetDirectoryName(Build(script))!, moved);
		}

		Directory.CreateDirectory(Path.Combine(moved, "lib"));
		File.WriteAllText(Path.Combine(moved, "beside.reqq"), "procedure where()\n\treturn \"beside\"\nend");
		File.WriteAllText(Path.Combine(moved, "lib", "beside.reqq"), "procedure where()\n\treturn \"in lib\"\nend");
		var program = Path.Combine(moved, "finds.dll");
		await Assert.That(Launch("", null, [], program)).IsEqualTo(new Run(0, $"beside\nin lib\n{program}\n", ""));
	}

	/// <summary>
	/// A <c>trace ?</c> pauses in a program as it does with <c>reqq</c>: it reads lines from standard input, runs each with the variables in reach, and writes the trace to
	/// standard error. Here a line changes <c>price</c>, which the next clause shows, and the empty line runs on to the end of the input.
	/// </summary>
	/// <remarks>The same script is run by <c>reqq</c> with the same input: its output is the same, and its errors but for the line that says there is no sandbox.</remarks>
	[Test]
	public async Task A_program_pauses_where_its_script_does()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("pauses.reqq", "trace ?results\nprice = 5\nsay price * 2\nsay \"done\"");
		const string Typed = "price = 7\n\n";

		var built = Launch(Typed, null, [], Build(script));
		var interpreted = ReqqWithInput(Typed, "--dangerously-grant-all", script);

		await Assert.That((built.Code, built.Output)).IsEqualTo((0, "14\ndone\n"));
		await Assert.That(built.Error).Contains("+++ Interactive trace");
		await Assert.That(interpreted.Output).IsEqualTo(built.Output);
		await Assert.That(interpreted.Error).EndsWith(built.Error);
	}

	/// <summary>
	/// What can't be built is an error, and nothing is written. Of a script that <c>reqq</c> runs, that is a name for the program which one of its libraries has.
	/// What of a host's own can't be built is in <c>Reqq.Hosting.Tests</c>.
	/// </summary>
	[Test]
	public async Task What_cannot_be_built_is_an_error_and_writes_nothing()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("Reqq.Runtime.reqq", "say 1");

		var run = Reqq("--build", script);

		await Assert.That((run.Code, run.Output)).IsEqualTo((1, ""));
		await Assert.That(run.Error).Contains("error RQ0227: ");
		await Assert.That(Directory.Exists(Path.Combine(folder.Path, "bin"))).IsFalse();
	}

	/// <summary>
	/// <c>--reference</c> gives a script a library that no <c>requires library</c> names: it is found by a <c>use</c>, and copied. <c>--name</c>
	/// names the program's files, and <c>--inputs</c> lists what was read, the module among it, which only the script names.
	/// </summary>
	/// <remarks>
	/// One library is given by its path and the other by a list, the two ways there are. The first needs the second, and has something of that
	/// name beside it that is no library: so the program can only be built, and run, if the reference is what counts, both to look at and to copy.
	/// </remarks>
	[Test]
	public async Task A_program_has_the_libraries_that_are_referenced()
	{
		using var folder = new ScriptFolder();
		using var gears = new ScriptFolder();
		var widgets = CopyLibrary(folder, "Acme.Widgets.dll");
		var gear = CopyLibrary(gears, "Acme.Gears.dll");
		folder.Write("Acme.Gears.dll", "an older copy");
		var list = folder.Write("list.txt", gear + "\n\n");
		var module = folder.Write("teeth.reqq", "procedure teeth(w as Widget) as int\n\treturn w.Gear.Teeth\nend");
		var script = folder.Write("main.reqq", "requires \"teeth.reqq\"\nuse Acme.Widgets, Acme.Gears, Acme\nsay teeth(Widget(\"a\", 2)) Bolt(3).Length");
		var bin = Path.Combine(folder.Path, "bin");
		var inputs = Path.Combine(folder.Path, "inputs.txt");

		var run = Reqq("--build", script, "--name", "parts", "--reference", widgets, "--reference", "@" + list, "--inputs", inputs);

		await Assert.That(run).IsEqualTo(new Run(0, Path.Combine(bin, "parts.dll") + "\n", ""));
		await Assert.That(Launch("", null, [], Path.Combine(bin, "parts.dll"))).IsEqualTo(new Run(0, "16 3\n", ""));
		await Assert.That(File.ReadAllLines(inputs)).IsEquivalentTo([script, module, widgets, gear]);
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
			(["--name", "x", script], "RQ9005: '--name' names the program of '--build', and there is no '--build'"),
			(["--reference", "x.dll", script], "RQ9005: '--reference' gives the program of '--build' a library, and there is no '--build'"),
			(["--inputs", "x.txt", script], "RQ9005: '--inputs' writes what '--build' read, and there is no '--build'"),
			(["--build", script + "x"], $"RQ9003: cannot read '{script}x'"),
			(["--build", script, "--reference", script + ".dll"], $"RQ9003: cannot read '{script}.dll'"),
			(["--build", script, "--reference", script], $"RQ9003: cannot read '{script}': it is not a library of .NET code"),
			(["--build", script, "--reference", "@" + script + ".txt"], $"RQ9003: cannot read '{script}.txt'"),
			(["--build", script, "--name", "a/b"], "RQ9009: the program can't be written: 'a/b' can't be the name of a file"),
			(["--build", script, "--output", script], "RQ9009: the program can't be written: "),
		])
		{
			var run = Reqq(args);
			await Assert.That((run.Code, run.Output)).IsEqualTo((1, "")).Because(error);
			await Assert.That(run.Error).StartsWith("reqq: error " + error);
		}
	}

	/// <summary>
	/// <c>reqq --debug</c> runs a script as <c>reqq</c> does, for a debugger: the same output and exit code, its arguments and its sandbox, and the same error with its
	/// place. That it is compiled for a debugger shows in a .NET stack trace, which has the script's file and line then, and only then.
	/// </summary>
	/// <remarks>
	/// The sandbox is kept: <c>File</c> is refused, as without the option. No debugger runs here; that one stops in such a script was tried by hand in both editors
	/// (docs/design/visual-studio.md).
	/// </remarks>
	[Test]
	public async Task A_script_runs_for_a_debugger()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("main.reqq", """
			parse arg word
			say word
			try
				say int.Parse(word)
			catch e
				say (e.StackTrace.Contains("main.reqq:line 4"))
			end
			exit 7
			""");
		var files = folder.Write("files.reqq", "use System.IO.File\nsay File.Exists(\"x\")");

		await Assert.That(Reqq("--sandbox", "--debug", script, "--tier")).IsEqualTo(new Run(7, "--tier\nTrue\n", ""));
		await Assert.That(Reqq("--sandbox", "--tier", "compiled", script, "--tier")).IsEqualTo(new Run(7, "--tier\nFalse\n", ""));
		await Assert.That(Reqq("--sandbox", "--debug", files).Error).Contains("RQ0177");
	}

	/// <summary>
	/// A debugger finds the clauses in a file, and only compiled code has them: so <c>--debug</c> without a script, with one from standard input, or with
	/// the interpreter is refused (RQ9005), and does not start the REPL or run anything.
	/// </summary>
	[Test]
	public async Task What_cannot_be_debugged_says_why()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("a.reqq", "say 1");

		foreach (var (args, error) in ((string[], string)[])[
			(["--debug"], "'--debug' needs a script's file"),
			(["--debug", "-"], "'--debug' needs a script's file"),
			(["--debug", "--tier", "interpreter", script], "'--debug' compiles the script, and '--tier interpreter' does not"),
		])
		{
			var run = ReqqWithInput("say 2", args);
			await Assert.That((run.Code, run.Output)).IsEqualTo((1, "")).Because(error);
			await Assert.That(run.Error).StartsWith("reqq: error RQ9005: " + error);
		}
	}
	/// <summary>Builds <paramref name="script"/> and gives the program's path.</summary>
	static string Build(string script)
	{
		var run = Reqq("--build", script);
		return run.Code == 0 ? run.Output.TrimEnd('\n') : throw new InvalidOperationException($"It was not built:\n{run.Error}");
	}
}
