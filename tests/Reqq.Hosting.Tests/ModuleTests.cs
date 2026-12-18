namespace Reqq.Hosting.Tests;

/// <summary>
/// Modules (language design §7, <i>Modules</i>, and §12): what the conformance suite cannot see of them, as it compares
/// diagnostics by ID and errors by line and column, and always runs with a resolver. Here: a host that loads no modules,
/// the file a module's problem is placed in, and a module edited between two runs of the same script.
/// </summary>
/// <remarks>
/// The resolver of these tests is a dictionary of module texts by name, each module placed at the path <c>lib/</c> and its
/// name: no file system, and a module can be changed between runs by changing the dictionary.
/// </remarks>
public class ModuleTests
{
	/// <summary>A resolver over <paramref name="modules"/>: a name it holds is the module at <c>lib/name</c>, any other none.</summary>
	static ModuleResolver Resolver(Dictionary<string, string> modules) =>
		(name, _) => modules.TryGetValue(name, out var text) ? new ScriptModule("lib/" + name, text) : null;

	/// <summary>
	/// A host that sets no resolver loads no modules: the script's <c>requires</c> is RQ0046 and the script does not run.
	/// </summary>
	/// <remarks>
	/// This is the sandbox's default, which the suite cannot show, as its runner always sets a resolver. The script would
	/// say "ran" if it ran; the output must stay empty.
	/// </remarks>
	[Test]
	public async Task Without_a_resolver_requires_is_an_error()
	{
		var output = new StringWriter();
		var result = new ReqqEngine { Output = output }.Run("""
			requires "text.reqq"
			say "ran"
			""", "main.reqq");

		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0046");
		await Assert.That(output.ToString()).IsEqualTo("");
	}

	/// <summary>
	/// A compile-time error in a module is placed in the module: its path, and the line and column in that file, counted
	/// from the module's first line, not the script's.
	/// </summary>
	/// <remarks>
	/// The module's second line declares <c>shout</c>, which the script declares too, three lines down; the clash is
	/// reported at the second declaration the binder meets, the module's (RQ0198), at its name: line 2, column 11 of
	/// <c>lib/text.reqq</c>. Placed by the script's text it would be past the script's end.
	/// </remarks>
	[Test]
	public async Task A_diagnostic_in_a_module_names_the_module()
	{
		var engine = new ReqqEngine
		{
			Output = TextWriter.Null,
			Modules = Resolver(new() { ["text.reqq"] = "-- text\nprocedure shout(s as string) as string\n\treturn s\nend shout\n" }),
		};
		var result = engine.Run("""
			requires "text.reqq"
			say shout("x")
			procedure shout(s as string) as string
				return s
			end shout
			""", "main.reqq");

		var diagnostic = result.Diagnostics.Single();
		await Assert.That(diagnostic.Id).IsEqualTo("RQ0198");
		await Assert.That((diagnostic.Path, diagnostic.Line, diagnostic.Column)).IsEqualTo(("lib/text.reqq", 2, 11));
	}

	/// <summary>
	/// A run-time error in a module's procedure is placed in the module, on the interpreter and on the IL tier alike: the
	/// IL tier keeps a file per statement, where it used to keep one for the whole script.
	/// </summary>
	/// <remarks>
	/// The module divides by its argument on its third line, whose statement starts at column 2, after a tab (a run-time
	/// error is placed at its statement); the script passes 0. The two tiers forced, as the conformance suite runs them, so each tier's places are seen on their own.
	/// </remarks>
	[Test]
	[Arguments(ExecutionTier.Interpreter)]
	[Arguments(ExecutionTier.Compiled)]
	public async Task A_run_time_error_in_a_module_names_the_module(ExecutionTier tier)
	{
		var engine = new ReqqEngine
		{
			Output = TextWriter.Null,
			Tier = tier,
			Modules = Resolver(new() { ["math.reqq"] = "-- math\nprocedure share(total as int, parts as int) as int\n\treturn total / parts\nend share\n" }),
		};

		var error = Assert.Throws<DivideByZeroException>(() => engine.Run("requires \"math.reqq\"\nsay share(1, 0)\n", "main.reqq"));
		var place = ScriptPlace.Of(error);
		await Assert.That(place).IsNotNull();
		await Assert.That((place!.Path, place.Line, place.Column)).IsEqualTo(("lib/math.reqq", 3, 2));
	}

