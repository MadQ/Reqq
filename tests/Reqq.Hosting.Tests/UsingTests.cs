using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <c>do using</c> (.NET interop §2, <i>Disposing: do using</i>): the value is disposed when the
/// block ends, however it ends, on both tiers. The conformance suite cannot show it: the safe core
/// has no disposable whose disposal a script can see. These tests grant <see cref="Ledger"/>,
/// whose <see cref="Resource"/> and <see cref="Handle"/> write <c>-name</c> to it when disposed, so
/// the order of what ran and what was disposed can be read back after the run.
/// </summary>
/// <remarks>
/// Each run uses a ledger of its own, named after the test and the tier plus a fresh GUID, so tests
/// that run side by side, the two tiers of one test, and a test run again in the same process
/// never write to the same one.
/// </remarks>
public class UsingTests
{
	/// <summary>
	/// Every way out of a <c>do using</c> block disposes its value, once, right when the block is
	/// left, on both tiers: the end of the block, <c>iterate</c> and <c>leave</c> of a loop around
	/// it, <c>jump</c> to a label outside it, and <c>return</c> from a procedure.
	/// </summary>
	/// <remarks>
	/// Each block notes something, then leaves; the ledger then shows the note before the disposal,
	/// and every disposal before whatever the script did next. <c>iterate</c> runs the block twice,
	/// so its two values are disposed one per pass. The one variable name <c>r</c> is used by every
	/// block, which the block scope allows. Before slice 4d2, <c>do using</c> was a syntax error.
	/// </remarks>
	[Test]
	public async Task Every_way_out_of_a_do_using_block_disposes_it()
	{
		foreach (var tier in Tiers)
		{
			var name = $"ways-{tier}-{Guid.NewGuid():N}";
			Run(tier, $$"""
				log = Ledger.Named("{{name}}")
				do using r = log.Open("end")
					log.Note("in")
				end
				do i = 1 to 2
					do using r = log.Open("iterate" || i)
						iterate i
					end
					log.Note("never")
				end
				do forever
					do using r = log.Open("leave")
						leave
					end
				end
				do using r = log.Open("jump")
					jump past
				end
				log.Note("never")
				past:
				call give log
				log.Note("done")

				procedure give(log as Ledger)
					do using r = log.Open("return")
						return
					end
					log.Note("never")
				end
				""");
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("in -end -iterate1 -iterate2 -leave -jump -return done").Because(tier.ToString());
		}
	}

	/// <summary>
	/// <c>exit</c> inside a <c>do using</c> block disposes the value before the script ends, at the
	/// top level and in a procedure, on both tiers. The two take different paths in both tiers (a
	/// top-level exit leaves the script's body; one in a procedure unwinds every call), so both are
	/// tested.
	/// </summary>
	[Test]
	[Arguments("top", "do using r = log.Open(\"exit\")\n\texit\nend")]
	[Arguments("procedure", "call finish log\n\nprocedure finish(log as Ledger)\n\tdo using r = log.Open(\"exit\")\n\t\texit\n\tend\nend")]
	public async Task Exit_disposes_the_value_of_a_do_using_block(string where, string code)
	{
		foreach (var tier in Tiers)
		{
			var name = $"exit-{where}-{tier}-{Guid.NewGuid():N}";
			Run(tier, $"log = Ledger.Named(\"{name}\")\n{code}");
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("-exit").Because(tier.ToString());
		}
	}

