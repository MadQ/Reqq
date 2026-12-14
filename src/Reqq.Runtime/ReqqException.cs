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
	/// Records where it happened. The run time throws without knowing; the tier that ran the code
	/// knows the statement and fills it in, through <see cref="ScriptErrors.Locate"/>. A place
	/// already known is kept.
	/// </summary>
	internal void Locate(string? path, int line, int column)
	{
		if (Line != 0)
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
