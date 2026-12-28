using System.Text.RegularExpressions;

namespace Reqq.Hosting.Tests;

/// <summary>
/// What <see cref="ReqqEngine.Describe"/> says of a word, and what <see cref="ReqqEngine.Outline"/> says of a script, for an editor's hover, its
/// <i>go to definition</i> and its outline (language design §13, <i>Editors</i>).
/// </summary>
/// <remarks>
/// The place asked for is written into each script as <c>|</c>, before the word, and taken out by <see cref="Describe"/>. The
/// answer is written as its text, then <c>@line,column</c> of the declaration when there is one. No mocks: a real engine, with
/// the safe core granted.
/// </remarks>
public class DescribeTests
{
	/// <summary>A type of the host's, for what the safe core has no example of.</summary>
	public class Host
	{
		/// <summary>An event.</summary>
		public event EventHandler? Changed;

		/// <summary>A property with a name.</summary>
		public string Name { get; set; } = "";

		/// <summary>Raises the event, so that it is used.</summary>
		public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
	}

	static ScriptWord? Word(string script, ReqqEngine? engine = null, bool grantUses = false)
	{
		var at = script.IndexOf('|');
		return (engine ?? new ReqqEngine()).Describe(script.Remove(at, 1), at, grantUses: grantUses);
	}

	static string Describe(string script, ReqqEngine? engine = null, bool grantUses = false) =>
		Word(script, engine, grantUses) is { } word ? word.Detail + (word.Definition is { } place ? $" @{place.Line},{place.Column}" : "") : "nothing";

