namespace Reqq.Hosting.Tests;

/// <summary>
/// What <see cref="ReqqEngine.Complete"/> offers in a script, for an editor's completion list (language design §13, <i>Editors</i>). Unlike
/// a session's completion (<see cref="CompleteTests"/>), it knows the script's own variables, from the binder, where the caret is.
/// </summary>
/// <remarks>
/// The caret is written into each script as <c>|</c>, which <see cref="Names"/> takes out, so a test reads as what the user sees. No mocks:
/// a real engine, with the safe core granted. The scripts are unfinished on purpose, as they are while somebody types.
/// </remarks>
public class FileCompleteTests
{
	static ScriptCompletions Complete(string script, bool grantUses = false)
	{
		var caret = script.IndexOf('|');
		return new ReqqEngine().Complete(script.Remove(caret, 1), caret, grantUses: grantUses);
	}

	static string[] Names(string script, bool grantUses = false) => [.. Complete(script, grantUses).Items.Select(i => i.Text)];

	/// <summary>
	/// A procedure sees its parameters, what it exposes and its own variables so far, and the script's constants and procedures: not
	/// <c>hidden</c> of the top level, which it does not expose, nor <c>later</c>, which has no type until its line. The names come first,
	/// a variable's detail is its type, and the script's own come before the keywords.
	/// </summary>
	[Test]
	public async Task A_procedure_offers_what_it_sees_at_the_caret()
	{
		const string script = """
			constant Top = 10
			total = 1.5
			hidden = 2
			add(1)
			procedure add(count as int) expose total
				mine = "x"
				say |
				later = 3
			end
			""";
		var items = Complete(script).Items;
		await Assert.That(items.Take(8).Select(i => $"{i.Kind} {i.Text}")).IsEquivalentTo(
			["Variable count", "Variable mine", "Variable total", "Constant Top", "Procedure add", "Variable args", "Variable script", "Keyword address"],
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(items[2].Detail).IsEqualTo("total as double");
		await Assert.That(items.Select(i => i.Text)).DoesNotContain("hidden").And.DoesNotContain("later");
	}

	/// <summary>
	/// An error before the caret hides nothing after it: <c>wrong</c> has no type, as <c>nowhere</c> is unknown, and <c>mine</c>, assigned after it, is
	/// still offered, in a procedure and in a block, where the binder looks around at the whole body first, when nothing has an error yet. A script
	/// being typed has errors most of the time.
	/// </summary>
	[Test]
	[Arguments("procedure f()\n\twrong = nowhere\n\tmine = 5\n\tsay |\nend")]
	[Arguments("do\n\twrong = nowhere\n\tmine = 5\n\tsay |\nend")]
	[Arguments("f = lam (x as int) do\n\twrong = nowhere\n\tmine = 5\n\tsay |\nend")]
	public async Task An_error_before_the_caret_hides_nothing(string script) =>
		await Assert.That(Names(script)).Contains("mine").And.Contains("wrong");

	/// <summary>
	/// The binder binds a lambda once for each overload of the call it is given to. What it sees at the best try counts, all of it: <c>size</c> has a
	/// type only where <c>x</c> is a string. At the try with a number, the lambda as a whole looks as good as before, and what is in it doesn't.
	/// </summary>
	[Test]
	[Arguments("First")]
	[Arguments("Last")]
	public async Task A_lambda_tried_for_each_overload_offers_what_the_best_try_saw(string method)
	{
		var engine = new ReqqEngine();
		engine.Allow(typeof(Tries));
		var script = $"Tries.{method}(lam x do\n\tsize = x.Length\n\treturn si";
		var item = engine.Complete(script, script.Length).Items.Single(i => i.Text == "size");
		await Assert.That(item.Detail).IsEqualTo("size as int");
	}

	/// <summary>
	/// A tuple offers its elements by the names its type gives them, with their types, which .NET's type does not know; its fields,
	/// <c>Item1</c>, too, and past the seventh <c>Item8</c>, for which .NET has no field. In a lambda as well, whose parameter is an element of the list.
	/// </summary>
	[Test]
	public async Task A_tuple_offers_its_elements_by_name()
	{
		var items = Complete("p = (x: 1, name: \"a\")\nsay p.|").Items;
		await Assert.That(items.Take(2).Select(i => $"{i.Kind} {i.Detail}")).IsEquivalentTo(["Field x as int", "Field name as string"]);
		await Assert.That(items.Select(i => i.Text)).Contains("Item1");
		await Assert.That(Names("t = (1, 2, 3, 4, 5, 6, 7, 8)\nsay t.|")).Contains("Item8").And.DoesNotContain("Item9");
		await Assert.That(Names("xs = [(x: 1, name: \"a\")]\nys = xs.Where(.na|")).IsEquivalentTo(["name"]);
	}

	/// <summary>
	/// After a dot, the members of the value there, whose type the binder found: of a variable; at a line's start, where <c>s.</c> is no
	/// clause yet; with a next line, whose first word must not be taken for the member; with a member after the caret already; in a hole of
	/// a string; in a loop, for its variable; and in a lambda, terse or not, unfinished or not, whose parameter gets its type from the call around it.
	/// </summary>
	[Test]
	[Arguments("s = \"hi\"\nsay s.|")]
	[Arguments("s = \"hi\"\ns.|\nsay 1")]
	[Arguments("s = \"hi\"\nif s = \"\" then s.|")]
	[Arguments("s = \"hi\"\nsay s.|Trim()")]
	[Arguments("s = \"hi\"\nsay $\"a {s.|")]
	[Arguments("xs as List of string\ndo x over xs\n\tsay x.|\nend")]
	[Arguments("xs = [\"a\"]\nys = xs.Where(lam x to x.|)")]
	[Arguments("xs = [\"a\"]\nys = xs.Where(lam x to x.|\nsay 1")]
	[Arguments("xs = [\"a\"]\nys = xs.Where(.|)")]
	[Arguments("xs = [\"a\"].ToList()\nxs.ForEach(lam x do\n\tx.|\nend)")]
	public async Task After_a_dot_the_members_of_the_values_type(string script) =>
		await Assert.That(Names(script)).Contains("ToUpper").And.Contains("Length").And.DoesNotContain("say");

	/// <summary>
	/// Extension methods come after the type's own members, and as they are called: <c>First</c> without the sequence it takes. An
	/// <c>int</c> has none of the sequences'. A <c>dynamic</c> value offers nothing: what it holds is known only when the script runs.
	/// </summary>
	[Test]
	public async Task Extension_methods_are_offered_and_nothing_of_a_dynamic_value()
	{
		var first = Complete("xs = [1, 2]\nsay xs.Firs|").Items[0];
		await Assert.That(first.Kind).IsEqualTo(ScriptCompletionKind.Method);
		await Assert.That(first.Detail).IsEqualTo("First() as TSource (+1 overload), an extension method");
		var all = Names("xs = [1, 2]\nsay xs.|");
		await Assert.That(Array.IndexOf(all, "Length")).IsLessThan(Array.IndexOf(all, "Aggregate"));
		await Assert.That(Names("n = 1\nsay n.|")).Contains("CompareTo").And.DoesNotContain("First");
		await Assert.That(Names("d as dynamic = \"x\"\nsay d.|")).IsEmpty();
	}

	/// <summary>
	/// Where a type must stand, only types and namespaces, at a word as after a dot: after a variable's, a parameter's and a caught error's
	/// <c>as</c>, and after an <c>of</c>. Not <c>total</c> or <c>try</c>, which fit the <c>t</c> or nothing typed as well.
	/// </summary>
	[Test]
	[Arguments("total = 1\nx as |")]
	[Arguments("total = 1\nx as List of |")]
	[Arguments("total = 1\nprocedure f(a as |")]
	[Arguments("total = 1\ntry\n\tnop\ncatch e as |\nend")]
	public async Task Where_a_type_must_stand_only_types_are_offered(string script) =>
		await Assert.That(Names(script)).Contains("string").And.Contains("StringBuilder").And.Contains("System").And.DoesNotContain("total").And.DoesNotContain("try");

	/// <summary>
	/// An <c>expose</c> lists variables alone: the top level's; in a nested procedure those of the one around it, whose later lines count,
	/// as its body runs before the call; and after <c>interpret</c> those used there, without a read-only one, which it can't take (RQ0181).
	/// </summary>
	[Test]
	[Arguments("total = 1\nprocedure f(a as int) expose |\n\tnop\nend", "total")]
	[Arguments("total = 1\nprocedure f(a as int)\n\tprocedure g() expose |\n\t\tnop\n\tend\n\tb = 2\nend", "a b")]
	[Arguments("readonly fixed = 1\ntotal = 1\ninterpret \"nop\" expose |", "total")]
	public async Task An_expose_offers_the_variables_it_can_list(string script, string expected) =>
		await Assert.That(string.Join(' ', Names(script))).IsEqualTo(expected);

	/// <summary>
	/// A <c>use</c> that counts as a grant can name any type, so all of .NET's are offered, namespace by namespace; <c>File</c> isn't granted by the
	/// safe core. Once it is written, the type has its members in the script. Without <c>grantUses</c>, only what the engine grants already.
	/// </summary>
	[Test]
	public async Task A_use_is_offered_every_type_when_it_grants_what_it_names()
	{
		await Assert.That(Names("use System.IO.Fil|", grantUses: true)).Contains("File").And.Contains("FileInfo");
		await Assert.That(Names("use System.|", grantUses: true)).Contains("IO").And.Contains("Environment");
		await Assert.That(Names("use Sys|", grantUses: true)).IsEquivalentTo(["System"]);
		await Assert.That(Names("use System.IO.File\nsay File.ReadAllT|", grantUses: true)).Contains("ReadAllText");
		await Assert.That(Names("use System.IO.Fil|")).IsEmpty();
		await Assert.That(Names("use System.IO.File\nsay File.ReadAllT|")).IsEmpty();
	}

	/// <summary>A type the host denied is not offered to a <c>use</c>, which would be refused; its neighbors still are.</summary>
	[Test]
	public async Task A_denied_type_is_not_offered_to_a_use()
	{
		var engine = new ReqqEngine();
		engine.Deny(typeof(File));
		const string script = "use System.IO.Fil";
		string[] names = [.. engine.Complete(script, script.Length, grantUses: true).Items.Select(i => i.Text)];
		await Assert.That(names).Contains("FileInfo").And.DoesNotContain("File");
	}

	/// <summary>
	/// Nothing where a list would only be in the way: where a new name is written (a procedure's, a parameter's, a constant's, a caught
	/// error's), in a string or a comment, and at a number's point, though an <c>int</c> has members.
	/// </summary>
	[Test]
	[Arguments("procedure t|")]
	[Arguments("procedure f(t|")]
	[Arguments("f = lam t|")]
	[Arguments("constant T|")]
	[Arguments("try\n\tnop\ncatch t|\nend")]
	[Arguments("say \"t|\"")]
	[Arguments("say $\"t|\"")]
	[Arguments("-- t|")]
	[Arguments("x = 1.|")]
	[Arguments("x = 1.5|")]
	public async Task Nothing_where_no_name_can_be_picked(string script) => await Assert.That(Names(script)).IsEmpty();

	/// <summary><c>script</c> has a path and a folder, as every script can read them, until the script has a variable of that name, whose members count then.</summary>
	[Test]
	public async Task The_script_itself_has_a_path_and_a_folder()
	{
		await Assert.That(Names("say script.|")).IsEquivalentTo(["folder", "path"]);
		await Assert.That(Names("script = \"x\"\nsay script.|")).Contains("Length").And.DoesNotContain("folder");
	}

	/// <summary>
	/// In a script a picked call brings its brackets as in a REPL's entry (<c>CompleteTests.A_call_brings_its_brackets</c>, which has the rules). Here the binder
	/// sees the whole script, so these are what only a script shows: a procedure declared further down, a function given to one, a lambda's parameter, and text after the caret.
	/// </summary>
	[Test]
	[Arguments("say twi|", "twice", "twice(|)")]
	[Arguments("gre|\nsay 1", "greet", "greet()|")]
	[Arguments("say apply(twi|)", "twice", "twice|")]
	[Arguments("say apply(f: twi|)", "twice", "twice|")]
	[Arguments("call gre|", "greet", "greet|")]
	[Arguments("xs = List of string()\nsay xs.Select(lam s to s.ToUpperI|)", "ToUpperInvariant", "ToUpperInvariant()|")]
	[Arguments("xs = List of string()\nsay xs.Select(int.Pa|)", "Parse", "Parse|")]
	[Arguments("xs = List of string()\nsay xs.Select(.ToUpperI|)", "ToUpperInvariant", "ToUpperInvariant()|")]
	public async Task A_call_brings_its_brackets(string script, string word, string expected)
	{
		script += "\nprocedure twice(n as int) as int\n\treturn n * 2\nend\nprocedure greet\n\tsay 1\nend\nprocedure apply(f as Func of (int, int)) as int\n\treturn f(1)\nend\n";
		var caret = script.IndexOf('|');
		var (inserted, at) = Complete(script).Items.Single(i => i.Text == word).TextAt(script.Remove(caret, 1), caret);
		await Assert.That(inserted.Insert(at, "|")).IsEqualTo(expected);
	}
	/// <summary>
	/// The word to replace counts in UTF-16 characters, as the caret does, though the compiler counts bytes: the pirate flag before it has more of
	/// those. And the name that stands in for the word while the script is compiled, <c>completed</c>, is told from the script's own of that name.
	/// </summary>
	[Test]
	public async Task The_place_counts_characters_and_no_name_gets_in_the_way()
	{
		var completions = Complete("completed = 1\nsay \"é🏴\" comp|");
		await Assert.That((completions.Start, completions.Length)).IsEqualTo((24, 4));
		await Assert.That(completions.Items.Select(i => i.Text)).Contains("completed").And.DoesNotContain("completed_");
	}
}

/// <summary>Methods for <see cref="FileCompleteTests"/> whose two overloads give a lambda's parameter two types. Not nested in it, as a script writes <c>Tries</c> alone.</summary>
public static class Tries
{
	/// <summary>With a string.</summary>
	public static void First(Func<string, int> f) => f("");

	/// <summary>With a number, which has no <c>Length</c>.</summary>
	public static void First(Func<int, int> f) => f(0);

	/// <summary>The same two, the other way around: which the binder tries last must not matter.</summary>
	public static void Last(Func<int, int> f) => f(0);

	/// <summary>With a string.</summary>
	public static void Last(Func<string, int> f) => f("");
}
