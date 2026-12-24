namespace Reqq.Hosting.Tests;

/// <summary>A host's generic type with static members of each kind, for <see cref="GenericStaticTests"/>. Every type made of it has its own.</summary>
public class Shelf<T>
{
	public enum Side { Left, Right }
	public class Divider<TOther>;

	public static int Count;
	public static T? Top { get; set; }
	public static event Action? Moved;

	public static void Move() => Moved?.Invoke();
	public static string Label<TOther>(TOther other) => $"{typeof(T).Name} {typeof(TOther).Name} {other}";
}

/// <summary>
/// The static members of a generic type, <c>(Shelf of int).Count</c> (#38), where .NET's safe core has no example: one that
/// can be set, an event, a generic method, a nested enum, and the sandbox. The conformance cases
/// <c>generics/static-members*</c> have the rest.
/// </summary>
public class GenericStaticTests
{
	/// <summary>
	/// A field, a property and an event of <c>Shelf of int</c> are set through the parentheses, also with <c>+=</c>, on both
	/// tiers, which emit and interpret them apart. <c>Shelf of string</c> keeps its own <c>Count</c>, as in .NET: the last value is
	/// 0, which shows that the type arguments reach the member and not only its name.
	/// </summary>
	[Test, NotInParallel(nameof(GenericStaticTests))]
	[Arguments(ExecutionTier.Interpreter)]
	[Arguments(ExecutionTier.Compiled)]
	public async Task Static_members_are_set_through_the_type_in_parentheses(ExecutionTier tier)
	{
		Shelf<int>.Count = 0;
		var output = new StringWriter { NewLine = "\n" };
		var engine = new ReqqEngine { Output = output, Tier = tier };
		engine.Allow(typeof(Shelf<>));
		var result = engine.Run("""
			(Shelf of int).Count = 3
			(Shelf of int).Count += 4
			(Shelf of int).Top = 9
			told = lam () do
				say "moved"
			end
			(Shelf of int).Moved += told
			(Shelf of int).Move()
			(Shelf of int).Moved -= told
			(Shelf of int).Move()
			say (Shelf of int).Count (Shelf of int).Top (Shelf of string).Count
			say (Shelf of int).Label of string("x")
			""");
		await Assert.That(result.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("moved\n7 9 0\nInt32 String x\n");
	}

	/// <summary>
	/// The members of an enum nested in a generic type are reached by the name it has since #37, in parentheses. Through the outer
	/// type, <c>(Shelf of int).Side</c>, it is an error that says that name, so that there is one way to write it. The same goes
	/// for <c>Shelf of (int).Side</c>, which was accepted at first, as the list ends the <c>of</c>.
	/// </summary>
	[Test]
	public async Task The_members_of_a_nested_enum_are_reached_by_its_own_name()
	{
		var output = new StringWriter { NewLine = "\n" };
		var engine = new ReqqEngine { Output = output };
		engine.Allow(typeof(Shelf<>));
		await Assert.That(engine.Run("say (Shelf.Side of int).Right").Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("Right\n");

		foreach (var script in new[] { "say (Shelf of int).Side.Right", "say Shelf of (int).Side.Right" })
		{
			var refused = engine.Run(script).Diagnostics;
			await Assert.That(refused.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0101" });
			await Assert.That(refused[0].Message).Contains("'Shelf.Side of int'");
		}
	}

	/// <summary>
	/// A nested type with type parameters of its own, given only those after the outer type's, is refused with all the parameters it
	/// takes. It never worked, but the error was RQ0142, which blamed a constraint the type does not have.
	/// </summary>
	[Test]
	[Arguments("x = Shelf of (int).Divider of string()")]
	[Arguments("x = (Shelf of int).Divider of string()")]
	public async Task A_nested_type_with_its_own_type_arguments_says_how_it_is_written(string script)
	{
		var engine = new ReqqEngine { Output = new StringWriter() };
		engine.Allow(typeof(Shelf<>));
		var refused = engine.Run(script).Diagnostics;
		await Assert.That(refused.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0101" });
		await Assert.That(refused[0].Message).Contains("'Shelf.Divider of (T, TOther)'");
		await Assert.That(engine.Run("x = Shelf.Divider of (int, string)()").Diagnostics).IsEmpty();
	}

	/// <summary>
	/// The parentheses open nothing: a type that was not granted, one the host denied, and a granted type made of one that was not
	/// are each RQ0133, for a member read, set and called. <c>Shelf of FileInfo</c> is the case a check of the
	/// definition alone would miss.
	/// </summary>
	[Test]
	[Arguments("say (Shelf of int).Count", false)]
	[Arguments("(Shelf of FileInfo).Count = 1", true)]
	[Arguments("(Shelf of FileInfo).Move()", true)]
	[Arguments("say (Environment).MachineName", true)]
	[Arguments("say (System.IO.File).Exists(\"x\")", true)]
	public async Task A_type_in_parentheses_needs_its_grants(string script, bool isShelfGranted)
	{
		var engine = new ReqqEngine { Output = new StringWriter() };
		engine.Allow(typeof(Shelf<>));
		if (!isShelfGranted)
			engine.Deny(typeof(Shelf<>));
		var result = engine.Run(script);
		await Assert.That(result.Diagnostics).IsNotEmpty();
		// A host's own type that is denied is unknown by its simple name, as any type of a host's that is not granted.
		await Assert.That(result.Diagnostics[0].Id).IsEqualTo(isShelfGranted ? "RQ0133" : "RQ0101");
	}
}