	/// <summary>
	/// Each way a script has to make a variable is where it is declared: an assignment, a declaration, a parameter, a loop, a <c>catch</c>, a
	/// tuple taken apart, an <c>out</c>, a <c>parse</c>, a lambda's parameter, <c>readonly</c>, <c>do using</c>. Each is asked at a use after
	/// it, and the last ones at the declaration itself and at a second assignment, which declares nothing.
	/// </summary>
	[Test]
	[Arguments("total = 1.5\nsay |total", "total as double @1,1")]
	[Arguments("total as decimal = 1\nsay |total", "total as decimal @1,1")]
	[Arguments("procedure f(count as int)\n\tsay |count\nend", "count as int @1,13")]
	[Arguments("do i = 1 to 3\n\tsay |i\nend", "i as int @1,4")]
	[Arguments("do name over [\"a\"]\n\tsay |name\nend", "name as string @1,4")]
	[Arguments("do (a, b) over [(1, \"x\")]\n\tsay |b\nend", "b as string @1,8")]
	[Arguments("try\n\traise \"x\"\ncatch e\n\tsay |e\nend", "e as Exception @3,7")]
	[Arguments("(a, b) = (1, \"x\")\nsay |b", "b as string @1,5")]
	[Arguments("if int.TryParse(\"1\", out n) then say |n", "n as int @1,26")]
	[Arguments("parse value \"a b\" with first rest\nsay |rest", "rest as string @1,30")]
	[Arguments("f = lam (x as int) to |x + 1", "x as int @1,10")]
	[Arguments("readonly top = 3\nsay |top", "top as int (read-only) @1,10")]
	[Arguments("Invoke = lam (x as int) to x + 1\nsay |Invoke(3)", "Invoke as Func of (int, int) @1,1")] // called through a method of that name
	[Arguments("|total = 1", "total as int @1,1")]
	[Arguments("n = 1\n|n = 2", "n as int @1,1")]
	[Arguments("n = 1\n|n += 2", "n as int @1,1")]
	[Arguments("n = 1\nsay $\"{n} {|n}\"", "n as int @1,1")]
	[Arguments("procedure f(|count as int)\nend", "count as int @1,13")]
	public async Task A_variable_has_its_type_and_the_place_that_makes_it(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>
	/// What is exposed is the variable it exposes, and is declared where that is: from the list, and from a use in the procedure, which the binder
	/// comes to before or after the top level. In an <c>interpret</c>'s list and a nested procedure's too.
	/// </summary>
	[Test]
	[Arguments("total = 1\nprocedure f() expose |total\nend", "total as int @1,1")]
	[Arguments("total = 1\nprocedure f() expose total\n\tsay |total\nend", "total as int @1,1")]
	[Arguments("procedure f() expose total\n\t(total, x) = (5, 6)\nend\ntotal = 1\nsay |total", "total as int @4,1")]
	[Arguments("procedure f() expose total\n\tdo total = 1 to 3; end\nend\ntotal = 1\nf()\nsay |total", "total as int @4,1")]
	[Arguments("f = lam () do\n\tn = 1\n\tg = lam () do\n\t\treturn |n\n\tend\nend", "n as int @2,2")]
	[Arguments("total = 1\ninterpret \"say 1\" expose |total", "total as int @1,1")]
	[Arguments("procedure f()\n\tn = 1\n\tg()\n\tprocedure g() expose |n\n\tend\nend", "n as int @2,2")]
	public async Task An_exposed_variable_is_the_one_outside(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>
	/// A procedure and a constant show their first line and lead to their name: where they are declared, called, given as a value, and after an
	/// <c>end</c>. The first line is as it is written, its constant's value with it.
	/// </summary>
	[Test]
	[Arguments("say |add(1)\nprocedure add(a as int) as int\n\treturn a\nend", "procedure add(a as int) as int @2,11")]
	[Arguments("call |add 1\nprocedure add(a as int)\nend", "procedure add(a as int) @2,11")]
	[Arguments("procedure |add(a as int)\nend", "procedure add(a as int) @1,11")]
	[Arguments("procedure add(a as int)\nend |add", "procedure add(a as int) @1,11")]
	[Arguments("f as Func of (int, int) = |add\nprocedure add(a as int) as int\n\treturn a\nend", "procedure add(a as int) as int @2,11")]
	[Arguments("constant Top = 10\nsay |Top + 1", "constant Top = 10 @1,10")]
	[Arguments("constant |Top = 10", "constant Top = 10 @1,10")]
	public async Task A_procedure_and_a_constant_show_their_first_line(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>
	/// The name of a block and that of an argument lead to what they name: a label, a loop's control variable, a parameter. A label wins where a loop has
	/// both, as the name it was given.
	/// </summary>
	[Test]
	[Arguments("a: do i = 1 to 2\n\tleave |a\nend a", "a: a label @1,1")]
	[Arguments("a: do i = 1 to 2\nend |a", "a: a label @1,1")]
	[Arguments("jump |b\nb:", "b: a label @2,1")]
	[Arguments("do i = 1 to 2\n\titerate |i\nend i", "i as int @1,4")]
	[Arguments("do i = 1 to 2\nend |i", "i as int @1,4")]
	[Arguments("f(|n: 1)\nprocedure f(n as int)\nend", "n as int @2,13")]
	public async Task The_name_of_a_block_or_an_argument_leads_to_it(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>
	/// What .NET declares is shown and leads nowhere. Of a method's overloads, the one the call chose is shown, here not the first, with the
	/// number of others; an extension method as it is called. A tuple's element has the name the script gave it, and an enum's member stands alone where
	/// its type is known. A type is shown in full, in every place one may stand, a generic one by its own type arguments.
	/// </summary>
	[Test]
	[Arguments("say \"a\".|Length", "string.Length as int (read-only)")]
	[Arguments("say \"abc\".|Substring(1, 2)", "string.Substring(startIndex as int, length as int) as string (+1 overload)")]
	[Arguments("xs = [1, 2]\nsay xs.|First()", "First() as int (+1 overload), an extension method of Enumerable")]
	[Arguments("say Math.|PI", "Math.PI as double (read-only)")]
	[Arguments("say |Math.PI", "class System.Math")]
	[Arguments("p = (x: 1, name: \"a\")\nsay p.|name", "name as string, an element of a tuple")]
	[Arguments("d as DayOfWeek = |Monday", "DayOfWeek.Monday as DayOfWeek (read-only)")]
	[Arguments("d = DayOfWeek.|Monday", "DayOfWeek.Monday as DayOfWeek (read-only)")]
	[Arguments("n as |int = 1", "struct System.Int32")]
	[Arguments("xs as |List of int = null", "class System.Collections.Generic.List of T")]
	[Arguments("xs = |List of int()", "class System.Collections.Generic.List of T")]
	[Arguments("xs as List of |DateTime = null", "struct System.DateTime")]
	[Arguments("sb = |StringBuilder()", "class System.Text.StringBuilder")]
	[Arguments("sb = System.|Text.StringBuilder()", "namespace System.Text")]
	[Arguments("sb = System.Text.|StringBuilder()", "class System.Text.StringBuilder")]
	[Arguments("x as object = 1\nsay x is |string", "class System.String")]
	[Arguments("d as dynamic = 1\nsay d.|Foo", "Foo as dynamic, found when the script runs")]
	[Arguments("say |args.Length", "args as array of string, the script's arguments")]
	[Arguments("say |script.path", "script: its path and its folder")]
	public async Task What_dotnet_declares_is_shown_in_full(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>The members of a host's own type, an event among them, and a name the host exposes, which no script declares.</summary>
	[Test]
	public async Task What_the_host_gives_is_shown()
	{
		var engine = new ReqqEngine();
		engine.Allow(typeof(Host));
		engine.Expose("app", new Host());
		await Assert.That(Describe("say |app.Name", engine)).IsEqualTo("app as Host, exposed by the host");
		await Assert.That(Describe("say app.|Name", engine)).IsEqualTo("Host.Name as string");
		await Assert.That(Describe("app.|Changed += lam (s, e) to say(1)", engine)).IsEqualTo("Host.Changed as EventHandler, an event");
	}

	/// <summary>A delegate's own methods show the overload that was called, as any method does: only its <c>Invoke</c>, which a call of the delegate itself uses, is different.</summary>
	[Test]
	public async Task A_delegates_own_method_shows_the_overload_called()
	{
		var engine = new ReqqEngine();
		engine.Allow(typeof(Delegate));
		const string made = "f = lam (x as int) to x + 1\n";
		await Assert.That(Describe(made + "g = Delegate.|Combine(f, f)", engine)).StartsWith("Delegate.Combine(a as Delegate, b as Delegate) as Delegate (");
		await Assert.That(Describe(made + "g = Delegate.|Combine(f, f, f)", engine)).StartsWith("Delegate.Combine(delegates as ");
		await Assert.That(Describe(made + "say f.|Invoke(1)", engine)).IsEqualTo("Func of (int, int).Invoke(arg as int) as int");
	}

	/// <summary>A <c>use</c> shows what it names, the namespace and the type in it, and, taken for a grant, so does the rest of the script.</summary>
	[Test]
	public async Task A_use_shows_what_it_names()
	{
		await Assert.That(Describe("use System.|IO.File", grantUses: true)).IsEqualTo("namespace System.IO");
		await Assert.That(Describe("use System.IO.|File", grantUses: true)).IsEqualTo("class System.IO.File");
		await Assert.That(Describe("use System.IO.File\nsay |File.Exists(\"x\")", grantUses: true)).IsEqualTo("class System.IO.File");
	}

	/// <summary>
	/// A script with errors, as one being typed has: a call no overload fits still says what is called, a constant assigned to is still
	/// that constant, and an error elsewhere hides nothing. A name of nothing means nothing.
	/// </summary>
	[Test]
	[Arguments("say \"abc\".|Substring(\"x\")", "string.Substring(startIndex as int) as string (+1 overload)")]
	[Arguments("constant Top = 1\n|Top = 2", "constant Top = 1 @1,10")]
	[Arguments("say totl\nn = 1\nsay |n +", "n as int @2,1")]
	[Arguments("say |totl", "nothing")]
	public async Task An_error_hides_no_more_than_it_must(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>A keyword, an operator, a number, and a name in a string or a comment are no words with a meaning, nor is a blank between two.</summary>
	[Test]
	[Arguments("n = 1\n|say n")]
	[Arguments("n = 1\nsay n |+ 1")]
	[Arguments("n = |1")]
	[Arguments("n = 1\nsay \"|n\"")]
	[Arguments("n = 1 -- |n")]
	[Arguments("n = 1 | -- x")]
	public async Task What_is_no_name_means_nothing(string script) => await Assert.That(Describe(script)).IsEqualTo("nothing");

	/// <summary>
	/// The place asked for counts UTF-16 characters, as do the places given back: the flag before the name is four of them and more bytes. A place
	/// right after a word is still in it, where a caret is after typing it.
	/// </summary>
	[Test]
	public async Task Places_count_UTF_16_characters()
	{
		var word = Word("s = \"é🏴\"; total = 1\nsay \"é🏴\" tot|al")!;
		await Assert.That($"{word.Place} to {word.Place.EndColumn}").IsEqualTo("(2,11) to 16");
		await Assert.That($"{word.Definition} to {word.Definition!.EndColumn}").IsEqualTo("(1,12) to 17");
		await Assert.That(Describe("n = 1\nsay n|")).IsEqualTo("n as int @1,1");
	}

	/// <summary>
	/// What a module declares is found in the module's file, with the lines counted there: from the script that requires it. The binder has the text of
	/// both as one.
	/// </summary>
	[Test]
	public async Task A_modules_procedure_is_declared_in_its_file()
	{
		var engine = new ReqqEngine { Modules = (name, _) => new(name, "constant one = 1\nprocedure twice(n as int) as int\n\treturn n * 2\nend") };
		var word = Word("requires \"m.reqq\"\nsay |twice(one)", engine)!;
		await Assert.That(word.Detail).IsEqualTo("procedure twice(n as int) as int");
		await Assert.That(word.Definition!.ToString()).IsEqualTo("m.reqq(2,11)");
	}

	/// <summary>
	/// A lambda is bound once for each overload that could take it. What the last try with a type saw counts, not one that had none:
	/// <c>n</c> is a string here, as the list's elements are.
	/// </summary>
	[Test]
	public async Task A_lambdas_parameter_has_the_type_the_call_gives_it()
	{
		await Assert.That(Describe("names = [\"Ada\"]\nsay names.Where(lam n to |n.Length > 2)")).IsEqualTo("n as string @2,21");
		await Assert.That(Describe("names = [\"Ada\"]\nsay names.Where(lam n to n.|Length > 2)")).IsEqualTo("string.Length as int (read-only)");
	}

	/// <summary>
	/// Every name in the samples and in the conformance cases without errors means something, and what its color says (<see cref="ReqqEngine.Classify"/>): the
	/// binder says both, in places of their own, so one that says the first and forgets the second is found here. Those scripts use every
	/// part of the language, so also what nobody thought of for a test of its own.
	/// </summary>
	/// <remarks>
	/// Left out is what has no meaning to show: trace settings, address environments, the names of a .NET method's arguments and of a tuple's
	/// elements where they are given, <c>array</c>, which is a keyword, and the letters in <c>use … of (K, V)</c>. Each question compiles
	/// the script, so a word that comes again after the same word in the same script is asked for once.
	/// </remarks>
	[Test]
	public async Task Every_name_in_a_script_means_something()
	{
		var root = EditorGrammarTests.RepositoryRoot();
		var files = new[] { "samples", "tests/Reqq.Conformance/cases" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.reqq", SearchOption.AllDirectories));
		var compared = 0;
		var missing = new System.Collections.Concurrent.ConcurrentBag<string>();
		Parallel.ForEach(files, file =>
		{
			var engine = new ReqqEngine { Modules = ModuleResolvers.Files() };
			engine.AllowEverything();
			var source = File.ReadAllText(file);
			var pieces = engine.Classify(source, out var check, file, grantUses: true);
			if (check.Diagnostics.Any(d => d.Severity == ScriptSeverity.Error))
				return;
			Interlocked.Increment(ref compared);
			var asked = new HashSet<(string, ScriptTextKind, string)>();
			var name = "";
			foreach (var piece in pieces)
			{
				var before = name;
				name = source.Substring(piece.Start, piece.Length);
				if (piece.Kind is not (ScriptTextKind.Name or ScriptTextKind.Constant or ScriptTextKind.Procedure or ScriptTextKind.Type or ScriptTextKind.Namespace or ScriptTextKind.Member or ScriptTextKind.Method))
					continue;
				if (!asked.Add((name, piece.Kind, before)))
					continue;
				var detail = engine.Describe(source, piece.Start, file, grantUses: true)?.Detail;
				var fits = detail is not null && piece.Kind switch
				{
					ScriptTextKind.Constant => detail.StartsWith("constant "),
					ScriptTextKind.Procedure => detail.Contains("procedure "),
					ScriptTextKind.Namespace => detail.StartsWith("namespace "),
					ScriptTextKind.Type => detail.Split(' ')[0] is "class" or "struct" or "enum" or "interface" or "delegate" or "dynamic:",
					_ => true,
				};
				var isLeftOut = detail is null && piece.Kind switch
				{
					ScriptTextKind.Name => Regex.IsMatch(source[..piece.Start], @"\b(trace|address)[ \t]+\??$") || Regex.IsMatch(source[(piece.Start + piece.Length)..], @"\A[ \t]*(:|as\b)"),
					ScriptTextKind.Type => name is "array" or "K" or "V" or "T",
					_ => false,
				};
				if (!fits && !isLeftOut)
					missing.Add($"{Path.GetFileName(file)}({source.AsSpan(0, piece.Start).Count('\n') + 1}) {piece.Kind} {name}: {detail}");
			}
		});
		await Assert.That(compared).IsGreaterThan(200); // were the files not found, nothing would be missing either
		if (!missing.IsEmpty)
			Assert.Fail(string.Join("\n", missing.Order())); // all of them, which IsEmpty would cut short
	}

	/// <summary>
	/// The outline has the procedures and constants in the order they are written, those in a procedure under it, each with the place of the
	/// whole and of its name, which an editor needs to be inside the first. An unfinished script has one too, and a module's are left out.
	/// </summary>
	[Test]
	public async Task The_outline_is_what_the_script_declares()
	{
		const string script = "requires \"m.reqq\"\nconstant Top = 10\nsay )\nprocedure outer(n as int) as int\n\tconstant In = 1\n\treturn inner()\n\tprocedure inner() as int\n\t\treturn 1\n\tend\nend outer\nasync procedure last()\nend";
		var items = new ReqqEngine { Modules = (_, _) => throw new InvalidOperationException("asked for a module") }.Outline(script);
		await Assert.That(string.Join("\n", items.Select(i => Show(i)))).IsEqualTo("""
			Constant Top (2,1)-(2,18) name (2,10): constant Top = 10
			Procedure outer (4,1)-(10,10) name (4,11): procedure outer(n as int) as int
			  Constant In (5,2)-(5,17) name (5,11): constant In = 1
			  Procedure inner (7,2)-(9,5) name (7,12): procedure inner() as int
			Procedure last (11,1)-(12,4) name (11,17): async procedure last()
			""");

		static string Show(ScriptOutlineItem item, string indent = "") =>
			$"{indent}{item.Kind} {item.Name} {item.Place}-({item.Place.EndLine},{item.Place.EndColumn}) name {item.NamePlace}: {item.Detail}"
			+ string.Concat(item.Items.Select(i => "\n" + Show(i, indent + "  ")));
	}
}
