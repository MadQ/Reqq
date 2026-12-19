using Reqq.Runtime;

namespace Reqq.Hosting;

/// <summary>
/// The scope <see cref="ReqqEngine.CancelKeptCalls"/> makes: while it lasts, its token stops the calls this flow of control
/// makes of lambdas whose scripts' runs have ended. Dispose it to end the scope, which puts back the token of the scope
/// outside it.
/// </summary>
/// <remarks>
/// A struct, so a host that makes a scope for every call of a handler allocates nothing for it. Dispose it in the flow of
/// control that made it, as a <c>using</c> does: the token is held in an <see cref="AsyncLocal{T}"/>.
/// </remarks>
public readonly struct KeptCallScope : IDisposable
{
	readonly CancellationToken outer;

	/// <summary>Whether <see cref="ReqqEngine.CancelKeptCalls"/> made it: a <c>default</c> one is no scope, and its <see cref="Dispose"/> must not end the scope around it.</summary>
	readonly bool made;

	internal KeptCallScope(CancellationToken cancellationToken)
	{
		outer = KeptCalls.Token;
		made = true;
		KeptCalls.Token = cancellationToken;
	}

	/// <summary>
	/// Ends the scope: the token of the scope outside it, if any, stops the calls this flow of control makes from now on. The
	/// <c>default</c> value is no scope, and its <c>Dispose</c> does nothing.
	/// </summary>
	public void Dispose()
	{
		if (made)
			KeptCalls.Token = outer;
	}
}
