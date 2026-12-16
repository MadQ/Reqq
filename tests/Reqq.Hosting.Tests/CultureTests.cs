using System.Globalization;

namespace Reqq.Hosting.Tests;

/// <summary>
/// What a script's <c>#culture</c> changes and what it leaves alone (numeric model §6), seen from a
/// host. The conformance suite shows what the directive does to the script's own text; what it
/// must not do, change the thread's culture that .NET's own methods format in, needs a host that
/// sets that culture.
/// </summary>
public class CultureTests
{
	/// <summary>
	/// <c>#culture nl-BE</c> makes the script's own formatting write a decimal comma, while a .NET
	/// method the script calls, <c>x.ToString()</c>, still formats in the thread's culture, which the
	/// script thread takes from the caller: Reqq does not patch the BCL. The caller's culture is
	/// en-US, with a decimal point, and the engine's <see cref="ReqqEngine.Culture"/> is left unset,
	/// so without the directive both would write <c>1.5</c>; with it, <c>say x</c> writes <c>1,5</c>
	/// and <c>x.ToString()</c> still <c>1.5</c>. The script also says the name of its own thread's
	/// culture, granted <see cref="CultureInfo"/> to read it: <c>en-US</c>, the caller's, which a
	/// directive that set the thread culture would have made <c>nl-BE</c>. Both tiers, which apply the
	/// directive each in its own way. The test changes the current culture, so it does not run in
	/// parallel with others.
	/// </summary>
	[Test]
	[NotInParallel]
	public async Task Culture_directive_formats_the_script_s_text_and_leaves_the_thread_culture_alone_on_both_tiers()
	{
		var current = CultureInfo.CurrentCulture;
		var english = CultureInfo.GetCultureInfo("en-US");
		try
		{
			CultureInfo.CurrentCulture = english;
			foreach (var tier in Enum.GetValues<ExecutionTier>())
			{
				var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
				var engine = new ReqqEngine { Output = output, Tier = tier };
				engine.Allow([typeof(CultureInfo)]);
				engine.Run("#culture nl-BE\nx = 1.5\nsay x x.ToString() CultureInfo.CurrentCulture.Name");

				await Assert.That(output.ToString()).IsEqualTo("1,5 1.5 en-US\n").Because(tier.ToString());
			}
		}
		finally
		{
			CultureInfo.CurrentCulture = current;
		}
	}
}
