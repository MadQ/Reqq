using System.Globalization;

namespace Reqq.Semantics.Binding;

/// <summary>Finds the culture a <c>#culture</c> names (numeric model §6), when the script is compiled.</summary>
static class Cultures
{
	/// <summary>
	/// Whether .NET runs without cultures (invariant globalization mode), where the invariant culture
	/// is the only one: then RQ0190 says so, rather than suggesting another name that would fail too.
	/// </summary>
	public static readonly bool InvariantOnly = Find("en-US") is null;

	/// <summary>
	/// The culture <paramref name="name"/> names: <c>invariant</c>, in any case, or a culture .NET knows,
	/// in any case. Predefined cultures only: .NET would otherwise make a culture of any well-formed
	/// name, a misspelt one included, with the invariant culture's data. Null for none.
	/// </summary>
	public static CultureInfo? Find(string name)
	{
		if (name.Equals("invariant", StringComparison.OrdinalIgnoreCase))
			return CultureInfo.InvariantCulture;
		// "" is the invariant culture's name to .NET; here it is a #culture that names nothing.
		if (name.Length == 0)
			return null;
		try
		{
			return CultureInfo.GetCultureInfo(name, predefinedOnly: true);
		}
		catch (CultureNotFoundException)
		{
			return null;
		}
	}
}
