using System.Globalization;
using System.Runtime.CompilerServices;

namespace Reqq.Runtime;

/// <summary>
/// The base of the class the IL tier compiles a script to. The compiled class adds the script's
/// procedures as methods and its exposed top-level variables as fields; this class holds what
/// every script needs from its host.
/// </summary>
/// <remarks>
/// Each compiled method keeps the number of the statement it is running in a local, and its body
/// has an exception filter that calls <see cref="Locate"/> and never catches. The innermost
/// method's filter runs first, and <see cref="ScriptErrors.Locate"/> keeps the first place, so the
/// error says where it happened, as the interpreter's does; it is thrown once, not rethrown at
/// every level.
/// </remarks>
public abstract class CompiledScript
{
	/// <summary>Where <c>say</c> writes.</summary>
	protected readonly TextWriter Output;

	/// <summary>The culture values are formatted in (numeric model §6).</summary>
	protected readonly CultureInfo Culture;

	/// <summary>The script's arguments, as the host passed them, for <c>parse arg</c>.</summary>
	protected readonly string[] Arguments;

	/// <summary>The handlers of the <c>address</c> environments the script uses, by the index the compiled code uses (language design §8).</summary>
	protected readonly Delegate[] Environments;

	/// <summary>The script's dynamic sites, by the index the compiled code uses (.NET interop §2, <i>Members of <c>dynamic</c> values</i>).</summary>
	protected readonly DynamicSite[] Sites;

	/// <summary>The run's tracer (language design §7, <i>Tracing</i>), which compiled trace points read; null for a program that cannot trace, which has none.</summary>
	protected ScriptTracer? Tracer;

	readonly string[] paths;
	readonly int[] places;

	/// <summary>What runs an <c>interpret</c> (language design §9); null when the host gave none.</summary>
	readonly InterpretCode? interpret;

	/// <summary>
	/// This run, as an error thrown in it records it (<see cref="ScriptErrors.Locate"/>), and whether it
	/// has ended: not the script, so an error a host keeps does not keep the script and its values alive.
	/// </summary>
	ScriptRun identity = new();

	/// <summary>
	/// The run's <see cref="ScriptRun.Cancellation"/>, kept here once it has started, so the check at every loop
	/// pass is one load from this and a branch (<see cref="Check"/>).
	/// </summary>
	RunCancellation cancellation = RunCancellation.None;

	/// <summary>
	/// The run's own thread, whose calls <see cref="depth"/> counts: the one the script was made on, or that of the run it took over
	/// (<see cref="Adopt"/>), which any of the run's threads may make it for. A lambda called on another thread counts in <see cref="otherThreads"/>.
	/// </summary>
	int thread = Environment.CurrentManagedThreadId;
	StrongBox<int> depth = new();
	ThreadLocal<StrongBox<int>>? otherThreads;

	/// <summary>The interpreter's count of the calls on the current thread, for a script that took over an interpreted run (<see cref="Adopt"/>).</summary>
	Func<StrongBox<int>>? adoptedOtherThreads;

	/// <summary>
	/// A script that writes to <paramref name="output"/>, formats with <paramref name="culture"/> and
	/// has <paramref name="arguments"/> to parse, sending its commands to <paramref name="environments"/>.
	/// <paramref name="places"/> holds a line and a column (from 1) and the index of its file in <paramref name="paths"/>
	/// (the script's first, then its modules') per statement number, for
	/// <see cref="Locate"/>; <paramref name="sites"/> the program's dynamic sites, which the
	/// interpreter's closures share; <paramref name="interpret"/> runs its <c>interpret</c>s.
	/// </summary>
	protected CompiledScript(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, string[] paths, int[] places, DynamicSite[] sites, InterpretCode? interpret)
	{
		this.interpret = interpret;
		Output = output;
		Culture = culture;
		Arguments = arguments;
		Environments = environments;
		this.paths = paths;
		this.places = places;
		Sites = sites;
	}

	/// <summary>
	/// Runs the script's top level. Returns the value of its <c>exit</c> (or top-level
	/// <c>return</c>), null when it has none.
	/// </summary>
	public abstract ReqqValue Run();

