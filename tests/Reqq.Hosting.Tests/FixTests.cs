using System.Text;

namespace Reqq.Hosting.Tests;

/// <summary>
/// The changes that a diagnostic offers (<see cref="ScriptDiagnostic.Fixes"/>), which an editor shows as quick fixes. Somebody picks one without reading what it did, so each
/// test makes the change and compiles the result: the problem must be gone, and nothing new in its place.
/// </summary>
public class FixTests
{
	/// <summary>
	/// Each kind of fix, by a script with the one problem, what the fix is called, and the script it makes. The last ones of a kind are the places where the obvious change would be wrong:
	/// <c>==</c> before <c>null</c> becomes <c>is</c>, as <c>=</c> is an error there; after an <c>is</c> or a <c>when</c>, <c>= null</c> loses its operator, as
	/// <c>is is null</c> says nothing; and with one <c>+</c> changed of several, <c>b + 1</c> would be added first, and give another text. The ones without blanks would make one word
	/// of two, <c>xisnull</c> or <c>return5</c>.
	/// </summary>
	[Test]
	[Arguments("a as int? = null\nsay a otherwise 0", "Change 'otherwise' to 'default'", "a as int? = null\nsay a default 0")]
	[Arguments("a as int? = null\nsay a otherwise -1", "Change 'otherwise' to 'default'", "a as int? = null\nsay a default -1")]
	[Arguments("select\n\twhen 1 = 2 then nop\n\totherwise nop\nend", "Change 'otherwise' to 'default'", "select\n\twhen 1 = 2 then nop\n\tdefault nop\nend")]
	[Arguments("s = \"a\"\nsay s.ToUpper", "Call it: 'ToUpper()'", "s = \"a\"\nsay s.ToUpper()")]
	[Arguments("say [3, 4].Sum", "Call it: 'Sum()'", "say [3, 4].Sum()")]
	[Arguments("say Math.Max (1, 2)", "Remove the blank before the '('", "say Math.Max(1, 2)")]
	[Arguments("Say 1", "Change 'Say' to 'say'", "say 1")]
	[Arguments("x = 1\nif x == 1 then say x", "Change '==' to '='", "x = 1\nif x = 1 then say x")]
	[Arguments("x as string? = \"a\"\nif x == null then say 1", "Change '==' to 'is'", "x as string? = \"a\"\nif x is null then say 1")]
	[Arguments("x as string? = \"a\"\nif x = null then say 1", "Test with 'is null'", "x as string? = \"a\"\nif x is null then say 1")]
	[Arguments("x as string? = \"a\"\nif x <> null then say 1", "Test with 'is not null'", "x as string? = \"a\"\nif x is not null then say 1")]
	[Arguments("x as string? = \"a\"\nif x is = null then say 1", "Test with 'null'", "x as string? = \"a\"\nif x is null then say 1")]
	[Arguments("x as string? = \"a\"\nif x is <> null then say 1", "Test with 'not null'", "x as string? = \"a\"\nif x is not null then say 1")]
	[Arguments("b = 1\nsay \"a\" + b", "Change '+' to '||'", "b = 1\nsay \"a\" || b")]
	[Arguments("b = 1\nsay \"a\" + b + 1", "Change '+' to '||'", "b = 1\nsay \"a\" || b || 1")]
	[Arguments("b = 1\nsay b + 1 + \"a\"", "Change '+' to '||'", "b = 1\nsay b + 1 || \"a\"")]
	[Arguments("s = \"a\"\ns += \"b\"", "Change '+' to '||'", "s = \"a\"\ns ||= \"b\"")]
	[Arguments("s = \"é🏴\"; say s . Length", "Remove the blank at the '.'", "s = \"é🏴\"; say s.Length")]
	[Arguments("s = \"a\"\nsay s\n\t. Length", "Remove the blank at the '.'", "s = \"a\"\nsay s\n\t.Length")]
	[Arguments("xs = [1, 2]\nsay xs  [0]", "Remove the blank before the '['", "xs = [1, 2]\nsay xs[0]")]
	[Arguments("n as int = '5'", "Leave the quotes out: 5", "n as int = 5")]
	[Arguments("say int('5')", "Leave the quotes out: 5", "say int(5)")]
	[Arguments("#dijkstra on\njump done\ndone:\nsay 1", "Write 'jump anyway'", "#dijkstra on\njump anyway done\ndone:\nsay 1")]
	[Arguments("x as string? = \"a\"\nif x=null then say 1", "Test with 'is null'", "x as string? = \"a\"\nif x is null then say 1")]
	[Arguments("x as string? = \"a\"\nif x<>null then say 1", "Test with 'is not null'", "x as string? = \"a\"\nif x is not null then say 1")]
	[Arguments("x as string? = \"a\"\nif x==null then say 1", "Change '==' to 'is'", "x as string? = \"a\"\nif x is null then say 1")]
	[Arguments("x as string? = \"a\"\nif x is=null then say 1", "Test with 'null'", "x as string? = \"a\"\nif x is null then say 1")]
	[Arguments("x as string? = \"a\"\nif x is<>null then say 1", "Test with 'not null'", "x as string? = \"a\"\nif x is not null then say 1")]
	[Arguments("procedure f() as int\n\treturn'5'\nend\nsay f()", "Leave the quotes out: 5", "procedure f() as int\n\treturn 5\nend\nsay f()")]
	public async Task A_fix_takes_the_problem_away(string source, string title, string changed)
	{
		// '== null' is two problems, and the first one's fix is for both.
		var problem = Check(source).Single(p => p.Fixes.Count > 0);
		var fix = problem.Fixes[0];
		await Assert.That(fix.Title).IsEqualTo(title);
		await Assert.That(Apply(source, fix)).IsEqualTo(changed);
		await Assert.That(Check(changed)).IsEmpty();
	}

