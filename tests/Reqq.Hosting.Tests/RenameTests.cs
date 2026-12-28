using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ReqqEngine.Rename"/>: another name for what a script declares, at every place that names it, or a reason why not, with nothing changed
/// (language design §13, <i>Editors</i>).
/// </summary>
/// <remarks>
/// The word asked about is marked with <c>«</c> in each script, which is taken out. No mocks: a real engine, with the safe core granted.
/// </remarks>
public class RenameTests
{
	/// <summary>What renaming the marked word gives, with <paramref name="engine"/> or a plain one.</summary>
	static ScriptRename Rename(string marked, string? newName, ReqqEngine? engine = null)
	{
		var at = marked.IndexOf('«');
		return (engine ?? new()).Rename(marked.Remove(at, 1), at, newName, "a.reqq");
	}

	/// <summary>
	/// The whole script afterwards, for each kind of name. An element of a tuple keeps the name it had from the variable, written out (<c>total: sum</c>), so
	/// that <c>pair.total</c> still finds it, but only where the element had that name: not in a tuple that is taken apart at once, nor where two elements
	/// would have had the same. A name that is a slip may be put right: what named nothing may name what is renamed. A constant called as a type that is
	/// not granted is the constant after <c>is</c> too. Another variable called the same stays, as do words in strings and comments. Characters of more than one byte stand before
	/// a place, since the compiler counts bytes and an editor does not.
	/// </summary>
	[Test]
	[Arguments("«total = 1 -- total\nsay $\"total é🍕 {total}\" f()\nprocedure f() as int expose total\n\treturn total\nend", "sum",
		"sum = 1 -- total\nsay $\"total é🍕 {sum}\" f()\nprocedure f() as int expose sum\n\treturn sum\nend")]
	[Arguments("n = 1\nsay n f(n: n)\nprocedure f(«n as int) as int\n\treturn n\nend", "count", "n = 1\nsay n f(count: n)\nprocedure f(count as int) as int\n\treturn count\nend")]
	[Arguments("say f(1)\nprocedure «f(n as int) as int\n\treturn n\nend f", "twice", "say twice(1)\nprocedure twice(n as int) as int\n\treturn n\nend twice")]
	[Arguments("«outer: do i = 1 to 3\n\titerate outer\nend outer", "rows", "rows: do i = 1 to 3\n\titerate rows\nend rows")]
	[Arguments("constant «Top = 1\nsay Top", "Étage", "constant Étage = 1\nsay Étage")]
	[Arguments("«total = 1\ncount = 2\npair = (total, count)\nsay pair.total", "sum", "sum = 1\ncount = 2\npair = (total: sum, count)\nsay pair.total")]
	[Arguments("«a = 1\nb = 2\n(a, b) = (b, a)\nsay (a, a)", "c", "c = 1\nb = 2\n(c, b) = (b, c)\nsay (c, c)")]
	[Arguments("«totl = 1\nsay total", "total", "total = 1\nsay total")]
	[Arguments("constant «Process = 3\nsay (3 is Process) (3 is 4 or Process)", "Three", "constant Three = 3\nsay (3 is Three) (3 is 4 or Three)")]
	public async Task Every_place_gets_the_new_name(string marked, string newName, string expected)
	{
		var rename = Rename(marked, newName);
		await Assert.That(rename.Refusal).IsNull();
		await Assert.That(rename.Text).IsEqualTo(expected);

		// The changes one by one, which an editor makes, come to the same. From the last, so that the places before it stay where they were.
		var lines = marked.Replace("«", "").Split('\n');
		foreach (var edit in rename.Edits.Reverse())
			lines[edit.Place.Line - 1] = lines[edit.Place.Line - 1][..(edit.Place.Column - 1)] + edit.NewText + lines[edit.Place.Line - 1][(edit.Place.EndColumn - 1)..];
		await Assert.That(string.Join('\n', lines)).IsEqualTo(expected);
	}

