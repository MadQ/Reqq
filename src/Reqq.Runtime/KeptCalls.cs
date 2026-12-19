namespace Reqq.Runtime;

/// <summary>
/// The token that stops a lambda kept past its run (language design §7, <i>Cancellation</i>): a host sets it for the calls
/// it makes in a flow of control (<c>ReqqEngine.CancelKeptCalls</c>), and the checks of a lambda whose run has ended read it,
/// as its run's own checks read its run's token (<see cref="ScriptRun.Stopping"/>).
/// </summary>
/// <remarks>
/// In an <see cref="AsyncLocal{T}"/>, as a host holds a plain delegate, which has no place for a token per call: what the
/// host sets reaches the calls it makes after, on its thread or in an <c>async</c> method's continuations, and the
/// <c>async</c> calls those start. A run that is going never reads it, so it costs a run nothing; a lambda kept past its
/// run reads it at each of its checks.
/// </remarks>
public static class KeptCalls
{
	/// <summary>
	/// The scope's token for the flow of control. Its change handler runs on each thread whose execution context changes the
	/// value, a set or a switch to another flow's context, so <see cref="current"/> always holds the value of the thread's
	/// context: a check reads a thread-static field instead of looking the value up in the context, which a check of a kept
	/// lambda's loop on the IL tier, a pass of a nanosecond or less, made several times slower.
	/// </summary>
	static readonly AsyncLocal<CancellationToken> token = new(static change => current = change.CurrentValue);

	/// <summary>The value of <see cref="token"/> in this thread's execution context, kept by its change handler.</summary>
	[ThreadStatic]
	static CancellationToken current;

	/// <summary>The token of the host's scope for the calls it makes now: <see cref="CancellationToken.None"/> outside one.</summary>
	public static CancellationToken Token
	{
		get => current;
		set => token.Value = value;
	}
}
