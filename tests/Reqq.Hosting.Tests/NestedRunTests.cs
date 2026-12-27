using System.Globalization;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// A script whose host method runs a second script sees what the host method throws, as C# would,
/// not the second script's error inside it (<see href="https://github.com/MadQ/Reqq/issues/7">#7</see>).
/// </summary>
/// <remarks>
/// <para>
/// Each tier unwraps a Reqq error that .NET code wrapped on its way out of one of the script's own
/// lambdas (<c>List.Sort</c> makes it an <see cref="InvalidOperationException"/>), so the script
/// ends with the error it raised. Before #7 it unwrapped any Reqq error it found among the inner
/// exceptions, so a host method that ran another script, caught its error and threw its own
/// exception with that error inside, was seen as the other script's error, with its ID and its
/// place in the other script's file; and a script's <c>catch</c> could not catch the host's
/// exception by its type. Now a Reqq error carries the run it was thrown in, and a run unwraps only
/// its own.
/// </para>
/// <para>
/// The host method is <see cref="NestedHost"/>: it runs <c>inner.reqq</c>, which ends with RQ1001
/// (a negative power of an integer) at line 2, column 1, on an engine of its own. Every test runs
/// the outer script on both tiers (<c>places.reqq</c>) with the inner script on each tier, so all
/// four pairs are checked: the run that tags the error and the run that unwraps can each be either
/// tier.
/// </para>
/// </remarks>
public class NestedRunTests
{
	static readonly string[] InnerTiers = [nameof(ExecutionTier.Interpreter), nameof(ExecutionTier.Compiled)];

	/// <summary>
	/// The host's exception ends the outer script: an <see cref="InvalidOperationException"/>
	/// placed at the outer statement that called the host method, with the inner script's RQ1001,
	/// at its own place, inside it.
	/// </summary>
	/// <remarks>
	/// Before #7 both tiers ended with <c>RQ1001 inner.reqq(2,1)</c>: the host's exception was gone,
	/// and the error named a place in a file the outer script is not. "before" shows the outer
	/// script ran up to the call; the missing "after" that the call ended it.
	/// </remarks>
	[Test]
	public async Task A_host_exception_around_another_scripts_error_ends_the_script_as_itself_on_both_tiers()
	{
		foreach (var inner in InnerTiers)
		{
			var script = $"""
				say "before"
				NestedHost.RunWrapped("{inner}")
				say "after"
				""";

			await Assert.That(Errors(script)).IsEqualTo(Both("before", "InvalidOperationException places.reqq(2,1) <- RQ1001 inner.reqq(2,1)"))
				.Because($"inner script on {inner}");
		}
	}

	/// <summary>
	/// A <c>catch</c> of the host's exception type catches it: the script sees what the host method
	/// threw, as a C# <c>catch</c> would.
	/// </summary>
	/// <remarks>
	/// Before #7 the <c>catch</c> was offered the inner script's <see cref="ReqqException"/> instead,
	/// which is no <see cref="InvalidOperationException"/>, so nothing caught it and the script
	/// ended with RQ1001. The message said shows which exception the <c>catch</c> got.
	/// </remarks>
	[Test]
	public async Task A_catch_catches_the_host_exception_around_another_scripts_error_on_both_tiers()
	{
		foreach (var inner in InnerTiers)
		{
			var script = $"""
				try
					NestedHost.RunWrapped("{inner}")
				catch e as InvalidOperationException
					say e.Message
				end
				""";

			await Assert.That(Errors(script)).IsEqualTo(Both("The inner script failed.", "no error"))
				.Because($"inner script on {inner}");
		}
	}

	/// <summary>
	/// A host method that lets the inner script's error through, unwrapped, ends the outer script
	/// with that error, at the place it has in the inner script: the first place it was given.
	/// </summary>
	/// <remarks>
	/// Nothing is unwrapped here, so #7 does not change it; it pins that the run an error belongs
	/// to does not move its place either. The outer statement, line 1, is not where it happened.
	/// </remarks>
	[Test]
	public async Task Another_scripts_error_a_host_lets_through_keeps_its_own_place_on_both_tiers()
	{
		foreach (var inner in InnerTiers)
		{
			var script = $"""
				NestedHost.Run("{inner}")
				""";

			await Assert.That(Errors(script)).IsEqualTo(Both("", "RQ1001 inner.reqq(2,1)"))
				.Because($"inner script on {inner}");
		}
	}