	/// <summary>
	/// <see cref="Run"/>, after which the run has ended, however it ended (<see cref="Exiting"/>).
	/// <paramref name="cancellationToken"/> cancels it at its next loop pass, <c>jump</c>, call,
	/// <c>interpret</c> or <c>exit</c>, and before it starts when it is already cancelled (<see cref="ScriptRun.Watch"/>).
	/// </summary>
	/// <remarks>
	/// <paramref name="tracer"/> is the run's tracer, which the run keeps for the code of its <c>interpret</c>s too;
	/// a program that can trace needs one (the caller makes it when the host gave none). <paramref name="input"/> is what its
	/// <c>parse pull</c> reads (<see cref="ScriptRun.Input"/>), and <paramref name="threads"/> where the bodies of its <c>async</c>
	/// calls run (<see cref="ScriptRun.Threads"/>). Its <c>warn</c> writes to <paramref name="errors"/> (<see cref="ScriptRun.ErrorOutput"/>),
	/// and <paramref name="dropped"/> is given its calls' errors that do not end it (<see cref="ScriptRun.AsyncErrorDropped"/>).
	/// </remarks>
	/// <exception cref="ReqqCanceledException">The run was cancelled.</exception>
	public ReqqValue Execute(CancellationToken cancellationToken = default, ScriptTracer? tracer = null, TextReader? input = null, ScriptThreadSource? threads = null, TextWriter? errors = null, Action<Exception>? dropped = null)
	{
		identity.Threads = threads;
		identity.Watch(cancellationToken);
		cancellation = identity.Cancellation;
		identity.Tracer = Tracer = tracer;
		identity.Input = input;
		identity.ErrorOutput = errors;
		identity.AsyncErrorDropped = dropped;
		try
		{
			Check();
			var value = Run();
			// The run waits for its async calls; one nobody awaited may end it with its error or exit (.NET interop §3, 5b).
			if (!exited)
			{
				// At the main body's end, the last place (ScriptBuilder), as the interpreter places it.
				var end = places.Length - 3;
				identity.FinishCalls(paths[places[end + 2]], places[end], places[end + 1]);
			}
			return value;
		}
		catch (ScriptExit exit) when (exit.Ends(identity) && identity.ExitCaught())
		{
			// Only from FinishCalls: the main body catches its own.
			return exit.Value;
		}
		finally
		{
			// After an exit or an error of the main body, which wins: the calls still finish before the run ends.
			identity.WaitForCalls();
			// A lambda of the script that a host kept and calls later cannot exit (RQ1008).
			identity.End();
		}
	}

	/// <summary>
	/// Takes this script into an interpreted run that moves to the IL tier while it runs (language design §11, <i>Tiering</i>), in
	/// place of <see cref="Execute"/>: the run's identity, so an error, an <c>exit</c> or a <c>catch</c> of either tier is the
	/// same run's; its cancellation and tracer; its count of the calls on its own thread, <paramref name="calls"/> on
	/// <paramref name="thread"/>, and on any other, <paramref name="callsOnThisThread"/>, so RQ1003 comes at the same call on both; and
	/// its top-level variables that procedures share, each in its cell in <paramref name="globals"/>, by slot (<see cref="AdoptGlobals"/>).
	/// Called once, on any of the run's threads, before any of them runs the script's code.
	/// </summary>
	public void Adopt(ScriptRun run, ScriptTracer? tracer, int thread, StrongBox<int> calls, Func<StrongBox<int>> callsOnThisThread, ReqqValue[] globals)
	{
		identity = run;
		cancellation = run.Cancellation;
		Tracer = tracer;
		this.thread = thread;
		depth = calls;
		adoptedOtherThreads = callsOnThisThread;
		AdoptGlobals(globals);
	}

	/// <summary>
	/// Sets the fields of the top-level variables that procedures share to their cells, which an interpreted run of a program
	/// that may move keeps in <paramref name="globals"/> at their slots (<see cref="Adopt"/>). Compiled for each script.
	/// </summary>
	protected virtual void AdoptGlobals(ReqqValue[] globals)
	{
	}

