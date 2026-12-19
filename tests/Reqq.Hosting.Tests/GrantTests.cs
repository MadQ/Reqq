using System.Collections.Concurrent;
using System.Globalization;
using Reqq.Semantics.Symbols;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Grants by namespace and denials (.NET interop §1, <i>Granting a namespace</i> and <i>Taking a type
/// away</i>): <see cref="ReqqEngine.AllowNamespace"/>, <see cref="ReqqEngine.Deny"/> and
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
	/// <c>Outer.Value</c> but <c>Outer.Inner.Value</c> is RQ0133. The other way round cannot be
	/// written in a script, which reaches a nested type only through its outer one, so the scope is
	/// asked: with <c>Inner</c> granted by name and <c>Outer</c> denied, <c>Inner</c> is not granted.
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
/// A public type granted by name in <see cref="GrantTests.The_types_nested_in_a_denied_type_go_with_it"/>, with a type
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
