using System.Globalization;

namespace Reqq.Hosting.Tests;

/// <summary>
/// The <c>arguments</c> of <see cref="ReqqEngine.Run"/>, which <c>parse arg</c> reads (language
/// design §7, <i>Parsing text</i>), where the hosting API's contract goes beyond what the
/// conformance cases can show: a case's <c>-- argument:</c> lines can give neither a null list nor a
/// null argument, and a case cannot change the host's list after its run.
/// </summary>
/// <remarks>
/// <see cref="ArgumentKeeper"/> is the host of the last test: it keeps a delegate in a static field,
/// which is why these tests do not run in parallel with each other.
/// </remarks>
[NotInParallel]
public class ScriptArgumentTests
{
	/// <summary>
	/// A null list is no arguments, and a null argument reads as <c>""</c>, as absence does in the
	/// language (principle 5): neither throws. The script prints three templates' worth, one per
	/// argument and bracketed, so a null that came through as something else (the text "null", or a
	/// missing argument that shifted the rest) would show.
	/// </summary>
	[Test]
	public async Task Null_arguments_read_as_none_and_a_null_argument_as_empty_on_both_tiers()
	{
		const string script = """
			parse arg a, b, c
			say "[" || a || "][" || b || "][" || c || "]"
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			await Assert.That(Run(script, tier, null)).IsEqualTo("[][][]\n").Because(tier.ToString());
			await Assert.That(Run(script, tier, ["x", null!, "z"])).IsEqualTo("[x][][z]\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// The arguments are copied when the run starts. A lambda the host keeps and calls after the run
	/// reads the arguments the run had, not what the host's list holds by then: the script's
	/// arguments are part of its run, as its output is, and a host reusing its list for the next run
	/// must not change an earlier run's. The lambda parses them joined (<c>"a b"</c>); the host has
	/// replaced the first by then.
	/// </summary>
	[Test]
	public async Task A_kept_lambda_reads_the_arguments_of_its_own_run_on_both_tiers()
	{
		const string script = """
			ArgumentKeeper.Keep(lam () do
				parse arg all
				return all
			end)
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			ArgumentKeeper.Kept = null;
			// An array, not a List: an engine that kept the host's array when it is one, instead of copying it, would fail.
			string[] arguments = ["a", "b"];
			Run(script, tier, arguments);
			arguments[0] = "changed";

			await Assert.That(ArgumentKeeper.Kept!()).IsEqualTo("a b").Because(tier.ToString());
		}
	}

	static string Run(string script, ExecutionTier tier, IReadOnlyList<string>? arguments)
	{
		var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
		engine.Allow(typeof(ArgumentKeeper));
		var result = engine.Run(script, "args.reqq", arguments);
		if (result.Diagnostics.Count > 0)
			throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
		return output.ToString();
	}
}

/// <summary>A host that keeps a script's lambda, to call it after the run: granted to the scripts of <see cref="ScriptArgumentTests"/>.</summary>
public static class ArgumentKeeper
{
	public static Func<string>? Kept;

	public static void Keep(Func<string> f) => Kept = f;
}
