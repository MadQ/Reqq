namespace Reqq.Runtime;

/// <summary>
/// <c>exit</c>: it ends the script through any number of calls, so it unwinds as an exception, and
/// the tier catches it where the script started. The interpreter throws it for every <c>exit</c>;
/// the IL tier only for one inside a procedure, since at the top level a branch to the end does.
/// </summary>
/// <remarks>
/// It records the run it ends, and only that run catches it (<see cref="Ends"/>): a lambda a host
/// kept and called from another script's run ends its own run, not the one it was called from
/// (language design §7, <see href="https://github.com/MadQ/Reqq/issues/12">#12</see>). The tiers make
/// one with <see cref="ScriptRun.Exiting"/>.
/// </remarks>
public sealed class ScriptExit : Exception
{
	readonly object run;

	internal ScriptExit(ReqqValue value, object run) : base("exit")
	{
		Value = value;
		this.run = run;
	}

	/// <summary>The value given to <c>exit</c>; null for none.</summary>
	public ReqqValue Value { get; }

	/// <summary>Whether this is the <c>exit</c> of <paramref name="run"/>, which ends it.</summary>
	public bool Ends(object run) => ReferenceEquals(this.run, run);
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
	/// <summary>
	/// The first <see cref="ScriptExit"/> of <paramref name="run"/> among <paramref name="error"/>'s inner exceptions, or
	/// <see cref="ReqqException"/> or <see cref="ReqqCanceledException"/> of <paramref name="run"/> (<see cref="ReqqException.Run"/>), when
	/// <paramref name="error"/> is not one itself; otherwise null.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Only the run's own errors: a host method the script calls may run another script, catch its
	/// error and throw its own exception with that error inside, and the script then sees the host's
	/// exception, as C# would (#7). The same for an <c>exit</c>: one leaves its run only in a lambda a
	/// host kept and called from another run, and it ends its own run, not that one (#12).
	/// </para>
	/// <para>
	/// An error that .NET code wrapped before a statement of the run placed it is placed here, where
	/// the innermost exception around it that has a place was: the statement that called that code.
	/// A lambda's RQ1003 is one: on the IL tier its call is counted before its own filter, and the
	/// interpreter places it at the statement running when the lambda was called, which is that
	/// statement too. Not only the exception directly around it: .NET code may wrap twice
	/// (reflection's <see cref="System.Reflection.TargetInvocationException"/>, then a host's own),
	/// and the one in between went through no statement.
	/// </para>
	/// <para>
	/// Once the run is cancelled, any <see cref="OperationCanceledException"/> in it is its cancellation (<see cref="ScriptRun.StoppedAs"/>,
	/// #33): the answer is then a <see cref="ReqqCanceledException"/> made for it, with it inside.
	/// </para>
	/// </remarks>
	public static Exception? Unwrap(Exception error, object run)
	{
		if (error is ScriptExit or ReqqException)
			return null;
		var script = run as ScriptRun;
		if (script is not null && script.StoppedAs(error))
			return script.Stopped(error, error);
		if (error is ReqqCanceledException)
			return null;
		var placed = error;
		for (var inner = error.InnerException; inner is not null; inner = inner.InnerException)
		{
			if (inner is ScriptExit exit && exit.Ends(run))
				return inner;
			if (inner is ReqqException reqq && ReferenceEquals(reqq.Run, run))
			{
				// A path of "" is one the run had none for: null, as a ReqqException the run placed itself has it.
				if (reqq.Line == 0 && TryGetPlace(placed, out var path, out var line, out var column))
					reqq.Locate(run, path.Length == 0 ? null : path, line, column);
				return inner;
			}
			// What stops this run, or another entry of its REPL session (a lambda an earlier entry made); not a nested run's.
			if (inner is ReqqCanceledException canceled && script is not null && script.StoppedBy(canceled))
			{
				// As a ReqqException: a lambda's call checks before its own filter, so .NET code may wrap it unplaced.
				if (canceled.Line == 0 && TryGetPlace(placed, out var path, out var line, out var column))
					canceled.Locate(path.Length == 0 ? null : path, line, column);
				return inner;
			}

			if (TryGetPlace(inner, out _, out _, out _))
				placed = inner;
			if (script is not null && script.StoppedAs(inner))
				return script.Stopped(inner, placed);
		}

		return null;
	}

