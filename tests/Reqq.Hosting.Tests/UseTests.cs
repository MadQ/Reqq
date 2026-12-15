using System.Collections.Concurrent;
using System.Globalization;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <c>use</c> (.NET interop §1, <i>Stating what a script needs</i>) and
/// <see cref="RunResult.MissingGrants"/>, where the hosting API's contract goes beyond what a
/// conformance case can show: the exact <see cref="Type"/>s a host is told it did not grant, that
/// granting them is enough for the script to run, and that a <c>use</c> is seen before code that
/// the binder binds out of source order (a procedure's signature) or finds by a simple name.
/// </summary>
public class UseTests
{
	/// <summary>
	/// <see cref="RunResult.MissingGrants"/> lists every type the script needs and the engine did not
	/// grant, in source order and each once, as the <see cref="Type"/> <see cref="ReqqEngine.Allow"/>
	/// takes. The script asks for <c>File</c> with a <c>use</c>, then uses <c>Path</c> twice and
	/// <c>ConcurrentBag of int</c> without one, and <c>File</c> after its <c>use</c>:
	/// <list type="bullet">
	/// <item>the diagnostics are RQ0177 at the <c>use</c> and RQ0133 at each use of a type that has
	/// no <c>use</c>; the use of <c>File</c> reports nothing more, as RQ0177 has said it;</item>
	/// <item>the list is <c>File</c>, <c>Path</c> (once, though used twice) and the generic
	/// definition <c>ConcurrentBag&lt;&gt;</c>, not the <c>ConcurrentBag&lt;int&gt;</c> the script
	/// made, since a host grants a generic type by its definition.</item>
	/// </list>
	/// The script does not run, so one tier is enough: what is reported comes from the binder.
	/// </summary>
	[Test]
	public async Task Missing_grants_are_the_types_to_allow_in_source_order_each_once()
	{
		const string script = """
			use System.IO.File
			a = Path.GetFileName("x/y")
			b = System.Collections.Concurrent.ConcurrentBag of int()
			c = File.Exists("y")
			d = Path.GetExtension("y")
			""";
		var result = Engine(ExecutionTier.Interpreter, out _).Run(script);

		await Assert.That(result.Ran).IsFalse();
		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0177 RQ0133 RQ0133 RQ0133");
		await Assert.That(result.MissingGrants.Count).IsEqualTo(3);
		await Assert.That(result.MissingGrants[0]).IsEqualTo(typeof(File));
		await Assert.That(result.MissingGrants[1]).IsEqualTo(typeof(Path));
		await Assert.That(result.MissingGrants[2]).IsEqualTo(typeof(ConcurrentBag<>));
	}

	/// <summary>
	/// Granting what <see cref="RunResult.MissingGrants"/> lists is enough for the script to run, on
	/// both tiers: the list is a host's whole answer, not a first step. The script needs
	/// <c>StringWriter</c> by a <c>use</c> and <c>Path</c> by a use; after
	/// <c>Allow(MissingGrants)</c> the same engine runs it and the output, <c>.txt b</c>, shows both
	/// types were used. <c>MissingGrants</c> is then empty.
	/// </summary>
	[Test]
	public async Task Granting_the_missing_grants_lets_the_script_run_on_both_tiers()
	{
		const string script = """
			use System.IO.StringWriter
			w = StringWriter()
			w.Write(Path.GetExtension("a/b.txt"))
			say w.ToString() Path.GetFileNameWithoutExtension("a/b.txt")
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			var refused = engine.Run(script);
			await Assert.That(refused.Ran).IsFalse().Because(tier.ToString());

			engine.Allow([.. refused.MissingGrants]);
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(result.MissingGrants).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo(".txt b\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A <c>use</c> is bound before anything else, so a type it asked for reports nothing more where
	/// the binder meets it out of source order: a procedure's signature is bound before the top level
	/// (a procedure can be called before it is written). Were the <c>use</c> bound in its place
	/// among the top level's clauses, the parameter type would be RQ0133 as well as the <c>use</c>
	/// being RQ0177. <c>FileInfo</c> is not in the safe core.
	/// </summary>
	[Test]
	public async Task A_use_covers_a_procedures_signature()
	{
		const string script = """
			use System.IO.FileInfo
			say 1
			procedure size(f as FileInfo) as long
				return f.Length
			end
			""";
		var result = Engine(ExecutionTier.Interpreter, out _).Run(script);

		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0177");
		await Assert.That(result.MissingGrants).IsEquivalentTo(new[] { typeof(FileInfo) });
	}

	/// <summary>
	/// A type nested in another is named with dots, as everywhere in Reqq, and a type outside
	/// <c>System</c> that a <c>use</c> asked for is the one a simple name means. <see cref="Secret"/>
	/// is nested in this class, in the test's own namespace: the binder's guess at an ungranted type
	/// by its simple name looks in <c>System</c> namespaces only, so without the <c>use</c> the
	/// name <c>Secret</c> would be an undefined name (RQ0100). With it, the only diagnostic is the
	/// <c>use</c>'s RQ0177, and the missing grant is the nested type itself.
	/// </summary>
	[Test]
	public async Task A_use_names_a_nested_type_and_its_simple_name_means_it()
	{
		const string script = """
			use Reqq.Hosting.Tests.UseTests.Secret
			s = Secret()
			""";
		var result = Engine(ExecutionTier.Interpreter, out _).Run(script);

		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0177");
		await Assert.That(result.Diagnostics[0].Message).Contains("Reqq.Hosting.Tests.UseTests+Secret");
		await Assert.That(result.MissingGrants).IsEquivalentTo(new[] { typeof(Secret) });
	}

	/// <summary>A public type nested in the test class, granted by no test, for the nested <c>use</c>.</summary>
	public sealed class Secret;

	static ReqqEngine Engine(ExecutionTier tier, out StringWriter output)
	{
		output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		return new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
	}
}
