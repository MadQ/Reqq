using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Reqq.Cli.Tests;

/// <summary>
/// The <c>reqq</c> command as a user meets it (language design §12, the <c>reqq</c> command): its
/// exit code, what goes to standard output and what to standard error, and the command lines it
/// refuses. Each test starts the built executable as a process, so what is checked is what a shell,
/// a build log or an editor would see, not a method's return value.
/// </summary>
/// <remarks>
/// The executable is found next to this project's output in the artifacts folder
/// (<c>artifacts/bin/Reqq.Cli/&lt;configuration&gt;/</c>), which the project reference builds first.
/// Scripts are written to a fresh temporary folder per test and deleted afterwards. Where a test is
/// about the script's run rather than the command line, it runs on both tiers: the command passes
/// the tier on, and the two must end the same way.
/// </remarks>
public partial class CommandTests
{
	static readonly string[] Tiers = ["interpreter", "compiled"];

	/// <summary>
	/// An integer <c>exit</c> value is the process's exit code, and what the script says is on
	/// standard output, with nothing on standard error.
	/// </summary>
	/// <remarks>
	/// 7 is used because it is neither 0 (success by default) nor 1 (the command's own error code),
	/// so an exit code that came from anywhere but the script shows. The line it says first checks
	/// that output reaches standard output before the run ends.
	/// </remarks>
	[Test]
	public async Task An_integer_exit_value_is_the_exit_code_on_both_tiers()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("seven.reqq", "say \"hi\"\nexit 7");
		foreach (var tier in Tiers)
		{
			var run = Reqq("--tier", tier, script);
			await Assert.That(run).IsEqualTo(new Run(7, "hi\n", "")).Because(tier);
		}
	}

	/// <summary>
	/// An <c>exit</c> value that is not an integer is written to standard output, as <c>say</c> would
	/// write it, and the exit code is 0; a script that ends without one exits with 0 and writes nothing
	/// more.
	/// </summary>
	/// <remarks>
	/// A text is the common case (<c>exit "done"</c>); a value that cannot be an exit code would
	/// otherwise be lost. The script without <c>exit</c> checks that "no value" is 0, not the absence
	/// of a code or an error.
	/// </remarks>
	[Test]
	public async Task Another_exit_value_is_written_out_with_exit_code_0()
	{
		using var folder = new ScriptFolder();
		var text = folder.Write("text.reqq", "exit \"done\"");
		var none = folder.Write("none.reqq", "say \"quiet\"");
		foreach (var tier in Tiers)
		{
			await Assert.That(Reqq("--tier", tier, text)).IsEqualTo(new Run(0, "done\n", "")).Because(tier);
			await Assert.That(Reqq("--tier", tier, none)).IsEqualTo(new Run(0, "quiet\n", "")).Because(tier);
		}
	}

	/// <summary>
	/// A script with a compile-time error does not run: nothing on standard output, exit code 1, and
	/// the diagnostic on standard error as <c>path(line,column): error ID: message</c>.
	/// </summary>
	/// <remarks>
	/// The script says something before the error, so output on standard output would show that it
	/// ran after all. The error is <c>nope</c>, undeclared (RQ0100), at line 2, column 5. The message
	/// is not compared, since its wording may change; the place and the ID, which editors and build
	/// logs read, are.
	/// </remarks>
	[Test]
	public async Task A_compile_time_error_is_reported_at_its_place_and_nothing_runs()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("bad.reqq", "say \"hi\"\nx = nope + 1");
		var run = Reqq(script);
		await Assert.That((run.Code, run.Output)).IsEqualTo((1, ""));
		await Assert.That(run.Error).StartsWith($"{script}(2,5): error RQ0100: ");
	}

	/// <summary>
	/// <c>warn</c> writes to the command's standard error and needs no grant for it, on every tier: the script's result
	/// alone is on standard output, for the program it is piped to, and the exit code stays the script's.
	/// </summary>
	/// <remarks>The é shows that a redirected standard error is UTF-8 for a warning too, as standard output is.</remarks>
	[Test]
	public async Task A_warning_goes_to_standard_error_without_a_grant()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("warn.reqq", "warn \"café\"\nsay \"result\"\nexit 3");
		foreach (var tier in Tiers)
			await Assert.That(Reqq("--tier", tier, script)).IsEqualTo(new Run(3, "result\n", "café\n")).Because(tier);
	}

	/// <summary>
	/// A run-time error ends the run with exit code 1 and its ID and place on standard error, on both
	/// tiers: one of Reqq's own errors by its ID, a .NET exception by its type's name, each at the
	/// statement that raised it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A recursion without an end is RQ1003, raised by the call at line 2, column 3; its message is
	/// fixed but for the limit, which is formatted in the current culture (1,000 here, 1.000 in
	/// German), so the line is compared whole with the number formatted as the child formats it: both
	/// processes have the same culture. A .NET exception is placed
	/// at the statement that threw it (<see href="https://github.com/MadQ/Reqq/issues/1">#1</see>): the
	/// division on line 3, column 1, as <c>path(3,1): error DivideByZeroException: …</c>; its message
	/// comes from .NET and is not compared.
	/// </para>
	/// <para>
	/// The division script says "a" first, so standard output shows that what a script wrote before
	/// it failed is kept.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_run_time_error_is_exit_code_1_with_its_ID_and_place_on_both_tiers()
	{
		using var folder = new ScriptFolder();
		var deep = folder.Write("deep.reqq", "procedure f() as int\n  return f()\nend\nsay f()");
		var divide = folder.Write("divide.reqq", "say \"a\"\nx as int = 0\nsay 1 % x");
		foreach (var tier in Tiers)
		{
			await Assert.That(Reqq("--tier", tier, deep)).IsEqualTo(
				new Run(1, "", $"{deep}(2,3): error RQ1003: More than {1000:N0} procedure calls deep: is a recursion missing its end?\n")).Because(tier);

			var run = Reqq("--tier", tier, divide);
			await Assert.That((run.Code, run.Output)).IsEqualTo((1, "a\n")).Because(tier);
			await Assert.That(run.Error).StartsWith($"{divide}(3,1): error DivideByZeroException: ").Because(tier);
		}
	}

	/// <summary>
	/// A script gets the safe core and no more, and <c>--allow</c> grants a type beyond it: the same
	/// script is RQ0133 without the option and runs with it.
	/// </summary>
	/// <remarks>
	/// <c>System.IO.File</c> is outside the safe core on purpose (a script may not touch the file
	/// system unasked) and lives in the core library, so its full name is enough for
	/// <c>Type.GetType</c>. <c>File.Exists</c> of a name that does not exist reads the file system
	/// without changing it and writes <c>False</c>.
	/// </remarks>
	[Test]
	public async Task Allow_grants_a_type_beyond_the_safe_core()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("file.reqq", "say File.Exists(\"no such file\")");

		var refused = Reqq(script);
		await Assert.That(refused.Code).IsEqualTo(1);
		await Assert.That(refused.Error).StartsWith($"{script}(1,5): error RQ0133: ");

		await Assert.That(Reqq("--allow", "System.IO.File", script)).IsEqualTo(new Run(0, "False\n", ""));
	}

	/// <summary>
	/// When a script needs types the command did not grant, by a <c>use</c> (RQ0177) or by using
	/// them (RQ0133), the command ends its errors with the options that grant them, and running it
	/// with those options works: the line is a fix to paste, not a hint to decode.
	/// </summary>
	/// <remarks>
	/// <c>File</c> is asked for by a <c>use</c> and lives in the core library, so its full name is
	/// enough. <c>ConcurrentBag of int</c> is used without one and lives in
	/// <c>System.Collections.Concurrent</c>, so the option needs its definition's name (<c>`1</c>) and
	/// its assembly's, and is in single quotes for the backtick and the blank, which PowerShell and
	/// the POSIX shells pass on literally. The second run passes the same two values, as a
	/// shell would after removing the quotes, and the script's output shows both types were used.
	/// </remarks>
	[Test]
	public async Task A_missing_grant_ends_with_the_allow_options_that_grant_it()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("needs.reqq", "use System.IO.File\nb = System.Collections.Concurrent.ConcurrentBag of int()\nb.Add(1)\nsay File.Exists(\"no such file\") b.Count");

		var refused = Reqq(script);
		await Assert.That(refused.Code).IsEqualTo(1);
		await Assert.That(refused.Error).IsEqualTo(
			$"{script}(1,5): error RQ0177: The script needs 'System.IO.File', which its host did not grant; the host decides which .NET types a script may use.\n"
			+ $"{script}(2,5): error RQ0133: 'System.Collections.Concurrent.ConcurrentBag`1' is not granted to this script; the host decides which .NET types a script may use.\n"
			+ "reqq: to grant what the script needs, run it with --allow System.IO.File --allow 'System.Collections.Concurrent.ConcurrentBag`1, System.Collections.Concurrent'\n");

		await Assert.That(Reqq("--allow", "System.IO.File", "--allow", "System.Collections.Concurrent.ConcurrentBag`1, System.Collections.Concurrent", script))
			.IsEqualTo(new Run(0, "False 1\n", ""));
	}

	/// <summary>
	/// A library a script requires is not loaded until the user allows it: RQ0055, and at the end the option that allows it,
	/// which works as it is. With the sandbox off it is loaded without. The command loads it for an <c>interpret</c>'s code on
	/// the same terms.
	/// </summary>
	/// <remarks>
	/// The library is <c>Acme.Widgets</c> with <c>Acme.Gears</c>, which it needs, beside it, copied to the script's own folder.
	/// The <c>use</c> of a namespace that no loaded library has is an error as well (RQ0101), which the user need not mind. An
	/// <c>--allow</c> of a library that is not there fails before the script runs, as a wrong name does.
	/// </remarks>
	[Test]
	public async Task A_library_is_loaded_once_it_is_allowed()
	{
		using var folder = new ScriptFolder();
		var library = CopyLibrary(folder, "Acme.Widgets.dll");
		CopyLibrary(folder, "Acme.Gears.dll");
		var script = folder.Write("widgets.reqq", "requires library \"Acme.Widgets.dll\"\nuse Acme.Widgets\nsay Widget(\"a\", 2)");
		var interprets = folder.Write("interprets.reqq", """"interpret """requires library "Acme.Widgets.dll"; use Acme.Widgets; say Widget("b", 3)""" """");

		var refused = Reqq(script);
		await Assert.That((refused.Code, refused.Output)).IsEqualTo((1, ""));
		await Assert.That(refused.Error).StartsWith($"{script}(1,18): error RQ0055: The library 'Acme.Widgets.dll' is not loaded: its code can do anything you can, and it was not allowed to run.\n");
		await Assert.That(refused.Error).EndsWith($"reqq: to grant what the script needs, run it with --allow \"{library}\"\n");
		await Assert.That(Reqq(interprets).Error).EndsWith($"reqq: to grant what the script needs, run it with --allow \"{library}\"\n");

		await Assert.That(Reqq("--allow", library, script)).IsEqualTo(new Run(0, "a (2)\n", ""));
		await Assert.That(Reqq("--allow", library, interprets)).IsEqualTo(new Run(0, "b (3)\n", ""));
		await Assert.That(Reqq("--dangerously-grant-all", script).Output).IsEqualTo("a (2)\n");
		await Assert.That(Reqq("--allow", library + ".dll", script).Error).StartsWith("reqq: error RQ9002: no library ");
	}

	/// <summary>
	/// A <c>use</c> of what is in a library that the required one needs is RQ0226, a namespace and a type alike, though nothing
	/// has loaded that library yet, and no option is suggested, as none would help. With the sandbox off, either works at once.
	/// </summary>
	/// <remarks>
	/// The conformance cases say the same, but in a process that has loaded <c>Acme.Gears</c> for another case or not: only
	/// a process of its own shows that the error does not depend on it.
	/// </remarks>
	[Test]
	[Arguments("Acme.Gears")]
	[Arguments("Acme.Gears.Gear")]
	public async Task What_a_library_needs_is_named_before_anything_loads_it(string used)
	{
		using var folder = new ScriptFolder();
		var library = CopyLibrary(folder, "Acme.Widgets.dll");
		CopyLibrary(folder, "Acme.Gears.dll");
		var script = folder.Write("gears.reqq", $"requires library \"Acme.Widgets.dll\"\nuse {used}\nsay Gear(3).Teeth");

		var run = Reqq("--allow", library, script);

		await Assert.That(run).IsEqualTo(new Run(1, "", $"{script}(2,5): error RQ0226: '{used}' is in the library 'Acme.Gears', which a library of the script's needs. To use it here, the script needs a 'requires library' for it too.\n"));
		await Assert.That(Reqq("--dangerously-grant-all", script).Output).IsEqualTo("3\n");
	}

	/// <summary>
	/// A library without one that it needs is RQ0055, which names the missing one, not a .NET error out of the compiler.
	/// </summary>
	/// <remarks>
	/// <c>Widget</c> has a property of a type in <c>Acme.Gears</c>, which is not copied here. A process of its own is needed for
	/// this, as one that has loaded <c>Acme.Gears</c> has it for good.
	/// </remarks>
	[Test]
	public async Task A_library_that_lacks_another_says_which()
	{
		using var folder = new ScriptFolder();
		var library = CopyLibrary(folder, "Acme.Widgets.dll");
		var script = folder.Write("widgets.reqq", "requires library \"Acme.Widgets.dll\"\nuse Acme.Widgets\nsay Widget(\"a\", 2).Gear");

		var run = Reqq("--allow", library, script);

		await Assert.That(run).IsEqualTo(new Run(1, "", $"{script}(1,18): error RQ0055: The library 'Acme.Widgets.dll' is not loaded: it needs the library 'Acme.Gears', which is not beside it.\n"));
	}

	/// <summary>Copies a library of <c>tests/libraries</c> to <paramref name="folder"/>, and gives its full path there.</summary>
	static string CopyLibrary(ScriptFolder folder, string name)
	{
		var path = Path.Combine(folder.Path, name);
		File.Copy(Path.Combine(AppContext.BaseDirectory, "cases", "libraries", "lib", name), path);
		return path;
	}

	/// <summary>
	/// When the code of an <c>interpret</c> needs a type the command did not grant, the script
	/// compiles and the code fails as it runs (RQ1009); the command still ends with the option that
	/// grants the type, and running it with that option works, as for a type the script itself needs.
	/// </summary>
	/// <remarks>
	/// The error's line is the <c>interpret</c>'s place, (1,1), and its message the code's own RQ0133
	/// at (1,5) of the code. <c>File.Exists</c> of a file that does not exist writes <c>False</c>,
	/// which shows the granted run used the type.
	/// </remarks>
	[Test]
	public async Task A_missing_grant_in_interpreted_code_ends_with_the_allow_option_that_grants_it()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("interprets.reqq", "interpret \"\"\"say File.Exists(\"no such file\")\"\"\"");

		var refused = Reqq(script);
		await Assert.That(refused.Code).IsEqualTo(1);
		await Assert.That(refused.Error).IsEqualTo(
			$"{script}(1,1): error RQ1009: The code given to 'interpret' does not compile: (1,5) RQ0133: 'System.IO.File' is not granted to this script; the host decides which .NET types a script may use.\n"
			+ "reqq: to grant what the script needs, run it with --allow System.IO.File\n");

		await Assert.That(Reqq("--allow", "System.IO.File", script)).IsEqualTo(new Run(0, "False\n", ""));
	}

	/// <summary>
	/// <c>--allow</c> takes a namespace when the name is no type, and a script's <c>use</c> of a namespace ends its errors
	/// with the option that grants it, as for a type: the line is a fix to paste.
	/// </summary>
	/// <remarks>
	/// <c>System.IO</c> has types in the core library, which reqq always loads, so the option names it alone, with no
	/// assembly. <c>Path.GetExtension</c> and <c>File.Exists</c> of a name that does not exist (<c>False</c>) show that
	/// both types of the namespace were used. A name that is neither a type nor a namespace anywhere loaded fails before
	/// the script runs, with exit code 1 and nothing on standard output.
	/// </remarks>
	[Test]
	public async Task Allow_grants_a_namespace_and_a_use_of_one_ends_with_the_option()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("namespace.reqq", "use System.IO\nsay Path.GetExtension(\"a/b.txt\") File.Exists(\"no such file\")");

		var refused = Reqq(script);
		await Assert.That(refused.Code).IsEqualTo(1);
		await Assert.That(refused.Error).IsEqualTo(
			$"{script}(1,5): error RQ0177: The script needs 'System.IO', which its host did not grant; the host decides which .NET types a script may use.\n"
			+ "reqq: to grant what the script needs, run it with --allow System.IO\n");

		await Assert.That(Reqq("--allow", "System.IO", script)).IsEqualTo(new Run(0, ".txt False\n", ""));

		var unknown = Reqq("--allow", "No.Such.Namespace", script);
		await Assert.That(unknown.Code).IsEqualTo(1);
		await Assert.That(unknown.Output).IsEmpty();
		await Assert.That(unknown.Error).StartsWith("reqq: error RQ9002: no type or namespace 'No.Such.Namespace'");
	}
	/// <summary>
	/// A nested type is granted under the name a script writes, with a dot, as well as .NET's own with a plus sign: the name in
	/// the error is the script's, and copying it must work.
	/// </summary>
	/// <remarks>
	/// <c>SpecialFolder</c> is nested in <c>Environment</c>, which stays ungranted. The script only asks for the type: without the
	/// grant its <c>use</c> is RQ0177 and nothing is written. The last line reqq then writes is the option to copy, with
	/// the dots, and only the nested type in it (#31). With the assembly's name after a comma, the dots in that name are left alone.
	/// </remarks>
	[Test]
	[Arguments("System.Environment.SpecialFolder")]
	[Arguments("System.Environment+SpecialFolder")]
	[Arguments("System.Environment.SpecialFolder, System.Private.CoreLib")]
	public async Task Allow_takes_a_nested_type_as_a_script_writes_it(string name)
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("nested.reqq", "use System.Environment.SpecialFolder\nsay Environment.SpecialFolder.Desktop");
		await Assert.That(Reqq("--allow", name, script)).IsEqualTo(new Run(0, "Desktop\n", ""));
		await Assert.That(Reqq(script).Error).EndsWith("reqq: to grant what the script needs, run it with --allow System.Environment.SpecialFolder\n");
	}


	/// <summary>
	/// A namespace outside the core library is granted with its assembly's name after a comma, as a type outside it is:
	/// <c>System.Collections.Concurrent</c> is in its own assembly, which a fresh reqq has not loaded, so the option names
	/// it, and the script makes and uses a <c>ConcurrentBag of int</c>.
	/// </summary>
	[Test]
	public async Task Allow_grants_a_namespace_from_the_assembly_named()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("bag.reqq", "b = ConcurrentBag of int()\nb.Add(1)\nsay b.Count");

		await Assert.That(Reqq("--allow", "System.Collections.Concurrent, System.Collections.Concurrent", script)).IsEqualTo(new Run(0, "1\n", ""));
	}

	/// <summary>
	/// A script's <c>parse pull</c> reads the command's standard input, a line at a time, as UTF-8 when it is piped in,
	/// as a script's source is; and the end of it gives null. A script read from standard input with <c>-</c> has used it
	/// up, so its <c>parse pull</c> reads the end at once rather than waiting or failing.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The first script pulls three times from two piped lines: the first line split into two words, the second whole,
	/// its length checked (<c>"é€😀"</c> is 4 UTF-16 characters read as UTF-8, 9 read as a one-byte code page, as in the
	/// test below), then the end, which is null. Its output is ASCII, so it does not depend on how the test decodes it.
	/// </para>
	/// <para>
	/// The second is itself the piped input: its own pull must say the input is at its end (null), not RQ1014, which
	/// is what a host that gives no input gets.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Parse_pull_reads_standard_input()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("pull.reqq", "parse pull a b\nsay b a\nparse pull text\nsay text.Length\nparse pull gone\nsay gone is null");
		await Assert.That(ReqqWithInput("ahoy matey\né€😀\n", script)).IsEqualTo(new Run(0, "matey ahoy\n4\nTrue\n", ""));

		await Assert.That(ReqqWithInput("parse pull line\nsay line is null", "-")).IsEqualTo(new Run(0, "True\n", ""));
	}

	/// <summary>
	/// <c>--trace ?results</c> starts the script pausing, as its own <c>trace ?results</c> would, and the pauses read the
	/// command's standard input, as <c>parse pull</c> does: the typed <c>n = 41</c> mends the variable before
	/// <c>say n + 1</c> uses it, and the trace, the pause's line included, goes to standard error, apart from what the script
	/// says. The end of the input after the empty line turns pausing off. A <c>?</c> with a word that is no setting is
	/// refused as a word alone is, before anything runs: the parsing of the <c>?</c> must not let one through. And
	/// <c>?off</c> is <c>off</c>, as <c>trace ?off</c> is <c>trace off</c>: the run is not traced and does not pause, so the
	/// script's own <c>parse pull</c> gets the first line of the input, and standard error stays empty. A host told to pause at
	/// <c>off</c> starts at <c>all</c> instead, so a <c>?off</c> taken for pausing would write <c>x = 1</c>'s trace line to
	/// standard error and run <c>first</c> at the pause after it, as a line of Reqq, leaving the pull nothing.
	/// </summary>
	[Test]
	public async Task Trace_with_a_question_mark_pauses_and_reads_standard_input()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("pause.reqq", "n = 1\nsay n + 1");

		await Assert.That(ReqqWithInput("n = 41\n\n", "--trace", "?results", script)).IsEqualTo(new Run(0, "42\n",
			"     1 *-* n = 1\n       >>>   1\n"
			+ "       +++ Interactive trace: Enter runs on; a line of Reqq runs here; 'trace off' ends the trace. +++\n"
			+ "     2 *-* say n + 1\n       >>>   42\n"));

		var refused = Reqq("--trace", "?r", script);
		await Assert.That(refused.Code).IsNotEqualTo(0);
		await Assert.That(refused.Output).IsEqualTo("");

		var pull = folder.Write("pull.reqq", "x = 1\nparse pull line\nsay line");
		await Assert.That(ReqqWithInput("first\n", "--trace", "?off", pull)).IsEqualTo(new Run(0, "first\n", ""));
	}

	/// <summary>
	/// <c>-</c> reads the script from standard input, and its diagnostics name it <c>&lt;stdin&gt;</c>,
	/// as compilers do.
	/// </summary>
	/// <remarks>
	/// <para>
	/// One script that runs (its output checked) and one with an error (its place checked), so both
	/// the reading and the name are covered. <c>say 1 + 2</c> writes 3, which a script echoed back
	/// unrun would not.
	/// </para>
	/// <para>
	/// The third is read as UTF-8, as a file is, whatever code page the console has: the text
	/// <c>"é€😀"</c> is 4 UTF-16 characters (the emoji is a surrogate pair), and the same 9 UTF-8
	/// bytes read as a one-byte code page are 9 characters. Its output is ASCII, so the answer does not
	/// depend on how the test decodes standard output.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_dash_reads_the_script_from_standard_input()
	{
		await Assert.That(ReqqWithInput("say 1 + 2", "-")).IsEqualTo(new Run(0, "3\n", ""));
		await Assert.That(ReqqWithInput("say \"é€😀\".Length", "-")).IsEqualTo(new Run(0, "4\n", ""));

		var run = ReqqWithInput("say nope", "-");
		await Assert.That(run.Code).IsEqualTo(1);
		await Assert.That(run.Error).StartsWith("<stdin>(1,5): error RQ0100: ");
	}

	/// <summary>
	/// Everything after the script is the script's, for <c>parse arg</c> (language design §7 and
	/// §12): words that look like the command's own options and <c>--</c> are passed on as they are,
	/// not read as options, and each word stays one argument.
	/// </summary>
	/// <remarks>
	/// The script prints its arguments both ways: <c>parse arg all</c> joins them with blanks, and
	/// <c>parse arg a, b, c, d</c> takes one per template, bracketed so that an argument holding a
	/// blank (<c>"x y"</c>, one word of the command line) shows it stayed whole and a missing fifth
	/// would show as <c>[]</c>. <c>--tier fast</c> after the script would be an error if the command
	/// read it (there is no tier <c>fast</c>), so its reaching the script shows the command stopped
	/// reading options at the script. The same holds after <c>-</c>, with the script on standard input.
	/// </remarks>
	[Test]
	public async Task The_words_after_the_script_are_its_arguments()
	{
		const string text = """
			parse arg all
			say all
			parse arg a, b, c, d
			say "[" || a || "][" || b || "][" || c || "][" || d || "]"
			""";
		using var folder = new ScriptFolder();
		var script = folder.Write("args.reqq", text);
		const string expected = "--tier fast x y --\n[--tier][fast][x y][--]\n";

		await Assert.That(Reqq(script, "--tier", "fast", "x y", "--")).IsEqualTo(new Run(0, expected, ""));
		await Assert.That(ReqqWithInput(text, "-", "--tier", "fast", "x y", "--")).IsEqualTo(new Run(0, expected, ""));
	}

	/// <summary>
	/// With <c>--address shell</c>, <c>address shell</c> runs a program directly and gives its exit code (language design
	/// §12, issue #23): each word of the command is one argument, a hole's value is part of one word whatever it holds,
	/// and the program's output comes out in order with the script's own.
	/// </summary>
	/// <remarks>
	/// The program is the built <c>reqq</c> itself, so the test runs the same on every system: first on a child script
	/// that prints its first three arguments bracketed and ends with <c>exit 3</c>, then with <c>--frob</c>, which it
	/// refuses with exit code 1 and a line on standard error. The arguments show the splitting:
	/// <list type="bullet">
	/// <item>the hole <c>{v}</c>, <c>x y; --frob</c>, is one argument, blanks, <c>;</c> and option-like word and all,
	/// where a platform shell would have made three words of it and run a second command;</item>
	/// <item>the hole <c>{empty}</c>, an empty string, is an argument of its own, an empty one, so the third bracket is
	/// not the one after it;</item>
	/// <item><c>"two words"</c>, quoted in the command's text, is one argument without its quotes.</item>
	/// </list>
	/// <c>before</c> and the exit codes printed after each command show the order. The script's arguments are the path
	/// of <c>reqq</c> and of the child script, which may hold blanks: holes, so they stay whole too.
	/// </remarks>
	[Test]
	public async Task Shell_runs_a_program_directly_and_gives_its_exit_code()
	{
		using var folder = new ScriptFolder();
		var child = folder.Write("child.reqq", """
			parse arg a, b, c
			say "[" || a || "][" || b || "][" || c || "]"
			exit 3
			""");
		var script = folder.Write("shell.reqq", """
			parse arg exe, child
			say "before"
			v = "x y; --frob"
			empty = ""
			code = address shell $"{exe} --sandbox {child} {v} {empty} \"two words\""
			say "code" code
			code = address shell $"{exe} --frob"
			say "code" code
			""");

		await Assert.That(Reqq("--address", "shell", script, Executable, child)).IsEqualTo(new Run(0,
			"before\n[x y; --frob][][two words]\ncode 3\ncode 1\n", "reqq: error RQ9005: no option '--frob'; 'reqq --help' lists them\n"));
	}

	/// <summary>
	/// A list in a command is an argument for each of its values, so <c>{args}</c> hands a script's own arguments on as they
	/// came, blanks and all, as bash's <c>"$@"</c> does; an empty list is no argument at all. With text or a quote around it, the
	/// command is an error (<see cref="ArgumentException"/>) and nothing runs, as which argument the text goes with is not known.
	/// </summary>
	/// <remarks>
	/// The program is <c>reqq</c> itself, on a child script that prints how many arguments it got and each in brackets. The
	/// script's own are its path, the child's, then <c>two words</c> and an empty one: were the list joined, the count would be
	/// off, and were it split at blanks, too. The numbers show that a value is written in the invariant culture, as one in a hole of its own is.
	/// </remarks>
	[Test]
	public async Task A_list_in_a_shell_command_is_an_argument_for_each_value()
	{
		using var folder = new ScriptFolder();
		var child = folder.Write("child.reqq", """
			line = args.Length
			do arg over args
				line = line || "[" || arg || "]"
			end
			say line
			""".Replace("line = args.Length", "line = $\"{args.Length}\""));
		var script = folder.Write("pass.reqq", """
			numbers = [1.5, 2]
			none = array of string(0)
			code = address shell $"{args}"
			code = address shell $"{args[0]} {args[1]} {args[2]} a {numbers} {none} b"
			try
				code = address shell $"{args[0]} {args[1]} x{args}"
			catch e as ArgumentException
				say "refused"
			end
			""");

		await Assert.That(Reqq("--address", "shell", script, Executable, "--sandbox", child, "two words", "")).IsEqualTo(new Run(0,
			"2[two words][]\n4[a][1.5][2][b]\nrefused\n", ""));
	}

	/// <summary>
	/// The compiler's warnings are written before the script runs, once, so a script that fails still shows them, above its
	/// error: here RQ0049, for the two strings that touch, and then the division by zero.
	/// </summary>
	/// <remarks>Only the starts of the two lines are compared: the messages' wording may change.</remarks>
	[Test]
	public async Task A_warning_is_written_before_the_script_runs()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("touch.reqq", "say \"a\"\"b\"\nx = 0\nsay 1 % x");
		foreach (var tier in Tiers)
		{
			var run = Reqq("--tier", tier, script);
			var lines = run.Error.TrimEnd('\n').Split('\n');
			await Assert.That((run.Code, run.Output, lines.Length)).IsEqualTo((1, "ab\n", 2)).Because(tier);
			await Assert.That(lines[0]).StartsWith($"{script}(1,7): warning RQ0049: ").Because(tier);
			await Assert.That(lines[1]).StartsWith($"{script}(3,1): error DivideByZeroException: ").Because(tier);
		}
	}

	/// <summary>
	/// An <c>exit 0</c> says that all went well, and an <c>async</c> call that failed with nobody awaiting it says otherwise: the
	/// exit code stays the script's, and a line on standard error, with the error's place, says what was lost.
	/// </summary>
	[Test]
	public async Task An_error_that_an_exit_drops_is_written_to_standard_error()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("save.reqq", "call save\nexit 0\nasync procedure save()\n\traise InvalidOperationException(\"disk full\")\nend");
		foreach (var tier in Tiers)
		{
			var run = Reqq("--tier", tier, script);
			await Assert.That((run.Code, run.Output)).IsEqualTo((0, "")).Because(tier);
			await Assert.That(run.Error).IsEqualTo($"{script}(4,2): warning: an async call that nobody awaited failed: InvalidOperationException: disk full\n").Because(tier);
		}
	}

	/// <summary>
	/// <c>script.folder</c> is the script's own folder, a full path, though the command was given a relative one and runs in
	/// another folder; the script's errors still name the path as it was typed. From standard input there is no file, so it is null.
	/// </summary>
	[Test]
	public async Task A_script_finds_its_own_folder()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("where.reqq", "say script.path\nsay script.folder");
		var full = Path.GetFullPath(script);
		var typed = Path.GetRelativePath(Environment.CurrentDirectory, full);
		await Assert.That(Reqq(typed)).IsEqualTo(new Run(0, $"{full}\n{Path.GetDirectoryName(full)}\n", ""));
		await Assert.That(ReqqWithInput("say script.folder is null", "-")).IsEqualTo(new Run(0, "True\n", ""));
	}

	/// <summary>
	/// <c>address capture</c> runs a program as <c>shell</c> does and gives its exit code and its output as text
	/// (language design §12, issue #28), under the names <c>code</c> and <c>output</c>, on both tiers.
	/// </summary>
	/// <remarks>
	/// The program is <c>reqq</c> itself, on a child script that writes 20,000 lines and then fails:
	/// <list type="bullet">
	/// <item>Some 200 KB is more than a pipe holds on any system (64 KB on Linux, less on Windows), so a command that
	/// waited for the program to end before it read would never end; the test's own time limit would stop it.</item>
	/// <item>The first line has <c>é€😀</c>, which only UTF-8 holds, as in <see cref="Redirected_output_is_UTF_8_without_a_BOM"/>.</item>
	/// <item>The last line is followed by an empty one: the output ends in two line breaks and loses one, so the text
	/// ends with one, whichever the system writes, where a shell's <c>$(…)</c> would have removed both.</item>
	/// <item>The error, a division by zero, is the child's exit code 1 and a line on standard error, which reaches this
	/// test's standard error and is not in <c>output</c>.</item>
	/// </list>
	/// Without <c>--address shell</c>, the script does not compile, and the last line names the option, as for <c>shell</c>.
	/// </remarks>
	[Test]
	public async Task Capture_gives_the_exit_code_and_the_output_as_text()
	{
		using var folder = new ScriptFolder();
		var child = folder.Write("child.reqq", """
			parse arg v
			say "é€😀"
			do i = 1 to 20000
				say "line" i
			end
			say v
			say ""
			n = 0
			say 1 / n
			""");
		var script = folder.Write("capture.reqq", """
			parse arg exe, child
			v = "last; one"
			(code, output) = address capture $"{exe} {child} {v}"
			lines = output.Split('\n')
			say code lines.Length lines[0].Trim() lines[20000].Trim() lines[20001].Trim() "[" || lines[20002] || "]"
			say (address capture $"{exe} {child} {v}").output.Length = output.Length
			""");

		foreach (var tier in Tiers)
		{
			var run = Reqq("--tier", tier, "--address", "shell", script, Executable, child);
			await Assert.That((run.Code, run.Output)).IsEqualTo((0, "1 20003 é€😀 line 20000 last; one []\nTrue\n")).Because(tier + run.Error);
			await Assert.That(run.Error).Contains("child.reqq(9,1): error DivideByZeroException: ").Because(tier);
		}

		var ungranted = Reqq(script, Executable, child);
		await Assert.That((ungranted.Code, ungranted.Output)).IsEqualTo((1, ""));
		await Assert.That(ungranted.Error).EndsWith("\nreqq: to let the script run programs, run it with --address shell\n");
	}

	/// <summary>
	/// <c>--dangerously-grant-all</c> runs a script that needs files and programs, with no option for either, and says on
	/// standard error that there is no sandbox, before the script's own first line there. The run after it, without the
	/// switch, does not compile: nothing was remembered.
	/// </summary>
	/// <remarks>
	/// The script needs one of each kind of grant: a type, a program to run, and a type in an assembly of its own, by a
	/// <c>use</c>. Who the warning says can do as much depends on whether the tests run elevated, so both are allowed for.
	/// With <c>--sandbox</c>, which is there to overrule footgun mode, it is an error, as one of the two is a mistake.
	/// </remarks>
	[Test]
	public async Task Granting_all_is_for_one_run_and_warns()
	{
		using var folder = new ScriptFolder();
		var child = folder.Write("child.reqq", "exit 4");
		var script = folder.Write("all.reqq", """
			use System.Xml.Linq.XElement
			parse arg exe, child
			warn "the script's"
			say File.Exists(child) XElement.Parse("<a/>") address shell $"{exe} --sandbox {child}"
			""");
		var who = Environment.IsPrivilegedProcess ? "an administrator" : "you";

		foreach (var tier in Tiers)
			await Assert.That(Reqq("--tier", tier, "--dangerously-grant-all", script, Executable, child)).IsEqualTo(
				new Run(0, "True <a /> 4\n", $"reqq: warning: no sandbox: the script can do anything {who} can (--dangerously-grant-all)\nthe script's\n")).Because(tier);

		await Assert.That(Reqq(script, Executable, child).Code).IsEqualTo(1);
		await Assert.That(Reqq("--dangerously-grant-all", "--sandbox", script)).IsEqualTo(
			new Run(1, "", "reqq: error RQ9005: '--dangerously-grant-all' and '--sandbox' ask for opposite things\n"));
	}

	/// <summary>
	/// <c>with input</c> is a program's standard input, for <c>shell</c> and <c>capture</c>, as UTF-8 and whole: far more than a
	/// pipe holds, both ways at once, so a handler that wrote it all before it read any output would wait for ever.
	/// </summary>
	/// <remarks>
	/// <list type="bullet">
	/// <item>The child is <c>reqq</c> with a script that gives each input line back, so the round trip is this program's own on
	/// every platform. 20,000 lines with an accent are about 250,000 bytes; the last is looked at, and how many came.</item>
	/// <item>A child that ends without reading its input is no failure: its exit code, 7, is the command's value.</item>
	/// <item>A command without an input still shares the command's own standard input, which the test pipes in: the child
	/// reads its line.</item>
	/// </list>
	/// </remarks>
	[Test]
	public async Task An_input_is_the_programs_standard_input()
	{
		using var folder = new ScriptFolder();
		var back = folder.Write("back.reqq", "do forever\n\tparse pull line\n\tif line is null then exit 0\n\tsay line\nend");
		var deaf = folder.Write("deaf.reqq", "exit 7");
		var script = folder.Write("feed.reqq", """
			parse arg exe, back, deaf
			lines = List of string()
			do i = 1 to 20000
				lines.Add($"café {i}")
			end
			(code, output) = address capture $"{exe} --sandbox {back}" with input lines
			got = output.Split('\n')
			say code got.Length got[19999].Trim()
			say address shell $"{exe} --sandbox {back}" with input "to the output"
			say address shell $"{exe} --sandbox {deaf}" with input lines
			say address shell $"{exe} --sandbox {back}"
			""");

		foreach (var tier in Tiers)
		{
			var run = ReqqWithInput("the test's own\n", "--tier", tier, "--address", "shell", script, Executable, back, deaf);
			await Assert.That((run.Code, run.Output, run.Error)).IsEqualTo((0, "0 20000 café 20000\nto the output\n0\n7\nthe test's own\n0\n", "")).Because(tier);
		}
	}

	/// <summary>
	/// Output that is not valid UTF-8 is read in the console's code page (language design §12, issue #28), as many
	/// Windows programs write in it; the bytes are never lost to an exception.
	/// </summary>
	/// <remarks>
	/// The child writes the bytes 0x82 and a line break. 0x82 alone is not UTF-8, where it may only follow a lead byte,
	/// and is a character in every Windows console code page but 65001 (<c>é</c> in 437 and 850), so on Windows it must
	/// not be U+FFFD, 65533, the mark of a byte that could not be read. Which character it is depends on the machine, so
	/// the test does not say. Elsewhere, and on a Windows whose code page is UTF-8, the console's encoding is UTF-8 too,
	/// and U+FFFD is right. Either way it is one character, with the line break gone.
	/// </remarks>
	[Test]
	public async Task Capture_reads_output_that_is_not_UTF_8_in_the_consoles_code_page()
	{
		using var folder = new ScriptFolder();
		var child = folder.Write("bytes.reqq", """
			stream = Console.OpenStandardOutput()
			stream.WriteByte(0x82)
			stream.WriteByte(10)
			""");
		var script = folder.Write("capture.reqq", """
			parse arg exe, child
			(code, output) = address capture $"{exe} --sandbox --allow System.IO.Stream --allow \"System.Console, System.Console\" {child}"
			say code output.Length (int(output[0]) = 65533)
			""");
		var unread = !OperatingSystem.IsWindows() || System.Globalization.CultureInfo.InstalledUICulture.TextInfo.OEMCodePage == 65001;

		await Assert.That(Reqq("--address", "shell", script, Executable, child)).IsEqualTo(new Run(0, $"0 1 {unread}\n", ""));
	}

	/// <summary>
	/// Cancelling a run that waits in <c>address capture</c> ends the wait and the program it started (language design
	/// §8 and §12): Ctrl+C must not leave the program running, though its output is still being read.
	/// </summary>
	/// <remarks>
	/// Ctrl+C cannot be sent to one process alone on Windows, so this test is the exception to the rule of this class: it
	/// loads the built command and calls the handler behind <c>address capture</c>, found by reflection as
	/// the tests have no reference to it, with a token of its own, which is what the command's Ctrl+C cancels. The child writes its process ID to
	/// a file, under another name first so that the test never reads half of it, and loops for ever; the test waits for the file, so the program surely runs when the token is cancelled,
	/// then for the handler's <see cref="OperationCanceledException"/>, then for the process to be gone. The time limits
	/// only stop a test that would hang: nothing depends on how long a step takes.
	/// </remarks>
	[Test]
	public async Task Cancelling_a_capture_ends_the_program()
	{
		using var folder = new ScriptFolder();
		var started = Path.Combine(folder.Path, "started");
		var child = folder.Write("loop.reqq", """
			parse arg file
			File.WriteAllText(file || ".new", $"{Environment.ProcessId}")
			File.Move(file || ".new", file)
			do forever
				nop
			end
			""");
		var capture = System.Reflection.Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(Executable)!, "Reqq.Program.dll")).GetType("Reqq.Programs.ShellEnvironment")!
			.GetMethod("Capture")!;
		using var cancel = new CancellationTokenSource();
		FormattableString command = $"{Executable} --allow System.IO.File --allow System.Environment {child} {started}";
		// More than a pipe holds, which the child never reads: the write still waiting for it must not keep the command from ending.
		var task = (Task)capture.Invoke(null, [command, new string('x', 1_000_000), cancel.Token])!;

		using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
		try
		{
			string? id = null;
			while (id is null && !task.IsCompleted)
			{
				await Task.Delay(20, limit.Token);
				try
				{
					id = File.ReadAllText(started);
				}
				catch (IOException)
				{
					// Not there yet, or there but still being renamed, when Windows lets nobody else open it.
				}
			}

			await Assert.That(task.IsCompleted).IsFalse();
			using var process = Process.GetProcessById(int.Parse(id!));

			cancel.Cancel();
			await Assert.That(async () => await task.WaitAsync(limit.Token)).Throws<OperationCanceledException>();
			await Assert.That(task.IsCanceled).IsTrue();
			await process.WaitForExitAsync(limit.Token);
		}
		finally
		{
			// A test that failed before it cancelled must not leave its child looping, nor its folder in use: deleting
			// that would throw over the failure and hide it.
			cancel.Cancel();
			await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10)));
		}
	}

	/// <summary>
	/// When a program's output cannot be kept, <c>address capture</c> fails and ends the program, instead of waiting for
	/// ever for one that itself waits for somebody to read its output (language design §12, issue #28).
	/// </summary>
	/// <remarks>
	/// For a script this happens when the output outgrows memory, some 2 GB, too much for a test. So the test calls the
	/// method behind the handler, as <see cref="Cancelling_a_capture_ends_the_program"/> does, with a stream of its own that
	/// holds 100,000 bytes and throws <see cref="NotSupportedException"/> for more, as a <see cref="MemoryStream"/> over an
	/// array does. The child writes lines without end, so it never ends by itself: were it left running with nobody
	/// reading, the wait would be stopped by the time limit, a <see cref="TimeoutException"/>, and not by the stream's
	/// exception. That the child is ended shows in its folder, which Windows would not delete while it ran.
	/// </remarks>
	[Test]
	public async Task A_capture_whose_output_cannot_be_kept_fails_and_ends_the_program()
	{
		using var folder = new ScriptFolder();
		var child = folder.Write("endless.reqq", """
			do forever
				say "a line, and another, and another"
			end
			""");
		var run = System.Reflection.Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(Executable)!, "Reqq.Program.dll")).GetType("Reqq.Programs.ShellEnvironment")!
			.GetMethod("Run", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static, [typeof(FormattableString), typeof(string), typeof(Stream), typeof(CancellationToken)])!;
		using var cancel = new CancellationTokenSource();
		using var small = new MemoryStream(new byte[100_000]);
		FormattableString command = $"{Executable} {child}";
		var task = (Task)run.Invoke(null, [command, null, small, cancel.Token])!;
		try
		{
			await Assert.That(async () => await task.WaitAsync(TimeSpan.FromSeconds(60))).Throws<NotSupportedException>();
		}
		finally
		{
			cancel.Cancel();
			await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10)));
		}
	}

	/// <summary>
	/// <c>shell</c> is there only when asked for: without <c>--address shell</c>, a script that uses it does not
	/// compile (RQ0175), and the last line says the option that grants it, as for a type <c>--allow</c> would grant.
	/// A program that cannot be started fails the command with .NET's exception, at the command's place, exit code 1.
	/// </summary>
	/// <remarks>
	/// The program's name, <c>reqq-no-such-program</c>, is one no system has. Its exception is a
	/// <c>Win32Exception</c> on every system, as <see cref="Process.Start(ProcessStartInfo)"/> throws it; the
	/// message is the system's, so only the start of the line is checked.
	/// </remarks>
	[Test]
	public async Task Shell_is_granted_only_with_the_option_and_a_missing_program_fails()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("shell.reqq", "address shell \"reqq-no-such-program\"");

		var ungranted = Reqq(script);
		await Assert.That((ungranted.Code, ungranted.Output)).IsEqualTo((1, ""));
		await Assert.That(ungranted.Error).StartsWith($"{script}(1,9): error RQ0175: ");
		await Assert.That(ungranted.Error).EndsWith("\nreqq: to let the script run programs, run it with --address shell\n");

		var missing = Reqq("--address", "shell", script);
		await Assert.That((missing.Code, missing.Output)).IsEqualTo((1, ""));
		await Assert.That(missing.Error).StartsWith($"{script}(1,1): error Win32Exception: ");
	}

	/// <summary>
	/// A program named without a folder is looked for in the folders of <c>PATH</c> alone (language design §12, #23):
	/// not in the command's own folder or the current one, where a cloned repository's own <c>git</c> could be found
	/// before the system's. On Windows a batch file is refused, since cmd.exe would read its arguments as commands.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The program is <c>reqq</c> itself, by its bare name, with <c>PATH</c> set to a folder that holds no program: the
	/// running <c>reqq</c>'s own folder holds it, where <c>Process.Start</c>'s own search would have found it (Windows'
	/// <c>CreateProcess</c> looks in the program's folder first, .NET on Unix too). Found on <c>PATH</c> alone, it is
	/// not there, so the command fails with the <c>Win32Exception</c> that names <c>PATH</c>, and the script's next
	/// line does not run. Then the same name with <c>PATH</c> holding its folder runs it, so the first run failed for
	/// the lookup, not for the name.
	/// </para>
	/// <para>
	/// The batch file part runs on Windows only, where cmd.exe runs one: elsewhere a <c>.bat</c> is a file like
	/// another. It is given by its path, which is looked for nowhere, so only the refusal can stop it.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Shell_finds_a_bare_name_on_PATH_alone_and_refuses_a_batch_file()
	{
		using var folder = new ScriptFolder();
		var name = Path.GetFileNameWithoutExtension(Executable);
		var script = folder.Write("shell.reqq", $"""
			code = address shell "{name} --version"
			say "code" code
			""");
		var home = Path.GetDirectoryName(Executable)!;

		var nowhere = ReqqWithPath(folder.Path, "--address", "shell", script);
		await Assert.That((nowhere.Code, nowhere.Output)).IsEqualTo((1, ""));
		await Assert.That(nowhere.Error).Contains($"error Win32Exception: There is no program '{name}' in the folders of PATH.");

		var found = ReqqWithPath(home, "--address", "shell", script);
		await Assert.That((found.Code, found.Error)).IsEqualTo((0, ""));
		await Assert.That(found.Output).EndsWith("code 0\n");

		if (!OperatingSystem.IsWindows())
			return;
		var batch = folder.Write("run.bat", "@echo ran");
		var batchScript = folder.Write("batch.reqq", """
			parse arg batch
			address shell $"{batch}"
			""");
		var refused = Reqq("--address", "shell", batchScript, batch);
		await Assert.That((refused.Code, refused.Output)).IsEqualTo((1, ""));
		await Assert.That(refused.Error).Contains("error ArgumentException: ");
	}

	/// <summary>
	/// A command line the command cannot use is exit code 1 with one line on standard error saying
	/// why, and the script does not run.
	/// </summary>
	/// <remarks>
	/// Each line has its ID, as a compiler's command-line errors do: RQ9005 for an option written wrong, and the
	/// REPL's RQ9002 and RQ9003 for what <c>#allow</c> and <c>#load</c> refuse for the same reasons (issue #21).
	/// The cases: an unknown option, an unknown tier, an unknown trace setting, an address environment the command has not, a name <c>--allow</c> finds as neither a type
	/// nor a namespace (the namespace is looked for once the engine is made, still before the run), a
	/// name whose assembly part cannot be read (a version that is not one: <see cref="Type.GetType(string, bool)"/>
	/// throws for it even when told not to), an array and a constructed generic type (which the engine
	/// only grants by element type and definition, and would refuse with an exception), an
	/// option missing its value (alone: after the script it would be a script argument; <c>--tier</c> and
	/// <c>--address</c>), and a file
	/// that does not exist. The others name a real script that would say "ran", so standard output
	/// shows if any of them ran it anyway. The messages are the
	/// command's own, so each is checked by its start.
	/// </remarks>
	[Test]
	[Arguments("reqq: error RQ9005: no option '--frob'", new[] { "--frob", "{script}" })]
	[Arguments("reqq: error RQ9005: no tier 'fast'", new[] { "--tier", "fast", "{script}" })]
	[Arguments("reqq: error RQ9005: no trace setting 'loud'", new[] { "--trace", "loud", "{script}" })]
	[Arguments("reqq: error RQ9002: no type or namespace 'No.Such.Type'", new[] { "--allow", "No.Such.Type", "{script}" })]
	[Arguments("reqq: error RQ9002: no type or namespace 'System.String, Foo, Version=x': ", new[] { "--allow", "System.String, Foo, Version=x", "{script}" })]
	[Arguments("reqq: error RQ9002: no type or namespace ',Foo'", new[] { "--allow", ",Foo", "{script}" })]
	[Arguments("reqq: error RQ9002: 'System.Int32[]' cannot be granted", new[] { "--allow", "System.Int32[]", "{script}" })]
	[Arguments("reqq: error RQ9002: 'System.Collections.Generic.List`1[System.Int32]' cannot be granted", new[] { "--allow", "System.Collections.Generic.List`1[System.Int32]", "{script}" })]
	[Arguments("reqq: error RQ9005: '--tier' needs a value", new[] { "--tier" })]
	[Arguments("reqq: error RQ9005: no footgun mode 'maybe'", new[] { "--footgun-mode", "maybe" })]
	[Arguments("reqq: error RQ9005: '--footgun-mode' needs a value", new[] { "--footgun-mode" })]
	[Arguments("reqq: error RQ9005: no address environment 'frob'", new[] { "--address", "frob", "{script}" })]
	[Arguments("reqq: error RQ9005: '--address' needs a value", new[] { "--address" })]
	[Arguments("reqq: error RQ9003: cannot read '", new[] { "{missing}" })]
	public async Task A_command_line_it_cannot_use_is_exit_code_1_and_runs_nothing(string error, string[] args)
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("ran.reqq", "say \"ran\"");
		var missing = Path.Combine(folder.Path, "missing.reqq");
		var run = Reqq([.. args.Select(arg => arg.Replace("{script}", script).Replace("{missing}", missing))]);

		await Assert.That((run.Code, run.Output)).IsEqualTo((1, ""));
		await Assert.That(run.Error).StartsWith(error);
	}

	/// <summary>
	/// With no script and its input piped in, the command runs the input as a script, as <c>-</c> does
	/// (<c>say 6 * 7</c> writes 42, exit code 0); <c>--help</c> prints the usage on standard output with
	/// exit code 0.
	/// </summary>
	/// <remarks>
	/// With no script at a console the command starts the REPL (language design §13), which a test that
	/// pipes the input cannot reach: these tests always pipe it. Piped input is a script, not entries,
	/// so <c>reqq &lt; s.reqq</c> runs <c>s.reqq</c> as <c>reqq s.reqq</c> does. The usage is checked by its
	/// first line, not its whole text, which will grow with the options.
	/// </remarks>
	[Test]
	public async Task No_script_runs_piped_input_and_help_prints_usage()
	{
		var piped = ReqqWithInput("say 6 * 7\n");
		await Assert.That((piped.Code, piped.Output, piped.Error)).IsEqualTo((0, "42\n", ""));

		var help = Reqq("--help");
		await Assert.That((help.Code, help.Error)).IsEqualTo((0, ""));
		await Assert.That(help.Output).StartsWith("Usage: reqq [options] [<script> [arguments]]\n");
	}

	/// <summary>
	/// Output that is redirected is UTF-8 without a BOM, on standard output and standard error alike (language design
	/// §12, issue #22): a character outside the console's code page arrives whole, not as <c>?</c>.
	/// </summary>
	/// <remarks>
	/// Both streams are redirected, as a pipe or a file is, and their bytes are read as strict UTF-8 (see
	/// <see cref="ReqqWithInput"/>), so a BOM would show as U+FEFF and fail the comparison. The text, <c>é€😀</c>, is a
	/// Latin-1 letter, a character Windows-1252 has and Latin-1 does not, and one outside the Basic Multilingual Plane
	/// (a surrogate pair in .NET): no Windows code page but UTF-8 has all three, so in a console's code page at least one
	/// becomes <c>?</c>, and what the code page keeps is not UTF-8 either (<c>é</c> is one byte in 437 and 1252), which the
	/// strict read refuses. <c>--trace all</c> puts the same text on standard error, in the
	/// clause's trace line, so one run checks both streams.
	/// </remarks>
	[Test]
	public async Task Redirected_output_is_UTF_8_without_a_BOM()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("utf8.reqq", "say \"é€😀\"");

		await Assert.That(Reqq("--trace", "all", script)).IsEqualTo(new Run(0, "é€😀\n", "     1 *-* say \"é€😀\"\n"));
	}

	/// <summary>
	/// A type or a namespace in a .NET library that nothing has loaded yet is one the script may be granted, not an unknown
	/// name (.NET interop §1): the error says so, and what it suggests works. A name nothing has stays unknown.
	/// </summary>
	/// <remarks>
	/// Here, in processes of their own, because a type stays loaded in the process that asked for it once: in the conformance
	/// suite another test may have loaded these before. <c>HttpClient</c> is made and never used, so nothing goes to the network;
	/// its time limit is 100 seconds, .NET's own default. The option is taken from the output, without the quotes a shell
	/// would remove. <c>HttpKlient</c> is one letter off, and in no library.
	/// </remarks>
	[Test]
	[Arguments("client = HttpClient()", "RQ0133", "System.Net.Http.HttpClient, System.Net.Http")]
	[Arguments("client = System.Net.Http.HttpClient()", "RQ0133", "System.Net.Http.HttpClient, System.Net.Http")]
	[Arguments("use System.Net.Http.HttpClient\nclient = HttpClient()", "RQ0177", "System.Net.Http.HttpClient, System.Net.Http")]
	[Arguments("use System.Net.Http\nclient = HttpClient()", "RQ0177", "System.Net.Http, System.Net.Http")]
	public async Task A_type_in_a_library_not_loaded_yet_can_be_granted(string source, string id, string name)
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("page.reqq", source + "\nsay client.Timeout.TotalSeconds");
		var refused = Reqq(script);
		await Assert.That(refused.Code).IsEqualTo(1);
		await Assert.That(refused.Error).Contains($"error {id}: ");
		await Assert.That(refused.Error).EndsWith($"reqq: to grant what the script needs, run it with --allow \"{name}\"\n");
		await Assert.That(Reqq("--allow", name, script)).IsEqualTo(new Run(0, "100\n", ""));

		var misspelled = Reqq(folder.Write("wrong.reqq", "client = HttpKlient()"));
		await Assert.That(misspelled.Error).Contains("error RQ0110: ");
		await Assert.That(misspelled.Error).DoesNotContain("--allow");
	}

	/// <summary>
	/// Without a console, a script that needs a grant fails at once, its last line the option that grants it, with
	/// <c>--no-ask</c> and without: the question is for a console only, and would wait here for an answer nobody gives.
	/// </summary>
	/// <remarks>
	/// The input is an answer the question would take, so a command that asked would run the script and exit with 0. The
	/// script's path is a new one, so nothing can be remembered for it.
	/// </remarks>
	[Test]
	public async Task Without_a_console_it_does_not_ask_for_a_grant()
	{
		using var folder = new ScriptFolder();
		var script = folder.Write("needs.reqq", "use System.IO.File\nsay \"ran\"");
		foreach (string[] options in new[] { [], new[] { "--no-ask" } })
		{
			var run = ReqqWithInput("once\n", [.. options, script]);
			await Assert.That(run.Code).IsEqualTo(1);
			await Assert.That(run.Output).IsEqualTo("");
			await Assert.That(run.Error).EndsWith("reqq: to grant what the script needs, run it with --allow System.IO.File\n");
			await Assert.That(run.Error).DoesNotContain("Allow it?");
		}
	}

	/// <summary>
	/// <c>--pause</c>, which a double-clicked script is run with, does not wait where the console is not the script's own or
	/// is redirected: a script run by its name in a terminal goes through the same registered command.
	/// </summary>
	/// <remarks>
	/// A wait would show as a hint on standard error, or hang the test. That it does wait in a window of its own is for a
	/// check by hand.
	/// </remarks>
	[Test]
	public async Task Pause_does_not_wait_without_a_window_of_its_own()
	{
		await Assert.That(ReqqWithInput("say 6 * 7\nexit 3", "--pause", "-")).IsEqualTo(new Run(3, "42\n", ""));
	}

	/// <summary>
	/// <c>--forget</c> takes a script that is not there, as one deleted since may still have its grants, says it had none,
	/// and runs nothing; without a script it is an option written wrong (RQ9005). An elevated run says that it looked among
	/// the answers of elevated runs.
	/// </summary>
	/// <remarks>Which of the two a test run sees depends on how it was started, and the command inherits it. Nothing is written.</remarks>
	[Test]
	public async Task Forget_needs_a_path_but_no_file()
	{
		using var folder = new ScriptFolder();
		var gone = System.IO.Path.Combine(folder.Path, "gone.reqq");

		await Assert.That(Reqq("--forget", gone)).IsEqualTo(
			new Run(0, $"Nothing was always allowed to {gone}{(Environment.IsPrivilegedProcess ? " in elevated runs" : "")}.\n", ""));
		await Assert.That(Reqq("--forget")).IsEqualTo(new Run(1, "", "reqq: error RQ9005: '--forget' needs a value\n"));
	}

	/// <summary>
	/// How a run of the command ended: its exit code, and its standard output and error with LF line ends, read as strict
	/// UTF-8, so a BOM shows as U+FEFF at the start and a byte that is not UTF-8 fails the test.
	/// </summary>
	/// <summary>
	/// <c>--language-server</c> serves an editor on standard input and output, with nothing else on either: the whole output is
	/// the two messages, framed. The input ends without an <c>exit</c>, for which the code is 1, so that the script is checked first: a server told
	/// to end checks nothing more. Its one error is the misspelt name. It sends a command to <c>shell</c>, which the server counts as allowed, as a
	/// script has no way to ask for it; a <c>use</c> of a type outside the safe core is no error either, nor one of a namespace of which
	/// only some assemblies are loaded: <c>FileVersionInfo</c> is in one of its own, which a new process has not loaded. What the server says about scripts is
	/// <c>Reqq.LanguageServer.Tests</c>' to test; this is that the command starts it, as it should.
	/// </summary>
	[Test]
	public async Task The_language_server_speaks_on_standard_input_and_output()
	{
		string[] messages =
		[
			"""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{}}}""",
			"""{"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"untitled:a","version":1,"text":"use System.IO.File, System.Diagnostics\nsay FileVersionInfo.GetVersionInfo(\"x\")\naddress shell \"whoami\"\nsay File.Exists(\"x\") totl"}}}""",
		];
		var run = ReqqWithInput(string.Concat(messages.Select(m => $"Content-Length: {m.Length}\r\n\r\n{m}")), "--language-server");
		await Assert.That(run.Error).IsEqualTo("");
		await Assert.That(run.Code).IsEqualTo(1);
		await Assert.That(run.Output).StartsWith("Content-Length: ");
		await Assert.That(run.Output).Contains("\"name\":\"reqq\"");
		await Assert.That(Regex.Matches(run.Output, "\"code\":\"(RQ\\d+)\"").Select(m => m.Groups[1].Value)).IsEquivalentTo(["RQ0100"]);
		await Assert.That(Regex.Count(run.Output, "Content-Length: ")).IsEqualTo(2);
	}

	/// <summary>
	/// The REPL works in a terminal that says it has no size, as one does that a build or a container made: it reads plain lines there, as from a
	/// pipe, since the editor has nowhere to draw. It ended with an exception of the editor's, before the first entry.
	/// </summary>
	/// <remarks>
	/// <c>script</c>, which every Linux has, makes such a terminal when its own input is none. The terminal repeats what is typed, so the entry's
	/// text is in the output whatever happens, and the test looks for its result, 42, which isn't in it. On Linux only: a console window on
	/// Windows always has a size, and macOS has another <c>script</c>.
	/// </remarks>
	[Test]
	public async Task The_REPL_reads_plain_lines_in_a_terminal_without_a_size()
	{
		if (!OperatingSystem.IsLinux())
			return;

		var start = new ProcessStartInfo("script", ["-qec", $"stty rows 0 cols 0; '{Executable}' --sandbox", "/dev/null"]) { RedirectStandardInput = true, RedirectStandardOutput = true };
		using var process = Process.Start(start)!;
		process.StandardInput.Write("say 6 * 7\nexit 5\n");
		process.StandardInput.Close();
		var output = process.StandardOutput.ReadToEndAsync();
		if (!process.WaitForExit(TimeSpan.FromMinutes(1)))
		{
			process.Kill(entireProcessTree: true);
			throw new TimeoutException("The REPL did not end within a minute.");
		}

		await Assert.That(await output).Contains("42");
		await Assert.That(process.ExitCode).IsEqualTo(5);
	}
	sealed record Run(int Code, string Output, string Error);

	static Run Reqq(params string[] args) => ReqqWithInput("", args);

	/// <summary>Runs the built <c>reqq</c> with <paramref name="args"/>, <paramref name="input"/> on its standard input.</summary>
	static Run ReqqWithInput(string input, params string[] args) => Launch(input, pathVariable: null, args);

	/// <summary>Runs the built <c>reqq</c> with <paramref name="args"/> and <paramref name="pathVariable"/> as its <c>PATH</c>.</summary>
	static Run ReqqWithPath(string pathVariable, params string[] args) => Launch("", pathVariable, args);

	/// <summary>
	/// Runs the built <c>reqq</c> with <paramref name="args"/>, <paramref name="input"/> on its standard input, and
	/// <paramref name="pathVariable"/> as its <c>PATH</c> when it is not null, the test's own otherwise. Or runs <paramref name="program"/>, in
	/// place of <c>reqq</c>: a DLL it built, with <c>dotnet</c>.
	/// </summary>
	static Run Launch(string input, string? pathVariable, string[] args, string? program = null)
	{
		var start = new ProcessStartInfo(program is null ? Executable : "dotnet")
		{
			RedirectStandardInput = true,
			StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			// A console of its own on Windows, in the system's code page: the test host's has been made UTF-8 (65001),
			// which the command would inherit, and output in the console's code page would then pass for UTF-8.
			CreateNoWindow = true,
		};
		// The machine these run on may have footgun mode on, which they must not depend on. A script here that runs reqq itself says so too.
		if (program is not null)
			start.ArgumentList.Add(program);
		else if (!args.Contains("--dangerously-grant-all") && !args.Contains("--build"))
			start.ArgumentList.Add("--sandbox");
		foreach (var arg in args)
			start.ArgumentList.Add(arg);
		if (pathVariable is not null)
			start.Environment["PATH"] = pathVariable;

		using var process = Process.Start(start)!;
		// Bytes, not the process's text readers: those decode in the console's code page, and skip a BOM.
		var output = Bytes(process.StandardOutput.BaseStream);
		var error = Bytes(process.StandardError.BaseStream);
		try
		{
			process.StandardInput.Write(input);
			process.StandardInput.Close();
		}
		catch (IOException)
		{
			// The command ended without reading its input, as one that fails at once may: what it wrote says whether that was right.
		}

		if (!process.WaitForExit(TimeSpan.FromMinutes(1)))
		{
			process.Kill();
			throw new TimeoutException($"reqq {string.Join(' ', args)} did not end within a minute.");
		}

		return new(process.ExitCode, Text(output.Result), Text(error.Result));

		static async Task<byte[]> Bytes(Stream stream)
		{
			using var bytes = new MemoryStream();
			await stream.CopyToAsync(bytes);
			return bytes.ToArray();
		}

		// GetString keeps a BOM, as U+FEFF; a byte that is not UTF-8, as from a code page, throws instead of reading as U+FFFD.
		static string Text(byte[] bytes) =>
			new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes).ReplaceLineEndings("\n");
	}

	/// <summary>The built command: this project's output folder with Reqq.Cli in place of Reqq.Cli.Tests.</summary>
	static readonly string Executable = Path.Combine(
		AppContext.BaseDirectory.Replace($"{Path.DirectorySeparatorChar}Reqq.Cli.Tests{Path.DirectorySeparatorChar}", $"{Path.DirectorySeparatorChar}Reqq.Cli{Path.DirectorySeparatorChar}"),
		OperatingSystem.IsWindows() ? "reqq.exe" : "reqq");

	/// <summary>A temporary folder for a test's scripts, deleted with everything in it.</summary>
	sealed class ScriptFolder : IDisposable
	{
		/// <summary>The folder's path without links, as a program that runs in it is told it: on macOS, <c>/var</c> is a link to <c>/private/var</c>.</summary>
		public string Path { get; } = Directory.CreateTempSubdirectory("reqq-cli-").FullName is var path && path.StartsWith("/var/") && OperatingSystem.IsMacOS() ? "/private" + path : path;

		/// <summary>Writes <paramref name="text"/> to <paramref name="name"/> in the folder and returns its full path.</summary>
		public string Write(string name, string text)
		{
			var path = System.IO.Path.Combine(Path, name);
			File.WriteAllText(path, text);
			return path;
		}

		/// <summary>Deletes the folder: again for two seconds, as Windows may hold a file of a built program a moment longer than its process lives.</summary>
		public void Dispose()
		{
			for (var tries = 20; ; tries--)
				try
				{
					Directory.Delete(Path, recursive: true);
					return;
				}
				catch (Exception e) when (tries > 0 && e is IOException or UnauthorizedAccessException)
				{
					Thread.Sleep(100);
				}
		}
	}
}
