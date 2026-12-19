using System.Globalization;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// A lambda a host keeps and calls outside the run that made it: from another script's run, or
/// after its own run has ended (language design §7,
/// <see href="https://github.com/MadQ/Reqq/issues/12">#12</see>). Its <c>exit</c> ends the run it
/// belongs to and no other, and is RQ1008 once that run has ended; its errors have the same place on
/// both tiers.
/// </summary>
/// <remarks>
/// <para>
/// Handing a host a callback is what an embedded script is for, so such a call is not refused. Before
/// #12, every run caught any <c>exit</c> that reached its top, so a kept lambda's <c>exit</c> ended the
/// script it happened to be called from; and the interpreter checked a lambda's call depth inside the
/// lambda, placing RQ1003 at the last statement of the lambda's own run, where compiled code counts
/// the call before the lambda's filter and leaves it unplaced, so the tiers disagreed.
/// </para>
/// <para>
/// <see cref="KeptLambdas"/> is the host: it keeps a delegate in a static field, which is why these
/// tests do not run in parallel with each other. The script that makes the lambda runs as
/// <c>kept.reqq</c> and the one that calls it as <c>other.reqq</c>, so a place names the script it is
/// in. Where two scripts take part, all four pairs of tiers are run: the run that made the lambda
/// and the run that calls it can each be either tier.
/// </para>
/// </remarks>
[NotInParallel]
public class KeptLambdaTests
{
	static readonly ExecutionTier[] Tiers = [ExecutionTier.Interpreter, ExecutionTier.Compiled];