	/// <summary>
	/// Another script's error that a host method lets through as it is belongs to this script once
	/// it unwinds through this script's code: when <c>List.Sort</c> wraps it on its way out of this
	/// script's lambda, the script ends with that error, as it does when it calls the host method
	/// outside a lambda.
	/// </summary>
	/// <remarks>
	/// The error is the inner script's RQ1001 and keeps its place there. With the run an error
	/// belongs to taken as the first that saw it, the inner script, this script would not unwrap
	/// it, and would end with <c>List.Sort</c>'s <see cref="InvalidOperationException"/>: the same
	/// error, said differently depending on whether a .NET method stood between. The run is the last
	/// one the error went through as itself.
	/// </remarks>
	[Test]
	public async Task Another_scripts_error_a_host_lets_through_is_unwrapped_from_a_lambda_on_both_tiers()
	{
		foreach (var inner in InnerTiers)
		{
			var script = $"""
				items = List of int()
				items.Add(2)
				items.Add(1)
				items.Sort(lam (a, b) do
					NestedHost.Run("{inner}")
					return 0
				end)
				""";

			await Assert.That(Errors(script)).IsEqualTo(Both("", "RQ1001 inner.reqq(2,1)"))
				.Because($"inner script on {inner}");
		}
	}

	/// <summary>
	/// RQ1003 from a lambda that the host calls through reflection and wraps again in an exception
	/// of its own ends the script as RQ1003, at the statement that called the host, on both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>deep</c> first calls itself, up to its call with 990, the 992nd call of the run. From there each
	/// level nests a lambda call and a procedure call, starting with a lambda, so the 1,001st
	/// call is a lambda's. On the IL tier that call is counted before the lambda's own filter, so no
	/// statement placed the error; the run gives it the place of the innermost exception around it
	/// that has one. <see cref="NestedHost.CallTwiceWrapped"/> wraps twice: reflection's
	/// <see cref="System.Reflection.TargetInvocationException"/>, which went through no statement and has
	/// no place, then its own <see cref="InvalidOperationException"/>, placed at the <c>return</c> in
	/// <c>deep</c>, line 6, column 2. Taking the place only from the exception directly around the
	/// error left it with none on the IL tier, where the interpreter placed it there.
	/// </para>
	/// <para>
	/// Only the last levels go through the host: .NET keeps a <c>catch</c> that throws on the stack until
	/// the new exception is caught, so wrapping at all 500 levels took up to 16,331 KB of a script thread's
	/// 16,384 KB on Linux (9,605 KB on Windows), and ended the test program once with a stack overflow.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_lambdas_call_limit_error_wrapped_twice_is_placed_at_the_call_on_both_tiers()
	{
		const string script = """
			say "start"
			say NestedHost.CallTwiceWrapped(lam (n as int) to deep(n), 0)

			procedure deep(n as int) as int
				if n < 990 then return deep(n + 1)
				return NestedHost.CallTwiceWrapped(lam (k as int) to deep(k + 1), n)
			end
			""";

		await Assert.That(Errors(script)).IsEqualTo(Both("start", "RQ1003 places.reqq(6,2)"));
	}

	/// <summary>
	/// The run's own error is still unwrapped when the lambda that raised it ran on another thread:
	/// the script ends with RQ1001 at its place in the lambda, not with the host's wrapper.
	/// </summary>
	/// <remarks>
	/// <see cref="NestedHost.CallOnOtherThread"/> calls the lambda on a new thread and throws what it
	/// threw inside an <see cref="InvalidOperationException"/>, as <c>Parallel.For</c> wraps it in an
	/// <see cref="AggregateException"/>. On the interpreter the lambda runs on a machine of that
	/// thread's own, so this pins that an error is tagged with the run, which all its machines share,
	/// and not with the machine that happened to run it: tagged with that machine, it would no
	/// longer be the run's own, and the host's wrapper would end the script. The lambda body starts
	/// at line 1, column 23.
	/// </remarks>
	[Test]
	public async Task The_runs_own_error_from_a_lambda_on_another_thread_is_still_unwrapped_on_both_tiers()
	{
		const string script = """
			f = lam (n as int) to 2 ** n
			say NestedHost.CallOnOtherThread(f, -1)
			""";

		await Assert.That(Errors(script)).IsEqualTo(Both("", "RQ1001 places.reqq(1,23)"));
	}

