using System.Globalization;

namespace Reqq.Runtime;

/// <summary>
/// One run of a script, as its errors and its <c>exit</c> record it (<see cref="ScriptErrors.Locate"/>,
/// <see cref="ScriptExit"/>), and whether it has ended. Code that the script runs with <c>interpret</c>
/// shares its run: an <c>exit</c> there ends the script, and a <c>catch</c> of the script sees the
/// code's errors as its own (language design §9).
/// </summary>
/// <remarks>
/// An object of its own, not the tier's state for the run, so an error a host keeps does not keep the
/// run's values alive.
/// </remarks>
public sealed class ScriptRun
{
	volatile bool ended;

	/// <summary>Whether the run's top level has returned, however it ended: a lambda of the run that a host kept cannot <c>exit</c> any more (RQ1008).</summary>
	public bool Ended => ended;

	/// <summary>Marks the run as ended, once its top level has returned.</summary>
	public void End() => ended = true;
}

/// <summary>
/// Runs the code of an <c>interpret</c> (language design §9): compiles <paramref name="code"/>, with
/// blank concatenation on or off as <paramref name="abutment"/> says unless the code sets its own, and
/// runs it in the run of <paramref name="context"/>. The host gives one to each tier, which calls it at
/// every <c>interpret</c>; it runs the code on the interpreter, whatever tier runs the script.
/// </summary>
/// <remarks>
/// Code with compile-time errors throws RQ1009 (<see cref="ReqqErrors.InterpretedCodeErrors"/>). An
/// <c>exit</c> in the code throws the run's <see cref="ScriptExit"/>, and a run-time error is thrown
/// as itself, recorded as the run's but with no place: the <c>interpret</c> gives it its place.
/// </remarks>
public delegate void InterpretCode(string code, bool abutment, InterpretContext context);

/// <summary>What the code of an <c>interpret</c> gets from the run that interprets it (language design §9).</summary>
/// <param name="output">Where its <c>say</c> writes.</param>
/// <param name="culture">The culture it formats in.</param>
/// <param name="arguments">The script's arguments, for its <c>parse arg</c>.</param>
/// <param name="run">The run, which it shares.</param>
/// <param name="depth">
/// How many calls are running, the <c>interpret</c> counted as one: the code's calls count on from
/// there, so code that interprets itself without end is RQ1003, as a procedure that calls itself is.
/// </param>
/// <param name="interpret">What runs an <c>interpret</c> in the code.</param>
public sealed class InterpretContext(TextWriter output, CultureInfo culture, string[] arguments, ScriptRun run, int depth, InterpretCode interpret)
{
	/// <summary>Where the code's <c>say</c> writes.</summary>
	public TextWriter Output { get; } = output;

	/// <summary>The culture the code formats in.</summary>
	public CultureInfo Culture { get; } = culture;

	/// <summary>The script's arguments, for the code's <c>parse arg</c>.</summary>
	public string[] Arguments { get; } = arguments;

	/// <summary>The run the code shares with the script.</summary>
	public ScriptRun Run { get; } = run;

	/// <summary>How many calls are running when the code starts, the <c>interpret</c> counted as one.</summary>
	public int Depth { get; } = depth;

	/// <summary>What runs an <c>interpret</c> in the code.</summary>
	public InterpretCode Interpret { get; } = interpret;
}