	/// <summary>
	/// What can't have another name, whatever it is: what the script does not declare, a variable an <c>interpret</c> gives its code (which is text that names
	/// it), a variable or procedure that a call only chooses between when it runs, and <c>main</c>. An editor asks this first, without a new name, so the
	/// answer has to be the same then. Nothing is changed.
	/// </summary>
	[Test]
	[Arguments("say 1 «+ 1", "There is no name here to change.")]
	[Arguments("say «Math.PI", "The script does not declare 'Math', so it can't be renamed.")]
	[Arguments("«n = 1\ninterpret \"say n\" using n", "Line 2 gives 'n' to the code of an 'interpret', which is text that names it too, so it can't be renamed.")]
	[Arguments("«q as dynamic = 5\nsay q(2)\nprocedure q(a = 1)\n\treturn a\nend", "Line 2 calls the variable or the procedure 'q', whichever fits when it runs, so neither can be renamed.")]
	[Arguments("procedure «main()\nend", "'main' is the procedure that runs the script, and has to be called that.")]
	public async Task Some_names_stay(string marked, string expected)
	{
		foreach (var newName in new[] { null, "other" })
		{
			var rename = Rename(marked, newName);
			await Assert.That(rename.Refusal).IsEqualTo(expected);
			await Assert.That(rename.Edits).IsEmpty();
			await Assert.That(rename.Text).IsEqualTo(marked.Replace("«", ""));
		}
	}

	/// <summary>
	/// A new name that would break the script, each in another way: it is no name; it is a keyword where it would stand; another variable has it, before or after; a type has it; a procedure of it would be what runs. Each script compiles, and
	/// some would with the new name too, as something else: only the comparison finds those.
	/// </summary>
	[Test]
	[Arguments("«n = 1", "2n", "'2n' is not a name: one has letters, digits and '_', and does not start with a digit.")]
	[Arguments("«n = 1", "", "'' is not a name: one has letters, digits and '_', and does not start with a digit.")]
	[Arguments("f = 1\n«n = 1\nsay n", "f", "'f' has a meaning already: with that name, line 2 would mean something else.")]
	[Arguments("«n = 1\nf = 1\nsay n", "f", "'f' has a meaning already: with that name, line 2 would mean something else.")]
	[Arguments("«n = 1\nsay n Math.PI", "Math", "'Math' has a meaning already: with that name, line 2 would mean something else.")]
	[Arguments("«n = 1\nsay (n)", "not", "Line 2 would not be read the same way with the name 'not'.")]
	[Arguments("say f()\nprocedure «f()\n\treturn 1\nend", "main", "A procedure called 'main' is what runs the script.")]
	public async Task A_new_name_that_would_break_the_script_changes_nothing(string marked, string newName, string expected)
	{
		var rename = Rename(marked, newName);
		await Assert.That(rename.Refusal).IsEqualTo(expected);
		await Assert.That(rename.Edits).IsEmpty();
		await Assert.That(Rename(marked, null).Refusal).IsNull();
	}

	/// <summary>
	/// A script may have errors, which are no reason to keep a name: only one more is. Here a call is the one error, of a type that is not there, a procedure
	/// that is not, too many arguments, a wrong name of one, or in a constant. What the compiler has no use for in such a call has the name all the same:
	/// a lambda, which gets no types from it, a <c>.name</c>, an <c>out</c>. Were a place missed there, nobody would hear of it before the call is put right.
	/// </summary>
	[Test]
	[Arguments("say Nothing.Here(«n)")]
	[Arguments("say Nothing.Here(lam x to x + «n)")]
	[Arguments("say Nothing.Here((lam x to lam y to x + «n))")]
	[Arguments("say Nothing.Here(.Length > «n)")]
	[Arguments("say Nothing.Here(out «n)")]
	[Arguments("say nothing(lam x to x + «n)")]
	[Arguments("say f(lam x to x + «n, 2, 3)\nprocedure f(a)\nend")]
	[Arguments("say f(b: lam x to x + «n)\nprocedure f(a = 1)\nend")]
	public async Task An_error_that_was_there_does_not_matter(string call)
	{
		var script = "«n = 1\n" + call.Replace("«", "");
		await Assert.That(new ReqqEngine().Check(script.Replace("«", "")).Diagnostics).IsNotEmpty();
		var rename = Rename(script, "count");
		await Assert.That(rename.Refusal).IsNull();
		await Assert.That(rename.Text).IsEqualTo("count = 1\n" + call.Replace("«n", "count"));
	}

