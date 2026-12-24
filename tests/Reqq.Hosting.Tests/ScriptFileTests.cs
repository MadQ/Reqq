namespace Reqq.Hosting.Tests;

/// <summary>
/// <c>script.path</c> and <c>script.folder</c> (language design §7, <i>Script arguments</i>). The conformance suite cannot
/// show them, as what they say depends on where the tests are: here each script is given a path of the test's own.
/// </summary>
/// <remarks>
/// No file is read: the paths are names under the system's temporary folder, which is a full path on every system.
/// </remarks>
public class ScriptFileTests
{
	/// <summary>The folder the scripts and modules of these tests say they are in; nothing is there.</summary>
	static readonly string Root = Path.Combine(Path.GetTempPath(), "reqq-script-file");

	/// <summary>What <paramref name="source"/> says when it is run as the script at <paramref name="path"/>, on <paramref name="tier"/>.</summary>
	static string Said(string source, string path, ExecutionTier tier, ModuleResolver? modules = null)
	{
		var output = new StringWriter { NewLine = "\n" };
		var result = new ReqqEngine { Output = output, Tier = tier, Modules = modules }.Run(source, path);
		return result.Ran ? output.ToString() : string.Join(" ", result.Diagnostics.Select(d => d.Id));
	}

	/// <summary>
	/// A script given a full path reads it, and its folder, wherever the words are: at the top, in a procedure, in a lambda
	/// and in the code of an <c>interpret</c>, which has no file of its own. All three tiers.
	/// </summary>
	[Test]
	[Arguments(ExecutionTier.Interpreter)]
	[Arguments(ExecutionTier.Compiled)]
	[Arguments(ExecutionTier.Tiered)]
	public async Task A_script_reads_its_own_path(ExecutionTier tier)
	{
		var path = Path.Combine(Root, "main.reqq");
		const string script = """
			say script.path
			call inside()
			[1].ToList().ForEach(lam n do
				say script.folder
			end)
			interpret "say script.path"
			procedure inside()
				say script.folder
			end
			""";
		await Assert.That(Said(script, path, tier)).IsEqualTo($"{path}\n{Root}\n{Root}\n{path}\n");
	}

	/// <summary>
	/// In a module they are the module's own file, so a module finds what lies beside it whoever requires it.
	/// </summary>
	/// <remarks>
	/// The resolver is a function that knows one module, in a folder <c>lib</c> of its own, and also answers for the script's
	/// path, which the script gives as <c>main.reqq</c> alone: the full path it answers is the one the script reads. That is
	/// how the <c>reqq</c> command, whose diagnostics show the path as it was typed, still gives a full one.
	/// </remarks>
	[Test]
	[Arguments(ExecutionTier.Interpreter)]
	[Arguments(ExecutionTier.Compiled)]
	public async Task A_module_reads_its_own_path_and_the_resolver_names_the_script(ExecutionTier tier)
	{
		var main = Path.Combine(Root, "main.reqq");
		var module = Path.Combine(Root, "lib", "m.reqq");
		ScriptModule? Resolve(string name, string requiredBy) => name switch
		{
			"m.reqq" => new ScriptModule(module, "procedure where() as string\n\treturn script.path\nend\n"),
			"main.reqq" => new ScriptModule(main, ""),
			_ => null,
		};

		await Assert.That(Said("requires \"m.reqq\"\nsay where()\nsay script.path", "main.reqq", tier, Resolve)).IsEqualTo($"{module}\n{main}\n");
		// With nothing required as well: the word 'script' alone makes the engine ask.
		await Assert.That(Said("say script.folder", "main.reqq", tier, Resolve)).IsEqualTo($"{Root}\n");
	}

	/// <summary>
	/// A procedure of a script loaded into a session, as the REPL's <c>#load</c> does, keeps its own file: a later entry, which
	/// binds it again with its own text, calls it at the prompt, and a second loaded script, in another folder, calls it too.
	/// </summary>
	/// <remarks>
	/// The entry itself has no file, so its own <c>script.path</c> is null, and so has a procedure typed at the prompt, even when a
	/// loaded script calls it.
	/// </remarks>
	[Test]
	public async Task A_loaded_procedure_keeps_its_own_file()
	{
		var output = new StringWriter { NewLine = "\n" };
		var session = new ReqqSession(new ReqqEngine { Output = output });
		session.RunScript("procedure config() as string\n\treturn script.folder\nend", Path.Combine(Root, "tools", "tools.reqq"));
		session.Run("procedure typed() as bool\n\treturn script.path is null\nend");
		session.Run("say config()");
		session.Run("say script.path is null");
		session.RunScript("say config()\nsay script.folder\nsay typed()", Path.Combine(Root, "other.reqq"));

		var tools = Path.Combine(Root, "tools");
		await Assert.That(output.ToString()).IsEqualTo($"{tools}\nTrue\n{tools}\n{Root}\nTrue\n");
	}

	/// <summary>
	/// A script with no path, or one that is no full path and that nothing makes full, has none: both are null, which reads as
	/// empty. The engine does not guess from the current folder, which may have nothing to do with the script, and which a
	/// host may not want to tell a script.
	/// </summary>
	[Test]
	[Arguments("")]
	[Arguments("rules/discount")]
	[Arguments("<stdin>")]
	public async Task Without_a_full_path_both_are_null(string path) =>
		await Assert.That(Said("say (script.path is null) (script.folder is null) \"[\" || script.folder || \"]\"", path, ExecutionTier.Interpreter)).IsEqualTo("True True []\n");

	/// <summary>
	/// A name of the script's own comes first, as for <c>args</c>: a variable called <c>script</c> is that variable, whose
	/// <c>path</c> a string does not have (RQ0129), and a procedure that does not <c>expose</c> it has no <c>script</c> at all
	/// (RQ0100), rather than quietly another one. <c>script</c> alone is no value (RQ0100), and its path cannot be assigned (RQ0137).
	/// </summary>
	[Test]
	[Arguments("script = \"abc\"\nsay script.path", "RQ0129")]
	[Arguments("script = \"abc\"\ncall p()\nprocedure p()\n\tsay script.path\nend", "RQ0100")]
	[Arguments("say script", "RQ0100")]
	[Arguments("script.path = \"x\"", "RQ0137")]
	public async Task A_name_of_the_scripts_own_comes_first(string source, string expected) =>
		await Assert.That(Said(source, Path.Combine(Root, "main.reqq"), ExecutionTier.Interpreter)).IsEqualTo(expected);
}
