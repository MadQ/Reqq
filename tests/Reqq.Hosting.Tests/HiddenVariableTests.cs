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
	/// An argument of a call to an async procedure goes through a hidden variable that the procedure's own code reads, so it is shared
	/// with that code as a captured variable is. It is cleared after the statement all the same: the call has the value by then.
	/// </summary>
	[Test]
	public async Task An_async_calls_argument_is_let_go_after_its_statement_on_both_tiers()
	{
		const string script = """
			await Look(Held.Fresh())
			say Held.Collected()

			async procedure Look(p as Payload)
				nop
			end
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("True"));
	}

	/// <summary>
	/// What a <c>select</c> tests is in a hidden variable, in one that is a value and in one of clauses, and is let go after it. A lambda that
	/// has the dot keeps it: the last payload is still there then, for the lambda to read after a collection.
	/// </summary>
	[Test]
	public async Task What_a_select_tests_is_let_go_unless_a_lambda_has_it_on_both_tiers()
	{
		const string script = """
			x = select Held.Fresh() when null to 1; otherwise 2; end
			say Held.Collected()
			select Held.Fresh() when null then nop; otherwise nop; end
			say Held.Collected()
			f as Func of string = select Held.Fresh() when not null to lam () to .Name; end
			say Held.Collected() f()
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("True\nTrue\nFalse payload"));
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

	/// <summary>
	/// An error skips the rest of its statement, that statement's clearing included, and a branch out of
	/// the <c>catch</c> that caught it skips the <c>try</c>'s clearing too: only the loop the branch goes
	/// to is left to clear the awaiter, and it must, although the statement that awaited has no branch
	/// in it of its own.
	/// </summary>
	/// <remarks>
	/// The review of #13 found this: a loop had stopped clearing again what was used in a statement no
	/// branch leaves, and an error caught by a <c>try</c> whose <c>catch</c> leaves the loop is a way out
	/// of such a statement that passes no clearing at all. A <c>try</c> that a branch leaves now counts
	/// everything inside it as unsettled (<c>HiddenClearing</c>).
	/// </remarks>
	[Test]
	public async Task A_branch_out_of_a_catch_does_not_skip_the_clearing_on_both_tiers()
	{
		const string script = """
			do forever
				try
					Held.Fail(await Held.Make())
				catch
					leave
				end
			end
			say Held.Collected()
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("True"));
	}

	/// <summary>
	/// The IL tier keeps a <c>do over</c> loop's collection and enumerator in locals of its own, which
	/// the binder cannot clear (#13). A script's method usually runs once, unoptimized, and there every
	/// local stays reachable until the method returns: the collection, and the payload it holds, would
	/// outlive the loop. The interpreter keeps them in locals of the loop's own code, which are gone
	/// once the loop is.
	/// </summary>
	/// <remarks>
	/// <see cref="Bag"/> holds the payload and yields numbers, so the loop variable never holds it:
	/// only the collection, or its enumerator, can. The loop is in a procedure, whose method is still
	/// running when the check is made.
	/// </remarks>
	[Test]
	public async Task A_do_over_collection_is_let_go_after_its_loop_on_both_tiers()
	{
		const string script = """
			say check()

			procedure check() as bool
				do n over Held.Bag()
					nop
				end
				return Held.Collected()
			end
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("True"));
	}

	/// <summary>
	/// The IL tier's <c>catch</c> holds the exception it is testing in locals of its own, which the
	/// binder cannot clear (#13); the exception here holds the payload. Once the <c>try</c> is done
	/// nothing the script can see refers to it, so the payload must be let go after it.
	/// </summary>
	/// <remarks>
	/// The <c>catch</c> names no variable and no type, so the binder's own copy of the exception is
	/// its hidden one, which #11 already clears: what is left are the tier's. This test passes on
	/// .NET 11's x64 JIT even without the tier's clearing, which the other two tests here do not:
	/// the locals a filter alone uses do not keep the exception alive there. It stays to pin the
	/// behaviour, which a JIT that reports them would otherwise lose without notice.
	/// </remarks>
	[Test]
	public async Task A_caught_exception_is_let_go_after_its_try_on_both_tiers()
	{
		const string script = """
			say check()

			procedure check() as bool
				try
					Held.Throw()
				catch
					say "caught"
				end
				return Held.Collected()
			end
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("caught\nTrue"));
	}

	/// <summary>
	/// Calling a method on a struct the script did not store copies the struct into a temporary, so
	/// the method can be called on it. The IL tier takes such temporaries from a pool, and a
	/// temporary given back to the pool kept its value until it was used again (#13): here the
	/// struct, and the payload in it.
	/// </summary>
	/// <remarks>
	/// <see cref="Wrapper"/> is a struct with a reference field, the kind of value that is only
	/// kept alive by being copied, never by a reference to it.
	/// </remarks>
	[Test]
	public async Task A_struct_copied_for_a_call_is_let_go_after_its_statement_on_both_tiers()
	{
		const string script = """
			say Held.Wrap().Length()
			say Held.Collected()
			""";

		await Assert.That(RunOnBothTiers(script)).IsEqualTo(Twice("7\nTrue"));
	}

	/// <summary>The output of <paramref name="script"/> from the interpreter, then from the IL tier, with <see cref="Held"/> and the types it hands out granted.</summary>
	static string RunOnBothTiers(string script)
	{
		var output = new StringWriter();
		foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
		{
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Allow(typeof(Held), typeof(Payload), typeof(Bag), typeof(Wrapper));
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

	/// <summary>A collection that holds a new payload.</summary>
	public static Bag Bag() => new(Fresh());

	/// <summary>Throws an exception that holds a new payload.</summary>
	public static void Throw() => throw new HeldException(Fresh());

	/// <summary>A struct that holds a new payload.</summary>
	public static Wrapper Wrap() => new(Fresh());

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

/// <summary>A collection of numbers that holds a payload, so only the collection or its enumerator can keep the payload alive.</summary>
public sealed class Bag(Payload payload) : IEnumerable<int>
{
	/// <summary>The length of the payload's name, then nothing more: one pass.</summary>
	public IEnumerator<int> GetEnumerator()
	{
		yield return payload.Name.Length;
	}

	System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>An exception that holds a payload.</summary>
public sealed class HeldException(Payload payload) : Exception("held")
{
	/// <summary>The payload, so that the exception holds it.</summary>
	public Payload Payload { get; } = payload;
}

/// <summary>A struct that holds a payload: copied for a call, the copy holds it too.</summary>
public readonly struct Wrapper(Payload payload)
{
	readonly Payload payload = payload;

	/// <summary>The length of the payload's name: 7.</summary>
	public int Length() => payload.Name.Length;
}
