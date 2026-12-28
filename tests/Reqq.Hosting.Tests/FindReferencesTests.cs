using System.Text.RegularExpressions;

namespace Reqq.Hosting.Tests;

/// <summary>
/// What <see cref="ReqqEngine.FindReferences"/> finds: every place that names what a word names, for an editor's <i>find references</i> and for the
/// marks it makes at the other uses of the word the caret is in (language design §13, <i>Editors</i>).
/// </summary>
/// <remarks>
/// The places expected are written into each script, each as <c>«</c> before the name, and taken out by <see cref="Marked"/>. So a test says both what is
/// to be found and, by what is not marked, what is not. No mocks: a real engine, with the safe core granted.
/// </remarks>
public class FindReferencesTests
{
	/// <summary>The script without its marks, and where they were.</summary>
	static (string Script, List<int> Marks) Marked(string marked)
	{
		var marks = new List<int>();
		for (var at = marked.IndexOf('«'); at >= 0; at = marked.IndexOf('«'))
		{
			marks.Add(at);
			marked = marked.Remove(at, 1);
		}

		return (marked, marks);
	}

	/// <summary>Where <paramref name="place"/>, in <paramref name="script"/>, starts, in characters from the start.</summary>
	static int Offset(string script, ScriptRange place)
	{
		var start = 0;
		for (var line = 1; line < place.Line; line++)
			start = script.IndexOf('\n', start) + 1;
		return start + place.Column - 1;
	}

	/// <summary>
	/// Asked at any of its places, a name gives all of them, in order, and no other name spelled the same: a procedure's own variable is not the script's of that name.
	/// Each kind of name a script declares is here, with each kind of place that can hold one: an <c>expose</c>, a hole in a string, a named
	/// argument, the name after an <c>end</c>, a <c>leave</c>, an <c>iterate</c> or a <c>jump</c>, an <c>interpret</c>'s list.
	/// </summary>
	[Test]
	[Arguments("«total = 1\n«total += 2\nsay $\"{«total}\" f()\nprocedure f() as int expose «total\n\treturn «total\nend")]
	[Arguments("«n = 1\nsay «n f(2)\nprocedure f(n as int) as int\n\treturn n\nend")]
	[Arguments("n = 1\nsay n f(«n: n)\nprocedure f(«n as int) as int\n\treturn «n\nend")]
	[Arguments("say f(1, «mark: \"?\")\nprocedure f(n as int, «mark = \"!\") as string\n\treturn n || «mark\nend f")]
	[Arguments("say «f(1)\ncall «f 2\ng as Func of (int, int) = «f\nprocedure «f(n as int) as int\n\tif n = 0 then return 0\n\treturn «f(n - 1)\nend «f")]
	[Arguments("constant «Top = 1\nconstant Next = «Top + 1\nsay «Top Next\nprocedure f(n as int = «Top)\nend")]
	[Arguments("do «i = 1 to 3\n\tif «i = 2 then iterate «i\n\tleave «i\nend «i\nsay «i")]
	[Arguments("do «x over [1, 2]\n\tleave «x\nend «x")]
	[Arguments("«outer: do i = 1 to 3\n\tdo j = 1 to 3\n\t\tif j = 2 then iterate «outer\n\t\tleave «outer\n\tend j\nend «outer")]
	[Arguments("jump «done\nsay 1\n«done:\nsay 2")]
	[Arguments("«pick: select\n\twhen true then say 1\nend «pick")]
	[Arguments("names = [\"Ada\"]\nsay names.Where(lam «n to «n.Length > 2 and «n <> \"\").Count() names.Where(lam n to n = \"\").Count()")]
	[Arguments("«low = 1\nf = lam (x as int) to x + «low\ninterpret \"say low\" using «low")]
	[Arguments("procedure f()\n\t«n = 1\n\tg()\n\tprocedure g() expose «n\n\t\t«n += 1\n\tend\nend\nn = 5")]
	[Arguments("b = 1\n«a = 2\npair = («a, 2)\nsay pair.a\n(«a, b) = (b, «a)")]
	public async Task A_name_is_found_wherever_it_is_the_same(string marked)
	{
		var (script, marks) = Marked(marked);
		foreach (var at in marks)
		{
			var found = new ReqqEngine().FindReferences(script, at);
			await Assert.That(found).IsNotNull();
			await Assert.That(string.Join(" ", found!.Places.Select(place => Offset(script, place)))).IsEqualTo(string.Join(" ", marks)).Because($"it was asked at {at} of:\n{script}");
		}
	}

	/// <summary>
	/// A <c>dynamic</c> variable and a procedure of one name: a call that is chosen when it runs is a place of both, one that names a parameter of the
	/// procedure is the procedure's alone, and an assignment is the variable's alone. So each has the places that would break without it.
	/// </summary>
	[Test]
	[Arguments("«q as dynamic = 5\nsay «q(2) q(a: 9)\nprocedure q(a = 1)\n\treturn a\nend q", 0)]
	[Arguments("q as dynamic = 5\nsay «q(2) «q(a: 9)\nprocedure «q(a = 1)\n\treturn a\nend «q", 1)]
	public async Task A_call_of_either_is_a_place_of_both(string marked, int asked)
	{
		var (script, marks) = Marked(marked);
		var found = new ReqqEngine().FindReferences(script, marks[asked])!;
		await Assert.That(string.Join(" ", found.Places.Select(place => Offset(script, place)))).IsEqualTo(string.Join(" ", marks));
	}

