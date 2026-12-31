namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ExecutionTier.Tiered"/> (language design §11, <i>Tiering</i>, slices 1 to 3b): a run that gets hot has
/// its program compiled off its thread, its own calls and loops move to the IL tier once that is done, and the program's
/// later runs start there. Which tier ran is not in the
/// output, which the tiers must agree on; it is in where a .NET error was thrown, which a host sees in its stack trace:
/// the IL tier's code is a method of the script's own class, <c>ReqqScript</c>, and the interpreter has none.
/// </summary>
/// <remarks>
/// The script divides by a variable that is 0 after a loop of 100 passes, so every run ends in a
/// <see cref="DivideByZeroException"/>, thrown by <c>div</c> in compiled code and by C#'s <c>/</c> in the interpreter's. Each
/// pass, and the run's start, is a check of the heat; the tests set the engine's heat (an internal setting, as a host has no
/// better number than the benchmark's) below or above that count.
/// </remarks>
public class TieringTests
{
	const string Script = """
		z = 0
		do i = 1 to 100
		end
		say 1 / z
		""";

	/// <summary>
	/// A tiered run that gets hot runs on the interpreter to its end, and a later run of the same script starts compiled.
	/// </summary>
	/// <remarks>
	/// The heat is 10 checks, which the first run passes in its loop, so it starts the compile; that run itself ends
	/// interpreted, which its error shows: a run moves at its calls (slice 2), and the script makes none, and at a loop's
	/// pass (slice 3), which gives the rest of that loop alone to compiled code, so the division after it is interpreted
	/// however the loop ran. The compile runs on another thread, so the
	/// later runs are repeated until one is compiled, for up to a minute: a run that never moves fails. The first compile of a
	/// process takes some 200 ms, as the compiler itself is compiled then, and on a processor shared with many threads the wait was
	/// measured at 16 seconds, with every compile successful (#46, where 10 seconds were too few once). Waiting longer costs a
	/// passing test nothing. Without the heat, or with a compile that fails or never reaches the
	/// cache, every run stays interpreted and the test fails at its timeout.
	/// </remarks>
	[Test]
	public async Task A_hot_run_makes_the_programs_later_runs_start_compiled()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };

		var first = Throws(engine);
		await Assert.That(Compiled(first)).IsFalse().Because("the run that got hot finishes on the interpreter");

		var deadline = DateTime.UtcNow.AddMinutes(1);
		var later = Throws(engine);
		while (!Compiled(later) && DateTime.UtcNow < deadline)
		{
			Thread.Sleep(10);
			later = Throws(engine);
		}

		await Assert.That(Compiled(later)).IsTrue().Because("a later run starts on the IL tier once the compile is done");
	}

	/// <summary>
	/// A tiered run that does not get hot compiles nothing, however often it runs: every run stays on the interpreter.
	/// So does every run on <see cref="ExecutionTier.Interpreter"/>, however hot.
	/// </summary>
	/// <remarks>
	/// The tiered engine's heat is 1,000 checks, more than the script's 101, and its runs do not add up: the heat is a
	/// run's own. Twenty runs, 50 ms apart, give a compile that a run had wrongly started a second to land. The forced
	/// interpreter has a heat of 10, which its runs pass, and must ignore.
	/// </remarks>
	[Test]
	public async Task A_run_that_is_not_hot_or_not_tiered_compiles_nothing()
	{
		var cool = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 1_000 };
		var forced = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Interpreter, TieredHeat = 10 };
		for (var i = 0; i < 20; i++)
		{
			await Assert.That(Compiled(Throws(cool))).IsFalse().Because($"tiered run {i + 1} never got hot");
			await Assert.That(Compiled(Throws(forced))).IsFalse().Because($"interpreter run {i + 1} is not tiered");
			Thread.Sleep(50);
		}
	}

	/// <summary>
	/// A tiered run that gets hot moves to the IL tier itself, at a call (slice 2): once the compile is done, the run's calls
	/// of its procedures run compiled code, and the run ends there with what it had made on the interpreter.
	/// </summary>
	/// <remarks>
	/// The script calls a procedure in a loop until the procedure finds itself compiled, and exits with the pass it got there
	/// at and the total its calls kept in a variable the top level shares. It asks the host, through an environment that
	/// answers whether the command came from the IL tier's code (<c>ReqqScript</c> on the stack). With a heat of 10 the
	/// compile starts at the tenth check, in the fifth pass, as the loop and the call each check once a pass. It takes about a
	/// millisecond, some thousands of passes, or none when the machine is busy and the script's thread waits meanwhile; a run that never moves
	/// ends its 1,000,000 passes with 0, which fails in seconds although each pass asks for a stack trace. The total is checked against the pass, so a variable the compiled
	/// code did not take over from the interpreter (it would start again at 0) fails too.
	/// </remarks>
	[Test]
	public async Task A_hot_run_moves_its_own_calls_to_compiled_code()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };
		engine.Address("where", (FormattableString _) => Environment.StackTrace.Contains("ReqqScript", StringComparison.Ordinal));

		var result = engine.Run("""
			total = 0
			do i = 1 to 1000000
				if compiled() then exit $"{i} {total}"
			end
			exit "0"

			procedure compiled() as bool expose total
				total += 1
				return address where "am I compiled?"
			end
			""");

		await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
		var parts = ((string)result.ExitValue!).Split(' ');
		var pass = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
		await Assert.That(pass).IsGreaterThanOrEqualTo(5).Because("the run moves only once it is hot, and the compile is done");
		await Assert.That(parts[1]).IsEqualTo(parts[0]).Because("every call counted in the variable the tiers share, before the move and after");
	}

	/// <summary>
	/// A tiered run that gets hot in a loop moves to the IL tier at one of its passes (slice 3), with no call to move at:
	/// compiled code runs the rest of the loop with the variables the interpreter had, and gives them back when it ends.
	/// </summary>
	/// <remarks>
	/// The script has no procedures, so only a loop can move it. Each pass counts itself in a variable and asks the host,
	/// as above, whether it runs compiled (<c>ReqqScript</c> on the stack), and leaves the loop when it does; the exit value,
	/// made after the loop, is the pass and the count. With a heat of 10 the compile starts at the tenth check, which is the ninth
	/// pass's as the run's start makes one too: so the loop leaves at the ninth when the compile is done at once, which it is only on
	/// a busy computer. Otherwise it takes some thousands of passes; a run that never moves ends its 1,000,000 passes, far more than that and few enough to fail
	/// in seconds although each asks for a stack trace, and fails on the pass it reports. The
	/// count is checked against the pass: a count that compiled code did not take from the interpreter (it would start
	/// again at 0), or did not give back, fails, and so does a loop variable that did not cross either way.
	/// </remarks>
	[Test]
	public async Task A_hot_run_moves_to_compiled_code_at_a_loops_pass()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };
		engine.Address("where", (FormattableString _) => Environment.StackTrace.Contains("ReqqScript", StringComparison.Ordinal));

		var result = engine.Run("""
			count = 0
			do i = 1 to 1000000
				count += 1
				if address where "am I compiled?" then leave
			end
			exit $"{i} {count}"
			""");

		await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
		var parts = ((string)result.ExitValue!).Split(' ');
		var pass = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
		await Assert.That(pass).IsGreaterThan(8).Because("the run moves only once it is hot, and the compile is done");
		await Assert.That(pass).IsLessThan(1_000_000).Because("the loop left at a pass that ran compiled");
		await Assert.That(parts[1]).IsEqualTo(parts[0]).Because("every pass counted, before the move and after, and the loop gave its variables back");
	}

	/// <summary>
	/// A tiered run that gets hot in a <c>do over</c> an array moves to the IL tier at one of its passes (slice 3b): compiled
	/// code walks on from the next element, with the array and the index the interpreter had.
	/// </summary>
	/// <remarks>
	/// As the test above, with a walk over the array 1 to 1,000,000 in place of the counted loop: each pass counts itself and
	/// leaves once it runs compiled. The element is the pass's number, so an index that did not cross, or crossed one off,
	/// makes the element and the count disagree; a run that never moves walks the whole array, which fails on the element.
	/// </remarks>
	[Test]
	public async Task A_hot_run_moves_to_compiled_code_at_a_walks_pass()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };
		engine.Address("where", (FormattableString _) => Environment.StackTrace.Contains("ReqqScript", StringComparison.Ordinal));

		var result = engine.Run("""
			count = 0
			do n over Enumerable.Range(1, 1000000).ToArray()
				count += 1
				if address where "am I compiled?" then leave
			end
			exit $"{n} {count}"
			""");

		await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
		var parts = ((string)result.ExitValue!).Split(' ');
		var element = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
		await Assert.That(element).IsGreaterThan(8).Because("the run moves only once it is hot, and the compile is done");
		await Assert.That(element).IsLessThan(1_000_000).Because("the walk left at a pass that ran compiled");
		await Assert.That(parts[1]).IsEqualTo(parts[0]).Because("every element walked once, before the move and after, in order");
	}

	/// <summary>
	/// A tiered run that gets hot in a loop of a procedure whose variable a lambda shares moves to the IL tier at one of the
	/// loop's passes (slice 3b), in the same call: the compiled loop takes over the variable's cell, which the lambda the
	/// interpreter made before the move goes on sharing.
	/// </summary>
	/// <remarks>
	/// The procedure is called once, so its call cannot move it (slice 2): only its loop can. Each pass counts itself through
	/// the lambda, and leaves once it runs compiled. Had the compiled loop made a cell of its own, or copied the value out of
	/// the cell, the count would stop at the pass it moved at, and disagree with the pass the loop left at.
	/// A pass heats the run twice, itself and by its call of the lambda, so a heat of 10 is reached at the fifth, where the
	/// loop leaves if the compile is done at once.
	/// </remarks>
	[Test]
	public async Task A_hot_procedure_with_a_shared_variable_moves_at_a_loops_pass()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };
		engine.Address("where", (FormattableString _) => Environment.StackTrace.Contains("ReqqScript", StringComparison.Ordinal));

		var result = engine.Run("""
			exit counted()

			procedure counted()
				count = 0
				bump as Action = lam () do
					count += 1
				end
				do i = 1 to 1000000
					bump.Invoke()
					if address where "am I compiled?" then leave
				end
				return $"{i} {count}"
			end
			""");

		await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("").Because("the script compiles");
		var parts = ((string)result.ExitValue!).Split(' ');
		var pass = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
		await Assert.That(pass).IsGreaterThan(4).Because("the run moves only once it is hot, and the compile is done");
		await Assert.That(pass).IsLessThan(1_000_000).Because("the loop left at a pass that ran compiled");
		await Assert.That(parts[1]).IsEqualTo(parts[0]).Because("the lambda made before the move and the compiled loop share one variable");
	}

	static DivideByZeroException Throws(ReqqEngine engine)
	{
		try
		{
			engine.Run(Script);
		}
		catch (DivideByZeroException error)
		{
			return error;
		}

		throw new InvalidOperationException("The script did not divide by zero.");
	}

	static bool Compiled(Exception error) => error.StackTrace?.Contains("ReqqScript", StringComparison.Ordinal) == true;
}
