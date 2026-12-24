namespace Reqq.Hosting.Tests.Harbor;

/// <summary>
/// Another public type called <c>Outer</c>, for <see cref="GrantTests.A_hosts_nested_type_granted_on_its_own_is_named_through_the_type_it_is_in"/>:
/// which of two types one simple name means. In a namespace of its own, as two of one name must be.
/// </summary>
public static class Outer
{
	/// <summary>Always 7, which the other one's 1 is told from.</summary>
	public static int Value => 7;
}

/// <summary>A host's type with the name of .NET's timers, for <see cref="GrantTests.A_grant_of_a_nested_type_narrows_nothing_where_everything_is_allowed"/>.</summary>
public static class Timer
{
	/// <summary>The type nested in it, which the test grants on its own.</summary>
	public enum Mode
	{
		/// <summary>The one the test names.</summary>
		Fast,
	}
}
