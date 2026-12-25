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
	/// A case that runs can be built into a program, unless it has what a program can't: something <c>dynamic</c> (an
	/// <c>object</c> can be one too), an <c>interpret</c>, a <c>trace ?</c>, or an environment or a name of the host's. The built
	/// way leaves out what can't be built, so without this a build that refused too much would go unseen: the reasons are
	/// held against what the case's lines say, and most cases, more than 250 of some 400 that run, must be built.
	/// </summary>
	[Test]
	public async Task A_case_is_built_unless_a_program_cannot_have_what_it_has()
	{
		var built = 0;
		var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
		Parallel.ForEach(Cases(), name =>
		{
			var path = Path.Combine(ConformanceRunner.CasesRoot, name);
			var source = File.ReadAllText(path);
			var result = BuiltPrograms.Build(source, path);
			if (result.Built)
				Interlocked.Increment(ref built);
			foreach (var problem in result.Diagnostics.Where(d => d.Id == "RQ0227"))
			{
				string[] expected = problem.Message switch
				{
					var m when m.Contains("'dynamic'") => ["dynamic", "object"],
					var m when m.Contains("'interpret'") => ["interpret"],
					var m when m.Contains("'trace ?'") => ["trace"],
					var m when m.Contains("environment") => ["-- address:"],
					var m when m.Contains("a name of the host's") => ["-- expose:", "-- property:"],
					_ => [],
				};
				// What a module has is not in the case's own text.
				if (!expected.Any(source.Contains) && !source.Contains("requires"))
					wrong.Add($"{name}: {problem}");
			}
		});
		await Assert.That(string.Join("\n", wrong.Order(StringComparer.Ordinal))).IsEqualTo("");
		await Assert.That(built).IsGreaterThan(250);
	}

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

	/// <summary>
	/// Runs <paramref name="source"/> on each tier, as a host that picks one would, and as a program built from it, where one can be
	/// (<see cref="BuiltPrograms"/>). A tiered run of a case that gets hot may move.
	/// </summary>
	static List<(string Way, Outcome Outcome)> Tiers(string source, string path)
	{
		List<(string, Outcome)> ways = [.. Enum.GetValues<ExecutionTier>().Select(tier => (tier.ToString(), ConformanceRunner.Run(source, path, tier)))];
		if (BuiltPrograms.Run(source, path) is { } built)
			ways.Add(("Built", built));
		return ways;
	}
}