	/// <summary>
	/// A script run again after one of its modules changed runs the module as it is now: the engine's cache of programs asks
	/// the resolver again, and compiles the script again when an answer changed.
	/// </summary>
	/// <remarks>
	/// The same engine runs the same script text twice, which without modules would reuse the cached program; between the
	/// runs the module's text changes from saying "one" to saying "two". A cache that keyed on the script alone would say
	/// "one" twice. A third run, with the module unchanged, still says "two".
	/// </remarks>
	[Test]
	public async Task An_edited_module_is_compiled_again()
	{
		var modules = new Dictionary<string, string> { ["say.reqq"] = "procedure word() as string\n\treturn \"one\"\nend word\n" };
		var output = new StringWriter { NewLine = "\n" };
		var engine = new ReqqEngine { Output = output, Modules = Resolver(modules) };
		const string script = "requires \"say.reqq\"\nsay word()\n";

		engine.Run(script, "main.reqq");
		modules["say.reqq"] = "procedure word() as string\n\treturn \"two\"\nend word\n";
		engine.Run(script, "main.reqq");
		engine.Run(script, "main.reqq");

		await Assert.That(output.ToString()).IsEqualTo("one\ntwo\ntwo\n");
	}

	/// <summary>
	/// A module that requires the script back loads nothing more, through the resolver the <c>reqq</c> command uses: the
	/// script and its modules are one program, in which each file is loaded once, and a cycle is no error (language design
	/// §7, <i>Modules</i>).
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script is run as <c>main.reqq</c>, relative to a new directory, as the command runs a path its user typed; the
	/// module finds it as <c>../main.reqq</c>, a different text for the same file, which <see cref="ModuleResolvers.Files"/>
	/// must give the script's own spelling for the parse to see it is already loaded. Loaded a second time, the script's
	/// <c>say</c> would be RQ0197 and its procedure RQ0198, declared in two files that are one.
	/// </para>
	/// <para>
	/// The module's procedure calls the script's, so the run also shows the two are one program: <c>hello</c> is the
	/// script's procedure's answer, through the module.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_module_that_requires_the_script_loads_nothing_more()
	{
		var directory = Directory.CreateTempSubdirectory("reqq-modules-");
		try
		{
			const string script = "requires \"lib/greet.reqq\"\n\nsay greet()\n\nprocedure word() as string\n\treturn \"hello\"\nend word\n";
			File.WriteAllText(Path.Combine(directory.FullName, "main.reqq"), script);
			Directory.CreateDirectory(Path.Combine(directory.FullName, "lib"));
			File.WriteAllText(Path.Combine(directory.FullName, "lib", "greet.reqq"),
				"requires \"../main.reqq\"\n\nprocedure greet() as string\n\treturn word()\nend greet\n");
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Modules = ModuleResolvers.Files(directory.FullName) };

			var result = engine.Run(script, "main.reqq");

			using var _ = Assert.Multiple();
			await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("");
			await Assert.That(output.ToString()).IsEqualTo("hello\n");
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}

	/// <summary>
	/// <see cref="ModuleResolvers.Files"/> sees a module file that changed, though it keeps the text of one that did not:
	/// a script run again from the engine's cache, which asks for every module again, runs the module as the file is now.
	/// </summary>
	/// <remarks>
	/// The resolver knows a file by its time and length; the new text is longer (<c>three</c> for <c>one</c>), so the edit
	/// is seen whatever the file system's clock. The third run, with the file as it was for the second, still says
	/// <c>three</c>: the kept text is the file's.
	/// </remarks>
	[Test]
	public async Task A_module_file_that_changed_is_read_again()
	{
		var directory = Directory.CreateTempSubdirectory("reqq-modules-");
		try
		{
			var module = Path.Combine(directory.FullName, "word.reqq");
			File.WriteAllText(module, "procedure word() as string\n\treturn \"one\"\nend word\n");
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Modules = ModuleResolvers.Files(directory.FullName) };
			const string script = "requires \"word.reqq\"\nsay word()\n";

			engine.Run(script, "main.reqq");
			File.WriteAllText(module, "procedure word() as string\n\treturn \"three\"\nend word\n");
			engine.Run(script, "main.reqq");
			engine.Run(script, "main.reqq");

			await Assert.That(output.ToString()).IsEqualTo("one\nthree\nthree\n");
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}
}
