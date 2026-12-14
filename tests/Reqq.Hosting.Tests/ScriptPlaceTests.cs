using System.Globalization;
using System.Runtime.ExceptionServices;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// Every run-time error that comes out of a script says where it happened, Reqq's own and .NET's
/// alike, and both tiers say the same (language design §7, run-time errors;
/// <see href="https://github.com/MadQ/Reqq/issues/1">#1</see>). A host reads the place with
/// <see cref="ScriptPlace.Of"/>.
/// </summary>
/// <remarks>
/// The conformance suite checks that the tiers agree on the place of every error its cases end
/// with, but keeps no place in its <c>.out</c> files. These tests pin the places themselves, for the
/// ways an error can reach the host: thrown in .NET code a procedure called, raised by the script,
/// caught and raised again, thrown in a lambda on another thread, and wrapped by .NET code.
/// Each script runs with the path <c>places.reqq</c>, so the place's path is checked too. A tab
/// counts as one column, as editors count UTF-16 characters, so a statement indented by one tab
/// starts at column 2.
/// </remarks>
public class ScriptPlaceTests
{
	const string Path = "places.reqq";

	/// <summary>
	/// An exception thrown in .NET code is placed at the script statement that called that code: the
	/// <c>return</c> in the procedure, not the call of the procedure at the top level. It keeps its
	/// own type, so a host still catches a <see cref="FormatException"/> as one.
	/// </summary>
	/// <remarks>
	/// <c>int.Parse("nope")</c> throws a <see cref="FormatException"/> inside .NET, two frames below
	/// the script: the innermost script statement running is line 2, column 2 (after the tab). The
	/// first call parses, so the place is not simply the first statement that calls
	/// <c>parse</c>. On the IL tier the procedure's method filter places it; on the interpreter the
	/// machine's statement at the time of the throw does.
	/// </remarks>
	[Test]
	public async Task An_exception_thrown_in_NET_code_is_placed_at_the_statement_that_called_it_on_both_tiers()
	{
		const string script = """
			procedure parse(s as string) as int
				return int.Parse(s)
			end
			say parse("1")
			say parse("nope")
			""";

		await Assert.That(Errors(script)).IsEqualTo(Both("1", "FormatException places.reqq(2,2)"));
	}

	/// <summary>
	/// A .NET exception the script raises is placed at its <c>raise</c>, as one of Reqq's own errors
	/// is at the statement that raised it.
	/// </summary>
	/// <remarks>
	/// The <c>raise</c> is on line 2, after a statement that runs, so a place taken from the start
	/// of the script would show as line 1.
	/// </remarks>
	[Test]
	public async Task A_raised_NET_exception_is_placed_at_the_raise_on_both_tiers()
	{
		const string script = """
			say "before"
			raise ArgumentException("no total")
			""";

		await Assert.That(Errors(script)).IsEqualTo(Both("before", "ArgumentException places.reqq(2,1)"));
	}

	/// <summary>
	/// An error keeps the first place it was given: a script that catches one and raises the same
	/// object again later raises it with the place where it first happened, as C#'s <c>throw;</c>
	/// keeps a stack trace (language design §7).
	/// </summary>
	/// <remarks>
	/// The <see cref="FormatException"/> happens at line 3, column 2; the <c>catch</c> stores it and
	/// the script goes on ("caught" shows it ran past the error) before raising it at line 8. The
	/// place stays (3,2). The <c>catch</c>'s filter is the first to place the error on both tiers,
	/// since the method's own filter never sees an exception a <c>catch</c> inside it takes.
	/// </remarks>
	[Test]
	public async Task A_caught_error_raised_again_keeps_its_first_place_on_both_tiers()
	{
		const string script = """
			saved as Exception
			try
				say int.Parse("nope")
			catch e as FormatException
				saved = e
			end
			say "caught"
			raise saved
			""";

		await Assert.That(Errors(script)).IsEqualTo(Both("caught", "FormatException places.reqq(3,2)"));
	}

	/// <summary>
	/// A script cannot make up the place of an error, nor move one from another error: what it
	/// writes to an exception's <see cref="Exception.Data"/> is not a place, and the exception is
	/// placed where it is raised, as <see cref="ReqqException"/>'s internal constructor keeps a
	/// script from raising one of Reqq's own errors at a place it chose.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script sees <see cref="Exception"/>, so it can reach <see cref="Exception.Data"/>. It
	/// copies the real place of the <see cref="FormatException"/> (line 3) onto a new exception,
	/// and adds made-up line and column entries, the form a place could have taken. Neither counts:
	/// the place is tied to the exception it was made for. The new exception is placed at its
	/// <c>raise</c>, line 8, column 2.
	/// </para>
	/// <para>
	/// Before this was fixed, the line and column a script wrote showed in the host as the place
	/// of the error, on both tiers.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_script_cannot_make_up_or_move_the_place_of_an_error_on_both_tiers()
	{
		const string script = """
			try
				say "caught"
				say int.Parse("nope")
			catch e as FormatException
				moved = InvalidOperationException("moved")
				moved.Data["Reqq.Place"] = e.Data["Reqq.Place"]
				moved.Data["Reqq.Line"] = 99
				raise moved
			end
			""";

		await Assert.That(Errors(script)).IsEqualTo(Both("caught", "InvalidOperationException places.reqq(8,2)"));
	}

