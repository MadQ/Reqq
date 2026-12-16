using Reqq.Runtime;

namespace Reqq.Hosting;

/// <summary>
/// Where in a script a run-time error happened (language design §7, run-time errors): for a
/// <see cref="ReqqException"/> and for a .NET exception alike, so a host shows both the same way.
/// </summary>
/// <remarks>
/// An error keeps the first place it was given. A script that catches an error and raises it again
/// elsewhere raises it with the place where it first happened, and an exception object a host
/// throws into two runs keeps the place the first run gave it.
/// </remarks>
public sealed class ScriptPlace
{
	ScriptPlace(string path, int line, int column)
	{
		Path = path;
		Line = line;
		Column = column;
	}

	/// <summary>
	/// The path the script was run with; empty when it had none. In a REPL entry (<see cref="ReqqSession"/>),
	/// <c>&lt;procedure q&gt;</c> for a place in a procedure an earlier entry defined, with its line counted in it.
	/// </summary>
	public string Path { get; }

	/// <summary>The line of the statement that was running, from 1.</summary>
	public int Line { get; }

	/// <summary>The column the statement starts at, from 1, in UTF-16 characters, as editors count.</summary>
	public int Column { get; }

	/// <summary>
	/// Where <paramref name="error"/> happened in a script: the statement that raised it or, for an
	/// exception thrown in .NET code, the statement that called that code. Null when it did not
	/// come out of a script.
	/// </summary>
	public static ScriptPlace? Of(Exception error)
	{
		ArgumentNullException.ThrowIfNull(error);
		return ScriptErrors.TryGetPlace(error, out var path, out var line, out var column) ? new(path, line, column) : null;
	}

	/// <summary>The form compilers use, which editors and build logs link to the place: <c>hello.reqq(3,5)</c>.</summary>
	public override string ToString() => $"{Path}({Line},{Column})";
}