	/// <summary>What no script declares has no places, though it means something: a type, a member, a value the host exposes. Nor has a keyword, or a name of nothing.</summary>
	[Test]
	[Arguments("say «Math.PI")]
	[Arguments("say Math.«PI")]
	[Arguments("say «greeting")]
	[Arguments("«say 1")]
	[Arguments("say «nothing")]
	[Arguments("n = 1 -- «n")]
	public async Task What_no_script_declares_has_no_places(string marked)
	{
		var (script, marks) = Marked(marked);
		var engine = new ReqqEngine();
		engine.Expose("greeting", "ahoy");
		await Assert.That(engine.FindReferences(script, marks[0])).IsNull();
	}

	/// <summary>
	/// A module's constant is found in the module too, with the module's path and lines, after the places in the script. The definition is the module's. The
	/// script comes first though the module declares the name, as it is the file the user asked in.
	/// </summary>
	[Test]
	public async Task A_modules_name_is_found_in_both_files()
	{
		var engine = new ReqqEngine { Modules = (name, _) => new(name, "constant one = 1\nprocedure twice(n as int) as int\n\treturn n * 2 * one\nend") };
		const string script = "requires \"m.reqq\"\nsay twice(one)";
		var found = engine.FindReferences(script, script.IndexOf("one"), "a.reqq")!;
		await Assert.That(string.Join(" ", found.Places)).IsEqualTo("a.reqq(2,11) m.reqq(1,10) m.reqq(3,17)");
		await Assert.That(found.Definition!.ToString()).IsEqualTo("m.reqq(1,10)");
	}

	/// <summary>
	/// The places are all there are: with each name of a script changed at its places alone, for every sample and every conformance case without errors, the
	/// script still compiles. A place that was missed would name nothing, and one too many would change what something else means. So this finds the
	/// kinds of place nobody thought of for a test of their own.
	/// </summary>
	/// <remarks>
	/// Left out are names a rename does not keep: a tuple's element that is named after the variable (<c>pair = (total, count)</c>), looked for as a member of
	/// that name, and <c>main</c>, which is what the script starts with. So are the cases of a variable and a procedure with one name, whose calls mean something
	/// else once one of the two has another. Names in the text an <c>interpret</c> runs are no matter here, as nothing runs. Only the first few names in a file,
	/// to be done in seconds.
	/// </remarks>
	[Test]
	public async Task Changing_every_place_keeps_the_script_whole()
	{
		var root = EditorGrammarTests.RepositoryRoot();
		var files = new[] { "samples", "tests/Reqq.Conformance/cases" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.reqq", SearchOption.AllDirectories))
			.Where(file => !Path.GetFileName(file).StartsWith("variable-beside-procedure"));
		var changed = 0;
		var broken = new System.Collections.Concurrent.ConcurrentBag<string>();
		Parallel.ForEach(files, file =>
		{
			var engine = new ReqqEngine { Modules = ModuleResolvers.Files() };
			engine.AllowEverything();
			var source = File.ReadAllText(file);
			var pieces = engine.Classify(source, out var check, file, grantUses: true);
			if (check.Diagnostics.Any(d => d.Severity == ScriptSeverity.Error))
				return;
			var seen = new HashSet<int>();
			var left = 5;
			foreach (var piece in pieces.Where(p => p.Kind is ScriptTextKind.Name or ScriptTextKind.Constant or ScriptTextKind.Procedure))
			{
				var name = source.Substring(piece.Start, piece.Length);
				if (seen.Contains(piece.Start) || name is "main" or "Main" || Regex.IsMatch(source, $@"\.{Regex.Escape(name)}\b"))
					continue;
				if (engine.FindReferences(source, piece.Start, file, grantUses: true) is not { } found || found.Places.Any(place => place.Path != file))
					continue;
				if (left-- == 0)
					break;
				var places = found.Places.Select(place => Offset(source, place)).ToArray(); // walked twice, and the second time backwards
				seen.UnionWith(places);
				var renamed = source;
				foreach (var at in places.Reverse())
					renamed = renamed.Remove(at, name.Length).Insert(at, "zzRenamed");
				Interlocked.Increment(ref changed);
				if (engine.Check(renamed, file, grantUses: true).Diagnostics.FirstOrDefault(d => d.Severity == ScriptSeverity.Error) is { } error)
					broken.Add($"{Path.GetFileName(file)}: {name}: {error}");
			}
		});
		await Assert.That(changed).IsGreaterThan(500); // were the files not found, nothing would be broken either
		if (!broken.IsEmpty)
			Assert.Fail(string.Join("\n", broken.Order())); // all of them, which IsEmpty would cut short
	}
}
