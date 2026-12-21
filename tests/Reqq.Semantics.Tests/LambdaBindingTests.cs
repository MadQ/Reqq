using Reqq.Semantics.Symbols;
using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// How the binder types lambdas and finds what they capture (.NET interop §2, <i>Lambdas and
/// delegates</i>): what the conformance cases cannot show from a program's output, which is the
/// type a lambda gets, which variables end up shared, and which mistakes are reported where.
/// </summary>
public class LambdaBindingTests
{
	/// <summary>
	/// A lambda assigned to a new variable has its natural type, as in C# 10: a <c>Func</c> of its
	/// parameter types and the type its body gives, or an <c>Action</c> when the body gives none.
	/// The return type is inferred as a procedure's is, from the expression or the first
	/// <c>return</c>. A <c>dynamic</c> parameter or result is an <c>object</c> to .NET, so it is
	/// one in the delegate type (the lambda itself still treats it as <c>dynamic</c>).
	/// </summary>
	/// <remarks>
	/// The inputs cover each shape: an expression body, no parameters, a block that returns
	/// nothing, a block whose type comes from its first <c>return</c> (<c>long</c>, not the
	/// <c>int</c> of the later one, which converts), and <c>dynamic</c> both ways.
	/// </remarks>
	[Test]
	[Arguments("f = lam (x as int) to x * 2", "Func of (int, int)")]
	[Arguments("f = lam () to \"ahoy\"", "Func of string")]
	[Arguments("f = lam (s as string) do\nsay s\nend", "Action of string")]
	[Arguments("f = lam (b as bool) do\nif b then return 5000000000\nreturn 1\nend", "Func of (bool, long)")]
	[Arguments("f = lam (d as dynamic) to d", "Func of (dynamic, dynamic)")]
	public async Task A_lambda_with_typed_parameters_has_a_natural_type(string source, string type) =>
		await Assert.That(TypeOf(source)).IsEqualTo(type);

	/// <summary>
	/// A variable a lambda uses is captured, and only that one: in a procedure it is marked to live
	/// in a cell (<see cref="VariableSymbol.IsCaptured"/>), and the lambda lists it among its
	/// captures; a variable of the procedure the lambda does not use stays an ordinary local. A
	/// top-level variable is not captured but hoisted, as <c>expose</c> hoists one, since every
	/// method of the script already reaches it.
	/// </summary>
	/// <remarks>
	/// <c>step</c> (a parameter) and <c>count</c> are used by the lambda, <c>unused</c> is not;
	/// <c>base</c> is a top-level variable used by a top-level lambda.
	/// </remarks>
	[Test]
	public async Task Only_the_variables_a_lambda_uses_are_captured()
	{
		var program = Bind("""
			base = 1
			g = lam () to base
			f = make(2)
			procedure make(step as int)
				count = 0
				unused = 0
				return lam () do
					count += step
					return count
				end
			end
			""");
		await Assert.That(program.Diagnostics.Count).IsEqualTo(0);

		var make = program.Procedures.Single(p => p.Name == "make");
		var captured = string.Join(" ", make.Variables.Where(v => v.IsCaptured).Select(v => v.Name));
		await Assert.That(captured).IsEqualTo("step count");

		var top = program.Variables.Single(v => v.Name == "base");
		await Assert.That(top.IsHoisted).IsTrue();
		await Assert.That(top.IsCaptured).IsFalse();
	}
	/// <summary>
	/// A lambda that calls a procedure is not using a variable that has the procedure's name: the
	/// call only looks to see whether that variable is a delegate, which would win over the
	/// procedure, and an <c>int</c> is not. So the variable is not captured, and stays an ordinary
	/// local, rather than living in a cell for nothing.
	/// </summary>
	/// <remarks>
	/// In <c>make</c>, <c>twice</c> is an <c>int</c> variable and also the name of a procedure the
	/// lambda calls. The lambda uses <c>step</c>, which is captured, as the control that shows the
	/// lambda's captures are recorded at all.
	/// </remarks>
	[Test]
	public async Task Calling_a_procedure_does_not_capture_a_variable_of_its_name()
	{
		var program = Bind("""
			f = make(2)
			procedure make(step as int)
				twice = 0
				return lam () to twice(step)
			end
			procedure twice(n as int)
				return n * 2
			end
			""");
		await Assert.That(program.Diagnostics.Count).IsEqualTo(0);

		var make = program.Procedures.Single(p => p.Name == "make");
		var captured = string.Join(" ", make.Variables.Where(v => v.IsCaptured).Select(v => v.Name));
		await Assert.That(captured).IsEqualTo("step");
	}


	/// <summary>
	/// Nothing shadows in Reqq (language design §7), lambdas included: a parameter cannot repeat a
	/// name the lambda can see (a top-level variable, a procedure's variable) or another parameter,
	/// RQ0104 each. A name a block lambda assigns first is its own, so it is unknown after the lambda
	/// (RQ0100).
	/// </summary>
	[Test]
	[Arguments("x = 1\nf = lam (x as int) to x", "RQ0104")]
	[Arguments("f = lam (a as int, a as int) to a", "RQ0104")]
	[Arguments("procedure p()\nn = 1\nf = lam (n as int) to n\nend", "RQ0104")]
	[Arguments("f = lam () do\ny = 1\nend\nsay y", "RQ0100")]
	public async Task Lambda_names_do_not_shadow_and_do_not_leak(string source, string ids) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo(ids);

	/// <summary>
	/// A block lambda is a body of its own: <c>leave</c> cannot reach a loop outside it (RQ0115),
	/// nor <c>jump</c> a label outside it (RQ0120), and in a lambda that returns a value a bare
	/// <c>return</c> is RQ0113 and a path without one RQ0124, as in a procedure.
	/// </summary>
	/// <remarks>
	/// The last two lambdas are typed <c>Func of int</c> by their declarations, so they must give an
	/// <c>int</c>. The bare <c>return</c> still ends its path, so that lambda is RQ0113 alone, as the
	/// same procedure would be.
	/// </remarks>
	[Test]
	[Arguments("do forever\nf = lam () do\nleave\nend\nend", "RQ0115")]
	[Arguments("top:\nf = lam () do\njump top\nend", "RQ0120")]
	[Arguments("f as Func of int = lam () do\nreturn\nend", "RQ0113")]
	[Arguments("f as Func of int = lam () do\nnop\nend", "RQ0124")]
	public async Task A_block_lambda_is_a_body_of_its_own(string source, string ids) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo(ids);

	/// <summary>
	/// Overload resolution binds a lambda on trial against each candidate, and takes back what the
	/// trials report. With a single candidate, an error in the lambda's body is reported once, by
	/// the conversion to that candidate's delegate type, and not as "no overload" (RQ0130): here
	/// <c>int</c> has no <c>Nope</c> (RQ0129). With several, a lambda that fits one is no error at
	/// all, though it fails the others (List's <c>FindIndex</c> with a <c>Predicate</c> only).
	/// </summary>
	[Test]
	[Arguments("items = List of int()\nitems.ForEach(lam n do\nsay n.Nope\nend)", "RQ0129")]
	[Arguments("items = List of int()\nsay items.FindIndex(lam n to n > 1)", "")]
	[Arguments("items = List of int()\nsay items.FindIndex(0, lam n to n.Nope)", "RQ0129")]
	public async Task Trial_binding_reports_only_the_lambda_errors_that_stand(string source, string ids) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo(ids);
}
