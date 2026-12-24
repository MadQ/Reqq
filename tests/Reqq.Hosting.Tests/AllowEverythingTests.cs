using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ReqqEngine.AllowEverything"/> (.NET interop §1, <i>Granting everything</i>): scripts with no sandbox. What
/// matters is that it only fills in missing grants, so that a script means the same with it as with the exact grants.
/// </summary>
/// <remarks>Each script runs on every tier: the compiled one names the types in its IL, which the interpreter does not.</remarks>
public class AllowEverythingTests
{
	/// <summary>
	/// A script reaches types nobody granted, wherever they are: the core library's by their simple names, one in an
	/// assembly that is probably not loaded by its full name and by its simple one, and the members of a <c>dynamic</c>
	/// value and of a value a member returns; code an <c>interpret</c> runs does too.
	/// </summary>
	/// <remarks>
	/// <c>XElement</c> and <c>Process</c> stand for the assemblies outside the core library, which are found by reading the
	/// files the process was started with. Whether they are loaded already depends on what ran before, and the answer must
	/// not. <c>FileInfo</c> held as <c>dynamic</c> is bound when it runs, by another part of the binder. The engine without
	/// the call is the check that the sandbox, not something else, is what the call takes away.
	/// </remarks>
	[Test]
	public async Task A_script_may_use_every_type()
	{
		const string script = """
			say Path.GetFileName("a/b.txt") Environment.GetEnvironmentVariables().Count.GetType().Name
			say System.Xml.Linq.XElement.Parse("<a><b/></a>").Elements().Count()
			say Process.GetCurrentProcess().Id = Environment.ProcessId
			d as dynamic = FileInfo("no such file")
			say d.Exists
			interpret "say File.Exists(Path.Combine(d.FullName, d.Name))" using d
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			await Assert.That(engine.Run(script).Ran).IsFalse().Because(tier.ToString());

			engine.AllowEverything();
			var result = engine.Run(script);

			await Assert.That(string.Join("\n", result.Diagnostics)).IsEqualTo("").Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("b.txt Int32\n1\nTrue\nFalse\nFalse\n").Because(tier.ToString());
			await Assert.That(result.MissingGrants).IsEmpty();
		}
	}

	/// <summary>
	/// A name means what it means with exact grants. <c>Timer</c> is the core library's, as in the question <c>reqq</c>
	/// asks; a grant of another <c>Timer</c>, or a <c>use</c> of the type or of its namespace, makes it that one, in the
	/// code of an <c>interpret</c> too; and a name two libraries have, with nothing to choose by, is the error RQ0132.
	/// </summary>
	/// <remarks>
	/// <c>Timer</c> is in <c>System.Threading</c> and in <c>System.Timers</c>, which is why it was chosen: were every type
	/// simply in scope, a script written for one of them would stop compiling, or worse, get the other.
	/// <c>PipeOptions</c> is in two libraries and not in the core one.
	/// </remarks>
	[Test]
	[Arguments("", false, "System.Threading.Timer")]
	[Arguments("", true, "System.Timers.Timer")]
	[Arguments("use System.Timers.Timer\n", false, "System.Timers.Timer")]
	[Arguments("use System.Timers\n", false, "System.Timers.Timer")]
	public async Task A_name_means_what_it_means_with_exact_grants(string use, bool grant, string expected)
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.AllowEverything();
			if (grant)
				engine.Allow(typeof(System.Timers.Timer));
			var result = engine.Run($$"""
				{{use}}say named(null)
				interpret "say List of Timer().GetType().GetGenericArguments()[0].FullName"

				procedure named(t as Timer?) as string
					return List of Timer().GetType().GetGenericArguments()[0].FullName
				end
				""");

			await Assert.That(string.Join("\n", result.Diagnostics)).IsEqualTo("").Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo($"{expected}\n{expected}\n").Because(tier.ToString());
			await Assert.That(engine.Run("x as PipeOptions? = null").Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0132"]);
		}
	}

	/// <summary>
	/// The extension methods of a class nobody granted are not in scope until a <c>use</c> names it, and then they are, as
	/// after a grant of it.
	/// </summary>
	/// <remarks>
	/// .NET has hundreds of extension methods, and one more in scope can win over another or make a call ambiguous: with
	/// all of them, <c>xs.Contains(1)</c> could change its meaning. <c>ToImmutableArray</c> is one with no other of its name.
	/// </remarks>
	[Test]
	public async Task Extension_methods_come_with_a_use()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.AllowEverything();

			await Assert.That(engine.Run("say [1, 2].ToImmutableArray().Length").Ran).IsFalse().Because(tier.ToString());
			await Assert.That(engine.Run("use System.Collections.Immutable.ImmutableArray\nsay [1, 2].ToImmutableArray().Length").Ran).IsTrue().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("2\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// What the host denied stays denied, before or after the call, by its simple name, its full one and a <c>use</c>, and
	/// is not listed as a missing grant. A type that does not exist is still unknown.
	/// </summary>
	/// <remarks>
	/// Reflection reaches a denied type all the same, so this guards against an accident only; but a host that says no to a
	/// type and then sees it used would rightly call that a bug.
	/// </remarks>
	[Test]
	[Arguments("say File.Exists(\"x\")", "RQ0133")]
	[Arguments("say System.IO.File.Exists(\"x\")", "RQ0133")]
	[Arguments("use System.IO.File", "RQ0177")]
	[Arguments("use System.Nope", "RQ0101")]
	public async Task A_denied_type_stays_denied(string script, string id)
	{
		foreach (var denyFirst in (bool[])[true, false])
		{
			var engine = Engine(ExecutionTier.Tiered, out _);
			if (denyFirst)
				engine.Deny(typeof(File));
			engine.AllowEverything();
			if (!denyFirst)
				engine.Deny(typeof(File));
			var result = engine.Run(script);

			await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo([id]);
			await Assert.That(result.MissingGrants).IsEmpty();
		}
	}

	/// <summary>
	/// A <c>use</c> of a namespace that only a plug-in in a collectible load context has is the missing grant RQ0177, as
	/// without the call, and one of its types is found by its full name; once the host grants the namespace from its
	/// assembly, the <c>use</c> is fine.
	/// </summary>
	/// <remarks>
	/// A grant of a namespace looks past such assemblies unless it is given one, so a <c>use</c> cannot stand for it. When the two
	/// disagreed on that, the engine threw an <see cref="ArgumentException"/> at the host. The plug-in is an assembly with one
	/// empty public class, whose namespace starts with neither <c>System</c> nor <c>Microsoft</c>, which the binder knows as
	/// namespaces without looking; so the full name also shows that any other start is looked for. It is made here and loaded from memory, as no real one is sure to be in such a context.
	/// </remarks>
	[Test]
	public async Task A_namespace_of_a_collectible_plug_in_needs_a_grant()
	{
		var plugin = new PersistedAssemblyBuilder(new AssemblyName("Acme.Collectible"), typeof(object).Assembly);
		plugin.DefineDynamicModule("Acme.Collectible").DefineType("Acme.Collectible.Tool", TypeAttributes.Public | TypeAttributes.Class).CreateType();
		using var image = new MemoryStream();
		plugin.Save(image);
		image.Position = 0;
		var context = new AssemblyLoadContext("plug-in", isCollectible: true);
		var assembly = context.LoadFromStream(image);
		try
		{
			var engine = Engine(ExecutionTier.Interpreter, out var output);
			engine.AllowEverything();

			await Assert.That(engine.Run("use Acme.Collectible").Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0177"]);
			// A check that takes a 'use' for a grant can't give this one either, and says so rather than throw.
			await Assert.That(engine.Check("use Acme.Collectible", grantUses: true).Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0177"]);
			await Assert.That(new ReqqEngine().Check("use Acme.Collectible", grantUses: true).Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0177"]);
			await Assert.That(string.Join("\n", engine.Run("say Acme.Collectible.Tool().GetType().Name").Diagnostics)).IsEqualTo("");
			await Assert.That(output.ToString()).IsEqualTo("Tool\n");
			await Assert.That(engine.Run("say Acme.Collectible.Nope()").Diagnostics.Single().Message).StartsWith("'Acme.Collectible.Nope' has not been declared");
			await Assert.That(engine.Run("say Acm.Collectible.Tool()").Diagnostics.Single().Message).StartsWith("'Acm' has not been declared");

			engine.AllowNamespace("Acme.Collectible", assembly);
			await Assert.That(engine.Run("use Acme.Collectible").Ran).IsTrue();
		}
		finally
		{
			context.Unload();
		}
	}

	/// <summary>
	/// In a session, what an entry's <c>use</c> settled holds for the entries after it, as a grant would, and still does
	/// after the host changed the engine's grants between two of them.
	/// </summary>
	/// <remarks>An entry is a program of its own, so the choice of <c>Timer</c> would otherwise end with the entry that made it.</remarks>
	[Test]
	public async Task A_use_holds_for_the_session()
	{
		var engine = Engine(ExecutionTier.Tiered, out var output);
		engine.AllowEverything();
		var session = new ReqqSession(engine);

		session.Run("use System.Timers");
		session.Run("say Timer(5).Interval");
		engine.Allow(typeof(Uri));
		session.Run("say Timer(6).Interval");

		await Assert.That(output.ToString()).IsEqualTo("5\n6\n");
	}

	/// <summary>An engine on <paramref name="tier"/> whose scripts write to <paramref name="output"/>.</summary>
	static ReqqEngine Engine(ExecutionTier tier, out StringWriter output) =>
		new() { Tier = tier, Output = output = new StringWriter { NewLine = "\n" }, Culture = System.Globalization.CultureInfo.InvariantCulture };
}