	// Where a .NET exception happened, in its Data (language design §7, run-time errors): the
	// exception stays the one .NET threw, and the place goes wherever the exception goes.
	const string PlaceKey = "Reqq.Place";

	/// <summary>
	/// The place of a .NET exception, as its <see cref="Exception.Data"/> holds it. A script sees
	/// <see cref="Exception.Data"/> and can write to it, so a place is a value a script cannot make,
	/// tied to the exception it was made for: a script that writes there can lose a place (and the
	/// exception is then placed where it is raised again), but cannot make one up or move one from
	/// another exception. <see cref="ReqqException"/> keeps its constructor internal for the same reason.
	/// </summary>
	sealed class Place(Exception error, string path, int line, int column)
	{
		// Internal, not public: a serializer that writes Exception.Data with public fields (Newtonsoft does) would
		// otherwise follow Error back to the exception it is writing, and fail on the loop.
		internal readonly Exception Error = error;
		internal readonly string Path = path;
		internal readonly int Line = line;
		internal readonly int Column = column;

		/// <summary>The compilers' form, for a logger that writes out <see cref="Exception.Data"/>.</summary>
		public override string ToString() => $"{Path}({Line},{Column})";
	}

	/// <summary>The place <see cref="Locate"/> recorded in <paramref name="error"/>'s <see cref="Exception.Data"/>; null when it has none, or holds one a script put there.</summary>
	static Place? PlaceOf(Exception error) =>
		error.Data[PlaceKey] is Place place && ReferenceEquals(place.Error, error) ? place : null;

	/// <summary>
	/// Records where <paramref name="error"/> happened, for the tier that ran the code: a
	/// <see cref="ReqqException"/> in its own properties, with the <paramref name="run"/> it was
	/// thrown in (see <see cref="Unwrap"/>), any other exception in its <see cref="Exception.Data"/>;
	/// <c>exit</c> has none. <paramref name="line"/> is 0 when no statement was running: then only
	/// the run is recorded. A place already known is kept, so an error raised again keeps the place
	/// where it first happened. Here rather than on <see cref="ReqqException"/>, which a script sees.
	/// </summary>
	public static void Locate(Exception error, object run, string? path, int line, int column)
	{
		switch (error)
		{
			case ReqqException reqq:
				reqq.Locate(run, path, line, column);
				break;
			case ReqqCanceledException canceled:
				canceled.Locate(path, line, column);
				break;
			case ScriptExit:
				break;
			default:
				// Every exception's Data takes new keys; the check is for a type that overrides Data with a dictionary that would not.
				var data = error.Data;
				if (line == 0 || data.IsReadOnly || data.IsFixedSize || PlaceOf(error) is not null)
					return;
				data[PlaceKey] = new Place(error, path ?? "", line, column);
				break;
		}
	}

	/// <summary>Where <paramref name="error"/> happened in a script, as <see cref="Locate"/> recorded it; false when it has no place.</summary>
	public static bool TryGetPlace(Exception error, out string path, out int line, out int column)
	{
		if (error is ReqqException reqq)
		{
			(path, line, column) = (reqq.SourcePath ?? "", reqq.Line, reqq.Column);
			return line != 0;
		}

		if (error is ReqqCanceledException canceled)
		{
			(path, line, column) = (canceled.SourcePath ?? "", canceled.Line, canceled.Column);
			return line != 0;
		}

		if (PlaceOf(error) is { } place)
		{
			(path, line, column) = (place.Path, place.Line, place.Column);
			return true;
		}

		(path, line, column) = ("", 0, 0);
		return false;
	}

	/// <summary>What the run returns for an unwrapped <paramref name="inner"/>: an <c>exit</c>'s value; an error is thrown again, as it was first thrown.</summary>
	public static ReqqValue Finish(Exception inner)
	{
		if (inner is ScriptExit exit)
			return exit.Value;
		System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
		return default; // never
	}
}
