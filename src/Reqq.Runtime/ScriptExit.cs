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

/// <summary>
/// A script's own exception (<c>exit</c>, or a <see cref="ReqqException"/>) that .NET code wrapped on
/// its way out of a lambda: <c>List.Sort</c> turns what its comparison throws into an
/// <see cref="InvalidOperationException"/>, <c>Parallel.For</c> into an <see cref="AggregateException"/>.
/// Each tier unwraps it where the script started, so the script ends as it would have, and the
/// error keeps its id and place (.NET interop §2, <i>Lambdas and delegates</i>).
/// </summary>
public static class ScriptErrors
{
	/// <summary>The first <see cref="ScriptExit"/> or <see cref="ReqqException"/> among <paramref name="error"/>'s inner exceptions, when <paramref name="error"/> is not one itself; otherwise null.</summary>
	public static Exception? Unwrap(Exception error)
	{
		if (error is ScriptExit or ReqqException)
			return null;
		for (var inner = error.InnerException; inner is not null; inner = inner.InnerException)
			if (inner is ScriptExit or ReqqException)
				return inner;
		return null;
	}

	/// <summary>
	/// Records where <paramref name="error"/> happened, for the tier that ran the code; a place
	/// already known is kept. Here rather than on <see cref="ReqqException"/>, which a script sees.
	/// </summary>
	public static void Locate(ReqqException error, string? path, int line, int column) => error.Locate(path, line, column);

	/// <summary>What the run returns for an unwrapped <paramref name="inner"/>: an <c>exit</c>'s value; an error is thrown again, as it was first thrown.</summary>
	public static ReqqValue Finish(Exception inner)
	{
		if (inner is ScriptExit exit)
			return exit.Value;
		System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
		return default; // never
	}
}
