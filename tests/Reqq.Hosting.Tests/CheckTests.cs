using System.Globalization;
using Reqq.Hosting;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ReqqEngine.Check"/>: compiling a script for an editor or a build, without running it (language design §13, <i>Editors</i>).
/// The conformance suite compares its diagnostics with a run's for every case; these are what it cannot see there.
/// </summary>
public class CheckTests
{
	/// <summary>
	/// Nothing of the script runs, and the engine is as it was: a <c>use</c> granted for a check is no grant for the run after it, which
	/// must be refused. If it were kept, an editor's check, or a build's, would open the sandbox for every script after it. The output shows
	/// that the <c>say</c> did not run, and <see cref="ReqqEngine.Warned"/> that a check does not call the host.
	/// </summary>
	[Test]
	public async Task A_check_runs_nothing_and_grants_nothing()
	{
		var output = new StringWriter();
		var warned = false;
		var engine = new ReqqEngine { Output = output, Warned = _ => warned = true };
		const string script = "use System.IO.File, System.IO.Compression\nsay File.Exists(\"x\")\nif not 1 > 2 then say 1";

		var check = engine.Check(script, grantUses: true);
		await Assert.That(check.Ran).IsFalse();
		await Assert.That(check.Diagnostics.Select(d => d.Severity)).DoesNotContain(ScriptSeverity.Error);
		await Assert.That(output.ToString()).IsEqualTo("");
		await Assert.That(warned).IsFalse();

		foreach (var after in (RunResult[])[engine.Run(script), engine.Check(script)])
		{
			await Assert.That(after.Ran).IsFalse();
			await Assert.That(after.MissingGrants).Contains(typeof(File));
			await Assert.That(after.MissingNamespaces).Contains("System.IO.Compression");
		}
	}

	/// <summary>
	/// What a host denied, no <c>use</c> gives, in a check either: the script would never run there, whatever its user granted. Both a
	/// type named itself and one that a <c>use</c> of its namespace would bring.
	/// </summary>
	[Test]
	[Arguments("use System.IO.File\nsay File.Exists(\"x\")")]
	[Arguments("use System.IO\nsay File.Exists(\"x\")")]
	public async Task A_denied_type_stays_denied(string script)
	{
		var engine = new ReqqEngine();
		engine.Deny(typeof(File));
		await Assert.That(engine.Check(script, grantUses: true).Diagnostics.Select(d => d.Severity)).Contains(ScriptSeverity.Error);
	}

	/// <summary>
	/// A diagnostic ends after its last character, in UTF-16 characters from 1: on its own line; after a character that is two in UTF-16 and
	/// four in UTF-8, where counting bytes would be off; and on a later line for a raw string that is no <c>int</c>.
	/// </summary>
	[Test]
	[Arguments("say totl", "1,5-1,9")]
	[Arguments("say \"🏴\" totl", "1,10-1,14")]
	[Arguments("n as int = \"\"\"\n\ta\n\t\"\"\"", "1,12-3,5")]
	public async Task A_diagnostic_has_an_end(string script, string expected)
	{
		var d = new ReqqEngine().Check(script).Diagnostics.Single();
		await Assert.That(string.Create(CultureInfo.InvariantCulture, $"{d.Line},{d.Column}-{d.EndLine},{d.EndColumn}")).IsEqualTo(expected);
	}

	/// <summary>
	/// An error at the end of one file ends there, not at the start of the next: a program is one text of all its modules, and
	/// an end looked up on its own could fall in the wrong one. The module ends in the name that is wrong, without a line break.
	/// </summary>
	[Test]
	public async Task An_error_at_the_end_of_a_module_ends_in_it()
	{
		var engine = new ReqqEngine { Modules = (name, _) => name == "main" ? null : new ScriptModule("m.reqq", "constant a = 1\nconstant b = totl") };
		var d = engine.Check("requires \"m.reqq\"\nsay b", "main").Diagnostics[0];
		await Assert.That(d.Path).IsEqualTo("m.reqq");
		await Assert.That((d.Line, d.Column, d.EndLine, d.EndColumn)).IsEqualTo((2, 14, 2, 18));
	}

