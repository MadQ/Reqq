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
}