	/// <summary>
	/// An exception thrown in a lambda that .NET code runs on another thread is placed in the lambda,
	/// where it happened, not at the statement that started the other thread.
	/// </summary>
	/// <remarks>
	/// <see cref="OtherThread.Run"/> runs the delegate on a new thread and rethrows what it threw on
	/// the run's own thread, as awaiting a task does. The run's own filters never see the statement
	/// that failed (it ran on the other thread); the lambda's do. <c>1 % n</c> with <c>n</c> 0 is a
	/// <see cref="DivideByZeroException"/> in the lambda's body, which starts at line 1, column 23; the
	/// call that started the thread is on line 2.
	/// </remarks>
	[Test]
	public async Task An_exception_in_a_lambda_on_another_thread_is_placed_in_the_lambda_on_both_tiers()
	{
		const string script = """
			f = lam (n as int) to 1 % n
			say OtherThread.Run(f, 0)
			""";

		await Assert.That(Errors(script, typeof(OtherThread))).IsEqualTo(Both("", "DivideByZeroException places.reqq(1,23)"));
	}

	/// <summary>
	/// When .NET code wraps what a lambda threw, as <c>List.Sort</c> wraps an exception from its
	/// comparison in an <see cref="InvalidOperationException"/>, each exception has its own place: the
	/// wrapper at the statement that called the .NET code, the one inside it in the lambda.
	/// </summary>
	/// <remarks>
	/// <see cref="Rewrapping.Call"/> calls the delegate and wraps whatever it throws, as
	/// <c>List.Sort</c> does. The wrapper reaches the host (it is a .NET exception, so the tiers do not
	/// unwrap it as they do an <c>exit</c> or a Reqq error), placed at line 2; its inner
	/// <see cref="DivideByZeroException"/> at line 1, column 23, where the lambda's body divided.
	/// The interpreter once kept the lambda's statement as its current one after the lambda failed,
	/// and placed the wrapper there too: it now gives the caller's statement back however a call ends.
	/// </remarks>
	[Test]
	public async Task A_wrapped_exception_and_the_one_inside_it_each_have_their_place_on_both_tiers()
	{
		const string script = """
			f = lam (n as int) to 1 % n
			say Rewrapping.Call(f, 0)
			""";

		await Assert.That(Errors(script, typeof(Rewrapping))).IsEqualTo(
			Both("", "InvalidOperationException places.reqq(2,1) <- DivideByZeroException places.reqq(1,23)"));
	}

	/// <summary>
	/// <see cref="ScriptPlace.Of"/> answers for Reqq's own errors the same way, gives null for an
	/// exception that never came out of a script, and writes a place in the compilers' form.
	/// </summary>
	/// <remarks>
	/// RQ1003 (a recursion without end) is raised at the call in the procedure, line 2, column 2. A
	/// new <see cref="InvalidOperationException"/> has no place: no script ran it. The compilers'
	/// form is <c>path(line,column)</c>, which editors and build logs link to the place.
	/// </remarks>
	[Test]
	public async Task A_place_is_read_the_same_way_for_Reqq_errors_and_is_absent_outside_a_script()
	{
		const string script = """
			procedure f() as int
				return f()
			end
			say f()
			""";

		await Assert.That(Errors(script)).IsEqualTo(Both("", "RQ1003 places.reqq(2,2)"));
		await Assert.That(ScriptPlace.Of(new InvalidOperationException())).IsNull();
	}

	/// <summary>
	/// Runs <paramref name="script"/> on both tiers, with <paramref name="grants"/> granted, and
	/// writes for each what it said and the error it ended with: its ID (Reqq's own) or type name
	/// (.NET's), its <see cref="ScriptPlace"/>, and after <c>&lt;-</c> the same for its inner
	/// exception, if any.
	/// </summary>
	static string Errors(string script, params Type[] grants)
	{
		var report = new StringWriter { NewLine = "\n" };
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Allow(grants);
			string error;
			try
			{
				var result = engine.Run(script, Path);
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

// The types the scripts above are granted: at namespace level, as a script names a granted type by its own name.

/// <summary>Runs a delegate on a thread of its own, as a task would, and rethrows what it threw on the caller's thread.</summary>
public static class OtherThread
{
	/// <summary>Calls <paramref name="f"/> with <paramref name="n"/> on a new thread and returns what it returned.</summary>
	public static int Run(Func<int, int> f, int n)
	{
		var result = 0;
		ExceptionDispatchInfo? error = null;
		var thread = new Thread(() =>
		{
			try
			{
				result = f(n);
			}
			catch (Exception e)
			{
				error = ExceptionDispatchInfo.Capture(e);
			}
		});
		thread.Start();
		thread.Join();
		error?.Throw();
		return result;
	}
}

/// <summary>Wraps what a delegate throws, as <c>List.Sort</c> wraps an exception from its comparison.</summary>
public static class Rewrapping
{
	/// <summary>Calls <paramref name="f"/> with <paramref name="n"/>; an exception it throws comes out inside an <see cref="InvalidOperationException"/>.</summary>
	public static int Call(Func<int, int> f, int n)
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
