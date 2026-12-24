using System.Collections.Concurrent;
using System.Globalization;
using Reqq.Semantics.Symbols;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Grants by namespace and by assembly, and denials (.NET interop §1, <i>Granting a namespace</i>, <i>Granting an
/// assembly</i> and <i>Taking a type away</i>): <see cref="ReqqEngine.AllowNamespace"/>,
/// <see cref="ReqqEngine.AllowAssembly"/>, <see cref="ReqqEngine.Deny"/> and
/// <see cref="RunResult.MissingNamespaces"/>, where the hosting API's contract goes beyond what the
/// conformance cases under <c>cases/grants</c> and <c>cases/use</c> show: the exceptions the methods
/// throw, the lists a host is handed, a namespace looked for in a named assembly, and a denied type
/// seen through <c>dynamic</c>.
/// </summary>
/// <remarks>
/// That a namespace grant is a snapshot (a type in an assembly loaded after the call is not granted)
/// is not tested here: it would need an assembly this test process is sure not to have loaded yet,
/// which no test can promise, as the tests share one process and run in any order.
/// </remarks>
public class GrantTests
{
	/// <summary>
	/// A <c>use</c> of a namespace the engine did not grant as one is RQ0177, and the namespace is
	/// what <see cref="RunResult.MissingNamespaces"/> lists, by the name <see cref="ReqqEngine.AllowNamespace"/>
	/// takes, while <see cref="RunResult.MissingGrants"/> stays empty: the uses of the namespace's
	/// types (<c>Path</c>, <c>File</c>) report nothing more, as RQ0177 has said it. Granting what
	/// the list names lets the same engine run the script, on both tiers.
	/// </summary>
	/// <remarks>
	/// <c>Path</c> is granted on its own beforehand, to show that a namespace's types granted one by
	/// one do not meet a <c>use</c> of the namespace: the script asked for all of it. <c>File.Exists</c>
	/// of a name that does not exist reads the file system without changing it, and gives
	/// <c>False</c>, so the output shows both types were used.
	/// </remarks>
	[Test]
	public async Task A_use_of_a_namespace_is_met_by_granting_what_MissingNamespaces_lists_on_both_tiers()
	{
		const string script = """
			use System.IO
			say Path.GetExtension("a/b.txt") File.Exists("no such file")
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			engine.Allow(typeof(Path));
			var refused = engine.Run(script);
			await Assert.That(refused.Ran).IsFalse().Because(tier.ToString());
			await Assert.That(string.Join(" ", refused.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0177").Because(tier.ToString());
			await Assert.That(refused.Diagnostics[0].Message).Contains("'System.IO'").Because(tier.ToString());
			await Assert.That(refused.MissingNamespaces).IsEquivalentTo(new[] { "System.IO" }).Because(tier.ToString());
			await Assert.That(refused.MissingGrants).IsEmpty().Because(tier.ToString());

			foreach (var ns in refused.MissingNamespaces)
				engine.AllowNamespace(ns);
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(result.MissingNamespaces).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo(".txt False\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A namespace is looked for in the assembly a host names. <c>System.Collections.Concurrent</c>
	/// is its own assembly, outside the core library: named by <c>typeof(ConcurrentBag&lt;&gt;).Assembly</c>,
	/// its generic types are granted by their definitions, as <see cref="ReqqEngine.Allow"/> grants
	/// them, so a script makes a <c>ConcurrentBag of int</c> and uses it. One tier: the grant is
	/// the binder's, the same for both, and the conformance cases run namespace grants on both.
	/// </summary>
	[Test]
	public async Task A_namespace_is_granted_from_the_assembly_named()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.AllowNamespace("System.Collections.Concurrent", typeof(ConcurrentBag<>).Assembly);
		var result = engine.Run("b = ConcurrentBag of int()\nb.Add(4)\nsay b.Count");

		await Assert.That(result.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("1\n");
	}

	/// <summary>
	/// A named assembly may be a facade, whose types are forwarded to where they live rather than exported: <c>System.Runtime</c>,
	/// which every .NET program references, forwards <c>System.IO</c>'s <c>Path</c> to the core library. Naming it grants the
	/// namespace's forwarded types, as naming the core library would, so <c>Path</c> is usable.
	/// </summary>
	[Test]
	public async Task A_namespace_is_granted_from_a_facade_assembly_by_its_forwarded_types()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.AllowNamespace("System.IO", System.Reflection.Assembly.Load("System.Runtime"));
		var result = engine.Run("say Path.GetExtension(\"a.txt\")");

		await Assert.That(result.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo(".txt\n");
	}

	/// <summary>
	/// <see cref="ReqqEngine.AllowAssembly"/> grants every public type of an assembly and each namespace they are in
	/// (.NET interop §1, <i>Granting an assembly</i>). This test assembly stands for a host's own library: without the
	/// grant, <c>use Reqq.Hosting.Tests</c> is RQ0177 and that namespace is what <see cref="RunResult.MissingNamespaces"/>
	/// lists; with it, the <c>use</c> is met and <see cref="Stamp"/>, one of its types, is used for its static
	/// <c>Limit</c> (99) and a new one's <c>Value</c> (3), on both tiers. A grant of the types alone would leave the
	/// <c>use</c> refused, so the run shows both halves of the grant.
	/// </summary>
	[Test]
	public async Task An_assembly_grants_its_public_types_and_namespaces_on_both_tiers()
	{
		const string script = "use Reqq.Hosting.Tests\nsay Stamp.Limit Stamp(3).Value\n";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			var refused = engine.Run(script);
			await Assert.That(refused.Diagnostics.Select(d => d.Id).First()).IsEqualTo("RQ0177").Because(tier.ToString());
			await Assert.That(refused.MissingNamespaces).IsEquivalentTo(new[] { "Reqq.Hosting.Tests" }).Because(tier.ToString());

			engine.AllowAssembly(typeof(Stamp).Assembly);
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("99 3\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A type taken away with <see cref="ReqqEngine.Deny"/> stays denied when its assembly is granted, whether the denial
	/// comes before the grant or after it, while the assembly's other types stay granted: <see cref="Purse"/>'s
	/// <c>Count</c> is 3, and <see cref="Stamp"/> is not a name the script can use. It is RQ0100, an undeclared name, not
	/// RQ0133: the binder names a type the script may not use only when it is in a <c>System</c> namespace
	/// (<c>TypeScope.FindNotGranted</c>), and a host's own type denied reads as one never granted. A grant of a whole
	/// assembly that undid a denial would make <c>Deny</c> worthless beside it.
	/// </summary>
	[Test]
	public async Task A_denied_type_stays_denied_when_its_assembly_is_granted()
	{
		var before = Engine(ExecutionTier.Interpreter, out var output);
		before.Deny(typeof(Stamp));
		before.AllowAssembly(typeof(Stamp).Assembly);
		await Assert.That(before.Run("say Stamp.Limit").Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0100" });
		await Assert.That(before.Run("say Purse().Count").Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("3\n");

		var after = Engine(ExecutionTier.Interpreter, out _);
		after.AllowAssembly(typeof(Stamp).Assembly);
		after.Deny(typeof(Stamp));
		await Assert.That(after.Run("say Stamp.Limit").Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0100" });
	}

	/// <summary>
	/// <see cref="ReqqEngine.AllowAssembly"/> refuses what it cannot or must not grant whole: the core library, which holds
	/// <c>File</c>, <c>Environment</c> and reflection, and <c>System.Console</c>, signed with the runtime's other key, both
	/// <see cref="ArgumentException"/>s that send the host to <c>Allow</c> or <c>AllowNamespace</c>; a dynamic assembly
	/// (made here with <see cref="System.Reflection.Emit.AssemblyBuilder"/>), which has no fixed types; and null. A refused
	/// call grants nothing: <c>Path</c>, in the core library, is still RQ0133 after it.
	/// </summary>
	/// <remarks>
	/// An assembly with no public types is refused too, but is not tested: every such assembly at hand ships with .NET (a
	/// facade such as <c>System.Runtime</c>), which is refused first.
	/// </remarks>
	[Test]
	public async Task An_assembly_that_ships_with_dotnet_or_is_dynamic_is_refused()
	{
		var engine = Engine(ExecutionTier.Interpreter, out _);
		var dynamicAssembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
			new System.Reflection.AssemblyName("Scratch"), System.Reflection.Emit.AssemblyBuilderAccess.Run);

		await Assert.That(() => engine.AllowAssembly(typeof(object).Assembly)).Throws<ArgumentException>();
		await Assert.That(() => engine.AllowAssembly(typeof(Console).Assembly)).Throws<ArgumentException>();
		await Assert.That(() => engine.AllowAssembly(dynamicAssembly)).Throws<ArgumentException>();
		await Assert.That(() => engine.AllowAssembly(null!)).Throws<ArgumentNullException>();
		await Assert.That(engine.Run("say Path.GetExtension(\"a.txt\")").Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0133" });
	}

	/// <summary>
	/// <see cref="ReqqEngine.AllowNamespace"/> throws <see cref="ArgumentException"/> when no public
	/// type is in the namespace where it looks, which catches a misspelt name: one no assembly has
	/// (<c>System.Nope</c>), one the named assembly does not have (<c>System.IO</c> in the assembly of
	/// <c>ConcurrentBag</c>), and an empty one. A failed call grants nothing: <c>Path</c> is still
	/// not granted after it.
	/// </summary>
	[Test]
	public async Task A_namespace_with_no_types_where_the_grant_looks_is_refused()
	{
		var engine = Engine(ExecutionTier.Interpreter, out _);

		await Assert.That(() => engine.AllowNamespace("System.Nope")).Throws<ArgumentException>();
		await Assert.That(() => engine.AllowNamespace("System.IO", typeof(ConcurrentBag<>).Assembly)).Throws<ArgumentException>();
		await Assert.That(() => engine.AllowNamespace(" ")).Throws<ArgumentException>();
		await Assert.That(engine.Run("say Path.GetExtension(\"a.txt\")").Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0133" });
	}

	/// <summary>
	/// A denied type is then a type nobody granted, also as the run-time type of a <c>dynamic</c>
	/// value, which is seen as its nearest granted base class (.NET interop §2). <see cref="Hidden"/>
	/// is granted, then denied: a dynamic holding one shows <see cref="Shown"/>'s <c>Name</c> and
	/// <c>Speak()</c>, which runs Hidden's override, and reading Hidden's own <c>Secret</c> is
	/// RQ1005 on both tiers, as for a Hidden that was never granted
	/// (<see cref="GrantedTypeTests.A_dynamic_value_of_a_type_not_granted_shows_its_granted_base_and_interfaces"/>).
	/// Without the denial, the same script reads <c>secret</c>, which shows the denial is what hid it.
	/// </summary>
	[Test]
	public async Task A_dynamic_value_of_a_denied_type_is_seen_as_its_nearest_granted_base_on_both_tiers()
	{
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var granted = Engine(tier, out var grantedOutput);
			granted.Allow(typeof(Hider), typeof(Shown), typeof(Hidden));
			granted.Run("h as dynamic = Hider.Hidden()\nsay h.Secret");
			await Assert.That(grantedOutput.ToString()).IsEqualTo("secret\n").Because(tier.ToString());

			var engine = Engine(tier, out var output);
			engine.Allow(typeof(Hider), typeof(Shown), typeof(Hidden));
			engine.Deny(typeof(Hidden));
			engine.Run("h as dynamic = Hider.Hidden()\nsay h.Name h.Speak()");
			await Assert.That(output.ToString()).IsEqualTo("shown hidden\n").Because(tier.ToString());

			var error = Assert.Throws<Runtime.ReqqException>(() => engine.Run("h as dynamic = Hider.Hidden()\nsay h.Secret"));
			await Assert.That(error.Id).IsEqualTo("RQ1005").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A denied type is reported where it is used (RQ0133), or at a <c>use</c> (RQ0177), but it is
	/// not in <see cref="RunResult.MissingGrants"/>: the host took it away, and the list is what to
	/// grant, which a host must not be told to grant back. <c>Path</c>, used beside it and never
	/// granted, is still listed, so the list is not simply empty.
	/// </summary>
	[Test]
	public async Task A_denied_type_is_reported_but_not_a_missing_grant()
	{
		var engine = Engine(ExecutionTier.Interpreter, out _);
		engine.Deny(typeof(File));

		var used = engine.Run("say File.Exists(\"a\") Path.GetExtension(\"a.txt\")");
		await Assert.That(string.Join(" ", used.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0133 RQ0133");
		await Assert.That(used.MissingGrants).IsEquivalentTo(new[] { typeof(Path) });

		var asked = engine.Run("use System.IO.File\nsay File.Exists(\"a\")");
		await Assert.That(string.Join(" ", asked.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0177");
		await Assert.That(asked.MissingGrants).IsEmpty();
	}

	/// <summary>
	/// The types nested in a denied type go with it, and a denied nested type goes alone. With
	/// <see cref="Outer"/> granted and <see cref="Outer.Inner"/> denied, a script reads
	/// <c>Outer.Value</c> but <c>Outer.Inner.Value</c> is RQ0133. The other way round, with
	/// <c>Inner</c> granted by name and <c>Outer</c> denied, <c>Inner</c> is not granted, and a script that names it is
	/// refused with nothing to grant: <c>Outer</c> is an unknown name then (RQ0100), as any host type that is not granted is.
	/// (.NET's own, which the binder knows, is RQ0133: the conformance case <c>grants/nested-denied</c>.)
	/// </summary>
	[Test]
	public async Task The_types_nested_in_a_denied_type_go_with_it()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.Allow(typeof(Outer));
		engine.Deny(typeof(Outer.Inner));
		engine.Run("say Outer.Value");
		await Assert.That(output.ToString()).IsEqualTo("1\n");
		await Assert.That(engine.Run("say Outer.Inner.Value").Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0133" });

		var scope = TypeScope.SafeCore.With([typeof(Outer.Inner)]).WithDenied([typeof(Outer)]);
		await Assert.That(scope.IsGranted(typeof(Outer.Inner))).IsFalse();
		await Assert.That(scope.Outers).IsEmpty();

		var other = Engine(ExecutionTier.Interpreter, out _);
		other.Allow(typeof(Outer.Inner));
		other.Deny(typeof(Outer));
		var refused = other.Run("say Outer.Inner.Value");
		await Assert.That(refused.Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0100" });
		await Assert.That(refused.MissingGrants).IsEmpty();
	}

	/// <summary>
	/// A host's own nested type granted on its own (#31): <c>Outer.Inner</c> is named by the simple name of the type it is in,
	/// and by its full name, while <c>Outer.Value</c>, of the type nobody granted, stays RQ0133 and asks for
	/// <see cref="Outer"/>. When the host also grants another type called <c>Outer</c>, that one is what the simple name
	/// means, so <c>Outer.Value</c> is its 7, <c>Outer.Inner</c> is no member of it (RQ0129), and the full name still
	/// reaches the nested type.
	/// </summary>
	/// <remarks>
	/// The conformance cases <c>grants/nested*</c> show the same with .NET's own <c>Environment.SpecialFolder</c>. A host's type is
	/// another path in the binder: its guess at a type that is not granted knows .NET's names only, so <c>Outer</c> is found
	/// from the grant or not at all.
	/// </remarks>
	[Test]
	public async Task A_hosts_nested_type_granted_on_its_own_is_named_through_the_type_it_is_in()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.Allow(typeof(Outer.Inner));
		engine.Run("say Outer.Inner.Value Reqq.Hosting.Tests.Outer.Inner.Value");
		await Assert.That(output.ToString()).IsEqualTo("2 2\n");

		var refused = engine.Run("say Outer.Value");
		await Assert.That(refused.Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0133" });
		await Assert.That(refused.Diagnostics[0].Message).Contains("'Reqq.Hosting.Tests.Outer'");
		await Assert.That(refused.MissingGrants).IsEquivalentTo(new[] { typeof(Outer) });

		engine.Allow(typeof(Harbor.Outer));
		output.GetStringBuilder().Clear();
		engine.Run("say Outer.Value Reqq.Hosting.Tests.Outer.Inner.Value");
		await Assert.That(output.ToString()).IsEqualTo("7 2\n");
		await Assert.That(engine.Run("say Outer.Inner.Value").Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0129" });
	}

	/// <summary>
	/// What a script is told to grant is the smallest grant that lets it run (#31): for a nested type, that type, not the one it
	/// is in, which would bring everything else in it; named with dots, as the script writes it. A script that uses the outer
	/// type too is told that one only, as the nested one comes with it.
	/// </summary>
	/// <remarks>
	/// <c>Environment</c> is the case that matters: its grant hands a script the environment variables and <c>Exit</c>, where the
	/// script wants the names of an enum. Before the fix the first script was told to grant it.
	/// </remarks>
	[Test]
	public async Task A_missing_grant_is_the_nested_type_unless_the_outer_one_is_needed_too()
	{
		var engine = Engine(ExecutionTier.Interpreter, out _);
		var nested = engine.Run("say Environment.SpecialFolder.Desktop\nx as System.Environment.SpecialFolder");
		await Assert.That(nested.Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0133", "RQ0133" });
		await Assert.That(nested.Diagnostics.All(d => d.Message.Contains("'System.Environment.SpecialFolder'"))).IsTrue();
		await Assert.That(nested.MissingGrants).IsEquivalentTo(new[] { typeof(Environment.SpecialFolder) });

		var both = engine.Run("say Environment.SpecialFolder.Desktop\nsay Environment.ProcessorCount");
		await Assert.That(both.Diagnostics.Select(d => d.Id)).IsEquivalentTo(new[] { "RQ0133", "RQ0133" });
		await Assert.That(both.MissingGrants).IsEquivalentTo(new[] { typeof(Environment) });
	}

	/// <summary>
	/// Where everything is allowed, a grant of a nested type on top takes nothing away: the type it is in is then no mere name
	/// on the way, so <c>Outer.Value</c> reads as well as <c>Outer.Inner.Value</c>, and .NET's <c>Environment</c> does.
	/// </summary>
	/// <remarks>
	/// The grant is what makes the simple name <c>Outer</c> known at all: with everything allowed, only .NET's own types are
	/// found by one. <see cref="Harbor.Timer"/> has the name of two of those: a script that means the host's, by the grant of the
	/// type nested in it, still does once everything is allowed, where .NET's would make <c>Timer</c> ambiguous. And
	/// <see cref="Quay.Quay"/> has the name of its namespace, which <c>Quay</c> goes on meaning, so its full name works in both.
	/// </remarks>
	[Test]
	public async Task A_grant_of_a_nested_type_narrows_nothing_where_everything_is_allowed()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.AllowEverything();
		engine.Allow(typeof(Outer.Inner), typeof(Environment.SpecialFolder));
		var result = engine.Run("say Outer.Value Outer.Inner.Value (Environment.ProcessorCount > 0) Environment.SpecialFolder.Desktop");
		await Assert.That(result.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("1 2 True Desktop\n");

		const string timer = "say Timer.Mode.Fast\nx as Timer.Mode = Fast\nsay x (x is Timer.Mode.Fast)\nsay Quay.Quay.Mode.Slow";
		foreach (var everything in new[] { false, true })
		{
			var other = Engine(ExecutionTier.Interpreter, out var written);
			other.Allow(typeof(Harbor.Timer.Mode), typeof(Quay.Quay.Mode));
			if (everything)
				other.AllowEverything();
			await Assert.That(other.Run(timer).Diagnostics).IsEmpty().Because($"everything allowed: {everything}");
			await Assert.That(written.ToString()).IsEqualTo("Fast\nFast True\nSlow\n").Because($"everything allowed: {everything}");
		}
	}

	/// <summary>
	/// <see cref="ReqqEngine.Deny"/> refuses what it cannot take away with <see cref="ArgumentException"/>:
	/// C#'s keyword types (<c>int</c>, <c>string</c>, <c>object</c>), which every script has, and a
	/// constructed generic type, denied by its definition as it is granted by it. After the refusals
	/// <c>int</c> still works, so a refused call changed nothing.
	/// </summary>
	[Test]
	public async Task Deny_refuses_the_keyword_types_and_constructed_generics()
	{
		var engine = Engine(ExecutionTier.Interpreter, out var output);

		await Assert.That(() => engine.Deny(typeof(int))).Throws<ArgumentException>();
		await Assert.That(() => engine.Deny(typeof(string))).Throws<ArgumentException>();
		await Assert.That(() => engine.Deny(typeof(object))).Throws<ArgumentException>();
		await Assert.That(() => engine.Deny(typeof(List<int>))).Throws<ArgumentException>();
		engine.Run("n as int = 2\nsay n.ToString()");
		await Assert.That(output.ToString()).IsEqualTo("2\n");
	}

	static ReqqEngine Engine(ExecutionTier tier, out StringWriter output)
	{
		output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		return new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
	}
}

/// <summary>
/// A public type granted by name in <see cref="GrantTests"/>, with a type
/// nested in it. Not nested in the test class: a script names a granted type by its simple name only when it is not nested.
/// </summary>
public static class Outer
{
	/// <summary>Always 1.</summary>
	public static int Value => 1;

	/// <summary>The nested type, denied on its own or with <see cref="Outer"/>.</summary>
	public static class Inner
	{
		/// <summary>Always 2.</summary>
		public static int Value => 2;
	}
}
