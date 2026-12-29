namespace Reqq.Hosting.Tests;

/// <summary>
/// What <see cref="ReqqEngine.DescribeCall"/> says of the call around a place, for an editor's help with its arguments (language design §13, <i>Editors</i>).
/// </summary>
/// <remarks>
/// The caret is written into each script as <c>|</c> and taken out by <see cref="Call"/>. The answer is written as the marked signature, with the marked parameter between
/// <c>«</c> and <c>»</c>, which also checks its place in the text. No mocks: a real engine, with the safe core granted.
/// </remarks>
public class DescribeCallTests
{
	const string Add = "\nprocedure add(a as int, b as int = 2) as int\n\treturn a + b\nend";

	static ScriptCall? Call(string script, ReqqEngine? engine = null)
	{
		var at = script.IndexOf('|');
		return (engine ?? new ReqqEngine()).DescribeCall(script.Remove(at, 1), at);
	}

	static string Describe(string script, ReqqEngine? engine = null)
	{
		if (Call(script, engine) is not { } call)
			return "nothing";
		var signature = call.Signatures[call.Current];
		if (signature.Current is not { } current)
			return signature.Text;
		var parameter = signature.Parameters[current];
		return signature.Text.Insert(parameter.Start + parameter.Length, "»").Insert(parameter.Start, "«");
	}

	/// <summary>
	/// The argument the caret is in is counted by the commas of this call alone: not those of a call, an array or a tuple in it, nor one in a string. Both edges of the
	/// brackets belong to the call, and outside them there is none. A named argument marks its parameter, wherever it stands, and one too many marks nothing.
	/// </summary>
	[Test]
	[Arguments("say add(|1, 2)", "add(«a as int», b as int = 2) as int")]
	[Arguments("say add(1,| 2)", "add(a as int, «b as int = 2») as int")]
	[Arguments("say add(1, 2|)", "add(a as int, «b as int = 2») as int")]
	[Arguments("say add([1, 2][0], |2)", "add(a as int, «b as int = 2») as int")]
	[Arguments("say add(\"a,b\".Length|, 2)", "add(«a as int», b as int = 2) as int")]
	[Arguments("say add(add(1, 2), |3)", "add(a as int, «b as int = 2») as int")]
	[Arguments("say add(b: |1, a: 2)", "add(a as int, «b as int = 2») as int")]
	[Arguments("say add(b: 1, a: |2)", "add(«a as int», b as int = 2) as int")]
	[Arguments("say add(1, 2, |3)", "add(a as int, b as int = 2) as int")]
	[Arguments("say $\"{add(1, |2)}\"", "add(a as int, «b as int = 2») as int")]
	[Arguments("say add|(1, 2)", "nothing")]
	[Arguments("say add(1, 2)|", "nothing")]
	[Arguments("say |1", "nothing")]
	public async Task The_argument_at_the_caret_is_marked(string script, string expected) =>
		await Assert.That(Describe(script + Add)).IsEqualTo(expected);

	/// <summary>
	/// A call that is still being written, which is when help is wanted: without its closing bracket the lines below, the procedure among them, would be its arguments. In
	/// brackets of another kind, in a string's hole, in another call, in the condition of an <c>if</c>, and in a word. Then a call that is closed, in brackets that are not,
	/// which hides the procedure as well; one in a block lambda, whose last bracket would close it; and one over several lines, which lacks nothing and must stay whole.
	/// </summary>
	[Test]
	[Arguments("say add(|", "add(«a as int», b as int = 2) as int")]
	[Arguments("say add(1, |", "add(a as int, «b as int = 2») as int")]
	[Arguments("say add(1,|)", "add(a as int, «b as int = 2») as int")]
	[Arguments("total = 1\nsay add(1, to|tal", "add(a as int, «b as int = 2») as int")]
	[Arguments("say add([1, 2|", "add(«a as int», b as int = 2) as int")]
	[Arguments("say Math.Abs(add(1, |", "add(a as int, «b as int = 2») as int")]
	[Arguments("say $\"{add(1, |}\"", "add(a as int, «b as int = 2») as int")]
	[Arguments("if add(1, | then say 1", "add(a as int, «b as int = 2») as int")]
	[Arguments("say Math.Abs(add(1, |2)", "add(a as int, «b as int = 2») as int")]
	[Arguments("say [\"é\", add(1, |2)", "add(a as int, «b as int = 2») as int")]
	[Arguments("call add (1), (|2", "add(a as int, «b as int = 2») as int")]
	[Arguments("say Math.Abs($\"{add(1, |2)}\"", "add(a as int, «b as int = 2») as int")]
	[Arguments("[1].ToList().ForEach(lam w do\n\tadd(w, |\nend)", "add(a as int, «b as int = 2») as int")]
	[Arguments("say Math.Abs(add(|1, $\"{2}{3}\".Length", "add(«a as int», b as int = 2) as int")]
	[Arguments("say add(\n\t1,\n\t|2\n)", "add(a as int, «b as int = 2») as int")]
	public async Task An_unfinished_call_has_help(string script, string expected) =>
		await Assert.That(Describe(script + Add)).IsEqualTo(expected);

