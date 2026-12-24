using System.Globalization;
using Reqq.Conformance;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// The conformance cases, and the samples of the run-time diagnostics' pages, run moved from the interpreter to the IL tier in
/// the middle of a run (language design §11, <i>Tiering</i>): each must give exactly what it gives on either tier alone, so the
/// tiers are checked to agree across a move, not only apart. The cases are the conformance suite's, read and judged by its own
/// runner (<see cref="ConformanceRunner"/>, linked into this project), so a case means the same thing in both. They run here,
/// not in that suite, because picking where a run moves takes the engine's internals (<see cref="ReqqEngine.TierUpProbe"/>),
/// which only this project sees.
/// </summary>
/// <remarks>
/// Each case runs four ways. On the interpreter, as the reference for the place of a run-time error. Tiered without moving,
/// with a <see cref="TierUp"/> that is asked at every safe point (a loop pass, a <c>jump</c>, a call, an <c>interpret</c>)
/// and never gives a compiled script, which counts them (<see cref="Counting"/>). Then moved at its first safe point, and moved
/// halfway through its safe points, each waiting for its compile when it gets hot (<see cref="Synchronous"/>), so a run
/// moves at exactly the safe point picked, every time. A case with no safe points never moves; one with fewer than four
/// moves only at its first.
/// </remarks>
public class MovedConformanceTests
{
	/// <summary>Every conformance case, as its path under <c>cases/</c>.</summary>
	public static IEnumerable<string> Cases() => ConformanceRunner.Cases();

	/// <summary>The pages of the run-time diagnostics (RQ1000 and up), whose samples are run.</summary>
	public static IEnumerable<string> RunTimeDiagnosticPages() => ConformanceRunner.RunTimeDiagnosticPages();

	/// <summary>
	/// A case gives exactly its expected result however its run moves between the tiers: the output in its <c>.out</c> file,
	/// with the run-time error it ends with at the place the interpreter gives, or for a case marked <c>-- invalid:</c>, its
	/// diagnostics and no run.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Cases))]
	public Task A_case_gives_its_expected_result_moved_mid_run(string name) => ConformanceRunner.CheckCase(name, Moved);

	/// <summary>
	/// Every sample of a run-time diagnostic's page fails, or runs, as the page says however its run moves between the tiers:
	/// a moved run must not lose an error, or gain one.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(RunTimeDiagnosticPages))]
	public Task Run_time_diagnostic_samples_fail_as_documented_moved_mid_run(string page) => ConformanceRunner.CheckPage(page, Moved);

	/// <summary>The pages of the language reference and the README, whose samples are run.</summary>
	public static IEnumerable<string> ReferencePages() => ConformanceRunner.ReferencePages();

	/// <summary>
	/// Every sample of the language reference and the README runs as the page shows however its run moves between the
	/// tiers, and writes what the interpreter writes: these samples are what a reader copies first, so a move must not change
	/// them.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(ReferencePages))]
	public Task Reference_samples_run_as_documented_moved_mid_run(string page) => ConformanceRunner.CheckReferencePage(page, Moved);

	static List<(string Way, Outcome Outcome)> Moved(string source, string path)
	{
		List<(string, Outcome)> ways = [("Interpreter", ConformanceRunner.Run(source, path, ExecutionTier.Interpreter))];
		var counting = new Counting();
		ways.Add(("Tiered, not moved", Tiered(1, _ => counting)));
		if (counting.Checks > 0)
			ways.Add(("Tiered, moved at its first safe point", Tiered(1, program => new Synchronous(program))));
		var halfway = counting.Checks / 2;
		if (halfway > 1)
			ways.Add(($"Tiered, moved at safe point {halfway} of {counting.Checks}", Tiered(halfway, program => new Synchronous(program))));
		return ways;

		Outcome Tiered(int heat, Func<TierUp, TierUp> probe) =>
			ConformanceRunner.Run(source, path, ExecutionTier.Tiered, engine =>
			{
				engine.TieredHeat = heat;
				engine.TierUpProbe = probe;
			});
	}

	/// <summary>
	/// What a tiered run asks that never gives it a compiled script, and is asked at every safe point the run passes, from the
	/// first (a heat of 1): so <see cref="Checks"/> is how many safe points the run has, for <see cref="Moved"/> to pick one. Each
	/// thread of a run counts for itself, so it is how many the busiest thread has. The run asks under a lock.
	/// </summary>
	sealed class Counting : TierUp
	{
		readonly Dictionary<int, int> checks = [];
		public int Checks => checks.Values.DefaultIfEmpty().Max();
		public override int AskEvery => 1;
		public override void Start() { }
		public override CompiledScript? Script(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, InterpretCode? interpret)
		{
			checks[Environment.CurrentManagedThreadId] = checks.GetValueOrDefault(Environment.CurrentManagedThreadId) + 1;
			return null;
		}
	}

	/// <summary>
	/// The program's own <see cref="TierUp"/>, with its compile waited for when the run gets hot, so the run moves at the safe
	/// point its heat names, and not whenever a compile on another thread is done. A compile that fails fails the case.
	/// </summary>
	sealed class Synchronous(TierUp program) : TierUp
	{
		public override void Start() => ((CachedProgram)program).CompileInBackground()?.GetAwaiter().GetResult();

		public override CompiledScript? Script(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, InterpretCode? interpret) =>
			program.Script(output, culture, arguments, environments, interpret) ?? throw new InvalidOperationException("The compiled program is not there to move to.");
	}
}
