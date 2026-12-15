using System.Globalization;
using System.Runtime.CompilerServices;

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
/// Where a variable lives when more than one piece of code shares it: a lambda that captures it, or the
/// code of an <c>interpret</c> that lists it (language design §9, .NET interop §2). Each tier has its
/// own kind, which holds the value as that tier does; <see cref="Load"/> and <see cref="Store"/> move it
/// in the interpreter's form, which is how interpreted code reaches a variable of either tier.
/// </summary>
public abstract class VariableCell
{
	/// <summary>The value, as the interpreter holds it (<see cref="ReqqValue"/>).</summary>
	public abstract ReqqValue Load();

	/// <summary>Sets the value from the interpreter's form, which is of the variable's type: the binder converted it.</summary>
	public abstract void Store(ReqqValue value);
}

/// <summary>
/// The IL tier's cell: the value as a <typeparamref name="T"/>, in a field compiled code reads and
/// writes directly, as C# reads a <c>StrongBox</c>. A <c>dynamic</c> variable's is a
/// <c>VariableCell&lt;ReqqValue&gt;</c>, as compiled code holds <c>dynamic</c> values as the
/// interpreter does.
/// </summary>
public sealed class VariableCell<T> : VariableCell
{
	/// <summary>The value.</summary>
	public T Value = default!;

	/// <summary>A cell that holds the type's default.</summary>
	public VariableCell() { }

	/// <summary>A cell that holds <paramref name="value"/>: a captured parameter's argument.</summary>
	public VariableCell(T value) => Value = value;

	/// <inheritdoc/>
	/// <remarks>
	/// A value of a reference type is held as the reference itself (<see cref="ReqqValue.FromReference"/>),
	/// as the interpreter holds it, so an <c>object</c> keeps its box. The type tests are constants to
	/// the JIT, which keeps one branch for each <typeparamref name="T"/>.
	/// </remarks>
	public override ReqqValue Load()
	{
		if (typeof(T) == typeof(ReqqValue))
			return Unsafe.As<T, ReqqValue>(ref Value);
		return typeof(T).IsValueType ? ReqqValue.Of(Value) : ReqqValue.FromReference(Value);
	}

	/// <inheritdoc/>
	public override void Store(ReqqValue value)
	{
		if (typeof(T) == typeof(ReqqValue))
			Value = Unsafe.As<ReqqValue, T>(ref value);
		else
			Value = ReqqValue.To<T>(value);
	}
}

/// <summary>
/// Runs the code of an <c>interpret</c> (language design §9): compiles <paramref name="code"/>, with
/// blank concatenation on or off as <paramref name="abutment"/> says unless the code sets its own, and
/// runs it in the run of <paramref name="context"/>. The host gives one to each tier, which calls it at
/// every <c>interpret</c>; it runs the code on the interpreter, whatever tier runs the script.
/// </summary>
/// <param name="code">The code.</param>
/// <param name="abutment">Whether blank concatenation is on where the <c>interpret</c> is.</param>
/// <param name="list">
/// Which of the program's <c>interpret</c>s with an <c>expose</c> or <c>using</c> list this is, by its
/// index in the program's lists, which say the variables' names and types and which the code may
/// assign; -1 for one without.
/// </param>
/// <param name="variables">The cells of the listed variables, in the list's order, which the code shares.</param>
/// <param name="context">The run.</param>
/// <remarks>
/// Code with compile-time errors throws RQ1009 (<see cref="ReqqErrors.InterpretedCodeErrors"/>). An
/// <c>exit</c> in the code throws the run's <see cref="ScriptExit"/>, and a run-time error is thrown
/// as itself, recorded as the run's but with no place: the <c>interpret</c> gives it its place.
/// </remarks>
public delegate void InterpretCode(string code, bool abutment, int list, VariableCell[] variables, InterpretContext context);

/// <summary>What the code of an <c>interpret</c> gets from the run that interprets it (language design §9).</summary>
/// <param name="output">Where its <c>say</c> writes.</param>
/// <param name="culture">The culture it formats in.</param>
/// <param name="arguments">The script's arguments, for its <c>parse arg</c>.</param>
/// <param name="run">The run, which it shares.</param>
/// <param name="depth">
/// How many calls are running, the <c>interpret</c> counted as one: the code's calls count on from
/// there, so code that interprets itself without end is RQ1003, as a procedure that calls itself is.
/// </param>
public sealed class InterpretContext(TextWriter output, CultureInfo culture, string[] arguments, ScriptRun run, int depth)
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
}