	/// <summary>
	/// Where the missing bracket goes: after the string or the number the caret is in, not into it, and after the arguments that follow on the line, which say which overload it is.
	/// </summary>
	[Test]
	[Arguments("say add(\"hello wor|ld\".Length", "add(«a as int», b as int = 2) as int")]
	[Arguments("say add(\"hello wor|ld\"", "add(«a as int», b as int = 2) as int")]
	[Arguments("say add(1|.5", "add(«a as int», b as int = 2) as int")]
	[Arguments("say \"abc\".Substring(|1, 2", "Substring(«startIndex as int», length as int) as string")]
	public async Task The_missing_bracket_goes_after_the_arguments(string script, string expected) =>
		await Assert.That(Describe(script + Add)).IsEqualTo(expected);

	/// <summary>A comment after the arguments does not end an unclosed call: the next argument may come after it, on the line or on the one below. At the end of the script, where nothing else follows.</summary>
	[Test]
	[Arguments("say Math.Max(1, -- first\n\t|")]
	[Arguments("say Math.Max(1, /* b */ |")]
	public async Task A_comment_does_not_end_an_unclosed_call(string script) =>
		await Assert.That(Describe(script)).IsNotEqualTo("nothing");

	/// <summary>An unclosed call is not the caret's any more once something came after it that can't be an argument, such as the <c>then</c> of its <c>if</c>, or a new clause.</summary>
	[Test]
	[Arguments("if add(1 then say |2")]
	[Arguments("say add(1; say |2")]
	public async Task An_unclosed_call_ends_where_its_arguments_do(string script) =>
		await Assert.That(Describe(script + Add)).IsEqualTo("nothing");

	/// <summary>
	/// <c>call</c> without brackets: its arguments start after a blank and end with the line. With a blank before it, a bracket belongs to the first argument.
	/// </summary>
	[Test]
	[Arguments("call add |", "add(«a as int», b as int = 2) as int")]
	[Arguments("call add 1, |2", "add(a as int, «b as int = 2») as int")]
	[Arguments("call add 1, |", "add(a as int, «b as int = 2») as int")]
	[Arguments("call add (1), |2", "add(a as int, «b as int = 2») as int")]
	[Arguments("call add(1, |2)", "add(a as int, «b as int = 2») as int")]
	[Arguments("call add|", "nothing")]
	[Arguments("call add 1\n|", "nothing")]
	[Arguments("call add 1; say |2", "nothing")]
	public async Task A_call_instruction_has_help_too(string script, string expected) =>
		await Assert.That(Describe(script + Add)).IsEqualTo(expected);

