using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// Procedures: hoisting, signatures, calls, return type inference and <c>expose</c>
/// (language design §7 and the binder decisions of 2026-12-08).
/// </summary>
public class ProcedureBindingTests
{
	/// <summary>
	/// Procedures are hoisted: a call before the procedure binds, with its arguments converted to the
	/// parameter types and left-out ones filled in with their defaults.
	/// </summary>
	[Test]
	public async Task Calls_before_the_procedure_bind() =>
		await Assert.That(TopLevel("say greet(\"Ada\")\nprocedure greet(name as string, mark = \"!\")\nreturn \"Hi\" name || mark\nend"))
			.IsEqualTo("(say (call greet string:\"Ada\" string:\"!\"))");

	/// <summary>
	/// A parameter takes the type of its default; with neither a type nor a default it is an error
	/// that suggests <c>as Type</c> or <c>as dynamic</c> (decision A). A default must be a constant,
	/// and a parameter without one cannot follow a parameter with one.
	/// </summary>
	[Test]
	public async Task Parameter_rules()
	{
		await Assert.That(DiagnosticIds("procedure log(message)\nend")).IsEqualTo("RQ0103");
		await Assert.That(Messages("procedure log(message)\nend")).Contains("'message as dynamic'");
		await Assert.That(DiagnosticIds("procedure f(a = 1, b as int)\nend")).IsEqualTo("RQ0126");
		await Assert.That(DiagnosticIds("procedure f(a as int, a as int)\nend")).IsEqualTo("RQ0104");
		await Assert.That(DiagnosticIds("procedure f(a = g())\nend\nprocedure g as int\nreturn 1\nend")).IsEqualTo("RQ0125");
	}

	/// <summary>
	/// Calls are checked against the signature: the argument count (with the range when there are
	/// defaults), the argument types, the procedure's existence.
	/// </summary>
	[Test]
	public async Task Call_errors()
	{
		await Assert.That(Messages("f(1, 2, 3)\nprocedure f(a as int, b = 2)\nend")).IsEqualTo("RQ0111: 'f' takes 1 to 2 arguments.");
		await Assert.That(DiagnosticIds("f(\"x\")\nprocedure f(a as int)\nend")).IsEqualTo("RQ0102");
		await Assert.That(DiagnosticIds("nothere(1)")).IsEqualTo("RQ0110");
		await Assert.That(DiagnosticIds("procedure f\nend\nprocedure f\nend")).IsEqualTo("RQ0112");
	}

	/// <summary>
	/// <c>call f a, b</c> is the same call as <c>f(a, b)</c>, its result discarded, so a procedure
	/// that returns a value can be called both ways.
	/// </summary>
	[Test]
	public async Task Call_instruction_is_the_same_call() =>
		await Assert.That(TopLevel("call f 1, 2\nf(1, 2)\nprocedure f(a as int, b as int)\nreturn a + b\nend"))
			.IsEqualTo("(call f int:1 int:2) | (call f int:1 int:2)");

	/// <summary>
	/// The return type is inferred from the first <c>return value</c>; later ones convert to it.
	/// No <c>return value</c> means the procedure returns nothing, and using its result is an error.
	/// </summary>
	[Test]
	public async Task Return_type_inference()
	{
		await Assert.That(TypeOf("x = f()\nprocedure f\nreturn 1\nend")).IsEqualTo("int");
		await Assert.That(Body("procedure f(c as bool)\nif c then return 1L\nreturn 2\nend", "f"))
			.IsEqualTo("(if c (return long:1)) | (return long:2)");
		await Assert.That(DiagnosticIds("procedure f(c as bool)\nif c then return 1\nreturn \"a\"\nend")).IsEqualTo("RQ0102");
		await Assert.That(DiagnosticIds("x = f()\nprocedure f\nsay 1\nend")).IsEqualTo("RQ0118");
	}