	/// <summary>
	/// Where the change is a guess, or would only bring another error, there is none: <c>otherwise</c> as a name; a method that needs an argument, or gives nothing to say; <c>null</c>
	/// compared with what never is; a <c>-</c> after the <c>+</c>, which may be meant for a number; a comment where the blank is; and a misspelled name.
	/// </summary>
	[Test]
	[Arguments("say otherwise")]
	[Arguments("say \"a\".Substring")]
	[Arguments("xs = List of int()\nsay xs.Clear")]
	[Arguments("n = 1\nif n = null then say 1")]
	[Arguments("b = 1\nsay \"a\" + b - 1")]
	[Arguments("s = \"a\"\nsay s /* the text */ . Length")]
	[Arguments("count = 1\nsay coutn")]
	public async Task What_is_not_certain_has_no_fix(string source)
	{
		await Assert.That(Check(source).Single().Fixes).IsEmpty();
	}

	/// <summary>
	/// With several problems of a kind in a file, each also has the fix for all of them. Here an <c>otherwise</c> that the parser reports (RQ0019) and two that are read as names (RQ0100) are one
	/// kind, as their user sees one mistake; the <c>==</c> between them is another, stays, and has no such fix, being alone.
	/// </summary>
	[Test]
	public async Task Several_of_a_kind_can_be_fixed_together()
	{
		const string source = "a as int? = null\nsay a otherwise 0\nselect\n\twhen 1 == 2 then say a otherwise 1\n\totherwise nop\nend";
		var problems = Check(source);
		await Assert.That(problems.Select(p => $"{p.Line} {p.Id} {p.Fixes.Count}")).IsEquivalentTo(["2 RQ0100 2", "4 RQ0024 1", "4 RQ0100 2", "5 RQ0019 2"]);
		foreach (var problem in problems.Where(p => p.Id != "RQ0024"))
		{
			await Assert.That(problem.Fixes[1].Title).IsEqualTo("Change every 'otherwise' in this file to 'default'");
			await Assert.That(Apply(source, problem.Fixes[1])).IsEqualTo(source.Replace("otherwise", "default"));
		}
	}

	/// <summary>
	/// A warning can be turned off at its place, with <c>#warn off</c> above and <c>#warn on</c> below: right around its line where directives may be there, else around the whole instruction, as
	/// between a <c>then</c> and its clause, between two <c>when</c>s, inside brackets or in a string with several lines. The lines keep their indentation and the file its line breaks, and a last
	/// line without one gets one. A second warning of the same ID, further down, must stay, which shows that it is turned on again.
	/// </summary>
	[Test]
	[Arguments("say xs [0]", "OFF\nsay xs [0]\nON")]
	[Arguments("say xs [0]\r\nsay 1", "OFF\r\nsay xs [0]\r\nON\r\nsay 1")]
	[Arguments("do forever\n\tsay xs [0]\nend", "do forever\n\tOFF\n\tsay xs [0]\n\tON\nend")]
	[Arguments("do while \"1\" = xs [0]\n\tsay 1\nend", "OFF\ndo while \"1\" = xs [0]\nON\n\tsay 1\nend")]
	[Arguments("if 1 = 1 then\n\tsay xs [0]\nelse\n\tsay 2", "OFF\nif 1 = 1 then\n\tsay xs [0]\nelse\n\tsay 2\nON")]
	[Arguments("select\n\twhen 1 = 2 then say 1\n\twhen 1 = 1 then say xs [0]\nend", "OFF\nselect\n\twhen 1 = 2 then say 1\n\twhen 1 = 1 then say xs [0]\nend\nON")]
	[Arguments("say Math.Max(\n\t(xs [0]).Length,\n\t2)", "OFF\nsay Math.Max(\n\t(xs [0]).Length,\n\t2)\nON")]
	[Arguments("say $\"\"\"\n\tone\n\t{xs [0]}\n\t\"\"\"", "OFF\nsay $\"\"\"\n\tone\n\t{xs [0]}\n\t\"\"\"\nON")]
	public async Task A_warning_can_be_turned_off_where_it_is(string code, string changed)
	{
		var line = code.Contains('\r') ? "\r\n" : "\n";
		var before = $"xs = [1, 2]{line}";
		var after = $"{line}say \"é\" xs [1]";
		var problems = Check(before + code + after);
		await Assert.That(problems.Select(p => p.Id)).IsEquivalentTo(["RQ0205", "RQ0205"]);
		var off = problems[0].Fixes[^1];
		await Assert.That(off.Title).IsEqualTo("Turn RQ0205 off here, with '#warn off'");
		var expected = changed.Replace("OFF", "#warn off RQ0205").Replace("ON", "#warn on RQ0205");
		await Assert.That(Apply(before + code + after, off)).IsEqualTo(before + expected + after);
		await Assert.That(Check(before + expected + after)).HasSingleItem();

		// And as the last line of its file.
		await Assert.That(Apply(before + code, Check(before + code).Single().Fixes[^1])).IsEqualTo(before + expected);
	}

