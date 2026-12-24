using System.Globalization;
using System.Text;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ReqqEngine.Expose{T}(string, T)"/> and <see cref="ReqqEngine.ExposeProperty{T}(string, Func{T}, Action{T}?)"/>
/// (language design §12): what a host sees of them that the conformance cases under <c>cases/expose</c> cannot show, as
/// those expose only literals: a value of the host's own type, a getter called on every read, a setter whose calls the
/// host observes, a type that is not granted or not public, an error a getter throws, and the exceptions the methods
/// throw. Most run on every tier, as an exposed name is lowered to a call of a handler, and the tiers must agree on it.
/// </summary>
public class ExposeTests
{
	/// <summary>
	/// An exposed value is the host's everywhere a script's code runs: its top level, a procedure that lists nothing in an
	/// <c>expose</c>, a lambda, a module's procedure and the code an <c>interpret</c> runs, which otherwise sees no
	/// variable it is not given. Each prints the same string, so a body that missed the name would fail to compile, and a
	/// tier that read it from somewhere else would print something else.
	/// </summary>
	[Test]
	public async Task An_exposed_value_is_seen_in_every_body_on_every_tier()
	{
		const string script = """
			requires "greet.reqq"
			say greeting
			say inner()
			f = lam () to greeting
			say f()
			say outer()
			interpret "say greeting"

			procedure inner() as string
				return greeting
			end inner
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Modules = (name, _) => name == "greet.reqq"
				? new ScriptModule(name, "procedure outer() as string\n\treturn greeting\nend outer\n")
				: null;
			engine.Expose("greeting", "ahoy");
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("ahoy\nahoy\nahoy\nahoy\nahoy\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A name the host exposes, named like its own granted type, reaches that type's static members too, by C#'s Color
	/// Color rule (.NET interop §2, #16), as a variable of that name does: <c>Stamp.Value</c> is the exposed value's 7,
	/// and <c>Stamp.Limit</c> and <c>Stamp.Zero</c>, which only the type has, its 99 and a stamp of 0. Before #16 the
	/// two static ones were errors, an instance member looked for on the value. The binder decides, so each tier must
	/// print the same.
	/// </summary>
	[Test]
	public async Task An_exposed_name_like_its_type_reaches_the_types_static_members_on_every_tier()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Allow(typeof(Stamp));
			engine.Expose("Stamp", new Stamp(7));
			var result = engine.Run("say Stamp.Value\nsay Stamp.Limit\nsay Stamp.Zero.Value\n");
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("7\n99\n0\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A delegate the host exposes is called by its name, as a delegate variable is: <c>log("ahoy")</c> calls the host's
	/// <see cref="Action{T}"/>, which the host sees in its list, and <c>twice(21)</c> its <see cref="Func{T, TResult}"/>,
	/// whose 42 the script prints. Before the call looked for exposed names, both were "no procedure": a call looked only
	/// for a variable of a delegate type, and an exposed name is none.
	/// </summary>
	[Test]
	public async Task A_delegate_the_host_exposes_is_called_by_its_name()
	{
		const string script = """
			log("ahoy")
			say twice(21)
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			var logged = new List<string>();
			engine.Expose<Action<string>>("log", logged.Add);
			engine.Expose<Func<int, int>>("twice", n => n * 2);
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("42\n").Because(tier.ToString());
			await Assert.That(logged).IsEquivalentTo(["ahoy"]).Because(tier.ToString());
		}
	}

	/// <summary>
	/// A property's getter runs on every read, so two reads in one clause see two values: the getter counts its calls, and
	/// <c>say ticks ticks</c> prints <c>1 2</c>, not a value read once and kept. Its setter runs on every way of assigning a
	/// name a property allows: <c>=</c>, a compound assignment (which reads, then writes), a deconstruction and a
	/// <c>parse</c> template. Each sets the host's field to a value the earlier ones could not have left (5, then 7, then
	/// 14, and "ada" for the text one), and the script reads the property back, so the getter and setter are seen to work on
	/// the same field the host checks afterwards.
	/// </summary>
	[Test]
	public async Task A_property_calls_its_getter_on_every_read_and_its_setter_on_every_assignment()
	{
		const string script = """
			say ticks ticks
			total = 5
			total += 2
			(total, other) = (total * 2, 1)
			say total other
			parse value "ada lovelace" with name .
			say name
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			var ticks = 0;
			var total = 0;
			var name = "";
			engine.ExposeProperty("ticks", () => ++ticks);
			engine.ExposeProperty("total", () => total, value => total = value);
			engine.ExposeProperty("name", () => name, value => name = value);
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("1 2\n14 1\nada\n").Because(tier.ToString());
			await Assert.That(total).IsEqualTo(14).Because(tier.ToString());
			await Assert.That(name).IsEqualTo("ada").Because(tier.ToString());
		}
	}

	/// <summary>
	/// Exposing is not a grant: a value of a public type the host did not grant can be held and passed on (<c>kept =
	/// purse</c> and <c>kept is null</c> compile), but a use of its member is RQ0133, and the type is what
	/// <see cref="RunResult.MissingGrants"/> lists, so a host learns what to grant. Granting it lets the same engine run
	/// the script. One tier: what compiles is the binder's, the same for both.
	/// </summary>
	[Test]
	public async Task A_value_of_a_type_not_granted_is_held_and_its_members_wait_for_the_grant()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.Expose("purse", new Purse());
		var held = engine.Run("kept = purse\nsay kept is null");
		await Assert.That(held.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("False\n");

		var refused = engine.Run("say purse.Count");
		await Assert.That(string.Join(" ", refused.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0133");
		await Assert.That(refused.MissingGrants).IsEquivalentTo(new[] { typeof(Purse) });

		engine.Allow(typeof(Purse));
		var result = engine.Run("say purse.Count");
		await Assert.That(result.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("False\n3\n");
	}

	/// <summary>
	/// An operator or a conversion a type defines is a member like any other, and runs the host's code: on a value whose
	/// type is not granted each is RQ0133, not a way around the sandbox. <c>total</c> adds, compares, negates and converts
	/// itself (to <c>int</c>, implicitly, and to <c>string</c>, by a cast). What asks nothing of the type still works:
	/// whether the value <c>is null</c>. With the grant they all work, on every tier.
	/// </summary>
	[Test]
	public async Task Operators_and_conversions_of_a_type_not_granted_wait_for_the_grant()
	{
		string[] uses = ["say total + total", "say total = total", "say -total", "n as int = total", "say Math.Abs(total)", "say string(total)"];
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.Expose("total", new Total(3));
		foreach (var use in uses)
		{
			var refused = engine.Run(use);
			await Assert.That(string.Join(" ", refused.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0133").Because(use);
			await Assert.That(refused.MissingGrants).IsEquivalentTo(new[] { typeof(Total) }).Because(use);
		}

		await Assert.That(engine.Run("say total is null").Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("False\n");

		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			engine = Engine(tier, out output);
			engine.Allow(typeof(Total));
			engine.Expose("total", new Total(3));
			var result = engine.Run(string.Join('\n', uses));
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("6\nTrue\n-3\n3\nthree or so\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A granted class has the operators of its base class, which is not granted, as it has its other inherited members, typed
	/// and as a <c>dynamic</c> value alike. The base class's own values don't.
	/// </summary>
	[Test]
	public async Task A_granted_class_has_the_operators_it_inherits()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.Allow(typeof(Penny));
		engine.Expose("penny", new Penny());
		engine.Expose("coin", new Coin());
		await Assert.That(engine.Run("say penny + penny\nd as dynamic = penny\nsay d + d").Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("two coins\ntwo coins\n");
		await Assert.That(engine.Run("say coin + coin").Diagnostics.Single().Id).IsEqualTo("RQ0133");
	}

	/// <summary>
	/// RQ0133 names the type that lacks the grant, the one <see cref="RunResult.MissingGrants"/> lists: of a list of a host's
	/// type that is the host's type, as <c>List</c> itself is in the safe core and granting it would change nothing.
	/// </summary>
	[Test]
	public async Task A_list_of_a_type_not_granted_names_that_type()
	{
		var engine = Engine(ExecutionTier.Interpreter, out _);
		engine.Expose("purses", new List<Purse>());
		var refused = engine.Run("say purses.Count");
		await Assert.That(refused.MissingGrants).IsEquivalentTo(new[] { typeof(Purse) });
		await Assert.That(refused.Diagnostics.Single().Message).Contains($"'{typeof(Purse).FullName}'");
	}

	/// <summary>
	/// The name has the type the host gives it, not the object's: exposed as <see cref="IGreeter"/>, which is granted, an
	/// object of a class that is not (and could not be, being internal) is used through the interface on every tier. This
	/// is how a host gives a script an object without letting it make more of its class.
	/// </summary>
	[Test]
	public async Task An_object_is_used_through_the_interface_it_is_exposed_as()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Allow(typeof(IGreeter));
			engine.Expose<IGreeter>("greeter", new Greeter());
			var result = engine.Run("say greeter.Greet(\"ada\")");
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("ahoy, ada\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A type that is not public, which compiled code could not name, is seen as its nearest public granted base class:
	/// <see cref="object"/> for a private class, and for a private struct, which the engine boxes. Both values reach the
	/// script whole, as their own <c>ToString</c> overrides show, on every tier, the IL tier included, which would fail to
	/// load code that named either type. A setter for such a type is refused, as no script could name a value to give it.
	/// </summary>
	[Test]
	public async Task A_value_of_a_type_that_is_not_public_is_seen_as_its_base()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Expose("hidden", new HiddenClass());
			engine.Expose("boxed", new HiddenStruct());
			var result = engine.Run("say hidden.ToString() boxed.ToString()");
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("class struct\n").Because(tier.ToString());
		}

		await Assert.That(() => new ReqqEngine().ExposeProperty("hidden", () => new HiddenClass(), _ => { })).Throws<ArgumentException>();
	}

	/// <summary>
	/// Exposing a name again replaces it, and a script compiled with the old one is compiled again: the second run of the
	/// same source sees the string that replaced the number, which a program kept from the first run (whose read is a call
	/// of a getter of an <c>int</c>) could not print.
	/// </summary>
	[Test]
	public async Task Exposing_a_name_again_replaces_it_for_the_next_run()
	{
		var engine = Engine(ExecutionTier.Compiled, out var output);
		engine.Expose("n", 1);
		engine.Run("say n");
		engine.Expose("n", "one");
		engine.Run("say n");
		await Assert.That(output.ToString()).IsEqualTo("1\none\n");
	}

	/// <summary>
	/// An exception a getter throws reaches the host as itself, with the place of the clause that read it: line 2, column
	/// 1, where <c>say boom</c> starts, on every tier, as a command's error has its clause's place. It is a failure of the
	/// host's code, which the script did not cause, so the script's place is what a host needs to find which read it was.
	/// </summary>
	[Test]
	public async Task An_error_a_getter_throws_has_the_place_of_the_read()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out _);
			engine.ExposeProperty<int>("boom", () => throw new InvalidOperationException("no"));
			var caught = await Assert.That(() => engine.Run("x = 1\nsay boom")).Throws<InvalidOperationException>().Because(tier.ToString());
			await Assert.That(ScriptPlace.Of(caught!) is { Line: 2, Column: 1 }).IsTrue().Because(tier.ToString());
		}
	}

	/// <summary>
	/// A session's entries see what the engine exposes, as the scripts it runs do: the REPL is a host of the same engine.
	/// </summary>
	[Test]
	public async Task A_session_sees_what_its_engine_exposes()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.Expose("answer", 42);
		var session = new ReqqSession(engine);
		session.Run("say answer + 1");
		await Assert.That(output.ToString()).IsEqualTo("43\n");
	}

	/// <summary>
	/// The arguments are checked when the host exposes, not when a script first runs: a name no script could write
	/// (a digit first, a dot, a blank) and a null name or getter throw at once.
	/// </summary>
	[Test]
	[Arguments("1x")]
	[Arguments("a.b")]
	[Arguments("a b")]
	public async Task A_name_no_script_can_write_is_refused(string name) =>
		await Assert.That(() => new ReqqEngine().Expose(name, 1)).Throws<ArgumentException>();

	/// <summary>Null arguments are refused at once, as the XML documentation of the methods says.</summary>
	[Test]
	public async Task Null_arguments_are_refused()
	{
		await Assert.That(() => new ReqqEngine().Expose(null!, 1)).Throws<ArgumentNullException>();
		await Assert.That(() => new ReqqEngine().ExposeProperty<int>("n", null!)).Throws<ArgumentNullException>();
	}

	static ReqqEngine Engine(ExecutionTier tier, out StringWriter output)
	{
		output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		return new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
	}

	sealed class HiddenClass
	{
		public override string ToString() => "class";
	}

	readonly struct HiddenStruct
	{
		public override string ToString() => "struct";
	}

	sealed class Greeter : IGreeter
	{
		public string Greet(string name) => new StringBuilder("ahoy, ").Append(name).ToString();
	}
}

/// <summary>
/// A type <see cref="ExposeTests"/> exposes a value of under its own name, <c>Stamp</c>, for C#'s Color Color rule: its
/// instance <see cref="Value"/> and its static <see cref="Limit"/> and <see cref="Zero"/> are each reached through the
/// one name.
/// </summary>
public sealed class Stamp(int value)
{
	/// <summary>The value it was made with.</summary>
	public int Value => value;

	/// <summary>Always 99, a static member the instance does not have.</summary>
	public static int Limit => 99;

	/// <summary>A stamp of 0, a static member of the type's own type.</summary>
	public static Stamp Zero { get; } = new(0);
}
/// <summary>A public type <see cref="ExposeTests"/> exposes without granting it at first: its <see cref="Count"/> is always 3.</summary>
public sealed class Purse
{
	/// <summary>Always 3, so the output shows the member was reached.</summary>
	public int Count => 3;
}

/// <summary>A public type <see cref="ExposeTests"/> exposes, whose members are all operators and conversions, each with a result of its own to see in the output.</summary>
public sealed record Total(int Value)
{
	/// <summary>The sum.</summary>
	public static int operator +(Total a, Total b) => a.Value + b.Value;

	/// <summary>The value, negated.</summary>
	public static int operator -(Total a) => -a.Value;

	/// <summary>The value.</summary>
	public static implicit operator int(Total a) => a.Value;

	/// <summary>A text the value's <c>ToString</c> would not give.</summary>
	public static explicit operator string(Total a) => "three or so";
}

/// <summary>A public class <see cref="ExposeTests"/> does not grant, with an operator that <see cref="Penny"/> inherits.</summary>
public class Coin
{
	/// <summary>A text that shows the operator ran.</summary>
	public static string operator +(Coin a, Coin b) => "two coins";
}

/// <summary>The class <see cref="ExposeTests"/> grants, which has nothing of its own.</summary>
public sealed class Penny : Coin;

/// <summary>An interface <see cref="ExposeTests"/> grants and exposes an object as, whose class it does not grant.</summary>
public interface IGreeter
{
	/// <summary>A greeting for <paramref name="name"/>.</summary>
	string Greet(string name);
}
