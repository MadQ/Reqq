namespace Reqq.Runtime;

/// <summary>
/// <c>exit</c> from inside a procedure: it ends the script through any number of calls, so it
/// unwinds as an exception. Both tiers throw it and catch it where the script started. An
/// <c>exit</c> at the top level needs no exception and the tiers do not throw one for it.
/// </summary>
public sealed class ScriptExit(ReqqValue value) : Exception("exit")
{
	/// <summary>The value given to <c>exit</c>; null for none.</summary>
	public ReqqValue Value { get; } = value;
}
