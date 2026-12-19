namespace Reqq.Hosting.Tests;

/// <summary>
/// The message of RQ0163 for a call whose overload a <c>dynamic</c> argument leaves to the run (.NET interop §2, Named
/// arguments). The conformance suite checks the diagnostic's ID only, so the wording a script's author reads is pinned
/// here.
/// </summary>
public class DynamicNamedArgumentTests
{
	/// <summary>
	/// A generic type's constructor is named in RQ0163 as Reqq spells the type, <c>'List of int'</c>, as the same call
	/// with no <c>dynamic</c> argument names it, and not by its .NET metadata name, <c>'List`1'</c>, which no script
	/// writes. The argument is <c>dynamic</c> so that the check is the one made for a call chosen when it runs; the name
	/// <c>capacityy</c> is one no constructor of <c>List</c> has.
	/// </summary>
	[Test]
	public async Task A_generic_constructor_is_named_as_reqq_spells_it()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		var result = engine.Run("d as dynamic = 5\nitems = List of int(capacityy: d)\n");
		await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0163"]);
		await Assert.That(result.Diagnostics[0].Message).IsEqualTo("'List of int' has no parameter called 'capacityy'.");
	}
}
