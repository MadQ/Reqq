using System.Runtime.ExceptionServices;
using Reqq.Hosting;
using Reqq.Runtime;

namespace Reqq.Conformance;

/// <summary>
/// A host for the samples of <c>docs/diagnostics/RQ1008.md</c>, granted with <c>-- grant: Reqq.Conformance.Later</c>:
/// it runs a script, keeps the lambda the script exits with, and calls it once that run has ended,
/// as a host that keeps a callback does. RQ1008 happens only there, in a host's call after the run,
/// so no sample can show it without one.
/// </summary>
/// <remarks>
/// The script runs on every tier, each with its own engine, and the lambda each tier made is called
/// with the same argument. The tiers must agree: the same value, or the same error (by its ID, or
/// type name for a .NET exception), which then comes out as it is; when they disagree, an
/// <see cref="InvalidOperationException"/> says how, so a sample cannot pass with only one tier right.
/// </remarks>
public static class Later
{
	/// <summary>Runs <paramref name="script"/>, which must exit with a lambda from <c>int</c> to <c>int</c>, then calls that lambda with <paramref name="argument"/>.</summary>
	public static int RunThenCall(string script, int argument)
	{
		string? agreed = null;
		var value = 0;
		ExceptionDispatchInfo? error = null;
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
			var lambda = (Func<int, int>)engine.Run(script, "later.reqq").ExitValue!;
			string outcome;
			try
			{
				value = lambda(argument);
				outcome = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
				error = null;
			}
			catch (Exception e)
			{
				outcome = e is ReqqException reqq ? reqq.Id : e.GetType().Name;
				error = ExceptionDispatchInfo.Capture(e);
			}

			if (agreed is not null && agreed != outcome)
				throw new InvalidOperationException($"The tiers disagree: {agreed} and {outcome} ({tier}).");
			agreed = outcome;
		}

		error?.Throw();
		return value;
	}
}
