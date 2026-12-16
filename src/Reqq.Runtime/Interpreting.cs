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

	/// <summary>What the run's checks read (<see cref="Check"/>): its own, or the one a REPL session's entries share.</summary>
	readonly RunCancellation cancellation;

	/// <summary>A run that only its own token stops.</summary>
	public ScriptRun() : this(new RunCancellation()) { }

	/// <summary>
	/// A run whose checks read <paramref name="cancellation"/>, which other runs may share. A REPL
	/// session's entries share one, so a lambda an earlier entry made, whose own run has ended, is
	/// stopped with the entry that calls it.
	/// </summary>
	public ScriptRun(RunCancellation cancellation) => this.cancellation = cancellation;

	/// <summary>Whether the run's top level has returned, however it ended: a lambda of the run that a host kept cannot <c>exit</c> any more (RQ1008).</summary>
	public bool Ended => ended;

	/// <summary>Whether <paramref name="other"/> is stopped by what stops this run: the same run, or another entry of its REPL session.</summary>
	internal bool SharesCancellation(ScriptRun other) => ReferenceEquals(cancellation, other.cancellation);

	/// <summary>
	/// Lets <paramref name="cancellationToken"/> cancel the run (language design §7, <i>Cancellation</i>):
	/// from its next check on, the run throws <see cref="ReqqCanceledException"/>. Called once, before the
	/// run starts; a token already cancelled cancels it at once. A token that cannot be cancelled costs
	/// nothing.
	/// </summary>
	public void Watch(CancellationToken cancellationToken) => cancellation.Watch(cancellationToken);

	/// <summary>
	/// The check a run makes at every loop pass, <c>jump</c>, call and <c>interpret</c>: throws
	/// <see cref="ReqqCanceledException"/> once its host has cancelled it. Both tiers check through here,
	/// so they stop at the same places.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Check()
	{
		if (cancellation.Cancelled)
			ThrowCanceled();
	}

	/// <summary>
	/// Out of <see cref="Check"/>'s way, so the check stays small enough to inline. Recorded as this run's,
	/// with no place yet, as RQ1003 is at a call: a lambda's call checks before its own filter, so when
	/// .NET code called it and wraps what it throws (<c>List.Sort</c>), the run still unwraps it
	/// (<see cref="ScriptErrors.Unwrap"/>), and the statement that called out places it.
	/// </summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	void ThrowCanceled()
	{
		var error = new ReqqCanceledException(cancellation.Token);
		error.Locate(this, null, 0, 0);
		throw error;
	}

	/// <summary>
	/// Marks the run as ended, once its top level has returned, and stops watching its token: a lambda
	/// of the run that a host kept and calls later is no longer cancelled by it.
	/// </summary>
	public void End()
	{
		ended = true;
		cancellation.Stop();
	}
}

/// <summary>
/// Whether a host has cancelled what is running (language design §7, <i>Cancellation</i>): the flag a
/// run's checks read (<see cref="ScriptRun.Check"/>), set by the token it watches. An object apart from
/// the run so that runs can share it: a REPL session gives each entry's run the same one, so a lambda an
/// earlier entry made, whose run has ended, is stopped by the token of the entry that calls it.
/// </summary>
/// <remarks>
/// It watches one token at a time, so the runs that share it run one after another, as a session's
/// entries do.
/// </remarks>
public sealed class RunCancellation
{
	/// <summary>
	/// Set by the token's callback, and read by every check: a field of its own, so a check is one read
	/// and a branch, not a call into the token's source.
	/// </summary>
	volatile bool cancelled;
	CancellationToken token;
	CancellationTokenRegistration registration;

	/// <summary>Whether the token it watches has been cancelled.</summary>
	public bool Cancelled => cancelled;

	/// <summary>The token it watches: the one <see cref="ReqqCanceledException"/> carries.</summary>
	public CancellationToken Token => token;

	/// <summary>Watches <paramref name="cancellationToken"/> until <see cref="Stop"/>; a token already cancelled sets the flag at once.</summary>
	public void Watch(CancellationToken cancellationToken)
	{
		if (!cancellationToken.CanBeCanceled)
			return;
		token = cancellationToken;
		// Unsafe: the callback only sets a flag, so it needs none of the registering thread's context.
		registration = cancellationToken.UnsafeRegister(static state => ((RunCancellation)state!).cancelled = true, this);
	}

	/// <summary>Stops watching the token, and clears the flag: what runs next is not cancelled until another token is watched.</summary>
	public void Stop()
	{
		// Dispose waits for a callback that is running, so none sets the flag after it is cleared.
		registration.Dispose();
		registration = default;
		token = default;
		cancelled = false;
	}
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
