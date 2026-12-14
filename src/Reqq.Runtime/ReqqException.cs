namespace Reqq.Runtime;

/// <summary>
/// One of Reqq's own run-time errors, with an ID like a diagnostic's (RQ1000 and up) and the place
/// in the script (language design §7, run-time errors). What C# would throw a .NET exception for
/// stays that .NET exception.
/// </summary>
public sealed class ReqqException : Exception
{
	/// <summary>An error with its number (1000 for RQ1000) and its message.</summary>
	public ReqqException(int code, string message)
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
	/// knows the statement and fills it in. A place already known is kept.
	/// </summary>
	public void Locate(string? path, int line, int column)
	{
		if (Line != 0)
			return;
		SourcePath = path;
		Line = line;
		Column = column;
	}

	/// <summary>RQ1000: a <c>select</c> with no matching <c>when</c> and no <c>otherwise</c>.</summary>
	public static ReqqException NoMatchingWhen() =>
		new(1000, "No 'when' matched and the 'select' has no 'otherwise'. Add an empty 'otherwise' if nothing is to be done.");

	/// <summary>RQ1001: a power the numeric type cannot give.</summary>
	public static ReqqException PowerNotDefined(string why) => new(1001, why);

	/// <summary>RQ1002: no operator for the run-time types of <c>dynamic</c> operands.</summary>
	public static ReqqException OperatorNotDefined(string op, string types) =>
		new(1002, $"Operator '{op}' is not defined for {types}.");

	/// <summary>RQ1003: a procedure call deeper than <see cref="MaxCallDepth"/>.</summary>
	public static ReqqException CallTooDeep() =>
		new(1003, $"More than {MaxCallDepth:N0} procedure calls deep: is a recursion missing its end?");

	/// <summary>RQ1004: a member of a null value used: <c>'customer' is null; cannot read .Name</c>.</summary>
	public static ReqqException NullReceiver(string receiver, string action) =>
		new(1004, $"'{receiver}' is null; cannot {action}.");

	/// <summary>RQ1005: a member of a <c>dynamic</c> value that its run-time type does not have, or that a script cannot use: <paramref name="why"/> says which.</summary>
	public static ReqqException NoUsableMember(string why) => new(1005, why);

	/// <summary>RQ1006: a call resolved when it runs, which no overload takes or two take equally well: <paramref name="why"/> says which.</summary>
	public static ReqqException NoSingleOverload(string why) => new(1006, why);

	/// <summary>RQ1007: <c>raise</c> of a null value, which has no exception to throw.</summary>
	public static ReqqException RaisedNull() =>
		new(1007, "'raise' was given null: it needs an exception to throw, such as 'raise InvalidOperationException(\"…\")'.");

	/// <summary>
	/// How many procedure calls a script may nest (language design §7). The same on every tier, so a
	/// deep recursion ends the same way on each: each run has a stack large enough for both to
	/// reach it.
	/// </summary>
	public const int MaxCallDepth = 1000;
}