	/// <summary>
	/// Calls procedure number <paramref name="procedure"/> (in the program's order) with the arguments an interpreted call put
	/// in <paramref name="stack"/> from <paramref name="frame"/>, each at its parameter's slot, converted to its parameter's
	/// type, and returns its value as the interpreter holds it: the call of an interpreted run that has moved (<see cref="Adopt"/>).
	/// Compiled for each script.
	/// </summary>
	public virtual ReqqValue Call(int procedure, ReqqValue[] stack, int frame) =>
		throw new ArgumentOutOfRangeException(nameof(procedure), procedure, "The script has no such procedure.");

	/// <summary>
	/// Lambda number <paramref name="lambda"/> of the program, for an interpreted run that has moved (<see cref="Adopt"/>): a new delegate
	/// of its compiled code over <paramref name="cells"/>, the cells of the variables it shares that the interpreter made it with, in
	/// order. The <c>Func</c> or <c>Action</c> of its delegate type's parameters and result, whatever that type is, as the interpreter
	/// calls it. Null when the script has no code for it. Compiled for each script.
	/// </summary>
	public virtual Delegate? Lambda(int lambda, VariableCell[] cells) => null;

	/// <summary>
	/// Runs the rest of loop number <paramref name="loop"/> (in the program's numbers of the loops that can move), for an interpreted
	/// run that has moved (<see cref="Adopt"/>) at the top of one of its passes, after the pass's check: with the variables of the
	/// frame it is in, at their slots in <paramref name="slots"/> from <paramref name="frame"/>, which it takes and gives back,
	/// converted. Returns how the loop ended: <see cref="LoopEnded"/>; <see cref="LoopReturned"/>, with the value in
	/// <paramref name="returned"/>; or <see cref="FirstLoopExit"/> and up, by a branch to the loop's exit of that number less
	/// <see cref="FirstLoopExit"/>. An <c>exit</c> throws, as it does in a procedure. Compiled for each script.
	/// </summary>
	public virtual int Resume(int loop, ReqqValue[] slots, int frame, out ReqqValue returned) =>
		throw new ArgumentOutOfRangeException(nameof(loop), loop, "The script has no such loop.");

	/// <summary>What <see cref="Resume"/> returns for a loop that ended, by its tests or a <c>leave</c> of itself.</summary>
	public const int LoopEnded = 0;

	/// <summary>What <see cref="Resume"/> returns for a loop a <c>return</c> ended.</summary>
	public const int LoopReturned = 1;

	/// <summary>What <see cref="Resume"/> returns for a branch to the loop's first exit; the next one is one more.</summary>
	public const int FirstLoopExit = 2;

	/// <summary>
	/// An argument an interpreted call gives a compiled procedure (<see cref="Call"/>), or a variable a loop that moved takes
	/// from the interpreter's frame (<see cref="Resume"/>): its value as a <typeparamref name="T"/>, which the binder made it.
	/// </summary>
	protected static T Argument<T>(ReqqValue value) =>
		typeof(T) == typeof(ReqqValue) ? Unsafe.As<ReqqValue, T>(ref value) : ReqqValue.To<T>(value);

	/// <summary>
	/// What a compiled procedure returns to an interpreted call (<see cref="Call"/>), or a value a loop that moved gives back to
	/// the interpreter's frame (<see cref="Resume"/>): as the interpreter holds it, as <see cref="VariableCell{T}.Load"/> gives it.
	/// </summary>
	protected static ReqqValue Result<T>(T value)
	{
		if (typeof(T) == typeof(ReqqValue))
			return Unsafe.As<T, ReqqValue>(ref value);
		return typeof(T).IsValueType ? ReqqValue.Of(value) : ReqqValue.FromReference(value);
	}

	/// <summary>The <c>exit</c> of this run with <paramref name="value"/>, for compiled code to throw; RQ1008 once the run has ended (<see cref="ScriptRun.Exiting"/>).</summary>
	protected Exception Exiting(ReqqValue value)
	{
		// exit checks too: an exit in a finally would otherwise end a cancelled run as if it had not been, its error dropped.
		Check();
		return identity.Exiting(value);
	}