	/// <summary>
	/// Runs <paramref name="script"/> as <c>places.reqq</c> on both tiers, with <see cref="NestedHost"/>
	/// granted, and writes for each what it said and the error it ended with: its ID (Reqq's own) or
	/// type name (.NET's), its <see cref="ScriptPlace"/>, and after <c>&lt;-</c> the same for its
	/// inner exception, if any.
	/// </summary>
	static string Errors(string script)
	{
		var report = new StringWriter { NewLine = "\n" };
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Allow(typeof(NestedHost));
			string error;
			try
			{
				var result = engine.Run(script, "places.reqq");
				error = result.Ran ? "no error" : string.Join(" ", result.Diagnostics);
			}
			catch (Exception e)
			{
				error = Describe(e);
			}

			report.WriteLine($"{tier}: {output.ToString().TrimEnd('\n')} | {error}");
		}

		return report.ToString();

		static string Describe(Exception e) =>
			$"{(e is ReqqException reqq ? reqq.Id : e.GetType().Name)} {ScriptPlace.Of(e)?.ToString() ?? "(no place)"}"
			+ (e.InnerException is { } inner ? $" <- {Describe(inner)}" : "");
	}

	/// <summary>What <see cref="Errors"/> writes when both tiers said <paramref name="said"/> and ended with <paramref name="error"/>.</summary>
	static string Both(string said, string error) =>
		$"Interpreter: {said} | {error}\nCompiled: {said} | {error}\n";
}

/// <summary>
/// A host that runs a script of its own while a script calls it: at namespace level, as a script
/// names a granted type by its own name.
/// </summary>
public static class NestedHost
{
	/// <summary>The inner script: RQ1001, a negative power of an integer, at line 2, column 1.</summary>
	const string Failing = "n = -1\nsay 2 ** n\n";

	/// <summary>Runs the inner script on <paramref name="tier"/>, and throws its error inside an <see cref="InvalidOperationException"/> of its own.</summary>
	public static void RunWrapped(string tier)
	{
		try
		{
			Run(tier);
		}
		catch (ReqqException e)
		{
			throw new InvalidOperationException("The inner script failed.", e);
		}
	}

	/// <summary>
	/// Calls <paramref name="f"/> with <paramref name="n"/> on a new thread; what it throws comes out
	/// on the caller's thread inside an <see cref="InvalidOperationException"/>.
	/// </summary>
	public static int CallOnOtherThread(Func<int, int> f, int n)
	{
		var result = 0;
		Exception? error = null;
		var thread = new Thread(() =>
		{
			try
			{
				result = f(n);
			}
			catch (Exception e)
			{
				error = e;
			}
		});
		thread.Start();
		thread.Join();
		return error is null ? result : throw new InvalidOperationException("The delegate failed.", error);
	}

	/// <summary>
	/// Calls <paramref name="f"/> with <paramref name="n"/> through reflection, which wraps what it
	/// throws in a <see cref="System.Reflection.TargetInvocationException"/>, and wraps that again in an
	/// <see cref="InvalidOperationException"/> of its own.
	/// </summary>
	public static int CallTwiceWrapped(Func<int, int> f, int n)
	{
		try
		{
			return (int)f.DynamicInvoke(n)!;
		}
		catch (System.Reflection.TargetInvocationException e)
		{
			throw new InvalidOperationException("The delegate failed.", e);
		}
	}

	/// <summary>Runs the inner script on <paramref name="tier"/>, letting its error through as it is.</summary>
	public static void Run(string tier) =>
		new ReqqEngine { Output = TextWriter.Null, Tier = Enum.Parse<ExecutionTier>(tier) }.Run(Failing, "inner.reqq");
}
