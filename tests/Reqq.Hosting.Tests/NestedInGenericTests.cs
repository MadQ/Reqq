namespace Reqq.Hosting.Tests;

/// <summary>A host's type with one type parameter, for <see cref="NestedInGenericTests"/>: its <see cref="Lid{TOwn}"/> has a second.</summary>
public class Crate<T>
{
	public class Lid<TOwn>;

	/// <summary>Takes no arguments of its own, so <c>Crate.Label of T</c>.</summary>
	public class Label
	{
		public string Text => typeof(T).Name;
	}

	public enum Size { Small, Large }

	public class Strict<TOwn> where TOwn : struct;
}

/// <summary>A host's type whose name starts with a small letter, as .NET's never do.</summary>
#pragma warning disable CS8981 // only lowercase letters: that is the point
public class crate<T>
{
	public class label
	{
		public string Text => typeof(T).Name;
	}
}
#pragma warning restore CS8981

/// <summary>The same name with two type parameters. Its <see cref="Lid"/> has none, and so also takes two in all.</summary>
public class Crate<T1, T2>
{
	public class Lid;
}

/// <summary>
/// Types nested in a host's own generic types, <c>Crate.Label of int</c> (#37), where .NET's own types have no example: two
/// that the same name and number of type arguments fit, an enum, a constraint, and grants by the host's C#. The
/// conformance cases <c>generics/nested-in-generic*</c>, <c>grants/nested-in-generic*</c> and <c>use/nested-in-generic*</c>
/// have the rest, on every tier.
/// </summary>
public class NestedInGenericTests
{
	static ReqqEngine Engine(StringWriter output, params Type[] granted)
	{
		var engine = new ReqqEngine { Output = output };
		engine.Allow(granted);
		return engine;
	}

	/// <summary>
	/// The arguments come after the whole name, so <c>Crate.Lid of (int, int)</c> is <c>Crate&lt;int&gt;.Lid&lt;int&gt;</c> and
	/// <c>Crate&lt;int, int&gt;.Lid</c> alike. That is RQ0132, which names both, and never a silent choice of one. With
	/// only one of the two outer types granted there is one meaning, and the script runs.
	/// </summary>
	[Test]
	public async Task Two_types_the_name_and_the_count_both_fit_are_ambiguous()
	{
		const string script = "x as object = Crate.Lid of (int, int)()\nsay x is null";
		var both = Engine(new(), typeof(Crate<>), typeof(Crate<,>)).Run(script);
		await Assert.That(both.Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0132" });
		await Assert.That(both.Diagnostics[0].Message).Contains("Crate`1+Lid`1").And.Contains("Crate`2+Lid");

		var output = new StringWriter { NewLine = "\n" };
		await Assert.That(Engine(output, typeof(Crate<,>)).Run(script).Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("False\n");
	}

	/// <summary>
	/// A nested type granted on its own is made and used by its simple path and its full one, while the outer type stays closed:
	/// making a <c>Crate of int</c> is an error. The type argument <c>T</c> of the outer type is the one the script gave, which
	/// <c>Text</c> shows.
	/// </summary>
	[Test]
	public async Task A_grant_of_the_nested_type_alone_does_not_open_the_outer_one()
	{
		var output = new StringWriter { NewLine = "\n" };
		var engine = Engine(output, typeof(Crate<>.Label));
		await Assert.That(engine.Run("say Crate.Label of int().Text\nsay Reqq.Hosting.Tests.Crate.Label of string().Text").Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("Int32\nString\n");
		await Assert.That(engine.Run("x = Crate of int()").Diagnostics).IsNotEmpty();
	}

	/// <summary>
	/// A type the host denied stays closed under its new name, though the type it is in is granted: naming more types must
	/// not open any. The error is RQ0133, and nothing is offered to grant, as the host knows.
	/// </summary>
	[Test]
	public async Task A_denied_nested_type_stays_closed()
	{
		var engine = Engine(new(), typeof(Crate<>));
		engine.Deny(typeof(Crate<>.Label));
		var result = engine.Run("x as Crate.Label of int\ny = Crate.Label of int()\nz as Reqq.Hosting.Tests.Crate.Label of int");
		await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0133", "RQ0133", "RQ0133" });
		await Assert.That(result.MissingGrants).IsEmpty();
	}

	/// <summary>
	/// An enum in a generic type is generic too, to .NET. It is a variable's type as any other, its members are found where it is
	/// expected, and a message names it with the type arguments, which the names of other enums do not have.
	/// </summary>
	[Test]
	public async Task An_enum_nested_in_a_generic_type_can_be_named()
	{
		var output = new StringWriter { NewLine = "\n" };
		var engine = Engine(output, typeof(Crate<>));
		await Assert.That(engine.Run("s as Crate.Size of int = Large\nsay s (s is Small)").Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("Large False\n");
		await Assert.That(engine.Run("s as Crate.Size of int = \"x\"").Diagnostics[0].Message).Contains("to Crate.Size of int");
	}

	/// <summary>A type argument the nested type's own constraint refuses is RQ0142, as for any generic type: <c>string</c> is no struct.</summary>
	[Test]
	public async Task A_constraint_is_checked()
	{
		var engine = Engine(new(), typeof(Crate<>));
		await Assert.That(engine.Run("x as Crate.Strict of (string, int)").Diagnostics).IsEmpty();
		await Assert.That(engine.Run("x as Crate.Strict of (int, string)").Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0142" });
	}

	/// <summary>
	/// The binder passes over small letters where it can, as .NET's own types have none. A host's type may: it is named and made
	/// like any other. A variable of the name still wins, and its member is what the script gets.
	/// </summary>
	[Test]
	public async Task A_type_may_start_with_a_small_letter()
	{
		var output = new StringWriter { NewLine = "\n" };
		var engine = Engine(output, typeof(crate<>));
		await Assert.That(engine.Run("x as crate.label of int = crate.label of int()\nsay x.Text\ncrate = \"abc\"\nsay crate.Length").Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("Int32\n3\n");
	}

	/// <summary>
	/// With everything allowed there is no grant to find the outer type by, only .NET's own index of names, and the types are
	/// found by it: <c>ImmutableArray</c> is in no safe core.
	/// </summary>
	[Test]
	public async Task They_are_found_where_everything_is_allowed()
	{
		var output = new StringWriter { NewLine = "\n" };
		var engine = Engine(output);
		engine.AllowEverything();
		await Assert.That(engine.Run("b as ImmutableArray.Builder of int = ImmutableArray.CreateBuilder of int()\nb.Add(1)\nsay b.Count").Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("1\n");
	}
}
