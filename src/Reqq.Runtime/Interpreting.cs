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
	public ScriptRun(RunCancellation cancellation)
	{
		this.cancellation = cancellation;
		// The entries' async calls too: one an earlier entry's lambda starts is the calling entry's to wait for and report.
		if (cancellation != RunCancellation.None)
			calls = cancellation.Calls ??= new();
	}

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
	/// Where the bodies of the run's <c>async</c> calls run (.NET interop §3, 5b): the host's script threads, set before the run
	/// starts. <see langword="null"/> runs each body to its end on its caller's thread, and an <c>await</c> of a task that is not done is RQ1017
	/// (<see cref="Awaiting.Wait{TAwaiter}"/>, <see cref="AsyncCalls"/>), as nothing else runs to complete it.
	/// </summary>
	public ScriptThreadSource? Threads { get; set; }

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
		// Called on the thread its main body runs on, as it starts: one that may pause (MainBodyHere), until End.
		if (!counted)
		{
			counted = true;
			mainBodies++;
		}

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
		if (counted)
		{
			counted = false;
			mainBodies--;
		}

		if (cancellation != RunCancellation.None)
			cancellation.Stop();
	}

	/// <summary>How many runs' main bodies run on this thread now (<see cref="Watch"/> to <see cref="End"/>): a host method may run another.</summary>
	[ThreadStatic]
	static int mainBodies;

	/// <summary>Whether this run is counted in <see cref="mainBodies"/>, so <see cref="End"/> takes it off once, as <see cref="Watch"/> adds it once.</summary>
	bool counted;

	/// <summary>
	/// Whether a run's main body runs on this thread: the threads that pause (language design §7, <i>Tracing</i>). An
	/// <c>async</c> call's body, or a lambda .NET runs on a thread of its own, traces without pausing (a body a run without
	/// <see cref="Threads"/> runs inline is on the main body's thread, and pauses there); a lambda an earlier REPL
	/// entry made pauses in the entry that calls it, on whichever thread that entry runs. Per thread, not per run, so a
	/// tracer can ask without a run (<see cref="ScriptTracer.Clause"/>). The code of an <c>interpret</c> that a host runs
	/// alone, outside any run's main body, does not pause.
	/// </summary>
	public static bool MainBodyHere => mainBodies > 0;

	/// <summary>The run's <c>async</c> calls (<see cref="AsyncCalls"/>): null until its first; a REPL session's, which its entries share, from the start.</summary>
	PendingCalls? calls;

	/// <summary>Counts <paramref name="call"/> as unfinished: RQ1016 past the host's limit (<see cref="ScriptThreadSource.CallLimit"/>).</summary>
	internal void Register(AsyncCalls.AsyncCall call) => LazyInitializer.EnsureInitialized(ref calls).Add(call, Threads?.CallLimit ?? AsyncCalls.Limit);

	/// <summary>Counts <paramref name="call"/> as finished, however it ended; gives how many are still unfinished.</summary>
	internal int Finished(AsyncCalls.AsyncCall call) => calls!.Finished(call);

	/// <summary>Records that <paramref name="call"/> ended with an error or an <c>exit</c>, before its task says so.</summary>
	internal void Failed(AsyncCalls.AsyncCall call) => calls!.Failed(call);

	/// <summary>
	/// Records that a script <c>await</c> of <paramref name="awaited"/> finished: when it is the task of one of the run's
	/// calls, that call's error or <c>exit</c> was the awaiting code's, not the run's (<see cref="FinishCalls"/>).
	/// </summary>
	public void Observe(object? awaited)
	{
		if (calls is { } set && awaited is Task task)
			set.Observe(task);
	}

	/// <summary>
	/// Waits for the run's <c>async</c> calls to finish, once its main body has ended without an <c>exit</c> or an error of its
	/// own (.NET interop §3, slice 5b), then throws the error or <c>exit</c> of the first that failed and that no script
	/// <c>await</c> saw, which ends the run as its own would. A cancellation stops the wait (RQ1010), placed at
	/// <paramref name="path"/>, <paramref name="line"/> and <paramref name="column"/>: the main body's last statement, which both
	/// tiers name alike (<c>BoundProgram.MainEnd</c>), as the interpreter's last statement run and the IL tier's could differ.
	/// </summary>
	public void FinishCalls(string? path, int line, int column)
	{
		if (calls is not { } set)
			return;
		try
		{
			set.WaitIdle(this);
		}
		catch (ReqqCanceledException error)
		{
			ScriptErrors.Locate(error, this, path, line, column);
			throw;
		}

		var failure = set.TakeFailures();
		// A body that saw the run's cancellation first ends the wait with it, placed in the body: the run's own all the same,
		// so it ends the run from the same place as when the wait sees it, whichever thread was quicker.
		if (failure?.SourceException is ReqqCanceledException own && StoppedBy(own))
		{
			var stopped = new ReqqCanceledException(cancellation);
			ScriptErrors.Locate(stopped, this, path, line, column);
			throw stopped;
		}

		failure?.Throw();
	}

	/// <summary>
	/// Waits for the run's <c>async</c> calls to finish, after its main body ended with an <c>exit</c> or an error, which
	/// wins: their own endings are dropped. A cancellation stops the calls too, each at its next check, and the run waits for
	/// that, as it waits for its main body to reach one.
	/// </summary>
	/// <remarks>
	/// The wait goes on without the token once it is cancelled: the run's end (<see cref="End"/>) clears the flag the checks
	/// read, so a call still in a .NET method then, in a loop, would never see the cancellation and would run for ever.
	/// </remarks>
	public void WaitForCalls()
	{
		if (calls is not { } set)
			return;
		try
		{
			set.WaitIdle(this);
		}
		catch (ReqqCanceledException)
		{
			set.WaitIdle(null);
		}

		set.TakeFailures();
	}

	/// <summary>The run's unfinished calls, and the failures no <c>await</c> saw yet, in the order they failed.</summary>
	internal sealed class PendingCalls
	{
		readonly Lock gate = new();
		// Set while no call is unfinished. Not disposed, as Awaiting's event is not.
		readonly ManualResetEventSlim idle = new(initialState: true);
		readonly List<AsyncCalls.AsyncCall> failures = [];
		int unfinished;

		public void Add(AsyncCalls.AsyncCall call, int limit)
		{
			lock (gate)
			{
				if (unfinished >= limit)
					throw ReqqErrors.TooManySuspendedCalls(limit);
				if (unfinished++ == 0)
					idle.Reset();
			}
		}

		public int Finished(AsyncCalls.AsyncCall call)
		{
			lock (gate)
			{
				if (--unfinished == 0)
					idle.Set();
				return unfinished;
			}
		}

		public void Failed(AsyncCalls.AsyncCall call)
		{
			lock (gate)
				failures.Add(call);
		}

		// A task completes only after its call is recorded as failed, so an await that saw it finds it here; and the count
		// read without the lock is not 0 then, as the await saw the task complete after the failure was added.
		public void Observe(Task task)
		{
			if (failures.Count == 0)
				return;
			lock (gate)
				for (var i = failures.Count - 1; i >= 0; i--)
					if (ReferenceEquals(failures[i].Task, task))
						failures.RemoveAt(i);
		}

		/// <summary>
		/// The first failure no await saw, which the run ends with or drops: each is taken off the list and its task's error
		/// marked as seen, as the run's end handles it. Otherwise a task's finalizer would report it as unobserved, and keep
		/// it, with the run its <c>exit</c> or error refers to and the script's code, alive until then.
		/// </summary>
		public System.Runtime.ExceptionServices.ExceptionDispatchInfo? TakeFailures()
		{
			lock (gate)
			{
				var first = failures.Count > 0 ? failures[0].Failure : null;
				foreach (var call in failures)
					_ = call.Task.Exception;
				failures.Clear();
				return first;
			}
		}

		/// <summary>
		/// Waits until no call is unfinished: a call may start another meanwhile, so the count is read again each time. A
		/// cancellation of <paramref name="run"/> ends the wait (RQ1010); with no run, nothing does.
		/// </summary>
		public void WaitIdle(ScriptRun? run)
		{
			while (true)
			{
				lock (gate)
					if (unfinished == 0)
						return;
				if (run is null)
					idle.Wait();
				else
					run.Wait(idle);
			}
		}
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
	/// The <c>async</c> calls of the runs that share it (.NET interop §3, slice 5b): a REPL session's entries, so an entry waits
	/// for, and reports, the calls a lambda of an earlier entry starts in it. Here because this is what the entries share.
	/// </summary>
	internal ScriptRun.PendingCalls? Calls;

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
			throw WaitCanceled(token);
		}
	}

	/// <summary>The token a wait watches now (<see cref="Wait"/>): a compiled async body's waits watch it too (<see cref="AsyncCalls.Machine{T}"/>).</summary>
	internal CancellationToken Watched => watched;

	/// <summary>The exception that ends a wait <paramref name="token"/> cancelled, which the <c>await</c> places.</summary>
	internal ReqqCanceledException WaitCanceled(CancellationToken token)
	{
		// The token's own callback may still be running on the thread that cancelled it, so what the exception carries
		// is set here too: the same token, so the two writes agree. The flag is the callback's to set, which it does
		// only while the run watches the token.
		canceledBy = token;
		return new ReqqCanceledException(this);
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
