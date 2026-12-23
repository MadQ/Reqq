using Reqq.Hosting;

namespace Reqq.Conformance;

/// <summary>
/// The conformance suite: Reqq programs with their expected results, run through the hosting API
/// on every execution tier. What a program writes, and the error it ends with, is what the language
/// does, stated in Reqq itself; the format is in <c>cases/README.md</c>.
/// </summary>
/// <remarks>
/// Each case runs once per <see cref="ExecutionTier"/> (<see cref="ConformanceRunner"/> reads, runs and judges it). A tier
/// whose result differs from the expected one fails the case, so two tiers that disagree with each other always fail it
/// too. They must also agree on where a run-time error happened, which the expected files leave out. The same cases also
/// run moved between the tiers in the middle of a run, in the hosting tests (<c>MovedConformanceTests</c>), which can
/// reach the engine's internals to pick where a run moves.
/// </remarks>
public class ConformanceTests
{
	/// <summary>Every case, as its path under <c>cases/</c>.</summary>
	public static IEnumerable<string> Cases() => ConformanceRunner.Cases();

	/// <summary>The pages of the run-time diagnostics (RQ1000 and up), whose samples are run here.</summary>
	public static IEnumerable<string> RunTimeDiagnosticPages() => ConformanceRunner.RunTimeDiagnosticPages();

	/// <summary>
	/// A case gives exactly its expected result on every tier: the output in its <c>.out</c> file
	/// (with the run-time error it ends with, if any, whose place both tiers agree on), or, for a case marked <c>-- invalid:</c>, exactly
	/// the diagnostics the marker lists and no run.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Cases))]
	public Task Case_gives_its_expected_result(string name) => ConformanceRunner.CheckCase(name, Tiers);

	/// <summary>
	/// Every sample of a run-time diagnostic's page runs as the page says on every tier: the invalid one, marked
	/// <c>-- invalid: RQ1nnn</c>, compiles and ends with exactly that error; the fix the page recommends runs without one. The
	/// binder's pages are bound by the Semantics tests; these can only be checked by running them.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(RunTimeDiagnosticPages))]
	public Task Run_time_diagnostic_samples_fail_as_documented(string page) => ConformanceRunner.CheckPage(page, Tiers);

	/// <summary>The pages of the language reference, the guides and the README, whose samples are run here.</summary>
	public static IEnumerable<string> ReferencePages() => ConformanceRunner.ReferencePages();

	/// <summary>
	/// Every sample of the language reference (<c>docs/language/</c>), the guides and the README compiles and runs as the page shows,
	/// on every tier, and every tier writes the same: one with no marker without an error, one marked <c>-- invalid:</c> with
	/// exactly what it lists, and one with an <c>output</c> fence below it writes just that. The Syntax tests only parse these samples; a sample that parses but no longer binds or runs, as
	/// the language moves on under it, fails here.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(ReferencePages))]
	public Task Reference_samples_run_as_documented(string page) => ConformanceRunner.CheckReferencePage(page, Tiers);

	/// <summary>Runs <paramref name="source"/> on each tier, as a host that picks one would. A tiered run of a case that gets hot may move.</summary>
	static List<(string Way, Outcome Outcome)> Tiers(string source, string path) =>
		[.. Enum.GetValues<ExecutionTier>().Select(tier => (tier.ToString(), ConformanceRunner.Run(source, path, tier)))];
}