	/// <summary>
	/// What .NET has: a method of a value and of a type, an extension method without the parameter the dot fills, a constructor, one of a generic type, a delegate under
	/// the name it has in the script, and a parameter array, which takes all that is left. The overload is the one the binder chose, with its type arguments.
	/// </summary>
	[Test]
	[Arguments("say \"abc\".Substring(1, |2)", "Substring(startIndex as int, «length as int») as string")]
	[Arguments("say Math.Max(1.5, |2.5)", "Max(val1 as double, «val2 as double») as double")]
	[Arguments("xs = [1, 2]\nsay xs.Take(|1)", "Take(«count as int») as IEnumerable of int")]
	[Arguments("sb = StringBuilder(|10)", "StringBuilder(«capacity as int»)")]
	[Arguments("xs = List of int(|10)", "List of int(«capacity as int»)")]
	[Arguments("twice = lam (n as int) to n * 2\nsay twice(|3)", "twice(«arg as int») as int")]
	[Arguments("say string.Join(\"-\", \"a\", \"b\", \"c\", |\"d\")", "Join(separator as string, «value as array of string») as string")]
	[Arguments("if int.TryParse(\"1\", out |n) then say n", "TryParse(s as string, «out result as int») as bool")]
	public async Task A_call_of_dotnet_shows_the_overload_it_is_of(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>
	/// A procedure as it is declared: a default value as it is written, a sign or a constant's name included, an <c>async</c> one with the task a call gives, and a return
	/// type that only its <c>return</c> says. A nullable value's own method, which the binder makes no call of, has help as well.
	/// </summary>
	[Test]
	[Arguments("f(|)\nprocedure f(a as int = -1)\nend", "f(«a as int = -1»)")]
	[Arguments("constant Top = 3\nf(|)\nprocedure f(a as int = Top)\nend", "f(«a as int = Top»)")]
	[Arguments("t = f(|1)\nasync procedure f(a as int) as int\n\treturn a\nend", "f(«a as int») as Task of int")]
	[Arguments("t = f(|1)\nasync procedure f(a as int)\nend", "f(«a as int») as Task")]
	[Arguments("say f(|1)\nprocedure f(a as int)\n\treturn \"x\"\nend", "f(«a as int») as string")]
	[Arguments("n as int? = null\nsay n.GetValueOrDefault(|5)", "GetValueOrDefault(«defaultValue as int») as int")]
	public async Task A_signature_is_as_it_is_declared(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>While the arguments fit no overload, the first with room for them is marked: <c>Substring</c> has one with one parameter and one with two, listed in that order.</summary>
	[Test]
	[Arguments("say \"abc\".Substring(|", 0)]
	[Arguments("say \"abc\".Substring(1, |", 1)]
	[Arguments("say \"abc\".Substring(length: |", 1)]
	[Arguments("say \"abc\".Substring(1, 2, 3, |", 0)]
	public async Task An_overload_with_room_is_marked(string script, int expected)
	{
		var call = Call(script)!;
		await Assert.That(call.Signatures.Select(s => s.Parameters.Count)).IsEquivalentTo([1, 2]);
		await Assert.That(call.Current).IsEqualTo(expected);
	}

	/// <summary>
	/// The call may be in a lambda, whose parameter gets its type from the call around it: the binder tries that once for each overload, some without a type. In the lines of
	/// a block lambda, the call it is given to is not the caret's: its help would stay open over all of them.
	/// </summary>
	[Test]
	[Arguments("words = [\"a\"]\nsay words.Where(lam w to w.Substring(1, |2) = \"\")", "Substring(startIndex as int, «length as int») as string")]
	[Arguments("words = [\"a\"]\nwords.ToList().ForEach(lam w do\n\tsay w|\nend)", "nothing")]
	public async Task A_call_in_a_lambda(string script, string expected) =>
		await Assert.That(Describe(script)).IsEqualTo(expected);

	/// <summary>A struct without arguments is its default value, not a constructor's call, yet the <c>(</c> just typed is where the help with its constructors opens.</summary>
	[Test]
	[Arguments("d = DateTime(|")]
	[Arguments("d = DateTime(|)")]
	public async Task A_struct_has_help_before_its_first_argument(string script) =>
		await Assert.That(Describe(script)).IsEqualTo("DateTime(«ticks as long»)");

	/// <summary>What has no parameters to show: a cast, a <c>dynamic</c> value's method, which is found when the script runs, and a name of nothing. An index is no call.</summary>
	[Test]
	[Arguments("say int(|1.5)")]
	[Arguments("d as dynamic = \"a\"\nsay d.Substring(|1)")]
	[Arguments("say nope(|1)")]
	[Arguments("xs = [1]\nsay xs[|0]")]
	public async Task Some_calls_have_none(string script) => await Assert.That(Describe(script)).IsEqualTo("nothing");

	/// <summary>A module's procedure has help, and a place that is not in the script is refused as in the other methods for editors.</summary>
	[Test]
	public async Task A_modules_procedure_and_a_wrong_place()
	{
		var engine = new ReqqEngine { Modules = (name, _) => name == "m" ? new ScriptModule("m.reqq", "procedure greet(name as string)\nend") : null };
		await Assert.That(Describe("requires \"m\"\ngreet(|", engine)).IsEqualTo("greet(«name as string»)");
		// On the last line, with no line break after it: the module's text, which follows the script's, has brackets and strings that are not the line's.
		var strings = new ReqqEngine { Modules = (_, _) => new ScriptModule("m.reqq", "procedure greet(name as string)\n\tsay $\"{name.Trim()} {name}\"\nend") };
		await Assert.That(Describe("requires \"m\"\ngreet($\"{greet(|}\"", strings)).IsEqualTo("greet(«name as string»)");
		await Assert.That(() => new ReqqEngine().DescribeCall("f()", 4)).Throws<ArgumentOutOfRangeException>();
	}
}
