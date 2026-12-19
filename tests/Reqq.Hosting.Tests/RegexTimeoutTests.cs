using System.Globalization;
using System.Text.RegularExpressions;

namespace Reqq.Hosting.Tests;

/// <summary>
/// A <see cref="Regex"/> a script makes, and the static <c>Regex</c> methods it calls, get the engine's
/// <see cref="ReqqEngine.RegexTimeout"/> when the call names no timeout, so a pattern that backtracks without end cannot
/// hold a run for ever (.NET interop §1, decided 2026-12-19). The binder does it by choosing the overload that takes a
/// timeout; these tests watch what a script sees of that, on both tiers.
/// </summary>
public class RegexTimeoutTests
{
	/// <summary>
	/// A <c>Regex</c> made with no timeout has the engine's: one second by default, then 20 ms once the host sets that,
	/// in the same script, which shows that a change compiles the script again rather than reusing the code bound with
	/// the old value. With <see cref="Timeout.InfiniteTimeSpan"/> it has none, -1 ms, as a <c>Regex</c> made in C#
	/// without one. A <c>Regex</c> made with its own timeout, 5 seconds, keeps it whatever the engine says, and so does
	/// one made with options only, which shows the swap for the overload that adds the timeout to the options. A
	/// <c>Regex</c> made from a <c>dynamic</c> pattern, whose constructor is chosen when the line runs, gets the engine's
	/// timeout as well: the run-time binder makes the same swap.
	/// </summary>
	[Test]
	public async Task A_regex_made_with_no_timeout_has_the_engines()
	{
		const string script = """
			say Regex("a").MatchTimeout.TotalMilliseconds
			say Regex("a", RegexOptions.IgnoreCase).MatchTimeout.TotalMilliseconds
			say Regex("a", RegexOptions.None, TimeSpan.FromSeconds(5)).MatchTimeout.TotalMilliseconds
			d as dynamic = "a"
			say Regex(d).MatchTimeout.TotalMilliseconds
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			await Assert.That(engine.RegexTimeout).IsEqualTo(TimeSpan.FromSeconds(1));
			engine.Run(script);
			engine.RegexTimeout = TimeSpan.FromMilliseconds(20);
			engine.Run(script);
			engine.RegexTimeout = Timeout.InfiniteTimeSpan;
			engine.Run(script);
			await Assert.That(output.ToString()).IsEqualTo("1000\n1000\n5000\n1000\n20\n20\n5000\n20\n-1\n-1\n5000\n-1\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A pattern that backtracks without end, <c>(a+)+$</c> on thirty a's and a '!', which takes some 2^30 steps to fail,
	/// throws <see cref="RegexMatchTimeoutException"/> after the engine's 20 ms, on both tiers, from the static
	/// <c>Regex.IsMatch</c> and <c>Regex.Replace</c> (whose two-argument and three-argument forms are swapped for their
	/// options-and-timeout overloads), from a made <c>Regex</c>'s <c>IsMatch</c>, and from <c>Regex.IsMatch</c> with a
	/// <c>dynamic</c> pattern, whose overload the run-time binder chooses and swaps. Without the timeout each would run
	/// for minutes, so a regression shows as a hang the test run's own timeout ends.
	/// </summary>
	[Test]
	[Timeout(60_000)]
	public async Task A_pattern_that_backtracks_without_end_times_out(CancellationToken cancellation)
	{
		string[] calls = ["say Regex.IsMatch(text, pattern)", "say Regex.Replace(text, pattern, \"b\")", "say Regex(pattern).IsMatch(text)",
			"d as dynamic = pattern\nsay Regex.IsMatch(text, d)"];
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			foreach (var call in calls)
			{
				var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier, RegexTimeout = TimeSpan.FromMilliseconds(20) };
				var script = $"text = \"{new string('a', 30)}!\"\npattern = \"(a+)+$\"\n{call}\n";
				await Assert.That(() => engine.Run(script)).Throws<RegexMatchTimeoutException>().Because($"{tier}: {call}");
			}
		}
	}

	/// <summary>
	/// A timeout Regex would refuse is refused where the host sets it, not later in a script's run: zero and a negative
	/// time other than <see cref="Timeout.InfiniteTimeSpan"/> throw <see cref="ArgumentOutOfRangeException"/>, and the
	/// engine keeps the timeout it had.
	/// </summary>
	[Test]
	public async Task A_timeout_regex_would_refuse_is_refused_when_set()
	{
		var engine = new ReqqEngine();
		await Assert.That(() => engine.RegexTimeout = TimeSpan.Zero).Throws<ArgumentOutOfRangeException>();
		await Assert.That(() => engine.RegexTimeout = TimeSpan.FromSeconds(-2)).Throws<ArgumentOutOfRangeException>();
		await Assert.That(engine.RegexTimeout).IsEqualTo(TimeSpan.FromSeconds(1));
	}
}
