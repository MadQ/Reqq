using System.Globalization;
using System.Runtime.CompilerServices;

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

	/// <summary>
	/// <c>not</c> on an enum stored as a <c>byte</c> complements its number within the byte, as
	/// C#'s <c>~</c> does: <c>not Small.A</c> (A is 1) is 254, whether the operand is the constant or a
	/// variable holding it. The operator works on the promoted <c>int</c> (giving -2) and converts
	/// back unchecked, as C# defines it, so the constant must fold the same way the variable runs.
	/// </summary>
	/// <remarks>
	/// Before the fix the constant was folded as a checked conversion, so -2 did not fit the byte and
	/// the script failed to compile with RQ0108, while the variable printed 254. <see cref="Small"/> is
	/// declared here because no enum of the safe core is stored as a byte.
	/// </remarks>
	[Test]
	public async Task Not_on_a_byte_enum_wraps_for_a_constant_as_for_a_variable_on_both_tiers()
	{
		const string script = """
			s = Small.A
			say int(not Small.A) int(not s) int(not Small.A and Small.B)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Small))).IsEqualTo(Twice("""
			254 254 2
			"""));
	}

	/// <summary>
	/// <c>do over</c> a multi-dimensional array gives its elements as its element type, as C#'s
	/// <c>foreach</c> does, though its enumerator (Array's own) gives them as <c>object</c>: each is
	/// unboxed to the element type, then converted to the loop variable's type as any element is.
	/// <see cref="Grid.Of"/> gives the 2×2 array 1, 2, 3, 4, so doubling each <c>int</c> sums to 20,
	/// and the same elements as <c>long</c> sum to 10.
	/// </summary>
	/// <remarks>
	/// Before the fix the elements were <c>object</c>, so <c>v * 2</c> did not bind. Reqq has no syntax
	/// for a multi-dimensional array, which is why the conformance suite cannot show this: a granted
	/// type has to make one.
	/// </remarks>
	[Test]
	public async Task Do_over_a_multidimensional_array_gives_its_element_type_on_both_tiers()
	{
		const string script = """
			g = Grid.Of()
			s = 0
			do v over g
				s += v * 2
			end
			total as long = 0
			do w as long over g
				total += w
			end
			say s total
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Grid))).IsEqualTo(Twice("""
			20 10
			"""));
	}

	/// <summary>
	/// A constant zero of any integer type converts to any enum, as in C# (spec §10.2.4), and that
	/// conversion may lead into a user-defined one: <c>byte(0)</c> is a <c>byte</c> constant, which
	/// converts to <see cref="DayOfWeek"/> (Sunday), which <see cref="Weekday"/>'s implicit operator
	/// takes.
	/// </summary>
	/// <remarks>
	/// The binder caches user-defined conversions by type and looks again with the constant only
	/// where a constant can matter. A first version of that cache counted only <c>int</c> and
	/// <c>long</c> constants, so this zero, a <c>byte</c>, got the cached answer for any byte (none)
	/// and the assignment did not bind.
	/// </remarks>
	[Test]
	public async Task A_zero_of_any_integer_type_reaches_a_user_conversion_from_an_enum()
	{
		const string script = """
			w as Weekday = byte(0)
			say w.Day
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Weekday))).IsEqualTo(Twice("""
			Sunday
			"""));
	}

	/// <summary>
	/// The default of a <c>parse</c> target (language design §7) is used when no word is left, also for a type a string converts to by
	/// the type's own operator: the operator gets the default, and never the null that says that nothing was there.
	/// </summary>
	/// <remarks>
	/// <see cref="Tag"/> makes a value of null, so as a <c>Tag?</c> it once hid the default, and the script wrote <c>[]</c>.
	/// <see cref="Slug"/> rejects null, so its script once ended in an exception. The words that are there show that they still win.
	/// The defaults after them are null, a value that has the target's type already (a first fix made a text of every default, which
	/// refused it), and one that is awaited, which splits the script between the read and its use.
	/// </remarks>
	[Test]
	public async Task A_default_of_a_parse_target_reaches_the_types_own_conversion()
	{
		const string script = """
			parse value "" with a as Tag? or "x" b as Slug or "y"
			say "[" || a.Value.Text || "]" b.Text
			parse value "p q" with c as Tag? or "x" d as Slug or "y"
			say "[" || c.Value.Text || "]" d.Text
			parse value "" with e as Tag? or null f as Slug or null g as Tag or "z" h as Slug or b
			say (e is null) (f is null) g.Text h.Text
			parse value "" with i as Tag or g j as Slug or (await Task.FromResult("late"))
			say i.Text j.Text
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Tag), typeof(Slug), typeof(Task), typeof(Task<>))).IsEqualTo(Twice("""
			[x] y
			[p] q
			True True z y
			z late
			"""));
	}
	/// <summary>
	/// A variable named like a member of an enum is RQ0208 only where that enum is expected (.NET
	/// interop §2, <i>Enums</i>). Where a <see cref="Weekday"/> is, whose implicit operator takes a
	/// <see cref="DayOfWeek"/>, the enum is only a step of the conversion: a bare member would not do
	/// there, so the variable is not in its way.
	/// </summary>
	/// <remarks>
	/// <c>Monday</c> holds Friday, so the output tells the variable from the member. The conversion's
	/// first step was once checked as any place that expects the enum is, which refused this script.
	/// </remarks>
	[Test]
	public async Task A_variable_named_like_a_member_goes_through_a_user_conversion()
	{
		const string script = """
			Monday = DayOfWeek.Friday
			w as Weekday = Monday
			say w.Day
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Weekday))).IsEqualTo(Twice("""
			Friday
			"""));
	}

	/// <summary>
	/// A null array reads as empty (language design §5): its <c>Length</c> is 0 and an element read
	/// gives the element default, for a one-dimensional array of strings (null, which a concatenation
	/// writes as nothing, so <c>[]</c>) and a two-dimensional one of <c>int</c>s (0). The index is not
	/// evaluated, as with any read of a null receiver: <see cref="NullArrays.Count"/> would add one to
	/// <see cref="NullArrays.Counted"/>, which the script prints after the reads: 0 on each tier.
	/// The counter is static, so the script sets it to 0 first: each tier's run then counts only its
	/// own reads, and a repeated run in the same process starts from 0 too.
	/// (An element write is RQ1004; the conformance suite shows that for a list.)
	/// </summary>
	/// <remarks>
	/// Reqq has no syntax for an array type, so a script cannot declare a null array; a granted type
	/// hands it one. The two tiers read a null array differently (the interpreter tests the value, the
	/// IL tier branches past <c>ldelem</c>), so both are run.
	/// </remarks>
	[Test]
	public async Task A_null_array_reads_as_empty_on_both_tiers()
	{
		const string script = """
			NullArrays.Counted = 0
			words = NullArrays.Words()
			grid = NullArrays.Grid()
			say words.Length "[" || words[NullArrays.Count()] || "]" grid.Length grid[1, NullArrays.Count()] NullArrays.Counted
			""";

		await Assert.That(RunOnBothTiers(script, typeof(NullArrays))).IsEqualTo(Twice("""
			0 [] 0 0 0
			"""));
	}

	/// <summary>
	/// The sandbox applies to a <c>dynamic</c> value's run-time type (.NET interop §2, <i>Members of
	/// <c>dynamic</c> values</i>). <see cref="Hidden"/> is not granted, so a dynamic holding one
	/// shows the members of its nearest granted base class, <see cref="Shown"/>: <c>Name</c>, and
	/// <c>Speak()</c>, which runs Hidden's override, as a call through the base class does in C#.
	/// <c>CompareTo</c> is not Shown's, so it is looked for in the granted interfaces Hidden
	/// implements, and found in <see cref="IComparable"/> (safe core). <see cref="Faceless"/> has no
	/// granted base but <see cref="object"/>, and is reached through the interface alone. Hidden's
	/// own <c>Secret</c> is in neither, so reading it is RQ1005 on both tiers.
	/// </summary>
	/// <remarks>
	/// Only <see cref="Hider"/>, which hands the objects out as <see cref="object"/>, and Shown are
	/// granted. The values 42 and 7 are what each type's <c>CompareTo</c> returns, so the output says
	/// whose method ran.
	/// </remarks>
	[Test]
	public async Task A_dynamic_value_of_a_type_not_granted_shows_its_granted_base_and_interfaces()
	{
		const string script = """
			h as dynamic = Hider.Hidden()
			f as dynamic = Hider.Faceless()
			say h.Name h.Speak() h.CompareTo(h) f.CompareTo(f)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Hider), typeof(Shown))).IsEqualTo(Twice("""
			shown hidden 42 7
			"""));

		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			engine.Allow(typeof(Hider), typeof(Shown));
			var error = Assert.Throws<Runtime.ReqqException>(() => engine.Run("h as dynamic = Hider.Hidden()\nsay h.Secret"));
			await Assert.That(error.Id).IsEqualTo("RQ1005").Because(tier.ToString());
		}
	}

	/// <summary>
	/// An element of a struct that is not a variable cannot be written, with a <c>dynamic</c> index
	/// as with a static one: <c>Cells.Make()</c> is a copy, so writing its element would change
	/// nothing (C#'s CS1612), and both are RQ0138 when the script is compiled. Before the review loop
	/// on slice 3a, the dynamic one bound, and its write went to a box of the copy and was lost.
	/// </summary>
	/// <remarks>
	/// <see cref="Cells"/> is a granted struct with a settable indexer, which the safe core does not
	/// have (its structs with indexers are read-only or spans). The test counts the diagnostics rather
	/// than matching their text: two per tier, one for each write, shows that neither form slipped
	/// through.
	/// </remarks>
	[Test]
	public async Task A_dynamic_index_into_a_struct_copy_cannot_be_written()
	{
		const string script = """
			i as dynamic = 0
			Cells.Make()[0] = 1
			Cells.Make()[i] = 1
			""";

		var output = RunOnBothTiers(script, typeof(Cells));
		await Assert.That(output.Split("RQ0138").Length - 1).IsEqualTo(4).Because(output);
	}

	/// <summary>
	/// <c>=</c> and <c>&lt;&gt;</c> on <c>dynamic</c> values of a reference type call its
	/// <c>operator ==</c>, as they do on static ones (.NET interop §2, <i>Operators and conversions
	/// on <c>dynamic</c> values</i>): two <see cref="Version"/> objects made from the same text are
	/// equal, in a dynamic and against a static Version alike. <see cref="System.Text.StringBuilder"/>
	/// has no such operator, so its <c>=</c> stays a reference comparison: a copy of the reference is
	/// equal, a new builder is not.
	/// </summary>
	/// <remarks>
	/// The break slice 3b records: before it, a dynamic <c>a = b</c> on two Versions compared
	/// references and printed False, where the same line on static Versions printed True. Version is
	/// outside the safe core, which is why this is not a conformance case.
	/// </remarks>
	[Test]
	public async Task Equality_on_dynamic_values_calls_the_type_operator_on_both_tiers()
	{
		const string script = """
			a as dynamic = Version("1.2")
			b as dynamic = Version("1.2")
			say (a = b) (a <> b) (a = Version("1.2")) (a = Version("1.3"))
			s as dynamic = StringBuilder()
			t = s
			say (s = t) (s = StringBuilder())
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Version))).IsEqualTo(Twice("""
			True False True False
			True False
			"""));
	}

	/// <summary>
	/// The sandbox applies to the operators of a <c>dynamic</c> value's run-time type as to its
	/// members: <see cref="Tally"/>'s own <c>+</c> is used when Tally is granted, and when it is not,
	/// the value is seen as its nearest granted base, <see cref="object"/>, which has no <c>+</c>, so
	/// <c>x + x</c> is RQ1002 on both tiers.
	/// </summary>
	/// <remarks>
	/// <see cref="Hider"/> hands the Tally out as an <see cref="object"/>, so the script never names
	/// its type: only the grant decides. 1 + 1 printing <c>2</c> shows that Tally's operator ran.
	/// </remarks>
	[Test]
	public async Task The_operators_of_a_dynamic_value_follow_the_sandbox()
	{
		const string script = """
			x as dynamic = Hider.Tally()
			say x + x
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Hider), typeof(Tally))).IsEqualTo(Twice("2"));

		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			engine.Allow(typeof(Hider));
			var error = Assert.Throws<Runtime.ReqqException>(() => engine.Run(script));
			await Assert.That(error.Id).IsEqualTo("RQ1002").Because(tier.ToString());
		}
	}

	/// <summary>
	/// The test of a <c>do</c> loop whose control variable is <c>dynamic</c> is converted to
	/// <c>bool</c> as every other conversion from <c>dynamic</c> is: by the run-time type's own
	/// <c>implicit</c> operator where it has one. <see cref="Step"/>'s <c>&lt;=</c> gives a
	/// <see cref="Verdict"/>, not a <c>bool</c>, and Verdict becomes a bool only through its own
	/// <c>implicit operator bool</c>; the loop must run 1, 2, 3 on both tiers.
	/// </summary>
	/// <remarks>
	/// Before, the loop test was made a bool by the predefined conversions alone, so this loop threw
	/// <see cref="InvalidCastException"/> while <c>b as bool = i &lt;= e</c> worked: the two
	/// conversions disagreed. <see cref="Hider"/> hands the Steps out as <see cref="object"/>, so the
	/// control variable is <c>dynamic</c> and every operator in the loop is resolved when it runs:
	/// Step's <c>+ int</c> for the default step of 1, its <c>&lt;=</c> for the test (the step is a
	/// positive constant, so the test is <c>i &lt;= e</c>). Verdict is granted too, or the sandbox
	/// would show it as an <see cref="object"/>, which has no conversion to bool.
	/// </remarks>
	[Test]
	public async Task A_dynamic_loop_test_converts_to_bool_by_the_type_own_operator()
	{
		const string script = """
			s as dynamic = Hider.Step(1)
			e as dynamic = Hider.Step(3)
			do i = s to e
				say i
			end
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Hider), typeof(Step), typeof(Verdict))).IsEqualTo(Twice("""
			1
			2
			3
			"""));
	}

	/// <summary>
	/// Arguments passed by reference (.NET interop §2, <i><c>ref</c> and <c>out</c> arguments</i>)
	/// reach the parameter shapes the safe core offers no example of, the same on both tiers:
	/// <list type="bullet">
	/// <item>a constructor's <c>out</c> parameter declares <c>n</c> and writes it: <c>"abc"</c> has 3
	/// characters, and the object is still made (<c>abc 3</c>);</item>
	/// <item>an <c>in</c> parameter takes a plain value, a literal or a variable, which the IL tier
	/// must pass by a temporary's address (<c>42 14</c>);</item>
	/// <item>a generic <c>ref T</c> infers <c>T</c> from the variables, <c>string</c>, and both are
	/// written back: <c>a</c> and <c>b</c> swap (<c>y x</c>);</item>
	/// <item><c>ref</c> on a procedure's own parameter, which the IL tier stores with <c>starg</c>
	/// and the interpreter in the procedure's stack frame: 5 bumped to 6, and the caller's <c>k</c>
	/// is untouched, since the parameter is a copy (<c>6 5</c>).</item>
	/// </list>
	/// </summary>
	/// <remarks>A method that throws leaves its variables as they were: see <see cref="A_method_that_throws_writes_no_ref_argument_back_on_both_tiers"/>.</remarks>
	[Test]
	public async Task Arguments_passed_by_reference_reach_every_parameter_shape_on_both_tiers()
	{
		const string script = """
			p = Measured("abc", out n)
			say p.Text n
			seven = 7
			say Refs.Twice(21) Refs.Twice(seven)
			a = "x"
			b = "y"
			Refs.Swap(ref a, ref b)
			say a b
			k = 5
			say bump(k) k

			procedure bump(value as int) as int
				Refs.Bump(ref value)
				return value
			end
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Measured), typeof(Refs))).IsEqualTo(Twice("""
			abc 3
			42 14
			y x
			6 5
			"""));
	}

	/// <summary>
	/// A plain value given to a method with two overloads that differ only in that one takes the
	/// parameter by value and the other as <c>in</c> (<see cref="Refs.Pick(int)"/> and
	/// <see cref="Refs.Pick(in int)"/>) goes to the by-value one, as C# chooses it, instead of being
	/// an ambiguous call: both overloads take the value, with the same parameter type, so only that
	/// last tie-break tells them apart. A literal and a variable are both tried, since the IL tier
	/// would pass either to the <c>in</c> overload by a temporary's address; each must print
	/// <c>value</c>, on both tiers.
	/// </summary>
	[Test]
	public async Task A_value_goes_to_the_by_value_overload_rather_than_the_in_one()
	{
		const string script = """
			seven = 7
			say Refs.Pick(1)
			say Refs.Pick(seven)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Refs))).IsEqualTo(Twice("""
			value 1
			value 7
			"""));
	}

	/// <summary>
	/// An <c>in</c> parameter takes a plain value in a call chosen at run time as it does in one
	/// bound before the run (#10): the run-time binder passes only values, and an <c>in</c>
	/// parameter takes one. Before #10 it refused every method with a reference parameter, so the
	/// same call failed with RQ1005 once an argument was <c>dynamic</c>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="Refs.Twice(in int)"/> with a <c>dynamic</c> 5 gives 10. <see cref="Refs.Pick(int)"/>
	/// still wins over <see cref="Refs.Pick(in int)"/> at run time, by the tie-break C# uses and the
	/// binder uses before the run, so <c>value 5</c>: now that the <c>in</c> overload is a candidate
	/// at run time too, this shows the two times choose alike.
	/// </para>
	/// <para>
	/// <see cref="Slots"/>' indexer takes its index as <c>in</c>. Written and read with an <c>int</c>
	/// index (7, bound before the run) and with a <c>dynamic</c> one (9, at run time; the setter is
	/// chosen apart from the getter there), each reads back what was written to its slot.
	/// </para>
	/// </remarks>
	[Test]
	public async Task An_in_parameter_takes_a_value_in_a_call_chosen_at_run_time_on_both_tiers()
	{
		const string script = """
			n as dynamic = 5
			say Refs.Twice(n)
			say Refs.Pick(n)
			s = Slots()
			s[1] = 7
			say s[1]
			k as dynamic = 2
			s[k] = 9
			say s[k] s[1]
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Refs), typeof(Slots))).IsEqualTo(Twice("""
			10
			value 5
			7
			9 7
			"""));
	}

	/// <summary>
	/// User-defined operators and conversions whose parameters are <c>in</c>, common on large
	/// structs, are used as C# uses them (#10), the same on both tiers: before #10 the binder left
	/// them out, so <c>+</c> on two <see cref="Big"/> values was RQ0105 and the conversion to
	/// <c>int</c> RQ0102.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>Big(1) + Big(2)</c> is <c>Big 3</c>; <c>-a</c>, a unary operator, <c>Big -1</c>; the same
	/// <c>+</c> with a <c>dynamic</c> operand, chosen at run time, <c>Big 3</c> too. <c>i as int =
	/// Big(4)</c> goes through the implicit conversion, which takes its <c>Big</c> as <c>in</c>: 4.
	/// </para>
	/// <para>
	/// On <c>Big?</c> values the operator is lifted, as C# lifts it whatever the parameters'
	/// modifier: with a value on each side it is called (<c>Big 3</c>), which the IL tier does by
	/// passing each operand's value by a temporary's address; with <c>null</c> on one side it is not,
	/// and the result is null, which <c>say</c> writes as an empty line. The conversion lifts the
	/// same way: <c>Big?</c> to <c>int?</c> gives 1 for <c>a</c> and null for <c>null</c>, so
	/// <c>say j k</c> writes <c>1</c> and a space before the empty <c>k</c>.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Operators_and_conversions_with_in_parameters_are_used_on_both_tiers()
	{
		const string script = """
			a = Big(1)
			b = Big(2)
			say a + b
			say -a
			d as dynamic = a
			say d + b
			i as int = Big(4)
			say i
			x as Big? = a
			y as Big? = null
			say x + b
			say x + y
			j as int? = x
			k as int? = y
			say j k
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Big))).IsEqualTo(Twice("""
			Big 3
			Big -1
			Big 3
			4
			Big 3

			1 
			"""));
	}

	/// <summary>
	/// Events (.NET interop §2, <i>Events and delegate arithmetic</i>) take handlers with <c>+=</c>
	/// and give them up with <c>-=</c>, on an instance event and a static one, the same on both tiers.
	/// The safe core has no type with an event, so <see cref="Alarm"/> is granted:
	/// <list type="bullet">
	/// <item>a handler kept in a variable, <c>note</c>, and an untyped lambda that takes the event's
	/// type, <c>Action of string</c>, both hear the first ring (<c>one(one)</c>);</item>
	/// <item><c>-=</c> with the same variable removes <c>note</c>, so the second ring reaches only the
	/// lambda (<c>(two)</c>), and the event is left with 1 handler;</item>
	/// <item>the static event, written through the type, hears both rings (2), and is emptied again
	/// at the end (0 listeners), so the second tier's run starts as the first did; if <c>-=</c> on a
	/// static event did nothing, the IL tier's line would differ.</item>
	/// </list>
	/// </summary>
	[Test]
	public async Task Handlers_are_added_to_and_removed_from_events_on_both_tiers()
	{
		const string script = """
			alarm = Alarm()
			heard = ""
			note = lam (what as string) do
				heard ||= what
			end
			alarm.Rang += note
			alarm.Rang += lam w do
				heard ||= "(" || w || ")"
			end
			rings = 0
			count = lam (n as int) do
				rings += n
			end
			Alarm.Counted += count
			alarm.Ring("one")
			alarm.Rang -= note
			alarm.Ring("two")
			Alarm.Counted -= count
			say heard
			say alarm.Handlers rings Alarm.Listeners
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Alarm))).IsEqualTo(Twice("""
			one(one)(two)
			1 2 0
			"""));
	}

	/// <summary>
	/// The same on a <c>dynamic</c> value, where whether <c>.Rang</c> is an event is known only when
	/// the script runs, and the same on both tiers:
	/// <list type="bullet">
	/// <item><c>a.Rang += note</c> twice adds the handler twice, so the ring is heard twice
	/// (<c>xx</c>), and <c>-=</c> takes one away (1 handler left): the event's own accessors, called
	/// with the receiver's run-time type;</item>
	/// <item><c>a.Snooze</c> is a property of a delegate type, not an event: <c>+=</c> reads it,
	/// combines and writes it back (heard twice, <c>yy</c>), and <c>-=</c> leaves 1;</item>
	/// <item><c>+</c> and <c>-</c> with a <c>dynamic</c> operand combine and remove delegates as with
	/// static ones, on the run-time operator site: <c>d + e</c>, both <c>dynamic</c>, calls
	/// <c>note</c> twice (<c>zz</c>), and <c>both - note</c>, one <c>dynamic</c> and one static,
	/// leaves one call (<c>w</c>). The binder sends both to the site rather than converting the
	/// <c>dynamic</c> one, so its exact-type rule is the one that applies. Before, a dynamic <c>+</c>
	/// found no operator for two delegates.</item>
	/// </list>
	/// The handler is declared <c>Action of string</c>, a delegate type known when the script is
	/// compiled, which is what sends <c>+=</c> on a dynamic member to the handler site.
	/// </summary>
	[Test]
	public async Task Handlers_on_dynamic_values_are_added_and_removed_on_both_tiers()
	{
		const string script = """
			a as dynamic = Alarm()
			heard = ""
			note as Action of string = lam (what as string) do
				heard ||= what
			end
			a.Rang += note
			a.Rang += note
			a.Chime("x")
			a.Rang -= note
			a.Snooze += note
			a.Snooze += note
			a.Wake("y")
			a.Snooze -= note
			d as dynamic = note
			e as dynamic = note
			both = d + e
			both("z")
			less = both - note
			less("w")
			say heard
			say a.Handlers a.Snoozers
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Alarm))).IsEqualTo(Twice("""
			xxyyzzw
			1 1
			"""));
	}

	/// <summary>
	/// A lambda added to an event of a <c>dynamic</c> value is a handler of its natural type, as a
	/// variable of that type is: <c>a.Rang += lam (what as string) …</c> adds it to the event (one
	/// handler, heard once as <c>x</c>), on both tiers. The lambda's parameter is typed, so its natural
	/// type, <c>Action of string</c>, is known when the script is compiled.
	/// </summary>
	/// <remarks>
	/// Before, the lambda took the path of <c>a.Rang = a.Rang + handler</c>, whose read of an event
	/// threw RQ1005 at run time, saying the handler's type was not known when it was. The same
	/// lambda on a delegate property (<c>a.Snooze</c>) worked, so the two members disagreed.
	/// </remarks>
	[Test]
	public async Task A_typed_lambda_is_added_to_an_event_of_a_dynamic_value()
	{
		const string script = """
			a as dynamic = Alarm()
			heard = ""
			a.Rang += lam (what as string) do
				heard ||= what
			end
			a.Chime("x")
			say heard a.Handlers
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Alarm))).IsEqualTo(Twice("""
			x 1
			"""));
	}

	/// <summary>
	/// A lambda or a procedure written at <c>+=</c> on an event of a <c>dynamic</c> value takes the
	/// event's delegate type when it runs, when the signatures are the same, as it takes the type of
	/// an event whose receiver's type is static. <see cref="Alarm.Bonged"/> is a <see cref="Ringing"/>,
	/// not the <c>Action of string</c> that is the lambda's and the procedure's natural type.
	/// </summary>
	/// <remarks>
	/// The script adds a lambda and the procedure <c>hear</c>, raises the event once (both are heard,
	/// <c>lh</c>), then removes <c>hear</c>: one handler is left, so the procedure's retyped delegate
	/// is the same on <c>-=</c> as on <c>+=</c>, one per procedure as with a static receiver. The last
	/// line adds <c>note</c>, a variable of type <c>Action of string</c>: a variable is converted, not
	/// retyped, and there is no conversion, so it is the <see cref="InvalidCastException"/> RQ0102 is
	/// for a static receiver, on both tiers. Before, the lambda and the procedure failed the same way.
	/// </remarks>
	[Test]
	public async Task Handlers_written_at_a_dynamic_event_take_its_delegate_type()
	{
		const string script = """
			a as dynamic = Alarm()
			heard = ""
			a.Bonged += lam (what as string) do
				heard ||= "l"
			end
			a.Bonged += hear
			a.Bong("x")
			a.Bonged -= hear
			say heard a.Bongers
			note as Action of string = hear
			a.Bonged += note

			procedure hear(what as string) expose heard
				heard ||= "h"
			end
			""";

		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var output = new StringWriter();
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow(typeof(Alarm));
			var error = Assert.Throws<InvalidCastException>(() => engine.Run(script));
			await Assert.That(output.ToString().TrimEnd()).IsEqualTo("lh 1").Because(tier.ToString());
			await Assert.That(error.Message).IsEqualTo("Cannot implicitly convert type 'Action of string' to 'Ringing'.").Because(tier.ToString());
		}
	}

	/// <summary>
	/// <c>+=</c> and <c>-=</c> on a member of a <c>dynamic</c> value declared <c>object</c>, which can
	/// hold any delegate: the delegate in it decides, as for <c>d.Tag = d.Tag + note</c> and in C#'s
	/// <c>dynamic</c>, on both tiers. Before, the handler had to have the member's declared type, so
	/// both refused with "Cannot implicitly convert type 'Action of string' to 'object'", a conversion
	/// that exists.
	/// </summary>
	/// <remarks>
	/// <see cref="Alarm.Tag"/> starts null. Adding <c>note</c> twice gives a delegate that prints
	/// <c>x</c> twice when <see cref="Alarm.Fire"/> calls it; removing it once leaves one
	/// (<see cref="Alarm.Tags"/>). Then <c>Tag</c> is given a number: <c>+</c> is not defined for a
	/// number and a delegate, so the last <c>+=</c> is the run-time RQ1002 that
	/// <c>a.Tag = a.Tag + note</c> would give, with the types it holds, not a cast's exception.
	/// </remarks>
	[Test]
	public async Task A_handler_is_added_to_an_object_member_of_a_dynamic_value()
	{
		const string script = """
			a as dynamic = Alarm()
			note as Action of string = lam (s as string) do
				say s
			end
			a.Tag += note
			a.Tag += note
			a.Fire("x")
			a.Tag -= note
			say a.Tags
			a.Tag = 5
			a.Tag += note
			""";

		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var output = new StringWriter();
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow(typeof(Alarm));
			var error = Assert.Throws<Runtime.ReqqException>(() => engine.Run(script));
			await Assert.That(output.ToString().ReplaceLineEndings("\n").TrimEnd()).IsEqualTo("x\nx\n1").Because(tier.ToString());
			await Assert.That(error.Message).IsEqualTo("RQ1002 (11,1): Operator '+' is not defined for int and Action of string.").Because(tier.ToString());
		}
	}

	/// <summary>
	/// <c>-=</c> with a delegate on a member of a <c>dynamic</c> value that is a number, which no
	/// delegate can be in, has no operator: RQ1002 "Operator '-' is not defined for int and Action of
	/// string", as <c>a.Volume = a.Volume - note</c> says, on both tiers. Before, it was a cast error
	/// from the handler to <c>int</c>, which spoke of a conversion nobody wrote.
	/// </summary>
	/// <remarks>
	/// <c>-=</c>, not <c>+=</c>, so the message's operator is shown to follow the one written.
	/// <see cref="Alarm.Volume"/> is an <c>int</c> property; the error is at line 4, the <c>-=</c>.
	/// </remarks>
	[Test]
	public async Task A_handler_on_a_number_member_of_a_dynamic_value_has_no_operator()
	{
		const string script = """
			a as dynamic = Alarm()
			note as Action of string = lam (s as string) do
			end
			a.Volume -= note
			""";

		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			engine.Allow(typeof(Alarm));
			var error = Assert.Throws<Runtime.ReqqException>(() => engine.Run(script));
			await Assert.That(error.Message).IsEqualTo("RQ1002 (4,1): Operator '-' is not defined for int and Action of string.").Because(tier.ToString());
		}
	}

	/// <summary>
	/// <c>+</c> between a delegate and a value whose type converts to the delegate's type by a
	/// user-defined implicit conversion combines them, as C#'s predefined <c>D operator +(D, D)</c>
	/// does, on both tiers. It guards the rule that a delegate and a value that cannot be one is
	/// RQ0105: the test for "can be one" is the implicit conversion, not only a delegate type or null.
	/// </summary>
	/// <remarks>
	/// <see cref="Chord"/> converts to an <c>Action of string</c> that records what it is given in
	/// <see cref="Chord.Heard"/>. <c>both("x")</c> calls the lambda (<c>one x</c>), then the converted
	/// chord, whose <c>Heard</c> is then <c>x</c>. Before, the conversion was refused as RQ0105.
	/// </remarks>
	[Test]
	public async Task A_value_that_converts_to_the_delegate_type_combines_with_it()
	{
		const string script = """
			one as Action of string = lam (s as string) do
				say "one" s
			end
			c = Chord()
			both = one + c
			both("x")
			say "chord" c.Heard
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Chord))).IsEqualTo(Twice("""
			one x
			chord x
			"""));
	}

	/// <summary>
	/// An enum in a run-time error is named as itself, not as the integer type under it:
	/// <c>Cannot convert null to 'DayOfWeek'</c>, on both tiers. <see cref="Type.GetTypeCode"/>
	/// gives an enum its underlying type's code, so before, the message named <c>int</c>.
	/// </summary>
	/// <remarks>A <c>dynamic</c> holding null, converted to a variable of type DayOfWeek, which cannot hold null.</remarks>
	[Test]
	public async Task A_run_time_error_names_an_enum_as_itself()
	{
		const string script = """
			n as dynamic = null
			day as DayOfWeek = n
			""";

		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			engine.Allow(typeof(DayOfWeek));
			var error = Assert.Throws<InvalidCastException>(() => engine.Run(script));
			await Assert.That(error.Message).IsEqualTo("Cannot convert null to 'DayOfWeek' because it is a non-nullable value type.").Because(tier.ToString());
		}
	}

	/// <summary>
	/// Two delegates whose run-time types differ do not combine: <c>+</c> and <c>-</c> throw the
	/// <see cref="InvalidCastException"/> of a failed conversion, on both tiers, rather than letting
	/// <see cref="Delegate.Combine(Delegate, Delegate)"/> or <see cref="Delegate.Remove"/> throw the
	/// <see cref="ArgumentException"/> that names neither type. The binder refuses two different
	/// static types (RQ0102); these are the cases it cannot see.
	/// </summary>
	/// <remarks>
	/// The cases, each with <c>one</c> an <c>Action of string</c> and <c>wide</c> an
	/// <c>Action of object</c>:
	/// <list type="bullet">
	/// <item><c>one + w</c>, with <c>w</c> a <c>dynamic</c> holding <c>wide</c>, which a conversion
	/// would let through by variance, and the same with both <c>dynamic</c>: the operator site's
	/// exact-type rule;</item>
	/// <item><c>narrow</c>, an <c>Action of string</c> holding <c>wide</c> by variance, so both static
	/// types are <c>Action of string</c> and the binder allows it: <c>+</c>, <c>-</c> and <c>+=</c>
	/// meet the check of the run-time types in <c>DynamicOperations.CombineDelegates</c> and
	/// <c>RemoveDelegate</c>. Before, these threw Combine's ArgumentException.</item>
	/// </list>
	/// The lambdas never run; only the <c>+</c> or <c>-</c> is under test.
	/// </remarks>
	[Test]
	[Arguments("both = one + w")]
	[Arguments("o as dynamic = one\nboth = o + w")]
	[Arguments("narrow as Action of string = wide\nboth = one + narrow")]
	[Arguments("narrow as Action of string = wide\nless = one - narrow")]
	[Arguments("narrow as Action of string = wide\none += narrow")]
	public async Task Delegates_of_different_run_time_types_do_not_combine(string line)
	{
		var script = $"""
			one as Action of string = lam (s as string) do
			end
			wide as Action of object = lam (o as object) do
			end
			w as dynamic = wide
			{line}
			""";

		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			var error = Assert.Throws<InvalidCastException>(() => engine.Run(script));
			// Reqq's own message, naming both types: Combine's ArgumentException would not.
			await Assert.That(error.Message).IsEqualTo("Cannot implicitly convert type 'Action of object' to 'Action of string'.").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A field that hides an event of its base class (<c>new</c>) is the member a script reaches, as
	/// in C#, which takes the most derived member of a name: <see cref="LoudBell"/>'s <c>Rang</c> field
	/// can be assigned and called, statically and through a <c>dynamic</c> value, where the base
	/// <see cref="Bell"/>'s event would be RQ0160 or RQ1005. On both tiers, <c>b.Rang = note</c> then
	/// <c>b.Rang("x")</c> prints <c>x</c>; <c>d.Rang += note</c> on the same object combines the field's
	/// delegate (the field path of the dynamic handler site, not the event's add accessor), so
	/// <c>d.Rang("y")</c> prints <c>y</c> twice.
	/// </summary>
	[Test]
	public async Task A_field_that_hides_an_event_is_the_member_used_on_both_tiers()
	{
		const string script = """
			b = LoudBell()
			note as Action of string = lam (s as string) do
				say s
			end
			b.Rang = note
			b.Rang("x")
			d as dynamic = b
			d.Rang += note
			d.Rang("y")
			""";

		await Assert.That(RunOnBothTiers(script, typeof(LoudBell))).IsEqualTo(Twice("""
			x
			y
			y
			"""));
	}

	/// <summary>
	/// <c>await</c> takes any type with C#'s awaitable pattern, not only a task, and blocks the script
	/// until it is done (.NET interop §2, <i>Awaiting</i>). <see cref="Later"/> is not done when it is
	/// first awaited: its awaiter's <c>OnCompleted</c> starts a thread that does the work 20 ms later
	/// and only then runs the continuation, and its <c>GetResult</c> throws if it is called before the
	/// work is done. So <c>42</c> shows the script waited for the other thread, rather than calling
	/// <c>GetResult</c> at once. The second <c>Later</c> is awaited twice: the second time it is done
	/// already, so no thread is started, and <c>GetResult</c> runs once per await (the count, 2).
	/// </summary>
	/// <remarks>
	/// The awaiter is a struct, as a Task's is, so both tiers must call <c>GetResult</c> on a copy
	/// taken after <c>OnCompleted</c>; it holds only a reference to its <see cref="Later"/>, so any
	/// copy sees the work done. The conformance suite awaits tasks only; a hand-written awaitable
	/// needs a host type, which is why this test is here.
	/// </remarks>
	[Test]
	public async Task Await_blocks_until_a_hand_written_awaitable_is_done_on_both_tiers()
	{
		const string script = """
			a = Later(21)
			say await a
			say a.GetResultCalls
			b = Later(5)
			say await b + await b
			say b.GetResultCalls
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Later))).IsEqualTo(Twice("""
			42
			1
			20
			2
			"""));
	}

	/// <summary>
	/// An <c>await</c> in a script lambda that the host calls on a thread with a
	/// <see cref="SynchronizationContext"/>, as a UI thread has, still ends: the task's continuation
	/// is not posted to that context, which could never run it while its thread is blocked in the
	/// wait. <see cref="OnUiThread.Run"/> calls the lambda on a thread whose context queues every
	/// post and never runs it, the way a blocked UI thread's message loop does, and reports
	/// <c>deadlocked</c> if the lambda has not returned within a minute.
	/// </summary>
	/// <remarks>
	/// <c>Task.Delay</c> is the task because it is never done when it is awaited, so the wait, and
	/// with it the continuation, really happens. Before the fix the TaskAwaiter captured the context
	/// and posted the continuation to it, so the run ended <c>deadlocked</c>.
	/// </remarks>
	[Test]
	public async Task Await_in_a_lambda_called_on_a_thread_with_a_context_does_not_deadlock()
	{
		const string script = """
			say OnUiThread.Run(lam () do
				await Task.Delay(20)
			end)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(OnUiThread), typeof(Task))).IsEqualTo(Twice("done"));
	}

	/// <summary>
	/// An <c>await</c> in a script lambda that the host runs as a task on a scheduler of its own
	/// still ends. With no <see cref="SynchronizationContext"/>, a TaskAwaiter queues its
	/// continuation to the current <see cref="TaskScheduler"/>; <see cref="OnOneAtATime.Run"/> runs the
	/// lambda on the exclusive scheduler of a <see cref="ConcurrentExclusiveSchedulerPair"/>, which
	/// would start that continuation only once the lambda's own task is over, and that task is waiting
	/// for it. It reports <c>deadlocked</c> if the lambda has not returned within a minute.
	/// </summary>
	/// <remarks>
	/// The companion of the test above: clearing the context alone left this case to deadlock, which
	/// the review of slice 4d4 found. <c>Task.Delay</c> is the task because it is never done when it
	/// is awaited, so the continuation is really needed.
	/// </remarks>
	[Test]
	public async Task Await_in_a_lambda_run_on_a_one_at_a_time_scheduler_does_not_deadlock()
	{
		const string script = """
			say OnOneAtATime.Run(lam () do
				await Task.Delay(20)
			end)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(OnOneAtATime), typeof(Task))).IsEqualTo(Twice("done"));
	}

	/// <summary>
	/// A method that writes its <c>ref</c> argument and then throws leaves the variable as it was, on
	/// both tiers: a variable passed by reference is copied in and copied back only when the method
	/// returns (.NET interop §2, <i><c>ref</c> and <c>out</c> arguments</i>), which C# would not do.
	/// <see cref="Refs.BumpThenFail"/> writes 6 before it throws, so the <c>catch</c> seeing 5 shows the
	/// write was lost; 6 on either tier would be the tiers passing the variable two ways.
	/// </summary>
	[Test]
	public async Task A_method_that_throws_writes_no_ref_argument_back_on_both_tiers()
	{
		const string script = """
			k = 5
			try
				Refs.BumpThenFail(ref k)
			catch e as InvalidOperationException
				say e.Message k
			end
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Refs))).IsEqualTo(Twice("failed 5"));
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

/// <summary>A base class with an event, which <see cref="LoudBell"/> hides.</summary>
public class Bell
{
	/// <summary>Never raised: it is here to be hidden.</summary>
	public event Action<string>? Rang;

	/// <summary>Raises <see cref="Rang"/>, so the compiler sees it used.</summary>
	protected void Raise(string what) => Rang?.Invoke(what);
}

/// <summary>Hides <see cref="Bell.Rang"/>, an event, with a field of the same name and type.</summary>
public sealed class LoudBell : Bell
{
	/// <summary>The field a script reaches as <c>Rang</c>.</summary>
	public new Action<string>? Rang;
}

/// <summary>An object with an instance event and a static one, which the safe core has no example of.</summary>
public sealed class Alarm
{
	/// <summary>Raised by <see cref="Ring"/> with what rang.</summary>
	public event Action<string>? Rang;

	/// <summary>Raised by every alarm's <see cref="Ring"/> with 1.</summary>
	public static event Action<int>? Counted;

	/// <summary>How many handlers <see cref="Rang"/> has.</summary>
	public int Handlers => Rang?.GetInvocationList().Length ?? 0;

	/// <summary>How many handlers <see cref="Counted"/> has.</summary>
	public static int Listeners => Counted?.GetInvocationList().Length ?? 0;

	/// <summary>Raises both events.</summary>
	public void Ring(string what)
	{
		Rang?.Invoke(what);
		Counted?.Invoke(1);
	}

	/// <summary>A delegate property, not an event: <c>+=</c> on it reads it, combines and writes it back.</summary>
	public Action<string>? Snooze { get; set; }

	/// <summary>How many delegates <see cref="Snooze"/> holds.</summary>
	public int Snoozers => Snooze?.GetInvocationList().Length ?? 0;

	/// <summary>Calls <see cref="Snooze"/>.</summary>
	public void Wake(string what) => Snooze?.Invoke(what);

	/// <summary>
	/// Raises <see cref="Rang"/> only: not the static <see cref="Counted"/>, whose handlers another test
	/// counts while this one may run beside it.
	/// </summary>
	public void Chime(string what) => Rang?.Invoke(what);

	/// <summary>
	/// An event of a delegate type of its own, <see cref="Ringing"/>, with the signature of an
	/// <c>Action of string</c> but not its type: what a lambda's natural type is not, as with most
	/// .NET events (<c>EventHandler</c>, <c>ElapsedEventHandler</c>).
	/// </summary>
	public event Ringing? Bonged;

	/// <summary>How many handlers <see cref="Bonged"/> has.</summary>
	public int Bongers => Bonged?.GetInvocationList().Length ?? 0;

	/// <summary>Raises <see cref="Bonged"/>.</summary>
	public void Bong(string what) => Bonged?.Invoke(what);

	/// <summary>A number, which <c>+=</c> and <c>-=</c> with a delegate have no operator for.</summary>
	public int Volume { get; set; }

	/// <summary>A member that can hold any delegate, or anything else: <c>+=</c> on it goes by what it holds.</summary>
	public object? Tag { get; set; }

	/// <summary>How many delegates <see cref="Tag"/> holds.</summary>
	public int Tags => (Tag as Delegate)?.GetInvocationList().Length ?? 0;

	/// <summary>Calls <see cref="Tag"/> when it holds an <c>Action of string</c>.</summary>
	public void Fire(string what) => (Tag as Action<string>)?.Invoke(what);
}

/// <summary>The delegate type of <see cref="Alarm.Bonged"/>: an <c>Action of string</c> in all but its type.</summary>
public delegate void Ringing(string what);

/// <summary>Not a delegate, but converts to one implicitly: an <c>Action of string</c> that records what it is given in <see cref="Heard"/>.</summary>
public sealed class Chord
{
	/// <summary>What the converted delegate was called with, in order.</summary>
	public string Heard { get; private set; } = "";

	/// <summary>The conversion that lets a <see cref="Chord"/> be added to an <c>Action of string</c>.</summary>
	public static implicit operator Action<string>(Chord chord) => what => chord.Heard += what;
}

/// <summary>
/// A large struct's way with operators: <c>+</c>, unary <c>-</c> and an implicit conversion to
/// <see cref="int"/>, each taking its operands as <c>in</c>, so they are not copied.
/// </summary>
public readonly struct Big(int value)
{
	/// <summary>The value; the operators work on it.</summary>
	public int Value { get; } = value;

	public static Big operator +(in Big a, in Big b) => new(a.Value + b.Value);

	public static Big operator -(in Big a) => new(-a.Value);

	public static implicit operator int(in Big b) => b.Value;

	/// <summary><c>Big</c> and the value, so the output shows which type came back.</summary>
	public override string ToString() => $"Big {Value}";
}

/// <summary>Three numbers behind an indexer that takes its index as <c>in</c>.</summary>
public sealed class Slots
{
	readonly int[] items = new int[3];

	/// <summary>The number in slot <paramref name="index"/>.</summary>
	public int this[in int index]
	{
		get => items[index];
		set => items[index] = value;
	}
}

/// <summary>
/// Methods with the reference parameters the safe core has no example of: <c>in</c>, a plain
/// <c>ref</c>, and a generic <c>ref T</c>.
/// </summary>
public static class Refs
{
	/// <summary>Twice <paramref name="value"/>, which is passed by reference and only read.</summary>
	public static int Twice(in int value) => value * 2;

	/// <summary>Adds one to the variable.</summary>
	public static void Bump(ref int value) => value++;

	/// <summary>Adds one to the variable, then throws an InvalidOperationException saying <c>failed</c>.</summary>
	public static void BumpThenFail(ref int value)
	{
		value++;
		throw new InvalidOperationException("failed");
	}

	/// <summary>Swaps the two variables.</summary>
	public static void Swap<T>(ref T a, ref T b) => (a, b) = (b, a);

	/// <summary>Says it took its argument by value; the overload a plain value goes to, by C#'s last tie-break.</summary>
	public static string Pick(int value) => $"value {value}";

	/// <summary>Says it took its argument as <c>in</c>: the same parameter type as the other <c>Pick</c>, by reference.</summary>
	public static string Pick(in int value) => $"in {value}";
}

/// <summary>
/// A text with a constructor that also gives its length through an <c>out</c> parameter.
/// </summary>
public sealed class Measured
{
	/// <summary>Keeps <paramref name="text"/> and gives its length.</summary>
	public Measured(string text, out int length)
	{
		Text = text;
		length = text.Length;
	}

	/// <summary>The text.</summary>
	public string Text { get; }
}

/// <summary>
/// A day, made from a <see cref="DayOfWeek"/> by an implicit conversion.
/// </summary>
/// <param name="day">The day.</param>
public sealed class Weekday(DayOfWeek day)
{
	/// <summary>The day.</summary>
	public DayOfWeek Day { get; } = day;

	/// <summary>The day as a Weekday.</summary>
	public static implicit operator Weekday(DayOfWeek day) => new(day);
}

/// <summary>A text a string converts to, null as well, which gives one without text.</summary>
/// <param name="text">The text.</param>
public readonly struct Tag(string? text)
{
	/// <summary>The text.</summary>
	public string? Text => text;

	/// <summary>The string as a Tag.</summary>
	public static implicit operator Tag(string? text) => new(text);
}

/// <summary>A text a string converts to, but not null, which throws.</summary>
/// <param name="text">The text.</param>
public sealed class Slug(string text)
{
	/// <summary>The text.</summary>
	public string Text { get; } = text ?? throw new ArgumentNullException(nameof(text));

	/// <summary>The string as a Slug.</summary>
	public static implicit operator Slug(string text) => new(text);
}
/// <summary>
/// Null arrays, which a script cannot declare itself, and an index that counts its uses.
/// </summary>
public static class NullArrays
{
	/// <summary>How many times <see cref="Count"/> ran.</summary>
	public static int Counted { get; set; }

	/// <summary>A null array of strings.</summary>
	public static string[]? Words() => null;

	/// <summary>A null two-dimensional array of <c>int</c>s.</summary>
	public static int[,]? Grid() => null;

	/// <summary>Index 0, counted.</summary>
	public static int Count() => Counted++ * 0;
}

/// <summary>A struct with a settable indexer, handed out as a copy.</summary>
public struct Cells
{
	int first;

	/// <summary>Any index reads and writes the one cell.</summary>
	public int this[int index] { readonly get => first; set => first = value; }

	/// <summary>A new, empty Cells: a value, not a variable.</summary>
	public static Cells Make() => default;
}

/// <summary>A class a test grants, as the base of one it does not (<see cref="Hidden"/>).</summary>
public class Shown
{
	/// <summary>Always <c>shown</c>.</summary>
	public string Name => "shown";

	/// <summary><c>base</c> here; a derived class says otherwise.</summary>
	public virtual string Speak() => "base";
}

/// <summary>A class no test grants, seen by a script through <see cref="Shown"/> and <see cref="IComparable"/>.</summary>
public sealed class Hidden : Shown, IComparable
{
	/// <summary>Hidden's own, which a script cannot reach.</summary>
	public string Secret => "secret";

	/// <summary>Always <c>hidden</c>.</summary>
	public override string Speak() => "hidden";

	/// <summary>Always 42, to show this one ran.</summary>
	public int CompareTo(object? other) => 42;
}

/// <summary>A class no test grants, with no base but <see cref="object"/>, seen by a script through <see cref="IComparable"/> alone.</summary>
public sealed class Faceless : IComparable
{
	/// <summary>Always 7, to show this one ran.</summary>
	public int CompareTo(object? other) => 7;
}

/// <summary>A count with its own <c>+</c>, which a script may use only when the type is granted.</summary>
/// <param name="count">The count.</param>
public sealed class Tally(int count)
{
	/// <summary>The count.</summary>
	public int Count { get; } = count;

	/// <summary>The sum of two tallies.</summary>
	public static Tally operator +(Tally a, Tally b) => new(a.Count + b.Count);

	/// <summary>The count, as text.</summary>
	public override string ToString() => Count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A loop counter whose comparisons give a <see cref="Verdict"/>, not a <c>bool</c>.</summary>
/// <param name="value">The count.</param>
public sealed class Step(int value)
{
	/// <summary>The count.</summary>
	public int Value { get; } = value;

	/// <summary>The count moved on by <paramref name="by"/>.</summary>
	public static Step operator +(Step a, int by) => new(a.Value + by);

	/// <summary>Whether <paramref name="a"/> is at most <paramref name="b"/>, as a Verdict.</summary>
	public static Verdict operator <=(Step a, Step b) => new(a.Value <= b.Value);

	/// <summary>Whether <paramref name="a"/> is at least <paramref name="b"/>, as a Verdict.</summary>
	public static Verdict operator >=(Step a, Step b) => new(a.Value >= b.Value);

	/// <summary>The count, as text.</summary>
	public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A yes or no that is not a <c>bool</c>, and becomes one only by its own implicit conversion.</summary>
/// <param name="holds">Yes or no.</param>
public readonly struct Verdict(bool holds)
{
	readonly bool holds = holds;

	/// <summary>The verdict as a bool.</summary>
	public static implicit operator bool(Verdict verdict) => verdict.holds;
}

/// <summary>Hands out objects of types a test does not grant, as <see cref="object"/>.</summary>
public static class Hider
{
	/// <summary>A <see cref="Hidden"/>.</summary>
	public static object Hidden() => new Hidden();

	/// <summary>A <see cref="Faceless"/>.</summary>
	public static object Faceless() => new Faceless();

	/// <summary>A <see cref="Tally"/> of 1.</summary>
	public static object Tally() => new Tally(1);

	/// <summary>A <see cref="Step"/> of <paramref name="value"/>.</summary>
	public static object Step(int value) => new Step(value);
}

/// <summary>
/// A maker of a multi-dimensional array, which Reqq cannot write itself.
/// </summary>
public static class Grid
{
	/// <summary>The 2×2 array of 1 and 2, then 3 and 4.</summary>
	public static int[,] Of() => new[,] { { 1, 2 }, { 3, 4 } };
}

/// <summary>
/// An enum stored as a byte, for <c>not</c>'s wrap within it.
/// </summary>
[Flags]
public enum Small : byte
{
	/// <summary>The first bit.</summary>
	A = 1,

	/// <summary>The second bit.</summary>
	B = 2,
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

	/// <summary>
	/// How often MoveNext has been called on any enumerator of it. It is kept here, not in the
	/// struct, because a tier that copied the enumerator for each call would lose a count kept there
	/// as it loses <c>next</c>.
	/// </summary>
	int moves;

	/// <summary>A new enumerator, which gives <c>from</c>, then each number below it down to 1.</summary>
	public Enumerator GetEnumerator() => new(this, from);

	/// <summary>The enumerator: a struct, as List's is, so <c>do over</c> must not copy it between calls.</summary>
	public struct Enumerator(Countdown owner, int next) : IDisposable
	{
		/// <summary>The number of this pass.</summary>
		public int Current { get; private set; }

		/// <summary>
		/// Moves to the next number; false once 1 has been given. A tier that copied the enumerator
		/// would call it forever, since <c>next</c> would never go down: past 100 calls it throws, so
		/// that regression fails the test instead of hanging the run (the test calls it 7 times).
		/// </summary>
		public bool MoveNext()
		{
			if (++owner.moves > 100)
				throw new InvalidOperationException("MoveNext was called over 100 times: the enumerator is being copied between calls.");
			if (next == 0)
				return false;
			Current = next--;
			return true;
		}

		/// <summary>Counts the disposal on the collection.</summary>
		public readonly void Dispose() => owner.Disposed++;
	}
}

/// <summary>
/// Runs a script's lambda the way a UI thread would call it: on a thread whose
/// <see cref="SynchronizationContext"/> never runs what is posted to it, since the thread is busy
/// (<see cref="GrantedTypeTests.Await_in_a_lambda_called_on_a_thread_with_a_context_does_not_deadlock"/>).
/// </summary>
public static class OnUiThread
{
	/// <summary>A context whose thread never gets to what is posted to it.</summary>
	sealed class Stuck : SynchronizationContext
	{
		public override void Post(SendOrPostCallback d, object? state) { }

		public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();
	}

	/// <summary>
	/// <c>done</c> when <paramref name="action"/> returned, <c>deadlocked</c> when it had not after a
	/// minute, and the exception's type name when it threw. The exception is caught on the thread, so
	/// a script that fails ends this test with that name instead of ending the test host.
	/// </summary>
	public static string Run(Action action)
	{
		string? failure = null;
		var thread = new Thread(() =>
		{
			SynchronizationContext.SetSynchronizationContext(new Stuck());
			try
			{
				action();
			}
			catch (Exception e)
			{
				failure = e.GetType().Name;
			}
		}) { IsBackground = true };
		thread.Start();
		return !thread.Join(TimeSpan.FromSeconds(60)) ? "deadlocked" : failure ?? "done";
	}
}

/// <summary>
/// Runs a script's lambda as a task on a scheduler that runs one task at a time, as a host's
/// own scheduler might (<see cref="GrantedTypeTests.Await_in_a_lambda_run_on_a_one_at_a_time_scheduler_does_not_deadlock"/>).
/// A continuation queued to that scheduler while the lambda's task waits for it would never run.
/// </summary>
public static class OnOneAtATime
{
	/// <summary>
	/// <c>done</c> when <paramref name="action"/> returned, <c>deadlocked</c> when it had not after a
	/// minute, and the exception's type name when it threw.
	/// </summary>
	public static string Run(Action action)
	{
		var scheduler = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
		var task = Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.None, scheduler);
		try
		{
			return task.Wait(TimeSpan.FromSeconds(60)) ? "done" : "deadlocked";
		}
		catch (AggregateException e)
		{
			return e.InnerException!.GetType().Name;
		}
	}
}

/// <summary>
/// An awaitable that is not a task: its work, doubling a number, is done on a thread of its own
/// once something waits for it (<see cref="GrantedTypeTests.Await_blocks_until_a_hand_written_awaitable_is_done_on_both_tiers"/>).
/// </summary>
public sealed class Later
{
	readonly int value;
	readonly ManualResetEventSlim done = new();
	int result;

	public Later(int value) => this.value = value;

	/// <summary>How many times an awaiter's <c>GetResult</c> gave the result.</summary>
	public int GetResultCalls { get; private set; }

	public Awaiter GetAwaiter() => new(this);

	/// <summary>The awaiter: a struct holding only its <see cref="Later"/>, so every copy sees the same work.</summary>
	public readonly struct Awaiter(Later later) : INotifyCompletion
	{
		public bool IsCompleted => later.done.IsSet;

		/// <summary>Starts the work, which runs <paramref name="continuation"/> on its own thread when it is done.</summary>
		public void OnCompleted(Action continuation)
		{
			var work = later;
			new Thread(() =>
			{
				Thread.Sleep(20);
				work.result = work.value * 2;
				work.done.Set();
				continuation();
			}).Start();
		}

		/// <summary>The result, which only exists once the work is done.</summary>
		public int GetResult()
		{
			if (!later.done.IsSet)
				throw new InvalidOperationException("GetResult was called before the work was done.");
			later.GetResultCalls++;
			return later.result;
		}
	}
}
