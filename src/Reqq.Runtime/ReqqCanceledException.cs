namespace Reqq.Runtime;

/// <summary>
/// RQ1010: a run its host cancelled with a <see cref="CancellationToken"/> (language design §7,
/// <i>Cancellation</i>), with the place the run had got to when it stopped.
/// </summary>
/// <remarks>
/// <para>
/// An <see cref="OperationCanceledException"/> with the host's token, as .NET code expects of a cancelled
/// call: <c>catch (OperationCanceledException) when (token.IsCancellationRequested)</c> takes it.
/// Not a <see cref="ReqqException"/>, which a script's <c>catch</c> can catch: no <c>catch</c> catches
/// this one, of any type (<see cref="Raising.Caught"/>), so a script cannot keep its host from
/// stopping it. It unwinds as <c>exit</c> does, through every <c>finally</c>.
/// </para>
/// <para>
/// Its place is recorded as a <see cref="ReqqException"/>'s is, through <see cref="ScriptErrors.Locate"/>,
/// and only the run knows it: the constructor and the place are internal, so a script that names this
/// type cannot make one that looks like its host's.
/// </para>
/// </remarks>
public sealed class ReqqCanceledException : OperationCanceledException
{
	internal ReqqCanceledException(CancellationToken token)
		: base("The run was cancelled by its host.", token)
	{
	}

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

	/// <summary>The last run it went through as itself, as <see cref="ReqqException"/> records it, for <see cref="ScriptErrors.Unwrap"/>.</summary>
	internal object? Run { get; private set; }

	/// <summary>Records the run it is going through and where it stopped, as <see cref="ReqqException"/> does; a place already known is kept.</summary>
	internal void Locate(object run, string? path, int line, int column)
	{
		Run = run;
		if (Line != 0 || line == 0)
			return;
		SourcePath = path;
		Line = line;
		Column = column;
	}
}
