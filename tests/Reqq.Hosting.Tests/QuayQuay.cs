namespace Quay;

/// <summary>A host's type with the name of the namespace it is in, for <see cref="Reqq.Hosting.Tests.GrantTests.A_grant_of_a_nested_type_narrows_nothing_where_everything_is_allowed"/>.</summary>
public static class Quay
{
	/// <summary>The type nested in it, which the test grants on its own.</summary>
	public enum Mode
	{
		/// <summary>The one the test names.</summary>
		Slow,
	}
}
