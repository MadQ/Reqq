using System.Globalization;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Language behaviour that needs a type outside the safe core, which the conformance suite cannot
/// grant: its cases run with the safe core alone. Each test grants its types to an engine, runs one
/// script on both tiers, and expects the same output from each, as a conformance case would.
/// </summary>
public class GrantedTypeTests
{
	/// <summary>
	/// <c>=</c> and <c>&lt;&gt;</c> on a reference type that defines <c>operator ==</c> call it, as C#'s
	/// <c>==</c> does (numeric model §5): two <see cref="Version"/> objects made from the same text
	/// are equal although they are different objects. The operator also handles null, so a
	/// <c>Version?</c> that is null equals another null and differs from a version. A plain
	/// <c>object</c> has no such operator, so its <c>=</c> stays a reference comparison: a copy of
	/// the reference is equal, a new object is not.
	/// </summary>
	/// <remarks>
	/// Version is the type here because it is a class with <c>operator ==</c> that the safe core
	/// leaves out, which is why the conformance suite cannot show this. Before slice 2a, <c>a = b</c>
	/// on two Versions compared references and printed False.
	/// </remarks>
	[Test]
	public async Task Equality_on_a_reference_type_calls_its_operator_on_both_tiers()
	{
		const string script = """
			a = Version("1.2")
			b = Version("1.2")
			say (a = b) (a <> b) (a = Version("1.3"))
			n as Version? = null
			m as Version? = null
			say (n = m) (a = n) (n <> a)
			o = object()
			p = o
			say (o = p) (o = object())
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Version))).IsEqualTo(Twice("""
			True False False
			True False True
			True False
			"""));
	}

	/// <summary>
	/// <c>do over</c> disposes the collection's enumerator however the loop ends, as C#'s
	/// <c>foreach</c> does: after its last pass, at a <c>leave</c>, and at a <c>return</c> from
	/// inside the loop. <see cref="Countdown"/> counts the disposals of its enumerator, so the count
	/// after each loop shows that it ran exactly once per loop: 1, 2, 3.
	/// </summary>
	/// <remarks>
	/// Countdown's enumerator is a mutable struct found by the GetEnumerator pattern, as List's is.
	/// That also checks that the IL tier keeps it in its local rather than boxing or copying it for
	/// each call: a copy would lose what MoveNext changed, so the countdown would never end, and
	/// <c>3 2 1</c> would not be printed.
	/// </remarks>
	[Test]
	public async Task Do_over_disposes_the_enumerator_however_the_loop_ends_on_both_tiers()
	{
		const string script = """
			c = Countdown(3)
			do n over c
				say n
			end
			say c.Disposed
			do n over c
				if n = 2 then leave
			end
			say c.Disposed
			say first(c) c.Disposed

			procedure first(c as Countdown) as int
				do n over c
					return n
				end
				return 0
			end
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Countdown))).IsEqualTo(Twice("""
			3
			2
			1
			1
			2
			3 3
			"""));
	}

	/// <summary>The output of <paramref name="script"/> from the interpreter, then from the IL tier, each with <paramref name="grants"/> granted.</summary>
	static string RunOnBothTiers(string script, params Type[] grants)
	{
		var output = new StringWriter();
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Allow(grants);
			var result = engine.Run(script);
			foreach (var diagnostic in result.Diagnostics)
				output.WriteLine(diagnostic);
		}

		return output.ToString().ReplaceLineEndings("\n");
	}

	/// <summary><paramref name="text"/> as each of the two tiers prints it, one after the other.</summary>
	static string Twice(string text)
	{
		// A raw string's lines end as the source file's do; the output's are normalized to LF.
		text = text.ReplaceLineEndings("\n");
		return $"{text}\n{text}\n";
	}
}

/// <summary>
/// A collection of the numbers from a start down to 1, walked by the GetEnumerator pattern with a
/// mutable struct enumerator, that counts how often an enumerator of it is disposed.
/// </summary>
/// <param name="from">The first number.</param>
public sealed class Countdown(int from)
{
	/// <summary>How many of its enumerators have been disposed.</summary>
	public int Disposed { get; private set; }

	/// <summary>A new enumerator, which gives <c>from</c>, then each number below it down to 1.</summary>
	public Enumerator GetEnumerator() => new(this, from);

	/// <summary>The enumerator: a struct, as List's is, so <c>do over</c> must not copy it between calls.</summary>
	public struct Enumerator(Countdown owner, int next) : IDisposable
	{
		/// <summary>The number of this pass.</summary>
		public int Current { get; private set; }

		/// <summary>Moves to the next number; false once 1 has been given.</summary>
		public bool MoveNext()
		{
			if (next == 0)
				return false;
			Current = next--;
			return true;
		}

		/// <summary>Counts the disposal on the collection.</summary>
		public readonly void Dispose() => owner.Disposed++;
	}
}
