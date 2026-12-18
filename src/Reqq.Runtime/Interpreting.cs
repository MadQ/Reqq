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

	/// <summary>
	/// What the run's checks read (<see cref="Check"/>): <see cref="RunCancellation.None"/> until a token
	/// that can be cancelled is watched, so a run without one allocates nothing for it, then its own; or
	/// the one a REPL session's entries share.
	/// </summary>
	RunCancellation cancellation;

	/// <summary>A run that only its own token stops, once it watches one (<see cref="Watch"/>).</summary>
	public ScriptRun() => cancellation = RunCancellation.None;

	/// <summary>
	/// A run whose checks read <paramref name="cancellation"/>, which other runs may share. A REPL
	/// session's entries share one, so a lambda an earlier entry made, whose own run has ended, is
	/// stopped with the entry that calls it.
	/// </summary>
	public ScriptRun(RunCancellation cancellation) => this.cancellation = cancellation;

	/// <summary>
	/// Waits until <paramref name="done"/> is set, the wait of an <c>await</c> (.NET interop §2, <i>Awaiting</i>):
	/// a run its host cancels meanwhile, or had cancelled already, stops here (<see cref="RunCancellation.Wait"/>).
	/// </summary>
	public void Wait(ManualResetEventSlim done) => cancellation.Wait(done);

	/// <summary>Whether the run's top level has returned, however it ended: a lambda of the run that a host kept cannot <c>exit</c> any more (RQ1008).</summary>
	public bool Ended => ended;

	/// <summary>
	/// What the run's checks read. A tier keeps it in a field of its own once the run has started
	/// (after <see cref="Watch"/>), so that a check is one load from it and a branch.
	/// </summary>
	public RunCancellation Cancellation => cancellation;

	/// <summary>
	/// What the run's <c>trace</c> writes with (language design §7, <i>Tracing</i>): the host's, set before the run
	/// starts, or one the tier makes for a program that can trace or for the code of an <c>interpret</c>, so the code of
	/// the run's <c>interpret</c>s traces with the same setting as the run. <see langword="null"/> until either.
	/// </summary>
	public ScriptTracer? Tracer { get; set; }

	/// <summary>
	/// What the run's <c>parse pull</c> reads a line from (language design §7, <i>Parsing text</i>): the host's, set before
	/// the run starts, which the code of its <c>interpret</c>s reads too. <see langword="null"/> when the host gives none.
	/// </summary>
	public TextReader? Input { get; set; }

	/// <summary>
	/// <c>parse pull</c>'s line: the next of <see cref="Input"/>, its line break dropped, or null at its end, which sets
	/// every target to null. RQ1014 when the host gives no input. A read blocks until a line comes, and is not cancelled:
	/// a run cancelled meanwhile stops once it returns, before it acts on the line.
	/// </summary>
	public string? Pull()
	{
		var line = (Input ?? throw ReqqErrors.NoInput()).ReadLine();
		// A Ctrl+C at a Windows console ends the read with null, which would read as the end of the input: the run stops
		// here instead, as it would at its next check, rather than carry on as if the input had ended.
		Check();
		return line;
	}

	/// <summary>
	/// Lets <paramref name="cancellationToken"/> cancel the run (language design §7, <i>Cancellation</i>):
	/// from its next check on, the run throws <see cref="ReqqCanceledException"/>. Called once, before the
	/// run starts; a token already cancelled cancels it at once. A token that cannot be cancelled costs
	/// nothing.
	/// </summary>
	public void Watch(CancellationToken cancellationToken)
	{
		if (cancellation == RunCancellation.None)
		{
			if (!cancellationToken.CanBeCanceled)
				return;
			cancellation = new RunCancellation();
		}

		cancellation.Watch(cancellationToken);
	}

	/// <summary>
	/// The check a run makes at every loop pass, <c>jump</c>, call, <c>interpret</c> and <c>exit</c>:
	/// throws <see cref="ReqqCanceledException"/> once its host has cancelled it. Both tiers check the
	/// same flag, so they stop at the same places.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Check()
	{
		if (cancellation.Cancelled)
			ThrowCanceled();
	}

	/// <summary>
	/// Throws <see cref="ReqqCanceledException"/> for this run, once a check found it cancelled: out of the
	/// check's way, so the check stays small enough to inline. It carries the run's
	/// <see cref="RunCancellation"/>, which tells it from another run's (<see cref="StoppedBy"/>), and no
	/// place yet: a lambda's call checks before its own filter, so the statement that called out places it.
	/// </summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	[System.Diagnostics.CodeAnalysis.DoesNotReturn]
	public void ThrowCanceled() => throw new ReqqCanceledException(cancellation);

	/// <summary>
	/// Whether <paramref name="error"/> is what stops this run: a cancellation of the run itself, or of a run
	/// that shares its <see cref="RunCancellation"/> (another entry of its REPL session). Only that one
	/// passes every <c>catch</c> (<see cref="Raising.Caught"/>); a nested run's, which a host method let
	/// out, is an exception like any other.
	/// </summary>
	public bool StoppedBy(ReqqCanceledException error) => ReferenceEquals(error.Cancellation, cancellation);

	/// <summary>
	/// Marks the run as ended, once its top level has returned, and stops watching its token: a lambda
	/// of the run that a host kept and calls later is no longer cancelled by it.
	/// </summary>
	public void End()
	{
		ended = true;
		if (cancellation != RunCancellation.None)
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
	/// What every run that has not watched a token reads: never cancelled, never watched, so such a run
	/// allocates nothing for its checks (<see cref="ScriptRun.Watch"/> gives a run its own first).
	/// </summary>
	public static readonly RunCancellation None = new();

	/// <summary>
	/// Set by the token's callback, and read by every check: a field of its own, so a check is one read
	/// and a branch, not a call into the token's source.
	/// </summary>
	volatile bool cancelled;

	/// <summary>
	/// The token that set <see cref="cancelled"/>, written by its callback before the flag, so a check that
	/// sees the flag sees it. Never cleared: an exception made as the run ends, by a lambda of the run on
	/// another thread, still carries the host's token.
	/// </summary>
	CancellationToken canceledBy;

	CancellationTokenRegistration registration;

	/// <summary>The token it watches, until <see cref="Stop"/>: what ends the wait of an <c>await</c> (<see cref="Wait"/>).</summary>
	CancellationToken watched;

	/// <summary>Whether the token it watches has been cancelled.</summary>
	public bool Cancelled => cancelled;

	/// <summary>The token that cancelled it: the one <see cref="ReqqCanceledException"/> carries.</summary>
	public CancellationToken Token => canceledBy;

	/// <summary>Watches <paramref name="cancellationToken"/> until <see cref="Stop"/>; a token already cancelled sets the flag at once.</summary>
	public void Watch(CancellationToken cancellationToken)
	{
		if (!cancellationToken.CanBeCanceled)
			return;
		watched = cancellationToken;
		// Unsafe: the callback only sets two fields, so it needs none of the registering thread's context.
		registration = cancellationToken.UnsafeRegister(static (state, token) =>
		{
			var self = (RunCancellation)state!;
			self.canceledBy = token;
			self.cancelled = true;
		}, this);
	}

	/// <summary>Stops watching the token, and clears the flag: what runs next is not cancelled until another token is watched.</summary>
	public void Stop()
	{
		// Dispose waits for a callback that is running, so none sets the flag after it is cleared.
		registration.Dispose();
		registration = default;
		watched = default;
		cancelled = false;
	}

	/// <summary>
	/// Waits until <paramref name="done"/> is set, or until the token it watches is cancelled, which ends the wait with
	/// <see cref="ReqqCanceledException"/> (.NET interop §2, <i>Awaiting</i>): a run waiting for a task that never ends can
	/// still be stopped. The task goes on; only the wait ends, as <see cref="Task.WaitAsync(CancellationToken)"/> ends it.
	/// </summary>
	/// <remarks>
	/// The exception has no place yet, as <see cref="ScriptRun.ThrowCanceled"/>'s has none: the statement that awaits places
	/// it. A wait that starts after the run has ended (a lambda a host kept) watches nothing, as the run's checks do then.
	/// </remarks>
	public void Wait(ManualResetEventSlim done)
	{
		var token = watched;
		if (!token.CanBeCanceled)
		{
			done.Wait();
			return;
		}

		try
		{
			done.Wait(token);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			// The token's own callback may still be running on the thread that cancelled it, so what the exception carries
			// is set here too: the same token, so the two writes agree. The flag is the callback's to set, which it does
			// only while the run watches the token.
			canceledBy = token;
			throw new ReqqCanceledException(this);
		}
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
/// blank concatenation on or off as <paramref name="abutment"/> says and arithmetic checked or not as
/// <paramref name="isChecked"/> says, unless the code sets its own, and runs it in the run of
/// <paramref name="context"/>, whose culture is the code's unless it has a <c>#culture</c>. The host gives one to each tier, which calls it at
/// every <c>interpret</c>; it runs the code on the interpreter, whatever tier runs the script.
/// </summary>
/// <param name="code">The code.</param>
/// <param name="abutment">Whether blank concatenation is on where the <c>interpret</c> is.</param>
/// <param name="isChecked">Whether arithmetic is checked where the <c>interpret</c> is (<c>#checked</c>).</param>
/// <param name="list">
/// Which of the program's <c>interpret</c>s this is, by its index in the program's list of them, which
/// says the names and types of the variables its <c>expose</c> or <c>using</c> list gives the code, and
/// which the code may assign, and the file its <c>requires</c> count from.
/// </param>
/// <param name="variables">The cells of the listed variables, in the list's order, which the code shares.</param>
/// <param name="context">The run.</param>
/// <remarks>
/// Code with compile-time errors throws RQ1009 (<see cref="ReqqErrors.InterpretedCodeErrors"/>). An
/// <c>exit</c> in the code throws the run's <see cref="ScriptExit"/>, and a run-time error is thrown
/// as itself, recorded as the run's but with no place: the <c>interpret</c> gives it its place.
/// </remarks>
public delegate void InterpretCode(string code, bool abutment, bool isChecked, int list, VariableCell[] variables, InterpretContext context);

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
