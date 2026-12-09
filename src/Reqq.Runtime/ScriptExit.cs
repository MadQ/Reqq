namespace Reqq.Runtime;

/// <summary>
/// <c>exit</c>: it ends the script through any number of calls, so it unwinds as an exception, and
/// the tier catches it where the script started. The interpreter throws it for every <c>exit</c>;
/// the IL tier only for one inside a procedure, since at the top level a branch to the end does.
/// </summary>
public sealed class ScriptExit(ReqqValue value) : Exception("exit")
{
	/// <summary>The value given to <c>exit</c>; null for none.</summary>
	public ReqqValue Value { get; } = value;
}
