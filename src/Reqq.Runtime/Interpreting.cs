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
	/// What the run's checks read (<see cref="Check"/>): its own, or the one a REPL session's entries share. Its own from the
	/// start, even when no token can cancel it, so that its end, and an <c>exit</c> that cannot unwind into it, can flag it
	/// too (language design §7, <i>Cancellation</i> and <i>A lambda kept past its run</i>): one small object a run.
	/// </summary>
	readonly RunCancellation cancellation;

	/// <summary>Whether <see cref="cancellation"/> is shared with other runs (a REPL session's entries), which its end leaves for the next.</summary>
	readonly bool shared;

	/// <summary>A run that only its own token stops, once it watches one (<see cref="Watch"/>).</summary>
	public ScriptRun() => cancellation = new RunCancellation();

	/// <summary>
	/// A run whose checks read <paramref name="cancellation"/>, which other runs may share. A REPL
	/// session's entries share one, so a lambda an earlier entry made, whose own run has ended, is
	/// stopped with the entry that calls it.
	/// </summary>
	public ScriptRun(RunCancellation cancellation)
	{
		this.cancellation = cancellation;
		shared = true;
		// The entries' async calls too: one an earlier entry's lambda starts is the calling entry's to wait for and report.
		calls = cancellation.Calls ??= new();
	}

	/// <summary>
	/// Waits until <paramref name="done"/> is set, the wait of an <c>await</c> (.NET interop §2, <i>Awaiting</i>):
	/// a run its host cancels meanwhile, or had cancelled already, stops here (<see cref="RunCancellation.Wait"/>). On a
	/// thread where the run's main body runs, an <c>exit</c> that asks the run to end stops it here too, with that
	/// <c>exit</c> (language design §7, <i>A lambda kept past its run</i>): its <c>await</c>s, its wait for an <c>async</c>
	/// call to hand back, and its wait for its calls at its end. An <c>async</c> body's wait goes on, as the ask ends only
	/// the main body.
	/// </summary>
	public void Wait(ManualResetEventSlim done)
	{
		if (Here(main: true))
			WaitHere(done);
		// A lambda an earlier REPL entry made, whose run has ended, called in the main body of the entry running here: the
		// wait is that entry's main body's, so the entry's exit asks wake it as they wake the entry's own waits.
		else if (shared && EntryHere() is { } entry)
			entry.WaitHere(done);
		else
			cancellation.Wait(done);
	}

	/// <summary>The REPL entry whose main body runs on this thread, innermost first, when it shares this run's <see cref="cancellation"/>.</summary>
	ScriptRun? EntryHere()
	{
		if (here is { } runs)
			for (var i = runs.Count - 1; i >= 0; i--)
				if (runs[i].Main && ReferenceEquals(runs[i].Run.cancellation, cancellation))
					return runs[i].Run;
		return null;
	}

	/// <summary>
	/// The main body's wait (<see cref="Wait"/>): it watches <see cref="wake"/>, which the host's token trips, and so does an
	/// <c>exit</c>'s ask (<see cref="Exiting"/>), and then ends as either would end a check.
	/// </summary>
	void WaitHere(ManualResetEventSlim done)
	{
		var wake = this.wake ?? Waking();
		if (!wake.IsCancellationRequested)
		{
			try
			{
				done.Wait(wake.Token);
				return;
			}
			catch (OperationCanceledException) when (wake.IsCancellationRequested)
			{
			}
		}

		// The host's token, which may trip the wake before its own callback flags the run (it registered later, so it runs
		// first), ends the wait as the run's own wait does.
		var token = cancellation.Watched;
		if (token.IsCancellationRequested)
			throw cancellation.WaitCanceled(token);
		// An exit's ask: the run ends here with it.
		Stopping();
		// The ask was taken back, as the run's top level caught an exit of its own; none can come now (ExitCaught), so only
		// the host's token ends the wait.
		cancellation.Wait(done);
	}

	/// <summary>
	/// <see cref="wake"/>, made at the main body's first wait that blocks, so a run that never blocks makes none. The host's
	/// token trips it through a registration that the run's end takes back (<see cref="End"/>).
	/// </summary>
	CancellationTokenSource Waking()
	{
		var source = new CancellationTokenSource();
		var token = cancellation.Watched;
		if (token.CanBeCanceled)
			wakeRegistration = token.UnsafeRegister(static state => ((CancellationTokenSource)state!).Cancel(), source);
		// An exit raises the flag before it reads the wake, and this writes the wake before it reads the flag, each with a
		// full fence between: so either the exit trips this wake, or this sees the flag and trips it here. The flag, not the
		// claim alone, which comes before the exit's value and its flag: a wake then would find no ask to end with. And the
		// run's own claim too, as a REPL session's flag may be one an earlier entry left (Watch), which would wake it for nothing.
		Interlocked.Exchange(ref wake, source);
		if ((cancellation.Reasons & RunCancellation.ExitReason) != 0 && Volatile.Read(ref exitAsked) == ExitAsked)
			source.Cancel();
		return source;
	}

	/// <summary>
	/// What wakes the main body when it waits (<see cref="WaitHere"/>): the host's token, or an <c>exit</c> that asks the run to
	/// end. Never disposed: a source with no timer and no wait handle holds nothing to free, and an <c>exit</c> on another
	/// thread may trip it as the run ends.
	/// </summary>
	CancellationTokenSource? wake;

	/// <summary>The host's token's registration that trips <see cref="wake"/>, which the run's end takes back.</summary>
	CancellationTokenRegistration wakeRegistration;

	/// <summary>
	/// The token an <c>address</c> command's handler gets when it takes one (language design §8): what stops the run, the host's
	/// token, or in a lambda a host kept past the run, the token of the host's scope for the call (<see cref="KeptCalls"/>). An
	/// <c>exit</c>'s ask does not cancel it: it ends the script, and is no failure of the command.
	/// </summary>
	public CancellationToken CommandToken => cancellation.Watched;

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
	/// Where the run's <c>warn</c> writes (language design §7, <i>Warnings</i>): the host's, set before the run starts, which the
	/// code of its <c>interpret</c>s writes to too. <see langword="null"/> when the host gives none: a warning then goes to the output.
	/// </summary>
	public TextWriter? ErrorOutput { get; set; }

	/// <summary><c>warn</c>: writes <paramref name="text"/> as a line of <see cref="ErrorOutput"/>, or of <paramref name="output"/>, the run's, when there is none.</summary>
	public void Warn(TextWriter output, string text) => ScriptOutput.Say(ErrorOutput ?? output, text);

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
	/// run starts; a token already cancelled cancels it at once. A token that cannot be cancelled is not
	/// watched.
	/// </summary>
	public void Watch(CancellationToken cancellationToken)
	{
		// Called on the thread its main body runs on, as it starts: one that may pause (MainBodyHere), until End.
		if (!counted)
		{
			counted = true;
			mainBodies++;
			Arrive(main: true);
		}

		// A REPL entry: an earlier entry's lambda may have asked its own run to end as that run ended, leaving the session's
		// flag set past the earlier entry's Stop. No ask of this entry can be there yet, as none of its code has run.
		// And the earlier entry's end: from here on this entry's token stops the session's lambdas, not a host's scope.
		if (shared)
			cancellation.Unflag(RunCancellation.ExitReason | RunCancellation.EndedReason);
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
		if (cancellation.Due)
			Stopping();
	}

	/// <summary>
	/// What a check does once its flag says there is something to look at (<see cref="RunCancellation.Due"/>), out of the
	/// check's way, so the check stays small enough to inline:
	/// <list type="bullet">
	/// <item>Cancelled by its host: throws <see cref="ReqqCanceledException"/>. It carries the run's <see cref="RunCancellation"/>,
	/// which tells it from another run's (<see cref="StoppedBy"/>), and no place yet: a lambda's call checks before its own
	/// filter, so the statement that called out places it.</item>
	/// <item>Ended, in a lambda a host kept: throws it when the host's scope for the call has a token that is cancelled
	/// (<see cref="KeptCalls"/>), and otherwise goes on.</item>
	/// <item>Asked to end by an <c>exit</c> that could not unwind into the run (<see cref="Exiting"/>): throws that
	/// <c>exit</c> on a thread its main body runs on, and otherwise goes on.</item>
	/// </list>
	/// </summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public void Stopping()
	{
		var reasons = cancellation.Reasons;
		if ((reasons & RunCancellation.CancelledReason) != 0)
			throw new ReqqCanceledException(cancellation);
		if ((reasons & RunCancellation.EndedReason) != 0)
		{
			if (KeptCalls.Token is { IsCancellationRequested: true } token)
				throw new ReqqCanceledException(cancellation, token);
			return;
		}

		if ((reasons & RunCancellation.ExitReason) != 0 && Volatile.Read(ref exitAsked) == ExitAsked && Here(main: true))
			throw new ScriptExit(exitValue, this);
	}

	/// <summary>
	/// The <c>exit</c> of this run with <paramref name="value"/>, to throw; RQ1008 once the run has ended, which leaves an
	/// <c>exit</c> in a lambda a host kept nothing to end (language design §7, <i>A lambda kept past its run</i>). Thrown on a
	/// thread where neither the run's main body nor one of its <c>async</c> bodies runs (a lambda .NET runs on a thread of
	/// its own, or a host calls), it may never unwind into the run: so it also asks the run to end at its next check, with
	/// <paramref name="value"/>, unless an earlier one did, or the run's top level has caught an <c>exit</c> already. Where it
	/// does unwind into the run (<c>Parallel.For</c>, which rethrows it there), the run's catch of it takes the ask back
	/// (<see cref="ExitCaught"/>).
	/// </summary>
	public Exception Exiting(ReqqValue value)
	{
		if (ended)
			return ReqqErrors.ExitAfterItsRun();
		if (!Here(main: false) && Interlocked.CompareExchange(ref exitAsked, ExitAsked, ExitNotAsked) == ExitNotAsked)
		{
			exitValue = value;
			cancellation.Flag(RunCancellation.ExitReason);
			// The run may have caught an exit, or ended, between the claim and the flag, past the point that takes an ask back:
			// no ask stands then, and the flag would only send every later check of a lambda it kept down the slow path. Each
			// of those writes comes before the other side's read, so one of the two sees it. Not a REPL entry's: the flag is
			// the session's, which the next entry's own ask may have set meanwhile; that entry clears a stale one as it starts
			// (Watch), and its checks look at their own run's ask, so a stale flag costs them time, never an exit.
			if (!shared && (ended || Volatile.Read(ref exitAsked) == ExitCaughtState))
				cancellation.Unflag(RunCancellation.ExitReason);
			// A main body that waits wakes for the ask (WaitHere), after the flag its check reads.
			Volatile.Read(ref wake)?.Cancel();
		}

		return new ScriptExit(value, this);
	}

	/// <summary>
	/// Called by the filter that catches this run's own <c>exit</c> at its top level, before any <c>finally</c> of the run
	/// runs (an exception's first pass), and by an <c>exit</c> at the top level, which returns: the run ends with that <c>exit</c>, so an ask to end (<see cref="Exiting"/>) is
	/// taken back, and none can be made from now on: the first <c>exit</c> wins, and the run's <c>finally</c> blocks run to
	/// their ends, whatever a lambda on another thread does meanwhile. Also by the wait for the run's calls after its main
	/// body ended with an error, which wins too (<see cref="WaitForCalls"/>). Returns true, to sit in the filter.
	/// </summary>
	public bool ExitCaught()
	{
		if (Interlocked.Exchange(ref exitAsked, ExitCaughtState) == ExitAsked)
			cancellation.Unflag(RunCancellation.ExitReason);
		return true;
	}

	/// <summary>
	/// Where the run's asks to end stand (<see cref="Exiting"/>): <see cref="ExitNotAsked"/>; <see cref="ExitAsked"/>, by the
	/// first <c>exit</c>, whose ask stands with its value; or <see cref="ExitCaughtState"/>, once the top level has caught an
	/// <c>exit</c>, which leaves no ask standing and takes no new one (<see cref="ExitCaught"/>).
	/// </summary>
	int exitAsked;

	const int ExitNotAsked = 0, ExitAsked = 1, ExitCaughtState = 2;

	/// <summary>The value of the <c>exit</c> that asked the run to end, written before the flag that says so.</summary>
	ReqqValue exitValue;

	/// <summary>
	/// Whether <paramref name="error"/> is what stops this run: a cancellation of the run itself, or of a run
	/// that shares its <see cref="RunCancellation"/> (another entry of its REPL session). Only that one
	/// passes every <c>catch</c> (<see cref="Raising.Caught"/>); a nested run's, which a host method let
	/// out, is an exception like any other.
	/// </summary>
	public bool StoppedBy(ReqqCanceledException error) => ReferenceEquals(error.Cancellation, cancellation);

	/// <summary>
	/// Whether <paramref name="error"/>, thrown by .NET code, is this run's cancellation all the same (#33): an
	/// <see cref="OperationCanceledException"/> while the token the run watches is cancelled. Whatever token it carries, as a
	/// handler may link the run's with one of its own. A command's handler, or a task awaited, given the run's token may see the
	/// cancellation before the run does, and which of the two is first is chance: a <c>catch</c> that took it then would
	/// see most cancellations. The token is asked, not the flag, whose callback may still be to come.
	/// </summary>
	internal bool StoppedAs(Exception error) =>
		error is OperationCanceledException && !(error is ReqqCanceledException own && StoppedBy(own)) && cancellation.Watched.IsCancellationRequested;

	/// <summary>The cancellation that <paramref name="error"/> is (<see cref="StoppedAs"/>), at the place of <paramref name="placed"/> when it has one.</summary>
	internal ReqqCanceledException Stopped(Exception error, Exception placed)
	{
		var stopped = new ReqqCanceledException(cancellation, cancellation.Watched, error);
		if (ScriptErrors.TryGetPlace(placed, out var path, out var line, out var column))
			stopped.Locate(path.Length == 0 ? null : path, line, column);
		return stopped;
	}

	/// <summary>
	/// Marks the run as ended, once its top level has returned, and stops watching its token: a lambda of the run that a
	/// host kept and calls later is no longer cancelled by it, but by the token of the host's scope for the call, which its
	/// checks then read (<see cref="KeptCalls"/>). A REPL session's entries share what stops them: between two entries that is
	/// the host's scope too, and the next entry's token once it runs (<see cref="Watch"/>).
	/// </summary>
	public void End()
	{
		ended = true;
		if (counted)
		{
			counted = false;
			mainBodies--;
			Depart();
		}

		// A host's token that outlives the run (a REPL session's, an app's) would otherwise keep each run's wake.
		wakeRegistration.Dispose();
		cancellation.Stop();
	}

	/// <summary>
	/// The runs whose code runs on this thread now, innermost last: a run's main body (<see cref="Watch"/> to <see cref="End"/>)
	/// and the bodies of its <c>async</c> calls (<see cref="Arrive"/>), each with whether it is a main body. A host method a
	/// run calls may run another run on the same thread. A list, made once a thread, so a body's arrival allocates nothing.
	/// </summary>
	[ThreadStatic]
	static List<(ScriptRun Run, bool Main)>? here;

	/// <summary>Records that code of this run runs on this thread from now on, its main body or an <c>async</c> body (<see cref="Depart"/>).</summary>
	internal void Arrive(bool main) => (here ??= []).Add((this, main));

	/// <summary>Takes back this run's latest <see cref="Arrive"/> on this thread.</summary>
	internal void Depart()
	{
		if (here is not { } runs)
			return;
		for (var i = runs.Count - 1; i >= 0; i--)
			if (ReferenceEquals(runs[i].Run, this))
			{
				runs.RemoveAt(i);
				return;
			}
	}

	/// <summary>
	/// Whether code of this run runs on this thread, further out on its stack: its main body, or with <paramref name="main"/>
	/// false one of its <c>async</c> bodies too. An <c>exit</c> thrown here unwinds into the run.
	/// </summary>
	bool Here(bool main)
	{
		if (here is { } runs)
			foreach (var (run, isMain) in runs)
				if (ReferenceEquals(run, this) && (isMain || !main))
					return true;
		return false;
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

		var failure = set.TakeFailures(out var others);
		Drop(others);
		// A body that saw the run's cancellation first ends the wait with it, placed in the body: the run's own all the same,
		// so it ends the run from the same place as when the wait sees it, whichever thread was quicker.
		if (failure?.SourceException is { } ending && (StoppedAs(ending) || ending is ReqqCanceledException own && StoppedBy(own)))
		{
			// With the token itself for one .NET code threw, as its callback may still be to come (StoppedAs).
			var stopped = StoppedAs(ending) ? new ReqqCanceledException(cancellation, cancellation.Watched, ending) : new ReqqCanceledException(cancellation);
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
		// The main body's own ending wins: an exit elsewhere can no longer ask the run to end, so it does not wake this wait.
		ExitCaught();
		try
		{
			set.WaitIdle(this);
		}
		catch (ReqqCanceledException)
		{
			set.WaitIdle(null);
		}

		var first = set.TakeFailures(out var others);
		if (first is not null)
			Drop([first.SourceException, .. others]);
	}

	/// <summary>
	/// Given each error of an <c>async</c> call that no <c>await</c> saw and that does not end the run, as something else does
	/// (.NET interop §3, 5b): the host's, set before the run starts, called on the run's thread as the run ends. An <c>exit</c> and a cancellation are
	/// no errors. <see langword="null"/> when the host does not want them.
	/// </summary>
	public Action<Exception>? AsyncErrorDropped { get; set; }

	void Drop(ReadOnlySpan<Exception> errors)
	{
		if (AsyncErrorDropped is { } dropped)
			foreach (var error in errors)
				if (error is not (ScriptExit or ReqqCanceledException) && !StoppedAs(error))
					dropped(error);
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
		/// it, with the run its <c>exit</c> or error refers to and the script's code, alive until then. <paramref name="others"/>
		/// are the failures after the first, in order.
		/// </summary>
		public System.Runtime.ExceptionServices.ExceptionDispatchInfo? TakeFailures(out Exception[] others)
		{
			lock (gate)
			{
				var first = failures.Count > 0 ? failures[0].Failure : null;
				foreach (var call in failures)
					_ = call.Task.Exception;
				others = failures.Count > 1 ? [.. failures.Skip(1).Select(call => call.Failure!.SourceException)] : [];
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
	/// <summary>What compiled code reads before its run has started: never cancelled, never watched, never flagged.</summary>
	public static readonly RunCancellation None = new();

	/// <summary>
	/// The <c>async</c> calls of the runs that share it (.NET interop §3, slice 5b): a REPL session's entries, so an entry waits
	/// for, and reports, the calls a lambda of an earlier entry starts in it. Here because this is what the entries share.
	/// </summary>
	internal ScriptRun.PendingCalls? Calls;

	/// <summary>
	/// Why its runs' checks must look (<see cref="ScriptRun.Stopping"/>), as bits: <see cref="CancelledReason"/>, set by
	/// the token's callback; <see cref="EndedReason"/>, by the run's end; <see cref="ExitReason"/>, by an <c>exit</c> that could
	/// not unwind into its run. Read by every check: a field of its own, so a check is one read and a branch, not a call
	/// into the token's source, and 0 for a run with none of them, the case that matters.
	/// </summary>
	int reasons;

	/// <summary>The token it watches has been cancelled.</summary>
	internal const int CancelledReason = 1;

	/// <summary>The run has ended: a lambda of it that a host kept reads the token of the host's scope (<see cref="KeptCalls"/>).</summary>
	internal const int EndedReason = 2;

	/// <summary>An <c>exit</c> that could not unwind into its run asked it to end (<see cref="ScriptRun.Exiting"/>).</summary>
	internal const int ExitReason = 4;

	/// <summary>
	/// The token that set <see cref="CancelledReason"/>, written by its callback before the flag, so a check that
	/// sees the flag sees it. Never cleared: an exception made as the run ends, by a lambda of the run on
	/// another thread, still carries the host's token.
	/// </summary>
	CancellationToken canceledBy;

	CancellationTokenRegistration registration;

	/// <summary>The token it watches, until <see cref="Stop"/>: what ends the wait of an <c>await</c> (<see cref="Wait"/>).</summary>
	CancellationToken watched;

	/// <summary>Whether a check must look why (<see cref="ScriptRun.Stopping"/>): the token it watches was cancelled, its run ended, or an <c>exit</c> asked it to end.</summary>
	public bool Due => Volatile.Read(ref reasons) != 0;

	/// <summary>
	/// <see cref="Due"/>, for compiled code's checks, less a run that has ended while the token of the host's scope for the call
	/// is not cancelled (<see cref="KeptCalls"/>), which <see cref="ScriptRun.Stopping"/> would only go on from. A running script's
	/// check still reads one field; a kept lambda's reads the scope's token here, as the call out to the slow path made each pass
	/// of its loop on the IL tier, a nanosecond or less, several times slower (KeptLambdaBenchmarks: 3 times a running lambda's,
	/// from 4, and from 9 within a scope). The interpreter keeps <see cref="Due"/>: the larger check saved its kept lambdas about
	/// 1%, and its every loop pass would carry it.
	/// </summary>
	public bool DueHere
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get
		{
			var due = Volatile.Read(ref reasons);
			return due != 0 && (due != EndedReason || KeptCalls.Token.IsCancellationRequested);
		}
	}

	/// <summary>The reasons a check must look (<see cref="reasons"/>).</summary>
	internal int Reasons => Volatile.Read(ref reasons);

	/// <summary>Adds <paramref name="reason"/>.</summary>
	internal void Flag(int reason) => Interlocked.Or(ref reasons, reason);

	/// <summary>Takes back <paramref name="reason"/>.</summary>
	internal void Unflag(int reason) => Interlocked.And(ref reasons, ~reason);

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
			self.Flag(CancelledReason);
		}, this);
	}

	/// <summary>
	/// Stops watching the token, and clears the flag: what runs next is not cancelled until another token is watched. The run,
	/// or a session's entry, has ended, which its kept lambdas' checks then see (<see cref="EndedReason"/>).
	/// </summary>
	public void Stop()
	{
		// Dispose waits for a callback that is running, so none sets the flag after it is cleared.
		registration.Dispose();
		registration = default;
		watched = default;
		Volatile.Write(ref reasons, EndedReason);
	}

	/// <summary>
	/// Waits until <paramref name="done"/> is set, or until the token it watches is cancelled, which ends the wait with
	/// <see cref="ReqqCanceledException"/> (.NET interop §2, <i>Awaiting</i>): a run waiting for a task that never ends can
	/// still be stopped. The task goes on; only the wait ends, as <see cref="Task.WaitAsync(CancellationToken)"/> ends it.
	/// </summary>
	/// <remarks>
	/// The exception has no place yet, as a check's has none (<see cref="ScriptRun.Stopping"/>): the statement that awaits places
	/// it. A wait that starts after the run has ended (a lambda a host kept) watches the token of the host's scope for the call
	/// (<see cref="KeptCalls"/>), as the run's checks do then.
	/// </remarks>
	public void Wait(ManualResetEventSlim done)
	{
		var token = Watched;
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

	/// <summary>
	/// The token a wait watches now (<see cref="Wait"/>): a compiled async body's waits watch it too (<see cref="AsyncCalls.Machine{T}"/>).
	/// Once its run has ended, the token of the host's scope for a call of a lambda it kept (<see cref="KeptCalls"/>).
	/// </summary>
	internal CancellationToken Watched => (Reasons & EndedReason) != 0 ? KeptCalls.Token : watched;

	/// <summary>The exception that ends a wait <paramref name="token"/> cancelled, which the <c>await</c> places.</summary>
	internal ReqqCanceledException WaitCanceled(CancellationToken token)
	{
		// The token's own callback may still be running on the thread that cancelled it, so what the exception carries
		// is set here too: the same token, so the two writes agree. The flag is the callback's to set, which it does
		// only while the run watches the token.
		// A lambda kept past its run: its host's scope's token, which calls on other threads may not share. Also when an entry of
		// its session has started since the wait did, whose token it is not.
		if ((Reasons & EndedReason) != 0 || token != watched)
			return new ReqqCanceledException(this, token);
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
[System.Diagnostics.DebuggerDisplay("{Value}")]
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