	/// <summary>
	/// Recursion works once the type is known: a base case's <c>return</c> before the recursive call
	/// gives it. A call that needs the type before any <c>return</c> has given it is an error asking
	/// for <c>as Type</c> (decision C).
	/// </summary>
	[Test]
	public async Task Recursion_and_cycles()
	{
		await Assert.That(DiagnosticIds("procedure fact(n as int)\nif n <= 1 then return 1\nreturn n * fact(n - 1)\nend")).IsEqualTo("");
		await Assert.That(DiagnosticIds("procedure fact(n as int)\nif n > 1 then return n * fact(n - 1)\nreturn 1\nend")).IsEqualTo("RQ0114");
		await Assert.That(DiagnosticIds("procedure fact(n as int) as int\nif n > 1 then return n * fact(n - 1)\nreturn 1\nend")).IsEqualTo("");
	}

	/// <summary>
	/// <c>return f()</c> of a call that returns nothing, in a procedure that returns nothing, calls
	/// and returns (§7); in a procedure that returns a value it is an error, as is a value returned
	/// from a procedure declared to return nothing... which Reqq cannot declare, so the case is a
	/// bare <c>return</c> where a value is due. The tree's comparison reads <c>p</c> as text,
	/// <c>p otherwise ""</c>, since a null string compares as <c>""</c> (language design §5).
	/// </summary>
	[Test]
	public async Task Returning_a_void_call()
	{
		await Assert.That(Body("procedure save(p as string)\nif p = \"\" then return warn(\"no path\")\nend\nprocedure warn(m as string)\nsay m\nend", "save"))
			.IsEqualTo("(if (= string (otherwise string p string:\"\") string:\"\") (block (call warn string:\"no path\") (return)))");
		await Assert.That(DiagnosticIds("procedure f as int\nreturn\nend")).IsEqualTo("RQ0113");
		await Assert.That(DiagnosticIds("procedure f(c as bool)\nif c then return\nreturn 1\nend")).IsEqualTo("RQ0113");
	}

	/// <summary>
	/// A procedure that returns a value must not reach its <c>end</c>; the check is conservative
	/// (both branches of an <c>if</c>, every case and an <c>otherwise</c> of a <c>select</c>, a
	/// <c>do forever</c> with no <c>leave</c>).
	/// </summary>
	[Test]
	public async Task All_paths_return()
	{
		await Assert.That(DiagnosticIds("procedure f(c as bool)\nif c then return 1\nend")).IsEqualTo("RQ0124");
		await Assert.That(DiagnosticIds("procedure f(c as bool)\nif c then return 1\nelse return 2\nend")).IsEqualTo("");
		await Assert.That(DiagnosticIds("procedure f\ndo forever\nreturn 1\nend\nend")).IsEqualTo("");
		await Assert.That(DiagnosticIds("procedure f\ndo forever\nleave\nend\nreturn 1\nend")).IsEqualTo("");
	}

	/// <summary>
	/// A procedure sees no top-level variable it does not expose; an exposed one is the same
	/// variable (shared storage, decision D) and is marked hoisted. Exposing a name the top level
	/// never declares or assigns is an error.
	/// </summary>
	[Test]
	public async Task Expose()
	{
		await Assert.That(DiagnosticIds("total = 0\nprocedure add\ntotal += 1\nend")).IsEqualTo("RQ0100");
		var program = Bind("total = 0\ncount = 0\nadd()\nprocedure add expose total\ntotal += 1\nend");
		await Assert.That(program.Diagnostics.Count).IsEqualTo(0);
		await Assert.That(program.Variables.Single(v => v.Name == "total").IsHoisted).IsTrue();
		await Assert.That(program.Variables.Single(v => v.Name == "count").IsHoisted).IsFalse();
		await Assert.That(ReferenceEquals(program.Procedures[0].Exposed[0], program.Variables[0])).IsTrue();
		await Assert.That(DiagnosticIds("procedure add expose total\ntotal = 1\nend")).IsEqualTo("RQ0117");
	}

	/// <summary>
	/// A procedure bound early, because a call needs its inferred return type, may assign an exposed
	/// variable before the top level does; the top level then finds it typed, and the program binds.
	/// </summary>
	[Test]
	public async Task Expose_before_the_top_level_assigns() =>
		await Assert.That(DiagnosticIds("x = f()\ntotal = 5\nprocedure f expose total\ntotal = 1\nreturn total\nend")).IsEqualTo("");
}
