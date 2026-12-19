namespace Reqq.Runtime;

/// <summary>
/// One of Reqq's own run-time errors, with an ID like a diagnostic's (RQ1000 and up) and the place
/// in the script (language design §7, run-time errors). What C# would throw a .NET exception for
/// stays that .NET exception.
/// </summary>
public sealed class ReqqException : Exception
{
	/// <summary>An error with its number (1000 for RQ1000) and its message.</summary>
	/// <remarks>
	/// Internal, as <see cref="Locate"/> is: a script sees this type (it is in the safe core, so a
	/// <c>catch</c> can name it), and a public constructor and place would let it raise an error that
	/// looks like one of Reqq's own, at a place it made up.
	/// </remarks>
	internal ReqqException(int code, string message)
		: base(message) => Code = code;

	/// <summary>Its number: 1000 for RQ1000.</summary>
	public int Code { get; }

	/// <summary>Its ID: <c>RQ1000</c>.</summary>
	public string Id => $"RQ{Code:D4}";

	/// <summary>The script it happened in, when it has a path.</summary>
	public string? SourcePath { get; private set; }

	/// <summary>The line it happened on, from 1; 0 while not known.</summary>
	public int Line { get; private set; }

	/// <summary>The column it happened at, from 1; 0 while not known.</summary>
	public int Column { get; private set; }

	/// <summary>
	/// The .NET types the failed code needs that its host did not grant, in source order, each once:
	/// for RQ1009, the code an <c>interpret</c> gave, whose missing grants are found only when it runs
	/// (language design §9). A generic type is its definition, as a host grants it. Empty for every
	/// other error.
	/// </summary>
	public IReadOnlyList<Type> MissingGrants { get; internal init; } = [];

	/// <summary>
	/// The namespaces the failed code's <c>use</c> asks for that its host did not grant as namespaces, in source order, each
	/// once: for RQ1009, as <see cref="MissingGrants"/>. Empty for every other error.
	/// </summary>
	public IReadOnlyList<string> MissingNamespaces { get; internal init; } = [];

	/// <summary>What went wrong, without the ID and the place that <see cref="Message"/> adds: for a host that shows them its own way.</summary>
	public string Description => base.Message;

	/// <summary>The message with the ID and, once known, the place: <c>RQ1000 (3,1): …</c>.</summary>
	public override string Message
	{
		get
		{
			var path = string.IsNullOrEmpty(SourcePath) ? "" : SourcePath;
			var place = Line == 0 ? "" : $"{path}({Line},{Column})";
			return place.Length == 0 ? $"{Id}: {base.Message}" : $"{Id} {place}: {base.Message}";
		}
	}

	/// <summary>
	/// The last run it went through as itself: a run's filters see it only while it unwinds through
	/// that run's own code, unwrapped. Only that run unwraps it from an exception .NET code wrapped it
	/// in (<see cref="ScriptErrors.Unwrap"/>). Another script's error that a host method caught and
	/// wrapped never reaches this run's filters as itself, so it stays the host's business; one the
	/// host let through, as it is, is this run's as much as any error a .NET method throws.
	/// Internal, as the place is.
	/// </summary>
	internal object? Run { get; private set; }

	/// <summary>
	/// Records the run it is going through and where it happened. The run time throws without
	/// knowing; the tier that ran the code knows the run and the statement and fills them in, through
	/// <see cref="ScriptErrors.Locate"/>; <paramref name="line"/> is 0 when no statement was running.
	/// The run is the latest; a place already known is kept.
	/// </summary>
	internal void Locate(object run, string? path, int line, int column)
	{
		Run = run;
		if (Line != 0 || line == 0)
			return;
		SourcePath = path;
		Line = line;
		Column = column;
	}

	/// <summary>
	/// How many procedure calls a script may nest (language design §7). The same on every tier, so a
	/// deep recursion ends the same way on each: each run has a stack large enough for both to
	/// reach it.
	/// </summary>
	public const int MaxCallDepth = 1000;
}