	/// <summary>
	/// Where the two directives must go around a whole <c>if</c>, those that are inside it already may undo them. In the first script a <c>#warn on</c> in the <c>then</c> branch would turn the
	/// warning on again before its place in the <c>else</c>. In the second a <c>#warn off</c> after the place counts to the end of the file, and the new <c>#warn on</c> would bring back the
	/// warning of the last line. Both keep the fix of the text and are not offered this one.
	/// </summary>
	[Test]
	[Arguments("xs = [1]\nif 1 = 1 then do\n\t#warn off RQ0205\n\tsay xs [0]\n\t#warn on RQ0205\nend\nelse say xs [0]")]
	[Arguments("xs = [1]\nif 1 = 1 then say xs [0]\nelse do\n\t#warn off RQ0205\n\tsay 1\nend\nsay xs [0]")]
	public async Task A_warning_is_not_turned_off_against_other_directives(string source)
	{
		await Assert.That(Check(source).Single().Fixes.Select(fix => fix.Title)).IsEquivalentTo(["Remove the blank before the '['"]);
	}
	/// <summary>
	/// A module's problem is fixed in the module: the places of the changes name its file and count its lines, not those of the script and the module together. Both files have
	/// the mistake, and <i>every</i> means those of one file, as the other may not even be open.
	/// </summary>
	[Test]
	public async Task A_fix_stays_in_the_file_of_its_problem()
	{
		const string module = "procedure f()\n\ts = \"a\"\n\ts += \"b\"\n\tsay \"c\" + \"d\"\n\tu = [1]\n\tsay u [0]\nend";
		var engine = new ReqqEngine { Modules = (name, _) => name == "m" ? new ScriptModule("m.reqq", module) : null };
		var problems = engine.Check("requires \"m\"\nsay \"a\" + 1", "s.reqq").Diagnostics;
		await Assert.That(problems.Select(p => $"{p.Path} {p.Line} {p.Id} {p.Fixes.Count}")).IsEquivalentTo(["s.reqq 2 RQ0106 1", "m.reqq 3 RQ0106 2", "m.reqq 4 RQ0106 2", "m.reqq 6 RQ0205 2"]);
		var every = problems.First(p => p.Path == "m.reqq").Fixes[1];
		await Assert.That(every.Edits.Select(e => $"{e.Place} {e.NewText}")).IsEquivalentTo(["m.reqq(3,4) ||=", "m.reqq(4,10) ||"]);
		var off = problems.Single(p => p.Id == "RQ0205").Fixes[1];
		await Assert.That(off.Edits.Select(e => e.Place.ToString())).IsEquivalentTo(["m.reqq(6,1)", "m.reqq(6,11)"]);
	}

	static IReadOnlyList<ScriptDiagnostic> Check(string source) => new ReqqEngine().Check(source).Diagnostics;

	/// <summary>Makes a fix's changes as an editor would, by lines and columns, from the last to the first, so that none moves another's place.</summary>
	static string Apply(string source, ScriptFix fix)
	{
		var text = new StringBuilder(source);
		foreach (var edit in fix.Edits.Reverse())
		{
			var start = At(edit.Place.Line, edit.Place.Column);
			text.Remove(start, At(edit.Place.EndLine, edit.Place.EndColumn) - start).Insert(start, edit.NewText);
		}

		return text.ToString();

		int At(int line, int column) => source.Split('\n').Take(line - 1).Sum(before => before.Length + 1) + column - 1;
	}
}