	/// <summary>
	/// Nesting is checked on a script thread, as a run compiles, whatever the caller's stack: from a thread with 256 KB, a hundred
	/// brackets, which a run takes, are no error. On the caller's own stack the check could say RQ0034 where the run says nothing.
	/// </summary>
	[Test]
	public async Task A_check_has_a_runs_stack()
	{
		var script = $"say {new string('(', 100)}1{new string(')', 100)}";
		IReadOnlyList<ScriptDiagnostic>? found = null;
		var thread = new Thread(() => found = new ReqqEngine().Check(script).Diagnostics, 256 * 1024);
		thread.Start();
		thread.Join();
		await Assert.That(found!).IsEmpty();
	}

	/// <summary>
	/// What <see cref="ReqqEngine.Classify"/> tells apart that <see cref="ReqqSession.Classify"/> cannot, one group of lines each,
	/// with only the pieces that are no keyword, operator, number or string: a constant and a procedure, declared and used, and a
	/// procedure as a delegate; a type and a namespace left of a dot; a type called as a constructor and as a cast; a member and a method,
	/// also where the method's <c>of</c> makes the whole of it look like a type; an enum's value, assigned and after <c>is</c>; a variable
	/// named like its own type, which is the type before a static member and the variable before another; a name in a lambda that is
	/// bound for several overloads; a type before its dot is typed, which is an error and still a type; and a name that is nothing, as an
	/// argument, where it could have been an enum's value until the call was settled; and a type that is a later part of a pattern,
	/// where the parser reads a value. In a <c>use</c>, a namespace, a type, and a type nested in another. A type
	/// nested in a generic one is found as a whole, not part by part, so its parts are looked at on their own: with its type arguments,
	/// without them, which is an error, and where there is no such type.
	/// </summary>
	[Test]
	[Arguments("constant top = 1\nsay top", "Constant:top Constant:top")]
	[Arguments("say twice(1)\nprocedure twice(n)\n\treturn n\nend", "Procedure:twice Procedure:twice Name:n Name:n")]
	[Arguments("f as Func of (int, int) = twice\nprocedure twice(n as int)\n\treturn n\nend", "Name:f Type:Func Type:int Type:int Procedure:twice Procedure:twice Name:n Type:int Name:n")]
	[Arguments("say Math.Max(1, 2) System.Math.PI", "Type:Math Method:Max Namespace:System Type:Math Member:PI")]
	[Arguments("use System.Text.StringBuilder\nb = StringBuilder(\"x\")\nsay b.Append(\"y\").Length double(3)", "Namespace:System Namespace:Text Type:StringBuilder Name:b Type:StringBuilder Name:b Method:Append Member:Length Type:double")]
	[Arguments("a = [1, 2]\nsay a.Cast of object().Count()", "Name:a Name:a Method:Cast Type:object Method:Count")]
	[Arguments("day as DayOfWeek = Friday\nif day is Monday then nop", "Name:day Type:DayOfWeek Member:Friday Name:day Member:Monday")]
	[Arguments("DayOfWeek as DayOfWeek = Friday\nsay DayOfWeek.Monday DayOfWeek.ToString()", "Name:DayOfWeek Type:DayOfWeek Member:Friday Type:DayOfWeek Member:Monday Name:DayOfWeek Method:ToString")]
	[Arguments("constant top = 1\na = [1, 2]\nsay a.Select(lam x to Math.Max(x, top)).Count()", "Constant:top Name:a Name:a Method:Select Name:x Type:Math Method:Max Name:x Constant:top Method:Count")]
	[Arguments("say Math", "Type:Math")]
	[Arguments("x as object = 1\nif x is string or int or not System.DateTime then nop", "Name:x Type:object Name:x Type:string Type:int Namespace:System Type:DateTime")]
	[Arguments("use System.IO, System.IO.File, System.Environment.SpecialFolder", "Namespace:System Namespace:IO Namespace:System Namespace:IO Type:File Namespace:System Type:Environment Type:SpecialFolder")]
	[Arguments("say Dictionary.KeyCollection", "Type:Dictionary Type:KeyCollection")]
	[Arguments("procedure f(k as System.Collections.Generic.Dictionary.KeyCollection of (string, int), n as Dictionary.Nothing)\nend", "Procedure:f Name:k Namespace:System Namespace:Collections Namespace:Generic Type:Dictionary Type:KeyCollection Type:string Type:int Name:n Type:Dictionary Type:Nothing")]
	[Arguments("say Math.Max(1, totl)", "Type:Math Method:Max Name:totl")]
	public async Task Names_are_told_apart(string script, string expected)
	{
		var pieces = new ReqqEngine().Classify(script, out _, grantUses: true)
			.Where(p => p.Kind is not (ScriptTextKind.Keyword or ScriptTextKind.Operator or ScriptTextKind.Number or ScriptTextKind.String))
			.Select(p => $"{p.Kind}:{script.Substring(p.Start, p.Length)}");
		await Assert.That(string.Join(" ", pieces)).IsEqualTo(expected);
	}

