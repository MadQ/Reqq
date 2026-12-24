using System.Runtime.ExceptionServices;

namespace Reqq.Runtime;

/// <summary>
/// What <c>try</c>, <c>catch</c> and <c>raise</c> need at run time (language design §7, <i>Errors</i>),
/// the same calls on both tiers, so they cannot disagree about what a <c>catch</c> sees or what
/// <c>raise</c> throws.
/// </summary>
public static class Raising
{
	/// <summary>
	/// What a <c>catch</c> sees of <paramref name="error"/>: <see langword="null"/> for an <c>exit</c> or the
	/// cancellation of <paramref name="run"/> (<see cref="ReqqCanceledException"/>, <see cref="ScriptRun.StoppedBy"/>),
	/// wrapped by .NET code or not, which no <c>catch</c> catches, nor any <see cref="OperationCanceledException"/> once the run is
	/// cancelled (<see cref="ScriptRun.StoppedAs"/>); the <see cref="ReqqException"/> a
	/// .NET caller wrapped (<c>List.Sort</c> makes one an <see cref="InvalidOperationException"/>),
	/// as the host sees it, when it was thrown in <paramref name="run"/> (<see cref="ScriptErrors.Unwrap"/>);
	/// otherwise <paramref name="error"/>.
	/// </summary>
	/// <remarks>Takes <see cref="object"/>: that is what an IL exception filter is given.</remarks>
	public static Exception? Caught(object error, object run)
	{
		static bool Stops(ReqqCanceledException canceled, object run) => run is ScriptRun stopped && stopped.StoppedBy(canceled);

		if (error is not Exception exception || exception is ScriptExit || exception is ReqqCanceledException canceled && Stops(canceled, run))
			return null;
		return ScriptErrors.Unwrap(exception, run) switch
		{
			null => exception,
			ScriptExit or ReqqCanceledException => null,
			var inner => inner,
		};
	}

	/// <summary><c>raise value</c>: the exception to throw; RQ1007 when there is none.</summary>
	/// <remarks>Returns it rather than throwing it, so each tier throws it itself and the stack trace starts there, as C#'s <c>throw e</c> starts it.</remarks>
	public static Exception Raise(Exception? error) => error ?? throw ReqqErrors.RaisedNull();

	/// <summary>
	/// A bare <c>raise</c>: throws <paramref name="error"/> again with the stack trace it had, as C#'s
	/// <c>throw;</c> does. Never returns; its result type lets compiled code end with a <c>throw</c>,
	/// which the IL verifier wants after a call that never returns.
	/// </summary>
	public static Exception Rethrow(Exception error)
	{
		ExceptionDispatchInfo.Throw(error);
		return error; // never
	}
}