	/// <summary>
	/// A kept lambda's <c>exit</c>, called from another script's run, ends the script that made the
	/// lambda, with the value given to <c>exit</c>; the other script is unwound and ends with it, and
	/// says nothing more.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The outer script <c>kept.reqq</c> keeps its lambda with <see cref="KeptLambdas.Keep"/>, then calls
	/// <see cref="KeptLambdas.RunOther"/>, which runs <see cref="KeptLambdas.Other"/> as <c>other.reqq</c> on an
	/// engine of its own; that script calls the lambda through <see cref="KeptLambdas.CallKept"/> with 7, and the lambda says
	/// <c>exit 7</c>. Neither script's own <c>exit</c> takes part: the value 7 can only come from the
	/// lambda.
	/// </para>
	/// <para>
	/// Before #12 the other script took the <c>exit</c> as its own and ended with 7, so
	/// <see cref="KeptLambdas.RunOther"/> returned and the outer script went on to say "kept after"
	/// and ended with null. Now the other script cannot catch it (no run catches another's <c>exit</c>,
	/// as no <c>catch</c> catches any), it leaves that run through the host method, and the outer script,
	/// whose <c>exit</c> it is, ends with 7. "other after" and "kept after" are never said.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_kept_lambdas_exit_ends_its_own_script_not_the_one_that_called_it_on_all_tier_pairs()
	{
		List<string> outcomes = [];
		foreach (var keptTier in Tiers)
		{
			foreach (var otherTier in Tiers)
			{
				var script = $"""
					say "kept before"
					KeptLambdas.Keep(lam (n as int) do
						if n > 0 then exit n
						return 0
					end)
					KeptLambdas.RunOther("{otherTier}")
					say "kept after"
					""";
				var (said, ending) = Run(script, keptTier);
				outcomes.Add($"{keptTier}/{otherTier}: {said} | other: {KeptLambdas.OtherSaid} | {ending}");
			}
		}

		await Assert.That(string.Join("\n", outcomes)).IsEqualTo("""
			Interpreter/Interpreter: kept before | other: other before | exit 7
			Interpreter/Compiled: kept before | other: other before | exit 7
			Compiled/Interpreter: kept before | other: other before | exit 7
			Compiled/Compiled: kept before | other: other before | exit 7
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// A lambda kept past the end of its script still runs and returns; its <c>exit</c>, with no script
	/// left to end, is RQ1008, placed at the <c>exit</c>, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script returns its lambda with <c>exit</c>, and the test calls the delegate after the run has
	/// returned: with 0 it returns 0, so a kept lambda works; with 5 it reaches <c>exit 5</c>. Before
	/// #12 that <c>exit</c> came out of the delegate as a bare <see cref="ScriptExit"/>, an exception no
	/// host would expect from a callback, and with no place.
	/// </para>
	/// <para>
	/// The <c>exit</c> is on line 2 of <c>kept.reqq</c>, after a tab (column 1) and <c>if n &gt; 0 then </c>
	/// (14 characters), so at column 16. The lambda's own filter places the error, as it places any
	/// error in its body.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_lambda_kept_past_its_script_returns_and_its_exit_is_RQ1008_on_both_tiers()
	{
		List<string> outcomes = [];
		foreach (var tier in Tiers)
		{
			const string script = """
				exit lam (n as int) do
					if n > 0 then exit n
					return 0
				end
				""";
			var engine = Engine(tier, TextWriter.Null);
			var f = (Func<int, int>)engine.Run(script, "kept.reqq").ExitValue!;
			string exited;
			try
			{
				exited = $"returned {f(5)}";
			}
			catch (Exception e)
			{
				exited = Describe(e);
			}

			outcomes.Add($"{tier}: f(0) = {f(0)} | f(5): {exited}");
		}

		await Assert.That(string.Join("\n", outcomes)).IsEqualTo("""
			Interpreter: f(0) = 0 | f(5): RQ1008 kept.reqq(2,16)
			Compiled: f(0) = 0 | f(5): RQ1008 kept.reqq(2,16)
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// RQ1003 in a kept lambda, called from another script's run and wrapped by .NET code, has the same
	/// place on both tiers: none of its own, inside the wrapper that the lambda's script placed.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The kept lambda calls <c>deep</c>, which calls itself until 1,000 calls run (the lambda's one and
	/// 999 of <c>deep</c>), then calls a second lambda through <see cref="KeptLambdas.CallWrapped"/>,
	/// which wraps what it throws, as <c>List.Sort</c> does. That lambda's call is the 1,001st: RQ1003.
	/// The lambda is called after its script has ended, from <c>other.reqq</c>, and its run counts from
	/// 0 there, so the depth is the same on every pair of tiers.
	/// </para>
	/// <para>
	/// The wrapper is placed in <c>kept.reqq</c> at the <c>return</c> that called the host method, line 4,
	/// column 2, by the procedure's filter on both tiers. The RQ1003 inside it belongs to the kept
	/// lambda's run, not to <c>other.reqq</c>'s, so that run does not unwrap it, and it keeps the place
	/// it was thrown with: none, on both tiers, as a lambda's call is counted before its own filter.
	/// Before #12 the interpreter counted it inside the lambda and placed it at the statement its own
	/// run was running, <c>kept.reqq(4,2)</c>, while compiled code gave it no place.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_kept_lambdas_call_limit_error_has_the_same_place_on_all_tier_pairs()
	{
		List<string> outcomes = [];
		foreach (var keptTier in Tiers)
		{
			foreach (var otherTier in Tiers)
			{
				const string script = """
					exit lam (n as int) to deep(n)
					procedure deep(n as int) as int
						if n < 998 then return deep(n + 1)
						return KeptLambdas.CallWrapped(lam (k as int) to k, n)
					end
					""";
				KeptLambdas.Kept = (Func<int, int>)Engine(keptTier, TextWriter.Null).Run(script, "kept.reqq").ExitValue!;
				string ending;
				try
				{
					var result = Engine(otherTier, TextWriter.Null).Run("say KeptLambdas.CallKept(0)", "other.reqq");
					ending = result.Ran ? "no error" : string.Join(" ", result.Diagnostics);
				}
				catch (Exception e)
				{
					ending = Describe(e);
				}

				outcomes.Add($"{keptTier}/{otherTier}: {ending}");
			}
		}

		await Assert.That(string.Join("\n", outcomes)).IsEqualTo("""
			Interpreter/Interpreter: InvalidOperationException kept.reqq(4,2) <- RQ1003 (no place)
			Interpreter/Compiled: InvalidOperationException kept.reqq(4,2) <- RQ1003 (no place)
			Compiled/Interpreter: InvalidOperationException kept.reqq(4,2) <- RQ1003 (no place)
			Compiled/Compiled: InvalidOperationException kept.reqq(4,2) <- RQ1003 (no place)
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// A lambda of a run that is still going, which a host calls on a thread of its own, throws its <c>exit</c> out to that
	/// host, which may never let it unwind into the run: so the <c>exit</c> also asks the run to end, and the run's main
	/// body ends at its next check, with the value given to <c>exit</c> (language design §7, <i>A lambda kept past its run</i>).
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script keeps its lambda with <see cref="KeptLambdas.Keep"/>, then loops for ever: nothing in the script ends the
	/// loop, so only the ask can end the run. The test runs the script on a task, waits until the lambda is kept, and calls
	/// it with 7 on its own thread, which is not the run's: the call throws <see cref="ScriptExit"/>, as the host gets the
	/// <c>exit</c> it would see from any lambda's, and the run, which before looped for ever, ends with 7. The 10-second
	/// waits only bound a failure.
	/// </para>
	/// <para>
	/// The value 7 can come only from the host's call: the script's own <c>exit</c> is never reached.
	/// </para>
	/// </remarks>
	[Test]
	public async Task An_exit_a_host_thread_gets_from_a_running_scripts_lambda_ends_that_script_on_both_tiers()
	{
		const string script = """
			KeptLambdas.Keep(lam (n as int) do
				if n > 0 then exit n
				return 0
			end)
			spins = 0
			do forever
				spins += 1
			end
			""";
		foreach (var tier in Tiers)
		{
			KeptLambdas.Reset();
			var run = Task.Run(() => Engine(tier, TextWriter.Null).Run(script, "kept.reqq"));
			var waited = System.Diagnostics.Stopwatch.StartNew();
			while (Volatile.Read(ref KeptLambdas.Kept) is null && waited.Elapsed < TimeSpan.FromSeconds(10))
				await Task.Delay(1);

			Exception? thrown = null;
			try
			{
				KeptLambdas.CallKept(7);
			}
			catch (Exception e)
			{
				thrown = e;
			}

			var result = await run.WaitAsync(TimeSpan.FromSeconds(10));
			await Assert.That(thrown).IsTypeOf<ScriptExit>().Because($"{tier}: the host gets the lambda's exit");
			await Assert.That(Convert.ToInt32(result.ExitValue, CultureInfo.InvariantCulture)).IsEqualTo(7).Because($"{tier}: the exit asked its run to end");
		}
	}

	/// <summary>An engine on <paramref name="tier"/> that writes to <paramref name="output"/>, with <see cref="KeptLambdas"/> granted.</summary>
	internal static ReqqEngine Engine(ExecutionTier tier, TextWriter output)
	{
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
		engine.Allow(typeof(KeptLambdas));
		return engine;
	}

	/// <summary>
	/// Runs <paramref name="script"/> as <c>kept.reqq</c> on <paramref name="tier"/>: what it said, on one
	/// line, and how it ended: <c>exit</c> and its value, or its error as <see cref="Describe"/> writes it.
	/// </summary>
	static (string Said, string Ending) Run(string script, ExecutionTier tier)
	{
		KeptLambdas.Reset();
		var output = new StringWriter { NewLine = "\n" };
		string ending;
		try
		{
			var result = Engine(tier, output).Run(script, "kept.reqq");
			ending = result.Ran ? $"exit {result.ExitValue ?? "null"}" : string.Join(" ", result.Diagnostics);
		}
		catch (Exception e)
		{
			ending = Describe(e);
		}

		return (output.ToString().TrimEnd('\n').Replace('\n', '/'), ending);
	}

	/// <summary>An error's ID (Reqq's own) or type name (.NET's), its <see cref="ScriptPlace"/>, and after <c>&lt;-</c> the same for its inner exception.</summary>
	static string Describe(Exception e) =>
		$"{(e is ReqqException reqq ? reqq.Id : e.GetType().Name)} {ScriptPlace.Of(e)?.ToString() ?? "(no place)"}"
		+ (e.InnerException is { } inner ? $" <- {Describe(inner)}" : "");
}

/// <summary>
/// A host that keeps a script's lambda and calls it later, for <see cref="KeptLambdaTests"/>: at
/// namespace level, as a script names a granted type by its own name.
/// </summary>
public static class KeptLambdas
{
	/// <summary>The lambda kept by <see cref="Keep"/>, or set by a test.</summary>
	public static Func<int, int>? Kept;

	/// <summary>What the script run by <see cref="RunOther"/> said, one line per <c>say</c>, joined with <c>/</c>.</summary>
	public static string OtherSaid = "";

	/// <summary>Forgets the kept lambda and what the other script said, before a test's run.</summary>
	public static void Reset()
	{
		Kept = null;
		OtherSaid = "";
	}

	/// <summary>Keeps <paramref name="f"/> for <see cref="CallKept"/>.</summary>
	public static void Keep(Func<int, int> f) => Kept = f;

	/// <summary>Calls the kept lambda with <paramref name="n"/>.</summary>
	public static int CallKept(int n) => Kept!(n);

	/// <summary>The other script: it says "other before", calls the kept lambda with 7 and says what it returned, then "other after".</summary>
	public const string Other = "say \"other before\"\nsay KeptLambdas.CallKept(7)\nsay \"other after\"\n";

	/// <summary>
	/// Runs <see cref="Other"/> as <c>other.reqq</c> on <paramref name="tier"/>, on an engine of its own,
	/// and keeps what it said in <see cref="OtherSaid"/>, however it ended; what it throws comes out as it is.
	/// </summary>
	public static void RunOther(string tier)
	{
		var output = new StringWriter { NewLine = "\n" };
		try
		{
			KeptLambdaTests.Engine(Enum.Parse<ExecutionTier>(tier), output).Run(Other, "other.reqq");
		}
		finally
		{
			OtherSaid = output.ToString().TrimEnd('\n').Replace('\n', '/');
		}
	}

	/// <summary>Calls <paramref name="f"/> with <paramref name="n"/>; an exception it throws comes out inside an <see cref="InvalidOperationException"/>, as <c>List.Sort</c> wraps one.</summary>
	public static int CallWrapped(Func<int, int> f, int n)
	{
		try
		{
			return f(n);
		}
		catch (Exception e)
		{
			throw new InvalidOperationException("The delegate failed.", e);
		}
	}
}
