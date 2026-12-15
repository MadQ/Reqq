using System.Globalization;
using System.Runtime.CompilerServices;

namespace Reqq.Hosting.Tests;

/// <summary>
/// The hidden variables the binder makes (an awaiter, an argument evaluated out of order, ...) let go
/// of what they hold once the statement that made them is done (#11). Before, they held it until the
/// procedure returned, or for the whole run at the top level, so a script's main loop kept every
/// finished task it had awaited, result included. The conformance suite cannot show this: what a
/// script can see does not change, only what the garbage collector may take, so each test asks the
/// host whether an object only a hidden variable could still reach has been collected.
/// </summary>
/// <remarks>
/// <see cref="Held"/> makes each <see cref="Payload"/> and tracks it with a weak reference only, so
/// after it is handed to the script nothing but the script can keep it alive. <see cref="Held.Collected"/>
/// forces a full collection and answers whether the payload is gone. It is called by the script
/// itself, so the run (and its frame or globals) is still alive, which is exactly the case #11 is
/// about. Each script is run on both tiers, and both must print the same: True for each check.
/// The tests take turns: they share <see cref="Held"/>'s last payload, which a test running at the
/// same time would replace with its own, so one test's check would look at another's payload.
/// </remarks>
[NotInParallel]
public class HiddenVariableTests
{
	/// <summary>
	/// <c>await</c> keeps the task's awaiter in a hidden variable, and the awaiter holds the task and
	/// so its result. At the top level that variable is one of the run's globals, which live as long
	/// as the run: the payload the task carried stays reachable after the <c>await</c> clause, until
	/// the binder clears it. The script throws the awaited value away, so only the hidden variable
	/// could keep it.
	/// </summary>
	[Test]
	public async Task An_awaited_result_is_let_go_after_its_statement_on_both_tiers()
	{
		const string script = """
			await Held.Make()
			say Held.Collected()
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("True"));
	}

	/// <summary>
	/// Named arguments given out of the parameters' order are evaluated in the order they are written,
	/// each into a hidden variable, and passed to the call from there. The payload passed as
	/// <c>second</c> is in one, and the method only reads its name, so after the call nothing else
	/// holds it. Inside a procedure, where the variables are the frame's, it would stay until the
	/// procedure returned; the check runs before that.
	/// </summary>
	[Test]
	public async Task An_argument_evaluated_out_of_order_is_let_go_after_its_statement_on_both_tiers()
	{
		const string script = """
			say check()

			procedure check() as bool
				Held.Take(second: Held.Fresh(), first: Held.Number())
				return Held.Collected()
			end
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("True"));
	}

	/// <summary>
	/// A <c>leave</c> skips what would run after the statement it is in, so the <c>if</c> that awaited
	/// in its condition never clears the awaiter itself. The loop clears the hidden variables of
	/// everything inside it, where the <c>leave</c> goes, so the payload is let go all the same.
	/// </summary>
	/// <remarks>
	/// <see cref="Held.Named"/> turns the awaited payload into a bool, so the <c>await</c> can be in
	/// the condition: <c>leave</c> is the <c>if</c>'s body, and the <c>if</c> statement as a whole
	/// does not end the flow (it has no <c>else</c>), which is the case only the loop's clearing covers.
	/// </remarks>
	[Test]
	public async Task A_leave_out_of_a_loop_does_not_skip_the_clearing_on_both_tiers()
	{
		const string script = """
			do forever
				if Held.Named(await Held.Make()) then leave
			end
			say Held.Collected()
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("True"));
	}

	/// <summary>
	/// An error skips the rest of the statement it ends, its clearing included: the awaiter of a
	/// payload that <see cref="Held.Fail"/> then throws on stays in its hidden variable. The <c>try</c>
	/// that catches the error clears the hidden variables of every statement inside it once it is done,
	/// so the payload is let go after the <c>try</c> all the same.
	/// </summary>
	/// <remarks>
	/// The <c>catch</c> names no variable, so nothing the script can see holds the exception either.
	/// It is a .NET exception from a host method rather than a <c>raise</c>: both end the statement
	/// the same way, and this one carries nothing that refers to the payload.
	/// </remarks>
	[Test]
	public async Task An_error_caught_by_a_try_does_not_skip_the_clearing_on_both_tiers()
	{
		const string script = """
			try
				Held.Fail(await Held.Make())
			catch
				say "caught"
			end
			say Held.Collected()
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("caught\nTrue"));
	}

	/// <summary>The output of <paramref name="script"/> from the interpreter, then from the IL tier, with <see cref="Held"/> and <see cref="Payload"/> granted.</summary>
	static string RunOnBothTiers(string script)
	{
		var output = new StringWriter();
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Allow(typeof(Held), typeof(Payload));
			var result = engine.Run(script);
			foreach (var diagnostic in result.Diagnostics)
				output.WriteLine(diagnostic);
		}

		return output.ToString().ReplaceLineEndings("\n");
	}

	/// <summary><paramref name="text"/> as each of the two tiers prints it, one after the other.</summary>
	static string Twice(string text) => $"{text}\n{text}\n";
}

/// <summary>An object whose collection the tests watch; it holds nothing of interest itself.</summary>
public sealed class Payload
{
	/// <summary>Something for a method to read, so that taking a payload is not a no-op.</summary>
	public string Name { get; } = "payload";
}

/// <summary>Hands payloads to a script and tells it whether the last one has been collected.</summary>
public static class Held
{
	static WeakReference<Payload>? last;

	/// <summary>A finished task whose result is a new payload, which only the task holds.</summary>
	public static Task<Payload> Make() => Task.FromResult(Fresh());

	/// <summary>A new payload, tracked weakly.</summary>
	// Not inlined, so no local of a caller's frame can hold the payload in the JIT's own code.
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static Payload Fresh()
	{
		var payload = new Payload();
		last = new WeakReference<Payload>(payload);
		return payload;
	}

	/// <summary>A number for an argument that has to be evaluated, not a constant.</summary>
	public static int Number() => 1;

	/// <summary>Reads the payload and keeps nothing.</summary>
	public static void Take(int first, Payload second) => _ = second.Name.Length + first;

	/// <summary>Throws, holding on to nothing: the exception's message does not mention the payload.</summary>
	public static void Fail(Payload payload) => throw new InvalidOperationException("failed");

	/// <summary>Whether the payload has a name, which it always has: a bool made from it.</summary>
	public static bool Named(Payload payload) => payload.Name.Length > 0;

	/// <summary>Whether the last payload has been collected, after a full, blocking collection.</summary>
	public static bool Collected()
	{
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
		return last is not null && !last.TryGetTarget(out _);
	}
}