	/// <summary><c>parse pull</c>'s line, from the run's input (<see cref="ScriptRun.Pull"/>): one the run took over (<see cref="Adopt"/>) reads the interpreted run's.</summary>
	protected string? Pull() => identity.Pull();

	/// <summary><c>warn</c>, on the run's error output (<see cref="ScriptRun.Warn"/>): one the run took over (<see cref="Adopt"/>) writes to the interpreted run's.</summary>
	protected void Warn(string text) => identity.Warn(Output, text);

	/// <summary>The run, which an <c>await</c> waits in (<see cref="Awaiting.Wait"/>): one the run took over (<see cref="Adopt"/>) gives the interpreted run.</summary>
	protected ScriptRun ThisRun() => identity;

	/// <summary>
	/// <c>interpret</c>: runs <paramref name="code"/> (null reads as empty) on the interpreter, in this run
	/// (<see cref="InterpretCode"/>), with the cells of the variables its <c>expose</c> or <c>using</c>
	/// list (<paramref name="list"/>) gives the code, counted as a call, as the interpreter counts it, so
	/// code that interprets itself without end is RQ1003.
	/// </summary>
	/// <exception cref="InvalidOperationException">The host gave no <see cref="InterpretCode"/>.</exception>
	protected void Interpret(string? code, bool abutment, bool isChecked, int list, VariableCell[] variables)
	{
		var run = interpret ?? throw new InvalidOperationException("The script interprets code, and its host gave it nothing to interpret code with.");
		Enter();
		try
		{
			run(code ?? "", abutment, isChecked, list, variables, new InterpretContext(Output, Culture, Arguments, identity, Depth()));
		}
		finally
		{
			Exit();
		}
	}

	/// <summary><c>trace setting</c>, <c>trace ?setting</c> or <c>trace ?</c> (<see cref="ScriptTracer.Set(TraceSetting, TracePause, ScriptRun)"/>): RQ1015 when it turns pausing on and the run has no input.</summary>
	protected void SetTrace(int setting, int pause) => Tracer!.Set((TraceSetting)setting, (TracePause)pause, identity);

	/// <summary>
	/// The pause due at a trace point (<see cref="ScriptTracer.Pause"/>): each line typed runs as the code of an
	/// <c>interpret</c> of the pause's list (<paramref name="list"/>), with the cells of the variables in reach.
	/// </summary>
	protected void Pause(bool abutment, bool isChecked, int list, VariableCell[] variables) =>
		Tracer!.Pause(identity, code => Interpret(code, abutment, isChecked, list, variables));

	/// <summary>
	/// The exception filter of the top level's <c>catch</c> of <c>exit</c>: this run's own only (<see cref="ScriptExit.Ends"/>).
	/// One it catches is the main body's own ending (<see cref="Exits"/>).
	/// </summary>
	protected bool Ends(object error) => error is ScriptExit exit && exit.Ends(identity) && identity.ExitCaught() && (exited = true);

	/// <summary>Whether the main body ended with an <c>exit</c>, which wins over one in an async call nobody awaited (<see cref="ScriptRun.FinishCalls"/>).</summary>
	bool exited;

	/// <summary>A top-level <c>exit</c>, which ends the main body without a throw.</summary>
	protected void Exits()
	{
		// As Exiting: every exit is a check.
		Check();
		exited = true;
		// The run ends with this exit, as with one its top level caught: the finally blocks it returns through run to their ends.
		identity.ExitCaught();
	}

	/// <summary>
	/// The exception filter of every compiled method: records that <paramref name="error"/> happened
	/// in this run, in statement number <paramref name="statement"/> (<see cref="ScriptErrors.Locate"/>).
	/// Returns false, so the exception goes on unwinding as it was thrown.
	/// </summary>
	protected bool Locate(object error, int statement)
	{
		if (error is Exception exception)
			ScriptErrors.Locate(exception, identity, paths[places[3 * statement + 2]], places[3 * statement], places[3 * statement + 1]);
		return false;
	}

	/// <summary>What a <c>catch</c> of this run sees of <paramref name="error"/> (<see cref="Raising.Caught"/>).</summary>
	protected Exception? Caught(object error) => Raising.Caught(error, identity);

