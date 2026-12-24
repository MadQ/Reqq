namespace Reqq.Runtime;

/// <summary>
/// The end of a run its host cancelled with a <see cref="CancellationToken"/>, RQ1010 (language design §7,
/// <i>Cancellation</i>), with the place the run had got to when it stopped.
/// </summary>
/// <remarks>
/// <para>
/// An <see cref="OperationCanceledException"/> with the host's token, as .NET code expects of a cancelled
/// call: <c>catch (OperationCanceledException) when (token.IsCancellationRequested)</c> takes it.
/// Not a <see cref="ReqqException"/>, which a script's <c>catch</c> can catch: no <c>catch</c> of the run
/// it stops catches this one, of any type, so a script cannot keep its
/// host from stopping it. It unwinds as <c>exit</c> does, through every <c>finally</c>. A nested run's,
/// which a host method let out into the script that called it, is an exception that script may catch.
/// </para>
/// </remarks>
public sealed class ReqqCanceledException : OperationCanceledException
{
	/// <summary>A run its host cancelled. <see cref="Raising.Caught"/> keeps every <c>catch</c> of the run from it.</summary>
	/// <remarks>
	/// The place is recorded as a <see cref="ReqqException"/>'s is, through <see cref="ScriptErrors.Locate"/>,
	/// and only the run knows it: the constructor and the place are internal, so a script that names this
	/// type cannot make one that looks like its host's.
	/// </remarks>
	internal ReqqCanceledException(RunCancellation cancellation)
		: base("The run was cancelled by its host.", cancellation.Token) => Cancellation = cancellation;

	/// <summary>
	/// A lambda kept past its run, stopped by <paramref name="token"/>, the token of its host's scope for the call
	/// (<see cref="KeptCalls"/>): <paramref name="cancellation"/> is its run's, so no <c>catch</c> of the lambda catches it.
	/// </summary>
	internal ReqqCanceledException(RunCancellation cancellation, CancellationToken token)
		: base("The call was cancelled by its host.", token) => Cancellation = cancellation;

	/// <summary>
	/// As the two above, for a run or a kept lambda that <paramref name="error"/> ended: what .NET code threw because of the
	/// cancellation, before a check of the run's own (<see cref="ScriptRun.StoppedAs"/>).
	/// </summary>
	internal ReqqCanceledException(RunCancellation cancellation, CancellationToken token, Exception error)
		: base("The run was cancelled by its host.", error, token) => Cancellation = cancellation;

	/// <summary>Its number: 1010.</summary>
	public int Code => 1010;

	/// <summary>Its ID: <c>RQ1010</c>.</summary>
	public string Id => "RQ1010";

	/// <summary>The script it stopped in, when it has a path.</summary>
	public string? SourcePath { get; private set; }

	/// <summary>The line it stopped on, from 1; 0 while not known.</summary>
	public int Line { get; private set; }

	/// <summary>The column it stopped at, from 1; 0 while not known.</summary>
	public int Column { get; private set; }

	/// <summary>What happened, without the ID and the place that <see cref="Message"/> adds.</summary>
	public string Description => base.Message;

	/// <summary>The message with the ID and, once known, the place: <c>RQ1010 (3,1): …</c>.</summary>
	public override string Message
	{
		get
		{
			var place = Line == 0 ? "" : $"{SourcePath}({Line},{Column})";
			return place.Length == 0 ? $"{Id}: {Description}" : $"{Id} {place}: {Description}";
		}
	}

	/// <summary>
	/// What cancelled it: tells the runs it stops from the others (<see cref="ScriptRun.StoppedBy"/>). Not the
	/// last run it went through, as <see cref="ReqqException.Run"/> is: a nested run's cancellation that a
	/// host method let out goes through the outer run too, and is that run's to catch.
	/// </summary>
	internal RunCancellation Cancellation { get; }

	/// <summary>Records where it stopped, as <see cref="ReqqException"/> does; a place already known is kept.</summary>
	internal void Locate(string? path, int line, int column)
	{
		if (Line != 0 || line == 0)
			return;
		SourcePath = path;
		Line = line;
		Column = column;
	}
}