	/// <summary>
	/// An error inside a <c>do using</c> block disposes the value, then goes on as it would have
	/// without the block, on both tiers: the script still fails with the same exception.
	/// </summary>
	/// <remarks>A division by a zero held in a variable, so it is the run-time <see cref="DivideByZeroException"/>, not a constant the binder folds.</remarks>
	[Test]
	public async Task An_error_in_a_do_using_block_disposes_it_and_goes_on()
	{
		foreach (var tier in Tiers)
		{
			var name = $"error-{tier}-{Guid.NewGuid():N}";
			var engine = Engine(tier);
			Assert.Throws<DivideByZeroException>(() => engine.Run($$"""
				log = Ledger.Named("{{name}}")
				zero = 0
				do using r = log.Open("error")
					log.Note("in")
					n = 1 % zero
					log.Note("never")
				end
				"""));
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("in -error").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A run-time error in a <c>do using</c> block is reported at the statement that failed, not at
	/// the <c>do</c> line, on both tiers, and the value is still disposed. The block's finally, which
	/// calls <c>Dispose</c> at the <c>do</c> line, runs before the error reaches the host, so a tier
	/// that took the error's place from the last statement it ran would report line 3.
	/// </summary>
	/// <remarks>
	/// The failing call is on a null <see cref="Ledger"/>, which is RQ1004 with its place in the
	/// message. It is written without indentation, so its column is 1 on both tiers.
	/// </remarks>
	[Test]
	public async Task An_error_in_a_do_using_block_keeps_its_place()
	{
		foreach (var tier in Tiers)
		{
			var name = $"place-{tier}-{Guid.NewGuid():N}";
			var engine = Engine(tier);
			var error = Assert.Throws<Runtime.ReqqException>(() => engine.Run($$"""
				log = Ledger.Named("{{name}}")
				nobody as Ledger = null
				do using r = log.Open("placed")
				log.Note("in")
				nobody.Note("never")
				end
				"""));
			await Assert.That(error.Message).StartsWith("RQ1004 (5,1)").Because(tier.ToString());
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("in -placed").Because(tier.ToString());
		}
	}

	/// <summary>
	/// The other forms and values of <c>do using</c>, on both tiers:
	/// <list type="bullet">
	/// <item>a value alone, with no name, which the block still disposes;</item>
	/// <item>a declared type, <c>r as IDisposable = …</c>, the value converted to it;</item>
	/// <item>null, which is not disposed (no <see cref="NullReferenceException"/>), as in C#;</item>
	/// <item>a struct, <see cref="Handle"/>, disposed through the boxed copy the block keeps;</item>
	/// <item>a nullable struct, disposed when it has a value and skipped when it is empty;</item>
	/// <item>the variable read in the block, the value it was given.</item>
	/// </list>
	/// </summary>
	[Test]
	public async Task The_forms_and_values_of_do_using()
	{
		foreach (var tier in Tiers)
		{
			var name = $"forms-{tier}-{Guid.NewGuid():N}";
			Run(tier, $$"""
				log = Ledger.Named("{{name}}")
				do using log.Open("nameless")
					log.Note("a")
				end
				do using r as IDisposable = log.Open("declared")
					log.Note("b")
				end
				nothing as Resource = null
				do using r = nothing
					log.Note("c")
				end
				do using h = log.Hold("struct")
					log.Note(h.Name)
				end
				some as Handle? = log.Hold("nullable")
				do using h = some
					log.Note("d")
				end
				none as Handle? = null
				do using h = none
					log.Note("e")
				end
				""");
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("a -nameless b -declared c struct -struct d -nullable e").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A struct in a <c>do using</c> variable is disposed as the block left it, on both tiers: calls
	/// in the block change the struct in place, and C# disposes the variable itself, not a copy made
	/// when the block started. <see cref="Counter"/> counts its <c>Add</c> calls and notes the count
	/// when disposed, so a copy from the start would note <c>-tally0</c>.
	/// </summary>
	[Test]
	public async Task A_struct_is_disposed_as_the_block_left_it()
	{
		foreach (var tier in Tiers)
		{
			var name = $"tally-{tier}-{Guid.NewGuid():N}";
			Run(tier, $$"""
				log = Ledger.Named("{{name}}")
				do using t = log.Count()
					t.Add()
					t.Add()
				end
				some as Counter? = log.Count()
				do using t = some
					log.Note("in")
				end
				""");
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("-tally2 in -tally0").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A <c>dynamic</c> value in <c>do using</c> is converted to <see cref="IDisposable"/> when the
	/// block starts, as C# converts it: a disposable one is disposed when the block ends, and one
	/// that is not disposable is an <see cref="InvalidCastException"/> before the block runs, on
	/// both tiers.
	/// </summary>
	/// <remarks>The second block holds a <see cref="Ledger"/>, which is not disposable: its <c>never</c> note must not be in the ledger.</remarks>
	[Test]
	public async Task A_dynamic_value_is_converted_when_the_block_starts()
	{
		foreach (var tier in Tiers)
		{
			var name = $"dynamic-{tier}-{Guid.NewGuid():N}";
			var engine = Engine(tier);
			Assert.Throws<InvalidCastException>(() => engine.Run($$"""
				log = Ledger.Named("{{name}}")
				d as dynamic = log.Open("dynamic")
				do using r = d
					log.Note("in")
				end
				d = log
				do using r = d
					log.Note("never")
				end
				"""));
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("in -dynamic").Because(tier.ToString());
		}
	}

	/// <summary>
	/// Several resources in one <c>do using</c>, <c>do using a = x, b = y</c>, are disposed in the reverse order when the
	/// block ends, on both tiers, as C# disposes several declarations in one <c>using</c>: the ledger shows the block's
	/// note, then <c>-b</c>, then <c>-a</c>. A later resource's value may use an earlier one's name: <c>k</c> is made from
	/// <c>h.Name</c>, so it is <c>h2</c>, and is disposed first. Before 2026-12-19 the comma was a syntax error and the
	/// two took nested blocks.
	/// </summary>
	[Test]
	public async Task Several_resources_are_disposed_in_the_reverse_order()
	{
		foreach (var tier in Tiers)
		{
			var name = $"several-{tier}-{Guid.NewGuid():N}";
			Run(tier, $$"""
				log = Ledger.Named("{{name}}")
				do using a = log.Open("a"), b = log.Open("b")
					log.Note("in")
				end
				do using h = log.Hold("h"), k = log.Hold(h.Name || "2")
				end
				""");
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("in -b -a -h2 -h").Because(tier.ToString());
		}
	}

	/// <summary>
	/// When a later resource of a <c>do using</c> fails to open, the ones before it are disposed, and the block does not
	/// run, on both tiers, as in C#: the second value is a <c>dynamic</c> ledger, which is not disposable, so its
	/// conversion throws <see cref="InvalidCastException"/> as the second resource opens; the first, <c>c</c>, is then
	/// disposed, and the block's note is never made.
	/// </summary>
	[Test]
	public async Task A_resource_that_fails_to_open_leaves_the_earlier_ones_disposed()
	{
		foreach (var tier in Tiers)
		{
			var name = $"fails-{tier}-{Guid.NewGuid():N}";
			var engine = Engine(tier);
			Assert.Throws<InvalidCastException>(() => engine.Run($$"""
				log = Ledger.Named("{{name}}")
				d as dynamic = log
				do using c = log.Open("c"), x = d
					log.Note("never")
				end
				"""));
			await Assert.That(Ledger.Named(name).Text).IsEqualTo("-c").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A struct held by a <c>do using</c> variable is read-only through and through, as C#'s CS1654: assigning its field,
	/// <c>c.Step = 1</c>, setting its property, <c>c.Limit = 2</c>, and setting its indexer, <c>c[0] = 3</c>, are each
	/// RQ0162, as assigning the variable is, while <c>c.Add()</c>, a call that changes the struct, compiles, as in C#.
	/// The three errors are on lines 4, 5 and 6 and none on line 3, so the call is seen not to be refused with them.
	/// Before 2026-12-19 the assignments compiled and changed the struct the block disposes. The check is the binder's,
	/// so both tiers see the same errors; each is run to show it.
	/// </summary>
	[Test]
	public async Task A_struct_in_a_do_using_variable_has_no_field_property_or_indexer_assigned()
	{
		foreach (var tier in Tiers)
		{
			var result = Engine(tier).Run("""
				log = Ledger.Named("never")
				do using c = log.Count()
					c.Add()
					c.Step = 1
					c.Limit = 2
					c[0] = 3
				end
				""");

			await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0162", "RQ0162", "RQ0162"]).Because(tier.ToString());
			await Assert.That(result.Diagnostics.Select(d => d.Line)).IsEquivalentTo([4, 5, 6]).Because(tier.ToString());
		}
	}

	static readonly ExecutionTier[] Tiers = [ExecutionTier.Interpreter, ExecutionTier.Compiled];

	/// <summary>An engine on <paramref name="tier"/> with the ledger's types granted, and <see cref="IDisposable"/> so a script can name it.</summary>
	static ReqqEngine Engine(ExecutionTier tier)
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Culture = CultureInfo.InvariantCulture, Tier = tier };
		engine.Allow([typeof(Ledger), typeof(Resource), typeof(Handle), typeof(Counter), typeof(IDisposable)]);
		return engine;
	}

	/// <summary>Runs <paramref name="script"/> on <paramref name="tier"/>, failing on any diagnostic, so a script that does not compile cannot pass by writing nothing.</summary>
	static void Run(ExecutionTier tier, string script)
	{
		var result = Engine(tier).Run(script);
		if (result.Diagnostics.Count > 0 || !result.Ran)
			throw new InvalidOperationException($"The script did not run on {tier}: {string.Join("; ", result.Diagnostics)}");
	}
}

/// <summary>A record of notes and disposals, one per name, so a test can read it after the script has run.</summary>
public sealed class Ledger
{
	static readonly ConcurrentDictionary<string, Ledger> ledgers = new();
	readonly StringBuilder text = new();

	/// <summary>The ledger called <paramref name="name"/>, made the first time it is asked for.</summary>
	public static Ledger Named(string name) => ledgers.GetOrAdd(name, _ => new Ledger());

	/// <summary>Everything noted, in order, separated by spaces.</summary>
	public string Text
	{
		get
		{
			lock (text)
				return text.ToString().TrimEnd();
		}
	}

	/// <summary>Adds <paramref name="what"/>.</summary>
	public void Note(string what)
	{
		lock (text)
			text.Append(what).Append(' ');
	}

	/// <summary>A class that notes <c>-name</c> here when disposed.</summary>
	public Resource Open(string name) => new(this, name);

	/// <summary>A struct that notes <c>-name</c> here when disposed.</summary>
	public Handle Hold(string name) => new(this, name);

	/// <summary>A struct that counts its <c>Add</c> calls and notes the count here when disposed.</summary>
	public Counter Count() => new(this);
}

/// <summary>A disposable class: disposing it notes <c>-name</c> in its ledger.</summary>
public sealed class Resource(Ledger ledger, string name) : IDisposable
{
	/// <inheritdoc/>
	public void Dispose() => ledger.Note("-" + name);
}

/// <summary>A mutable disposable struct: disposing it notes <c>-tally</c> and how many times <see cref="Add"/> was called on it.</summary>
public struct Counter(Ledger ledger) : IDisposable
{
	int count;

	/// <summary>A field a script may try to assign, which a <c>do using</c> variable's struct refuses (RQ0162).</summary>
	public int Step;

	/// <summary>A property a script may try to set, which a <c>do using</c> variable's struct refuses as well (RQ0162).</summary>
	public int Limit { readonly get => Step; set => Step = value; }

	/// <summary>An indexer a script may try to set, refused the same way (RQ0162).</summary>
	public int this[int index] { readonly get => Step + index; set => Step = value - index; }

	/// <summary>Counts one more.</summary>
	public void Add() => count++;

	/// <inheritdoc/>
	public readonly void Dispose() => ledger.Note("-tally" + count);
}

/// <summary>A disposable struct: disposing it notes <c>-name</c> in its ledger.</summary>
public readonly struct Handle(Ledger ledger, string name) : IDisposable
{
	/// <summary>The name it was given.</summary>
	public string Name => name;

	/// <inheritdoc/>
	public void Dispose() => ledger.Note("-" + name);
}