	/// <summary>
	/// A script's pieces are its own: those of the modules it requires, whose text the compiler adds after it, are not among them,
	/// though a module gives <c>one</c> its meaning. The emoji before it is two UTF-16 characters and four bytes, so a mix-up of the two
	/// would cut the script off too late.
	/// </summary>
	[Test]
	public async Task A_modules_text_has_no_pieces()
	{
		const string script = "requires \"m.reqq\"\nsay \"🏴\" one";
		var engine = new ReqqEngine { Modules = (name, _) => name == "main" ? null : new ScriptModule("m.reqq", "constant one = 1\nsay one") };
		var last = engine.Classify(script, out var check, "main")[^1];
		await Assert.That(check.Diagnostics.Select(d => d.Path)).DoesNotContain("main");
		await Assert.That((script.Substring(last.Start, last.Length), last.Kind)).IsEqualTo(("one", ScriptTextKind.Constant));
	}

	/// <summary>
	/// On every sample and conformance case, <see cref="ReqqEngine.Classify"/> has the pieces <see cref="ReqqSession.Classify"/> has, at the
	/// same places, and differs only in what it calls a name. So what the binder notes of names never lands on a keyword or a
	/// number, whatever the script does. The cases are the input as they use every part of the language, errors included.
	/// </summary>
	[Test]
	public async Task Knowing_the_names_changes_nothing_but_names()
	{
		var engine = new ReqqEngine();
		var session = new ReqqSession(engine);
		var root = EditorGrammarTests.RepositoryRoot();
		var compared = 0;
		foreach (var folder in (string[])["samples", "tests/Reqq.Conformance/cases"])
			foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.reqq", SearchOption.AllDirectories))
			{
				var text = File.ReadAllText(file);
				var parsed = session.Classify(text);
				var bound = engine.Classify(text, out _, file, grantUses: true);
				for (var i = 0; i < Math.Max(parsed.Count, bound.Count); i++)
					if (i >= parsed.Count || i >= bound.Count || (parsed[i].Start, parsed[i].Length) != (bound[i].Start, bound[i].Length)
						|| parsed[i].Kind != bound[i].Kind && !(IsName(parsed[i].Kind) && IsName(bound[i].Kind)))
						Assert.Fail($"{file}, piece {i}: {parsed.ElementAtOrDefault(i)}, but {bound.ElementAtOrDefault(i)}");
				compared++;
			}

		// Were the files not found, nothing would differ either.
		await Assert.That(compared).IsGreaterThan(300);

		static bool IsName(ScriptTextKind kind) => kind is ScriptTextKind.Name or ScriptTextKind.Type or > ScriptTextKind.Operator;
	}
}
