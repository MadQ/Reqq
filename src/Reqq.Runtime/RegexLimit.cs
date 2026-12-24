namespace Reqq.Runtime;

/// <summary>Holds the match timeouts a script names for a <c>Regex</c> to its host's (.NET interop §1).</summary>
public static class RegexLimit
{
	/// <summary>
	/// <paramref name="named"/>, or a timeout of <paramref name="ticks"/> when it is longer or none (<see cref="Timeout.InfiniteTimeSpan"/>).
	/// Zero and other negative ones stay, for <c>Regex</c> to refuse.
	/// </summary>
	public static TimeSpan AtMost(TimeSpan named, long ticks) =>
		named.Ticks > ticks || named == Timeout.InfiniteTimeSpan ? new TimeSpan(ticks) : named;
}
