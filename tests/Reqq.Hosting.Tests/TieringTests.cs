namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ExecutionTier.Tiered"/> across runs (language design §11, <i>Tiering</i>, slice 1): a run that gets hot has
/// its program compiled off its thread, and the program's later runs start on the IL tier. Which tier ran is not in the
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
	/// The heat is 10 checks, which the first run passes in its loop, so it starts the compile; that run itself is
	/// interpreted (slice 1 moves only the next run), which its error shows. The compile runs on another thread, so the
	/// later runs are repeated until one is compiled, for up to 10 seconds, far more than a compile of this script takes
	/// (about a millisecond): a run that never moves fails. Without the heat, or with a compile that never reaches the
	/// cache, every run stays interpreted and the test fails at its timeout.
	/// </remarks>
	[Test]
	public async Task A_hot_run_makes_the_programs_later_runs_start_compiled()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = ExecutionTier.Tiered, TieredHeat = 10 };

		var first = Throws(engine);
		await Assert.That(Compiled(first)).IsFalse().Because("the run that got hot finishes on the interpreter");

		var deadline = DateTime.UtcNow.AddSeconds(10);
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
