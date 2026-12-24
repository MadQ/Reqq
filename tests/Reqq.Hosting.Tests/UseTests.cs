using System.Collections.Concurrent;
using System.Globalization;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <c>use</c> (.NET interop §1, <i>Stating what a script needs</i>) and
/// <see cref="RunResult.MissingGrants"/>, where the hosting API's contract goes beyond what a
/// conformance case can show: the exact <see cref="Type"/>s a host is told it did not grant, that
/// granting them lets the script run when nothing hides behind them, and that a <c>use</c> is seen before code that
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
	/// Granting what <see cref="RunResult.MissingGrants"/> lists lets the script run, on both tiers,
	/// when every type it needs is reached by name (the next test shows one that is not). The script needs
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
	/// <see cref="RunResult.MissingGrants"/> is what one compile found, as its documentation says: the
	/// members of a value whose type is not granted are not bound, so a type reached only through
	/// one appears once that type is granted. <c>File.OpenText</c> returns a <c>StreamReader</c>,
	/// which is not in the safe core either; the first run can only see <c>File</c>, and the second,
	/// with <c>File</c> granted, finds <c>StreamReader</c> at <c>ReadLine</c>. A <c>use</c> listing
	/// both makes the first run name both, which is what the third run shows: the way a script says
	/// all it needs at once.
	/// </summary>
	[Test]
	public async Task A_type_reached_through_one_not_granted_is_found_on_the_next_run()
	{
		const string script = """
			r = File.OpenText("no such file")
			say r.ReadLine()
			""";
		var engine = Engine(ExecutionTier.Interpreter, out _);

		var first = engine.Run(script);
		await Assert.That(first.MissingGrants).IsEquivalentTo(new[] { typeof(File) });

		engine.Allow(typeof(File));
		var second = engine.Run(script);
		await Assert.That(second.MissingGrants).IsEquivalentTo(new[] { typeof(StreamReader) });

		var declared = Engine(ExecutionTier.Interpreter, out _).Run("use System.IO.File, System.IO.StreamReader\n" + script);
		await Assert.That(declared.MissingGrants.Count).IsEqualTo(2);
		await Assert.That(declared.MissingGrants[0]).IsEqualTo(typeof(File));
		await Assert.That(declared.MissingGrants[1]).IsEqualTo(typeof(StreamReader));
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
		await Assert.That(result.Diagnostics[0].Message).Contains("'Reqq.Hosting.Tests.UseTests.Secret'");
		await Assert.That(result.MissingGrants).IsEquivalentTo(new[] { typeof(Secret) });
	}

	/// <summary>
	/// RQ0177 names the type as the <c>use</c> writes it, so the script's own words are in the
	/// message: a generic type with its placeholders, <c>ConcurrentBag of T</c>, rather than the
	/// runtime's <c>ConcurrentBag`1</c>. (The nested case, dots rather than <c>+</c>, is checked by
	/// the test before.) <see cref="RunResult.MissingGrants"/> still holds the definition, which is
	/// what a host grants.
	/// </summary>
	[Test]
	public async Task RQ0177_names_a_generic_type_as_the_use_writes_it()
	{
		var result = Engine(ExecutionTier.Interpreter, out _).Run("use System.Collections.Concurrent.ConcurrentBag of T");

		await Assert.That(result.Diagnostics[0].Message).Contains("'System.Collections.Concurrent.ConcurrentBag of T'");
		await Assert.That(result.MissingGrants).IsEquivalentTo(new[] { typeof(ConcurrentBag<>) });
	}

	/// <summary>
	/// A type nested in a generic type is named with dots and no type arguments, as the outer type's
	/// arity is not written: <c>Dictionary.KeyCollection</c> is nested in <c>Dictionary`2</c>.
	/// <c>Dictionary</c> is in the safe core and its nested types come with it, so the <c>use</c>
	/// finds a granted type and the script has no diagnostic; were the nested type not found, it
	/// would be RQ0101 (unknown type).
	/// </summary>
	[Test]
	public async Task A_use_names_a_type_nested_in_a_generic_type()
	{
		var result = Engine(ExecutionTier.Interpreter, out var output).Run("use System.Collections.Generic.Dictionary.KeyCollection\nsay 1");

		await Assert.That(result.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("1\n");
	}

	/// <summary>
	/// A <c>use</c> silences only the uses of the type it names. <see cref="Timer"/> is nested in
	/// this class, so it shares its simple name with .NET's timers, none of them granted. The script
	/// asks for this one and then uses the simple name <c>Timer</c> with a member only
	/// <c>System.Threading.Timer</c> has, which the binder's guess at an ungranted type by simple
	/// name finds in a <c>System</c> namespace. That use is RQ0133 as it would be without the
	/// <c>use</c>, and both types are missing grants: a <c>use</c> of one <c>Timer</c> said nothing
	/// about another.
	/// </summary>
	[Test]
	public async Task A_use_does_not_silence_another_type_of_the_same_name()
	{
		const string script = """
			use Reqq.Hosting.Tests.UseTests.Timer
			say Timer.ActiveCount
			""";
		var result = Engine(ExecutionTier.Interpreter, out _).Run(script);

		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0177 RQ0133");
		await Assert.That(result.MissingGrants.Count).IsEqualTo(2);
		await Assert.That(result.MissingGrants[0]).IsEqualTo(typeof(Timer));
		await Assert.That(result.MissingGrants[1].Namespace).StartsWith("System");
	}

	/// <summary>
	/// A <c>use</c> of a type settles its simple name against a .NET type of that name that nothing has loaded: this class's
	/// <see cref="Ping"/>, and not <c>System.Net.NetworkInformation.Ping</c>, which no test uses. The script has one error, at
	/// the <c>use</c>, and one missing grant. Were the other found too, <c>reqq</c> would ask its user to allow a type for the
	/// network that the script never meant.
	/// </summary>
	[Test]
	public async Task A_use_settles_the_name_of_a_type_nothing_has_loaded()
	{
		var result = Engine(ExecutionTier.Interpreter, out _).Run("use Reqq.Hosting.Tests.UseTests.Ping\np = Ping()");

		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0177");
		await Assert.That(result.MissingGrants).IsEquivalentTo(new[] { typeof(Ping) });
	}

	/// <summary>
	/// A variable of the script's that is called is the variable, and no .NET type of its name: <c>ZipFile</c> here, whose type is
	/// in a library of its own, and <c>File</c>, whose type is in the core library. The error says what is wrong with the call, and no
	/// grant is missing, so <c>reqq</c> asks for none.
	/// </summary>
	[Test]
	[Arguments("ZipFile")]
	[Arguments("File")]
	public async Task A_variable_that_is_called_is_not_a_type_that_is_not_granted(string name)
	{
		var result = Engine(ExecutionTier.Interpreter, out _).Run($"{name} = 5\nsay {name}(1)");

		await Assert.That(result.Diagnostics.Count).IsEqualTo(1);
		await Assert.That(result.Diagnostics[0].Id).IsNotEqualTo("RQ0133");
		await Assert.That(result.MissingGrants).IsEmpty();
	}

	/// <summary>A public type with the simple name of a .NET one that is in a library no test loads, granted by no test.</summary>
	public sealed class Ping;

	/// <summary>A public type nested in the test class, granted by no test, for the nested <c>use</c>.</summary>
	public sealed class Secret;

	/// <summary>A public type nested in the test class with the simple name of .NET's timers, granted by no test.</summary>
	public sealed class Timer;

	static ReqqEngine Engine(ExecutionTier tier, out StringWriter output)
	{
		output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		return new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
	}
}
