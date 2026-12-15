using System.Globalization;
using System.Runtime.ExceptionServices;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Lambdas with .NET types outside the safe core (.NET interop §2, <i>Lambdas and delegates</i>),
/// which the conformance suite cannot grant: overloads that differ only in their delegate types,
/// and lambdas called on another thread. Each script runs on both tiers, which must write the same.
/// </summary>
public class LambdaTests
{
	/// <summary>
	/// Overload resolution with a lambda argument follows C#'s rules. A lambda converts to a
	/// delegate type when it has as many parameters, its typed parameters match, and its body binds
	/// and gives what the delegate returns: so a body that uses <c>s.Length</c> converts to
	/// <c>Predicate of string</c> but not to <c>Func of (int, bool)</c>, and that trial's errors are
	/// taken back. Between two that fit, a delegate that returns a value beats one that returns
	/// nothing, and otherwise the better conversion of the return type the body gives (an
	/// <c>int</c>) decides: <c>Func of (int, int)</c> over <c>Func of (int, long)</c>.
	/// </summary>
	/// <remarks>
	/// <see cref="Overloads"/> writes which overload ran, so the output names the choice. The
	/// block lambda without <c>return</c> returns nothing, so only <c>Action</c> fits it; the
	/// one with <c>return 2</c> fits only <c>Func of int</c>. <c>5000000000</c> is a <c>long</c>,
	/// which converts to no <c>int</c>, so only the <c>long</c> overload fits that lambda.
	/// </remarks>
	[Test]
	public async Task Overloads_with_lambdas_are_chosen_as_in_CSharp_on_both_tiers()
	{
		const string script = """
			say Overloads.Run(lam () to 1)
			say Overloads.Run(lam () do
				nop
			end)
			say Overloads.Run(lam () do
				return 2
			end)
			say Overloads.Pick(lam x to x + 1)
			say Overloads.Pick(lam x to 5000000000)
			say Overloads.Count(lam s to s.Length > 2)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Overloads))).IsEqualTo(Twice("""
			func 1
			action
			func 2
			int 2
			long 5000000000
			predicate 1
			"""));
	}

	/// <summary>
	/// A lambda called on another thread runs there with a stack of its own and shares the top
	/// level's variables and the output (.NET interop §2): it adds to <c>total</c> and says a line,
	/// and both show on the run's own thread afterwards. Its calls are counted on that thread: a
	/// lambda that calls itself without end there is RQ1003 at the call limit, not a stack overflow
	/// that would end the process, and the error is placed in the lambda, on both tiers.
	/// </summary>
	/// <remarks>
	/// <see cref="Elsewhere.Run"/> runs the delegate on a new thread, waits for it, and rethrows
	/// what it threw, as awaiting a task would. The place (line 9, column 17: the call in the
	/// lambda's body, which makes the call past the limit) is the same on both tiers: the IL tier's
	/// filter in the lambda's method gives it, and the interpreter's machine for that thread does.
	/// </remarks>
	[Test]
	public async Task A_lambda_on_another_thread_shares_variables_and_counts_its_own_calls_on_both_tiers()
	{
		const string script = """
			total = 1
			f = lam (n as int) do
				total += n
				say "elsewhere" n
				return n * 2
			end
			say Elsewhere.Run(f, 21) total
			deep as Func of (int, int)
			deep = lam n to deep(n + 1)
			say Elsewhere.Run(deep, 0)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Elsewhere))).IsEqualTo(Twice("""
			elsewhere 21
			42 22
			!! RQ1003 (9,17)
			"""));
	}

	/// <summary>
	/// A lambda made on another thread and called back on the run's own thread counts its calls with
	/// the run's, as compiled code does: one call limit per thread, whichever thread made the lambda.
	/// (Before this was fixed the interpreter gave such a lambda a machine of its own for the run's
	/// thread, which counted from 0, so it went deeper than compiled code before RQ1003, and the tiers
	/// disagreed.)
	/// </summary>
	/// <remarks>
	/// <see cref="Elsewhere.Make"/> runs the outer lambda on a new thread, so the inner one, which
	/// calls itself through <c>deep</c>, is made there. <c>probe</c> calls itself 10 times first, so 11
	/// calls are running when <see cref="Elsewhere.Swallow"/> calls <c>deep(0)</c> on the run's thread,
	/// and <c>deep(n)</c> is call 12 + n. The limit is 1000 calls (<see cref="ReqqException.MaxCallDepth"/>),
	/// so <c>deep(989)</c> is RQ1003 and the last <c>n</c> recorded is 988. Counting from 0, the
	/// interpreter would have reached 999. <see cref="Elsewhere.Swallow"/> catches the error, as a host
	/// that recovers from it would, so the script goes on to say how deep it got.
	/// </remarks>
	[Test]
	public async Task A_lambda_made_on_another_thread_counts_its_calls_with_the_run_on_the_runs_thread_on_both_tiers()
	{
		const string script = """
			reached = 0
			deep as Func of (int, int)
			deep = Elsewhere.Make(lam () to lam (n as int) do
				reached = n
				return deep(n + 1)
			end)
			probe(10, deep)
			say reached

			procedure probe(k as int, f as Func of (int, int)) as int
				if k > 0 then return probe(k - 1, f)
				say Elsewhere.Swallow(f)
				return 0
			end
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Elsewhere))).IsEqualTo(Twice("""
			RQ1003
			988
			"""));
	}

	/// <summary>
	/// A field or property of a delegate type is called with parentheses, <c>x.Handler(a)</c>, as in C#,
	/// whether <c>x</c> has its type or is <c>dynamic</c>: a dynamic value finds no method of the name,
	/// sees the delegate member, reads it and invokes it. A null delegate is RQ1004 when it is called.
	/// </summary>
	/// <remarks>
	/// <see cref="Holder"/> has a delegate property, <c>Handler</c>, and a delegate field, <c>Doubler</c>.
	/// The typed calls bind at compile time; the dynamic ones are chosen when the line runs, and must
	/// give the same results (3 + 1 and 3 * 2). <c>Spare</c> is never assigned, so calling it fails;
	/// the error is placed at the statement that makes the call, line 9, column 1, as for any
	/// dynamic call, the same place on both tiers.
	/// </remarks>
	[Test]
	public async Task A_delegate_field_or_property_is_called_through_a_typed_or_dynamic_value_on_both_tiers()
	{
		const string script = """
			h = Holder()
			h.Handler = lam (n as int) to n + 1
			h.Doubler = lam (n as int) to n * 2
			say h.Handler(3) h.Doubler(3)
			d as dynamic = h
			say d.Handler(3) d.Doubler(3)
			say d.Handler(d.Doubler(10))
			say "spare"
			say d.Spare(1)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Holder))).IsEqualTo(Twice("""
			4 6
			4 6
			21
			spare
			!! RQ1004 (9,1)
			"""));
	}

	/// <summary>
	/// When no overload takes a lambda because its body has an error, that error is reported, not
	/// RQ0130, if every overload that could take the lambda gives it the same parameter types
	/// (#8). If they give it different ones, the error would hold for one overload only and could
	/// blame a lambda that is right for the other, so RQ0130 stays.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Both <see cref="Overloads.Pick(Func{int, int})"/> overloads give <c>x</c> the type
	/// <c>int</c>: the lambda is bound with it, and <c>x.Foo</c> is RQ0129 at line 1, column 29,
	/// where <c>x.Foo</c> starts. Before #8 the call was RQ0130.
	/// </para>
	/// <para>
	/// <see cref="Overloads.Count(Predicate{string})"/> gives <c>s</c> the type <c>string</c>, and
	/// the other <c>Count</c> gives it <c>int</c>. <c>s.Foo</c> fails with both, but nothing says
	/// which overload was meant, so the call stays RQ0130 at line 2, column 5, where the call
	/// starts. The diagnostics are the binder's, so both tiers write the same ones.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_lambdas_own_error_is_reported_when_every_overload_gives_it_the_same_parameters_on_both_tiers()
	{
		const string script = """
			say Overloads.Pick(lam x to x.Foo)
			say Overloads.Count(lam s to s.Foo)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Overloads))).IsEqualTo(Twice("""
			(1,29): error RQ0129: int has no member 'Foo'.
			(2,5): error RQ0130: No overload of 'Count' takes (lambda).
			"""));
	}

	/// <summary>
	/// Two edges of the rule above (#8). An overload that cannot take the call's other arguments
	/// gives the lambda nothing, by C#'s rules for <c>ref</c> parameters too. And a lambda whose
	/// result is <c>null</c> has no error of its own when only the overload decides what the result
	/// is: the call says no overload takes it, as it did before #8.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>Overloads.Apply(5, lam v to v.Foo)</c>: the <c>ref int</c> overload cannot take the value
	/// <c>5</c>, so only the other one counts, and it gives <c>v</c> the type <c>string</c>: RQ0129,
	/// <i>string has no member 'Foo'</i>, at line 1, column 33, where <c>v.Foo</c> starts. When the <c>ref</c> overload was
	/// counted too, the two disagreed (<c>int</c> against <c>string</c>) and the call was RQ0130.
	/// </para>
	/// <para>
	/// Both <c>Pick</c> overloads give <c>x</c> an <c>int</c> and want an <c>int</c> or a <c>long</c>
	/// back, which <c>null</c> is neither. Inferring the result from <c>null</c> fails (RQ0119), but
	/// that is how the binder asks, and its hint, <i>give it one with 'as Type'</i>, is not one a
	/// lambda's result can take; so the calls are RQ0130 at column 5, an expression lambda on line
	/// 2 and a block lambda on line 3. The diagnostics are the binder's, so both tiers write them.
	/// </para>
	/// <para>
	/// Only the lambda's own result is spared, found by its node, not by the name RQ0119 gives it:
	/// the block lambda on line 6 assigns <c>null</c> to a new variable that happens to be named
	/// <c>lambda</c>, which is RQ0119 of its own, at line 7, column 2 where the variable is, and it
	/// stays. Its result, 1, is fine, so the call itself would be chosen.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Only_overloads_that_take_the_other_arguments_shape_a_lambda_and_a_null_result_is_not_its_error_on_both_tiers()
	{
		const string script = """
			say Overloads.Apply(5, lam v to v.Foo)
			say Overloads.Pick(lam x to null)
			say Overloads.Pick(lam x do
				return null
			end)
			say Overloads.Pick(lam x do
				lambda = null
				return 1
			end)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Overloads))).IsEqualTo(Twice("""
			(1,33): error RQ0129: string has no member 'Foo'.
			(2,5): error RQ0130: No overload of 'Pick' takes (lambda).
			(3,5): error RQ0130: No overload of 'Pick' takes (lambda).
			(7,2): error RQ0119: Cannot infer a type for 'lambda' from null; give it one with 'as Type'.
			"""));
	}

	/// <summary>
	/// The interpreter calls its own lambdas without their delegates (#6), and what a call gives must
	/// stay what the delegate's <c>Invoke</c> gives, which the IL tier calls: a <c>dynamic</c>
	/// parameter holds its argument as <c>dynamic</c> holds it, a <c>dynamic</c> result comes out as the
	/// delegate's <c>object</c> (a member called on it finds the boxed <c>int</c>), a lambda of five
	/// parameters works as one of one, and a lambda that returns nothing is a statement.
	/// </summary>
	/// <remarks>
	/// <c>d</c> is used by a dynamic operator, a comparison and a .NET call each, since a value held in
	/// the wrong form could pass one and fail another. <see cref="Delegates.Describe"/> names the type
	/// .NET sees. Five parameters is more than the call keeps on the stack, so that call takes its
	/// arguments from the array pool instead.
	/// </remarks>
	[Test]
	public async Task A_lambda_called_directly_gives_what_its_delegate_would_on_both_tiers()
	{
		const string script = """
			next = lam (d as dynamic) to d + 1
			big = lam (d as dynamic) to d > 40
			same = lam (d as dynamic) to Delegates.Describe(d)
			say next(41)
			say big(41)
			say same(41)
			say same("text")
			twice = lam (d as dynamic) to d * 2
			o = twice(21)
			say Delegates.Describe(o)
			say o.Equals(42)
			five = lam (a as int, b as int, c as int, e as int, f as int) to a + b * c - e + f
			say five(1, 2, 3, 4, 5)
			show = lam (n as int) do
				say n
			end
			show(7)
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Delegates))).IsEqualTo(Twice("""
			42
			True
			Int32 41
			String text
			Int32 42
			True
			8
			7
			"""));
	}

	/// <summary>
	/// Only a delegate whose one target is a lambda of the interpreter is called directly (#6). One that
	/// .NET combined from two lambdas runs both, the last one's result being the call's, as
	/// <c>Delegate.Combine</c> makes it; and a lambda's delegate that .NET handed back as a wider type
	/// (<c>Func of string</c> as <c>Func of object</c>, by variance) is still the lambda, called as
	/// the wider type. A <c>dynamic</c> parameter seen through a narrower type (<c>IComparable</c>, by
	/// contravariance) still gets the form <c>dynamic</c> holds, which only the lambda knows it needs:
	/// <c>d + 1</c> on 5 gives an <c>Int32 6</c>. And a delegate that .NET made over the lambda's thunk
	/// with another method runs that method (99), not the lambda (1).
	/// </summary>
	/// <remarks>
	/// <see cref="Delegates.Combine"/>, <see cref="Delegates.Widen"/>, <see cref="Delegates.Narrow"/>
	/// and <see cref="Delegates.Elsewhere"/> are the .NET code; each combined lambda says its argument
	/// in its own way, so the output shows both ran, in order. <see cref="Delegates.Elsewhere"/> binds
	/// to the lambda's target whatever it is, on either tier, so both print 99.
	/// </remarks>
	[Test]
	public async Task A_combined_or_widened_delegate_of_lambdas_is_called_whole_on_both_tiers()
	{
		const string script = """
			first = lam (n as int) do
				say n
				return n + 1
			end
			second = lam (n as int) do
				say n * 100
				return n + 2
			end
			both = Delegates.Combine(first, second)
			say both(10)
			wide = Delegates.Widen(lam () to "text")
			say Delegates.Describe(wide())
			narrow = Delegates.Narrow(lam (d as dynamic) to d + 1)
			say Delegates.Describe(narrow(5))
			other = Delegates.Elsewhere(lam () to 1)
			say other()
			""";

		await Assert.That(RunOnBothTiers(script, typeof(Delegates))).IsEqualTo(Twice("""
			10
			1000
			12
			String text
			Int32 6
			99
			"""));
	}

	/// <summary>
	/// Runs <paramref name="script"/> on the interpreter, then compiled, with <paramref name="grants"/>
	/// granted, into one output; a diagnostic is written as itself, a run-time error as its ID and place.
	/// </summary>
	static string RunOnBothTiers(string script, params Type[] grants)
	{
		var output = new StringWriter();
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Allow(grants);
			try
			{
				var result = engine.Run(script);
				foreach (var diagnostic in result.Diagnostics)
					output.WriteLine(diagnostic);
			}
			catch (ReqqException e)
			{
				output.WriteLine($"!! {e.Id} ({e.Line},{e.Column})");
			}
		}

		return output.ToString().ReplaceLineEndings("\n");
	}

	static string Twice(string text)
	{
		// A raw string's lines end as the source file's do; the output's are normalized to LF.
		text = text.ReplaceLineEndings("\n");
		return $"{text}\n{text}\n";
	}
}

/// <summary>.NET code that a lambda's delegate passes through, for the tests of direct calls (#6).</summary>
public static class Delegates
{
	/// <summary>The type .NET sees and the value: <c>Int32 42</c>.</summary>
	public static string Describe(object? value) => value is null ? "null" : $"{value.GetType().Name} {value}";

	/// <summary>One delegate that calls <paramref name="first"/>, then <paramref name="second"/>, giving the second's result.</summary>
	public static Func<int, int> Combine(Func<int, int> first, Func<int, int> second) => (Func<int, int>)Delegate.Combine(first, second);

	/// <summary>The same delegate as a wider type, by variance: no new delegate is made.</summary>
	public static Func<object> Widen(Func<string> narrow) => narrow;

	/// <summary>
	/// <paramref name="lambda"/> as a delegate of a <c>dynamic</c> parameter seen through a narrower
	/// parameter type, by contravariance: the caller then holds the argument as an <c>IComparable</c>.
	/// </summary>
	public static Func<IComparable, object> Narrow(Func<object, object> lambda) => lambda;

	/// <summary>
	/// A delegate over <paramref name="lambda"/>'s target that binds another method, <see cref="Other"/>:
	/// on the interpreter that target is the lambda's thunk, which this delegate must not run.
	/// </summary>
	public static Func<int> Elsewhere(Func<int> lambda) =>
		(Func<int>)Delegate.CreateDelegate(typeof(Func<int>), lambda.Target, typeof(Delegates).GetMethod(nameof(Other))!);

	/// <summary>The method <see cref="Elsewhere"/> binds, closed over the lambda's target, whatever it is.</summary>
	public static int Other(object? target) => 99;
}

/// <summary>Overloads that differ in their delegate types; each says which ran, and what the delegate gave.</summary>
public static class Overloads
{
	public static string Run(Action action)
	{
		action();
		return "action";
	}

	public static string Run(Func<int> func) => "func " + func();

	public static string Pick(Func<int, int> func) => "int " + func(1);

	public static string Pick(Func<int, long> func) => "long " + func(1);

	public static string Count(Predicate<string> predicate) => "predicate " + new List<string> { "ab", "abc" }.FindAll(predicate).Count;

	public static string Count(Func<int, bool> func) => "func " + (func(3) ? 1 : 0);

	/// <summary>Takes its value by reference, which an ordinary value cannot go to; its delegate takes an <see cref="int"/>.</summary>
	public static string Apply(ref int value, Func<int, int> func) => "ref " + func(value);

	/// <summary>Takes its value as a value; its delegate takes a <see cref="string"/>.</summary>
	public static string Apply(int value, Func<string, int> func) => "value " + func(value.ToString());
}

/// <summary>Delegates held in members: a property, and fields, one of which is never assigned.</summary>
public sealed class Holder
{
	public Func<int, int>? Handler { get; set; }

	public Func<int, int>? Doubler;

	public Func<int, int>? Spare;
}

/// <summary>Runs a delegate on a thread of its own, as a host's background work would.</summary>
public static class Elsewhere
{
	/// <summary><paramref name="work"/> of <paramref name="value"/>, on a new thread; what it throws is rethrown here.</summary>
	public static int Run(Func<int, int> work, int value)
	{
		var result = 0;
		Exception? error = null;
		var thread = new Thread(() =>
		{
			try
			{
				result = work(value);
			}
			catch (Exception e)
			{
				error = e;
			}
		}, maxStackSize: 16 * 1024 * 1024);
		thread.Start();
		thread.Join();
		if (error is not null)
			ExceptionDispatchInfo.Throw(error);
		return result;
	}

	/// <summary>What <paramref name="make"/> gives, made on a new thread: a delegate the script made there.</summary>
	public static Func<int, int> Make(Func<Func<int, int>> make)
	{
		Func<int, int>? made = null;
		var thread = new Thread(() => made = make());
		thread.Start();
		thread.Join();
		return made!;
	}

	/// <summary><paramref name="work"/> of 0, on this thread; a script's run-time error is caught, and its ID is the result.</summary>
	public static string Swallow(Func<int, int> work)
	{
		try
		{
			return work(0).ToString(CultureInfo.InvariantCulture);
		}
		catch (ReqqException e)
		{
			return e.Id;
		}
	}
}