	/// <summary>As above, for a constant whose value is a call, which no constant can have: what the call is given is a constant that has the new name too.</summary>
	[Test]
	public async Task A_call_in_a_constants_value_has_the_new_name() => await Assert.That(
		Rename("constant «Top = 1\nconstant Next = f(Top)\nsay Next\nprocedure f(a = 1)\n\treturn a\nend", "First").Text)
		.IsEqualTo("constant First = 1\nconstant Next = f(First)\nsay Next\nprocedure f(a = 1)\n\treturn a\nend");

	/// <summary>
	/// What scripts that nobody looks at may name stays: a procedure or a constant of a module, and a parameter of such a procedure, which a call can name.
	/// Asked in the script that requires it or in the module itself, which is known by having nothing but such declarations. The module's other names, and
	/// a script's own procedures, are renamed as ever.
	/// </summary>
	[Test]
	public async Task A_modules_names_stay()
	{
		const string Module = "constant one = 1\nprocedure twice(n as int) as int\n\tdouble = n * 2 * one\n\treturn double\nend";
		var engine = new ReqqEngine { Modules = (name, _) => new(name, Module) };
		const string There = "requires \"m.reqq\"\nsay twice(n: one)";
		foreach (var name in new[] { "twice", "n:", "one" })
			await Assert.That(Rename(There.Insert(There.IndexOf(name), "«"), "other", engine).Refusal)
				.IsEqualTo($"'{name.TrimEnd(':')}' is also in the module m.reqq, which other scripts may use, so it can't be renamed.");
		foreach (var name in new[] { "twice", "n as", "one" })
			await Assert.That(Rename(Module.Insert(Module.IndexOf(name), "«"), "other").Refusal)
				.IsEqualTo($"This file is a module, as it holds only procedures and constants. Other scripts may use '{name.Split(' ')[0]}', so it can't be renamed.");

		await Assert.That(Rename(Module.Insert(Module.IndexOf("double"), "«"), "d").Text).IsEqualTo(Module.Replace("double", "d"));
		await Assert.That(Rename(Module.Insert(Module.IndexOf("twice"), "«") + "\nsay twice(1)", "double2").Refusal).IsNull();
	}
	/// <summary>
	/// The first few names of every sample and every conformance case without errors can be renamed, but for those that stay for a reason. As a rename that
	/// leaves an error or another meaning is refused, a place that is missed, or one too many, shows as a refusal here. So this finds the kinds of place
	/// nobody thought of for a test of their own, and refusals nobody meant.
	/// </summary>
	/// <remarks>Only the first few, to be done in seconds: a rename compiles the script three or four times.</remarks>
	[Test]
	public async Task Names_in_every_script_can_be_changed()
	{
		var root = EditorGrammarTests.RepositoryRoot();
		var files = new[] { "samples", "tests/Reqq.Conformance/cases" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.reqq", SearchOption.AllDirectories));
		var changed = 0;
		var refused = new ConcurrentBag<string>();
		Parallel.ForEach(files, file =>
		{
			var engine = new ReqqEngine { Modules = ModuleResolvers.Files() };
			engine.AllowEverything();
			var source = File.ReadAllText(file);
			var pieces = engine.Classify(source, out var check, file, grantUses: true);
			if (check.Diagnostics.Any(d => d.Severity == ScriptSeverity.Error))
				return;
			var seen = new HashSet<string>();
			foreach (var piece in pieces.Where(p => p.Kind is ScriptTextKind.Name or ScriptTextKind.Constant or ScriptTextKind.Procedure))
			{
				var name = source.Substring(piece.Start, piece.Length);
				if (!seen.Add(name))
					continue;
				var rename = engine.Rename(source, piece.Start, "zzRenamed", file, grantUses: true);
				if (rename.Refusal is null)
					Interlocked.Increment(ref changed);
				else if (!Regex.IsMatch(rename.Refusal, "does not declare|other scripts may use|Other scripts may use|whichever fits|to the code of an|has to be called that"))
					refused.Add($"{Path.GetFileName(file)}: {name}: {rename.Refusal}");
				if (seen.Count == 5)
					break;
			}
		});
		await Assert.That(changed).IsGreaterThan(500); // were the files not found, nothing would be refused either
		if (!refused.IsEmpty)
			Assert.Fail(string.Join("\n", refused.Order())); // all of them, which IsEmpty would cut short
	}
}