	/// <summary>
	/// The <c>exit</c> or error of this run that .NET code wrapped <paramref name="error"/> around (<see cref="ScriptErrors.Unwrap"/>); null for
	/// none. The filter of the top level's catch of it: an <c>exit</c> that <c>Parallel.For</c> wrapped takes back its ask to end, as
	/// <see cref="Ends"/> does, before the run's <c>finally</c> blocks run (<see cref="ScriptRun.ExitCaught"/>).
	/// </summary>
	public Exception? Unwrap(Exception error) => ScriptErrors.Unwrap(error, identity) is { } inner && (inner is not ScriptExit || identity.ExitCaught()) ? inner : null;

	/// <summary>
	/// The start of a procedure call: RQ1003 past <see cref="ReqqException.MaxCallDepth"/>, as the
	/// interpreter counts it. The stack check stays as a net for a host that runs a script on a
	/// small stack of its own.
	/// </summary>
	protected void Enter()
	{
		ref var calls = ref Depth();
		if (calls == ReqqException.MaxCallDepth)
		{
			// The run, here: a lambda's call is counted before its own filter, so when .NET code called it and wraps what
			// it throws (List.Sort), no filter of the run sees the error as itself (#7). Unwrap gives it its place.
			var error = ReqqErrors.CallTooDeep();
			ScriptErrors.Locate(error, identity, paths[0], 0, 0);
			throw error;
		}
		// After the limit, as the interpreter checks it; before the callee's filter, so the caller places it.
		Check();
		RuntimeHelpers.EnsureSufficientExecutionStack();
		calls++;
	}

	/// <summary>The check at every loop pass and <c>jump</c>: <see cref="ReqqCanceledException"/> once the host has cancelled the run (<see cref="ScriptRun.Check"/>).</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	protected void Check()
	{
		if (cancellation.DueHere)
			identity.Stopping();
	}

	/// <summary>
	/// The start of a step of an async body's state machine after its first (.NET interop §3, slice 5c): its
	/// <paramref name="frames"/> calls counted (<see cref="Enter(int)"/>), as its <see cref="Exit(int)"/> counts them off, but with no check, so a cancellation is seen where the body goes on, at its
	/// <c>await</c>, placed, as the interpreter, blocked in the wait there, sees it. On a script thread of its own it counts from 0.
	/// </summary>
	protected void Reenter(int frames)
	{
		RuntimeHelpers.EnsureSufficientExecutionStack();
		Depth() += frames;
	}

	/// <summary>
	/// The first step of an async body's state machine: <paramref name="frames"/> calls, each counted and checked as
	/// <see cref="Enter()"/> counts one, as the interpreter counts the calls its lowering makes on the body's thread (a
	/// procedure's two: the lambda that calls it, and itself). One that fails takes back those before it, which no
	/// <see cref="Exit(int)"/> would: the step's <c>finally</c> has not begun.
	/// </summary>
	protected void Enter(int frames)
	{
		for (var entered = 0; entered < frames; entered++)
		{
			try
			{
				Enter();
			}
			catch
			{
				Depth() -= entered;
				throw;
			}
		}
	}

	/// <summary>The end of a step of an async body's state machine: its <paramref name="frames"/> calls counted off.</summary>
	protected void Exit(int frames) => Depth() -= frames;

	/// <summary>The end of a procedure call, however it ended.</summary>
	protected void Exit() => Depth()--;

	/// <summary>
	/// The count of the calls running on this thread: a lambda the script made, called on another
	/// thread, counts there from 0, as the interpreter's machine for that thread does.
	/// </summary>
	ref int Depth()
	{
		if (Environment.CurrentManagedThreadId == thread)
			return ref depth.Value;
		if (adoptedOtherThreads is not null)
			return ref adoptedOtherThreads().Value;
		if (otherThreads is null)
			Interlocked.CompareExchange(ref otherThreads, new ThreadLocal<StrongBox<int>>(static () => new StrongBox<int>()), null);
		return ref otherThreads.Value!.Value;
	}
}
