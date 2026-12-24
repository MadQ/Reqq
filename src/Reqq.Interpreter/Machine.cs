using System.Globalization;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Text;

namespace Reqq.Interpreter;

/// <summary>
/// How control leaves a statement. <c>leave</c>, <c>iterate</c>, <c>jump</c> and <c>return</c> are
/// statuses passed outward until the loop, block or call they target takes them; the
/// <see cref="Machine"/> says which loop or label that is.
/// </summary>
enum Flow : byte { Normal, Leave, Iterate, Jump, Return }

/// <summary>A compiled statement: runs it, and says how control leaves it.</summary>
delegate Flow Code(Machine m);

/// <summary>A compiled expression: evaluates it.</summary>
delegate T Eval<T>(Machine m);

/// <summary>
/// The state of one run, passed to every closure: the closures of a program hold nothing of a run,
/// so runs on several threads share them. Fields rather than properties, as every closure reads them.
/// </summary>
sealed class Machine
{
	public readonly TextWriter Output;
	public readonly CultureInfo Culture;

	/// <summary>The script's arguments, as the host passed them, for <c>parse arg</c>.</summary>
	public readonly string[] Arguments;

	/// <summary>The handlers of the <c>address</c> environments the script uses, by <see cref="BoundEnvironment.Index"/>.</summary>
	public readonly Delegate[] Environments;

	/// <summary>The top level's variables, also when a procedure reads them through <c>expose</c>.</summary>
	public readonly ReqqValue[] Globals;

	/// <summary>
	/// The frames of the running procedure calls, one after another: a call's variables are
	/// <c>Stack[Base + slot]</c>. Grown when a call needs more, so read it again after anything that can
	/// call. Above <see cref="Top"/> it is always cleared, so a new frame starts out null and a returned
	/// one holds on to nothing.
	/// </summary>
	public ReqqValue[] Stack = [];

	/// <summary>Where the running procedure's frame starts in <see cref="Stack"/>.</summary>
	public int Base;

	/// <summary>Where the next frame goes in <see cref="Stack"/>.</summary>
	public int Top;

	/// <summary>Where a leave or iterate is going, while its <see cref="Flow"/> travels outward.</summary>
	public LoopSymbol? FlowLoop;

	/// <summary>Where a jump is going, while its <see cref="Flow"/> travels outward.</summary>
	public LabelSymbol? FlowLabel;

	/// <summary>The value of a <c>return</c> (or top-level <c>exit</c>), on its way to the call it returns from.</summary>
	public ReqqValue ReturnValue;

	/// <summary>
	/// Whether the top level ended with <c>exit</c> rather than <c>return</c>: the same to a script, but a REPL
	/// entry's <c>exit</c> ends the session and its <c>return</c> only the entry (<see cref="ScriptInterpreter.RunEntry"/>).
	/// </summary>
	public bool Exited;

	/// <summary>The statement running, for the place of a run-time error.</summary>
	public BoundStatement? Current;

	/// <summary>How many procedure calls are running on this machine's thread, against <see cref="ReqqException.MaxCallDepth"/>.</summary>
	public ref int Depth => ref Calls.Value;

	/// <summary>
	/// Where <see cref="Depth"/> is kept: a box of its own, which compiled code shares once the run has moved to the IL tier
	/// (<see cref="CompiledScript.Adopt"/>), so both tiers count the calls of the thread together and RQ1003 comes at the
	/// same call however a run moved.
	/// </summary>
	public readonly System.Runtime.CompilerServices.StrongBox<int> Calls = new();

	/// <summary>
	/// What the run traces with (language design §7, <i>Tracing</i>): the run's <see cref="ScriptRun.Tracer"/>, kept
	/// here, so a trace point's check is one load from this and one from it. Null when the program cannot trace,
	/// which then has no trace points to read it.
	/// </summary>
	public ScriptTracer? Tracer;

	/// <summary>What runs an <c>interpret</c> (language design §9); null when the host gave none.</summary>
	public readonly InterpretCode? Interpret;

	/// <summary>
	/// Whether an error gets the place of the statement running: not in code an <c>interpret</c> runs,
	/// whose errors the <c>interpret</c> places (<see cref="Locate"/>).
	/// </summary>
	readonly bool placesErrors = true;

	/// <summary>The thread the run is on: a lambda called on another one runs on a machine of its own (<see cref="ForThisThread"/>).</summary>
	readonly int thread = Environment.CurrentManagedThreadId;

	/// <summary>
	/// The run's machines for other threads, by thread, one each, so the calls on a thread count
	/// together. Only the run's own machine has them. A dictionary, not a <see cref="ThreadLocal{T}"/>:
	/// nothing disposes a machine, and each <c>interpret</c> makes one, so a <see cref="ThreadLocal{T}"/>
	/// per machine piled up for its finalizer. A thread id is reused only once its thread has ended, and
	/// by then its machine has no call running: its depth is 0 and its stack cleared, as a new one's.
	/// </summary>
	System.Collections.Concurrent.ConcurrentDictionary<int, Machine>? otherThreads;

	/// <summary>
	/// The run's own machine: this one, or the one this machine for another thread was made for. A
	/// lambda made on another thread carries that thread's machine, and is still called on the run's
	/// thread with the run's machine, whose calls it counts with, as compiled code counts them.
	/// </summary>
	readonly Machine root;

	/// <summary>The program's source, for the place of a run-time error (<see cref="Locate"/>).</summary>
	readonly SourceText source;

	/// <summary>
	/// The run, as an error thrown in it records it (<see cref="ScriptErrors.Locate"/>), and whether it
	/// has ended: one object for all its machines and for the code its <c>interpret</c>s run, and not a
	/// machine, so an error a host keeps does not keep the run's values alive.
	/// </summary>
	readonly ScriptRun identity;

	/// <summary>
	/// The run's <see cref="ScriptRun.Cancellation"/>, kept here once it has started (<see cref="Watch"/>), so the
	/// check at every loop pass is one load from this and a branch (<see cref="Check"/>).
	/// </summary>
	RunCancellation cancellation;

	/// <summary>
	/// How many more checks (<see cref="Check"/>) until this machine counts as hot (language design §11, <i>Tiering</i>), or
	/// once it is, until it asks again whether the compiled script is ready. Each of a run's machines counts for itself, so the
	/// check costs the same on every thread. In a run that is not tiered none gets hot: its count starts at the most there is and
	/// starts there again each time it runs out (every 2 seconds, at a check a nanosecond).
	/// </summary>
	int heat = int.MaxValue;

	/// <summary>How the run moves to the IL tier, one for all its machines (<see cref="Heat"/>); null for a run that is not tiered.</summary>
	Move? move;

	/// <summary>What a run's machines share of its move to the IL tier: one compile and one compiled script, whichever thread is hot first.</summary>
	/// <remarks>
	/// Everything but <see cref="Compiling"/> is read and written under <see cref="Gate"/>, which a machine takes only when it is hot and
	/// has no script yet, and once more before it uses the one it got: so each thread sees a script that has taken the run over whole.
	/// </remarks>
	sealed class Move(TierUp up, int budget)
	{
		public readonly Lock Gate = new();
		public readonly TierUp Up = up;
		public readonly int Budget = budget;
		public volatile bool Compiling;
		public CompiledScript? Script;
		public bool Adopted;
	}

	/// <summary>
	/// The compiled script the run moves to, once its compile is done and this machine has asked for it
	/// (<see cref="TierUp.Script"/>): from then on the procedure calls on its thread run compiled code (<see cref="Compiled"/>).
	/// Null until then. <see cref="adopted"/> is whether this machine knows that the script has taken the run over.
	/// </summary>
	CompiledScript? moved;
	bool adopted;

	/// <summary>The machine of a run; <paramref name="cancellation"/> is what stops it, when the run shares one (a REPL session's entries), otherwise its own.</summary>
	public Machine(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, int globals, SourceText source, InterpretCode? interpret, RunCancellation? cancellation = null)
	{
		Output = output;
		Culture = culture;
		Arguments = arguments;
		Environments = environments;
		Globals = new ReqqValue[globals];
		Interpret = interpret;
		this.source = source;
		root = this;
		identity = cancellation is null ? new ScriptRun() : new ScriptRun(cancellation);
		this.cancellation = identity.Cancellation;
	}

	/// <summary>
	/// The machine for code an <c>interpret</c> runs (language design §9): variables of its own, the run
	/// of <paramref name="context"/> with its output, culture and arguments, and its calls counted on from
	/// the <c>interpret</c>'s. As that count is never 0, every <c>exit</c> in the code throws, and so ends
	/// the script, from its top level too.
	/// </summary>
	public Machine(InterpretContext context, Delegate[] environments, int globals, SourceText source, InterpretCode? interpret)
	{
		Output = context.Output;
		Culture = context.Culture;
		Arguments = context.Arguments;
		Environments = environments;
		Globals = new ReqqValue[globals];
		Interpret = interpret;
		Depth = context.Depth;
		this.source = source;
		root = this;
		identity = context.Run;
		cancellation = identity.Cancellation;
		Tracer = identity.Tracer;
		placesErrors = false;
	}

	Machine(Machine run)
	{
		Output = run.Output;
		Culture = run.Culture;
		Arguments = run.Arguments;
		Environments = run.Environments;
		Globals = run.Globals;
		Interpret = run.Interpret;
		placesErrors = run.placesErrors;
		source = run.source;
		root = run;
		identity = run.identity;
		cancellation = identity.Cancellation;
		Tracer = run.Tracer;
		move = run.move;
		// Once the run compiles, a new thread's machine asks at its first check: it may move at once.
		if (move is not null)
			heat = move.Compiling ? 1 : move.Budget;
	}

	/// <summary>Gives the run <paramref name="input"/> for its <c>parse pull</c>, which the code of its <c>interpret</c>s reads too (<see cref="ScriptRun.Input"/>).</summary>
	public void Read(TextReader? input) => identity.Input = input;

	/// <summary>Gives the run <paramref name="errors"/> for its <c>warn</c>, which the code of its <c>interpret</c>s writes to too (<see cref="ScriptRun.ErrorOutput"/>).</summary>
	public void Warn(TextWriter? errors) => identity.ErrorOutput = errors;

	/// <summary>Gives the run who to tell of an <c>async</c> call's error that does not end it (<see cref="ScriptRun.AsyncErrorDropped"/>).</summary>
	public void Drop(Action<Exception>? dropped) => identity.AsyncErrorDropped = dropped;

	/// <summary><c>parse pull</c>'s line, from the run's input (<see cref="ScriptRun.Pull"/>).</summary>
	public string? Pull() => identity.Pull();

	/// <summary>The run, which an <c>await</c> waits in (<see cref="Awaiting.Wait"/>).</summary>
	public ScriptRun ThisRun => identity;

	/// <summary><c>trace ?setting</c>, <c>trace ?</c> or a setting without <c>?</c> in a program that can pause (<see cref="ScriptTracer.Set(TraceSetting, TracePause, ScriptRun)"/>).</summary>
	public void SetTrace(TraceSetting setting, TracePause pause) => Tracer!.Set(setting, pause, identity);

	/// <summary>The pause due at a trace point, each line typed at it run by <paramref name="line"/> (<see cref="ScriptTracer.Pause"/>).</summary>
	public void Pause(Action<string> line) => Tracer!.Pause(identity, line);

	/// <summary>
	/// Gives the run <paramref name="tracer"/>, the host's, before it starts; for a program that can trace
	/// (<paramref name="traces"/>) and no tracer from the host, one of its own that writes to its output, starting
	/// <c>off</c>. The run keeps it too, for the code of its <c>interpret</c>s.
	/// </summary>
	public void Trace(ScriptTracer? tracer, bool traces)
	{
		if (tracer is null && traces)
			tracer = new ScriptTracer(Output, Culture);
		identity.Tracer = tracer;
		Tracer = tracer;
	}

	/// <summary>
	/// Gives <paramref name="error"/> this run and the place of the statement running,
	/// <see cref="Current"/>, unless it has them (<see cref="ScriptErrors.Locate"/> keeps the first).
	/// The run is the same for its machines for other threads. In code an <c>interpret</c> runs it is
	/// the run alone, with no place, which the <c>interpret</c> gives the error as it unwinds through it.
	/// Returns false, to be an exception filter that never catches.
	/// </summary>
	public bool Locate(Exception error)
	{
		var (path, line, column) = (source.Path, 0, 0);
		if (placesErrors && Current is { } statement)
		{
			(path, var position) = source.GetPlace(statement.Syntax.Span.Start);
			(line, column) = (position.Line + 1, position.Character + 1);
		}

		ScriptErrors.Locate(error, identity, path, line, column);
		return false;
	}

	/// <summary>What a <c>catch</c> of this run sees of <paramref name="error"/> (<see cref="Raising.Caught"/>).</summary>
	public Exception? Caught(Exception error) => Raising.Caught(error, identity);

	/// <summary>
	/// The <c>exit</c> or error of this run that .NET code wrapped <paramref name="error"/> around (<see cref="ScriptErrors.Unwrap"/>); null for
	/// none. The filter of the top level's catch of it: an <c>exit</c> that <c>Parallel.For</c> wrapped takes back its ask to end, as
	/// <see cref="Ends"/> does, before the run's <c>finally</c> blocks run (<see cref="ScriptRun.ExitCaught"/>).
	/// </summary>
	public Exception? Unwrap(Exception error) => ScriptErrors.Unwrap(error, identity) is { } inner && (inner is not ScriptExit || identity.ExitCaught()) ? inner : null;

	/// <summary>Marks the run as ended, once its top level has returned, however it ended (<see cref="Exiting"/>).</summary>
	public void End() => identity.End();

	/// <summary>Lets <paramref name="cancellationToken"/> cancel the run (<see cref="ScriptRun.Watch"/>).</summary>
	public void Watch(CancellationToken cancellationToken)
	{
		identity.Watch(cancellationToken);
		cancellation = identity.Cancellation;
	}

	/// <summary>
	/// Starts <paramref name="tierUp"/> once the run has made <paramref name="budget"/> checks (<see cref="Check"/>) on one of its
	/// threads, the heat of a tiered run (language design §11, <i>Tiering</i>), and from then on asks it now and then for the
	/// compiled script to move to. Called on the run's own machine, before it starts; the machines for its <c>async</c> calls and
	/// for lambdas called on other threads count for themselves, and each moves by itself: the main body may wait at an
	/// <c>await</c> meanwhile, and makes no checks there.
	/// </summary>
	public void Heat(int budget, TierUp tierUp)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
		heat = budget;
		move = new Move(tierUp, budget);
	}

	/// <summary>
	/// The compiled script this thread of the run has moved to, which its procedure calls now go to (<see cref="CompiledScript.Call"/>),
	/// and the loops that can move, at their next pass (<see cref="CompiledScript.Resume"/>); null while it has not. The script takes
	/// the run into itself (<see cref="CompiledScript.Adopt"/>) once, at the first call or pass of any thread that goes to it, not at
	/// the check that found it ready: those are sure to come after the top level has made its cells, which the script takes over.
	/// </summary>
	public CompiledScript? Compiled()
	{
		var script = moved;
		if (script is not null && !adopted)
			Adopt(script);
		return script;
	}

	/// <summary>Has <paramref name="script"/> take over the run, unless another of its threads had it do so: the run's own machine's count and thread, whichever thread asks.</summary>
	void Adopt(CompiledScript script)
	{
		lock (move!.Gate)
		{
			if (!move.Adopted)
			{
				var run = root;
				script.Adopt(identity, run.Tracer, run.thread, run.Calls, () => run.ForThisThread().Calls, Globals);
				move.Adopted = true;
			}
		}

		adopted = true;
	}

	/// <summary>
	/// Throws <see cref="ReqqCanceledException"/> once the host has cancelled the run (<see cref="ScriptRun.Check"/>): at
	/// every loop pass, <c>jump</c>, call, <c>interpret</c> and <c>exit</c>. Counts the run's heat too (<see cref="Heat"/>):
	/// these are the places where interpreted work repeats.
	/// </summary>
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
	public void Check()
	{
		if (cancellation.Due)
			identity.Stopping();
		if (--heat == 0)
			GotHot();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	void GotHot()
	{
		heat = int.MaxValue;
		if (move is null || moved is not null)
			return;
		lock (move.Gate)
		{
			if (!move.Compiling)
			{
				move.Compiling = true;
				move.Up.Start();
			}

			moved = move.Script ??= move.Up.Script(Output, Culture, Arguments, Environments, Interpret);
		}

		if (moved is null)
			heat = Math.Max(move.Up.AskEvery, 1);
	}

	/// <summary>The <c>exit</c> of this run with <paramref name="value"/>, to throw; RQ1008 once the run has ended (<see cref="ScriptRun.Exiting"/>).</summary>
	public Exception Exiting(ReqqValue value)
	{
		// exit checks too: an exit in a finally would otherwise end a cancelled run as if it had not been, its error dropped.
		Check();
		return identity.Exiting(value);
	}

	/// <summary>What the code of an <c>interpret</c> gets from this run, its calls counted from <paramref name="depth"/> (<see cref="InterpretContext"/>).</summary>
	public InterpretContext Interpreting(int depth) =>
		new(Output, Culture, Arguments, identity, depth);

	/// <summary>Whether <paramref name="exit"/> is this run's, which ends it (<see cref="ScriptExit.Ends"/>): the filter of the top level's catch of it, which takes back an ask to end (<see cref="ScriptRun.ExitCaught"/>).</summary>
	public bool Ends(ScriptExit exit) => exit.Ends(identity) && identity.ExitCaught();

	/// <summary>
	/// RQ1003 for a lambda's call, recorded as this run's but with no place: as compiled code counts
	/// it, before the lambda's own filter, so the statement that called out places it, whichever run
	/// that is in (#12).
	/// </summary>
	public ReqqException CallTooDeep()
	{
		var error = ReqqErrors.CallTooDeep();
		ScriptErrors.Locate(error, identity, source.Path, 0, 0);
		return error;
	}

	/// <summary>
	/// The machine for a lambda of this run called on the current thread: this one on the run's own
	/// thread, otherwise the one for the current thread, made at its first call there, with a stack
	/// and a call depth of its own; it shares the top level's variables and the output, as a C#
	/// lambda on another thread shares what it captured (.NET interop §2).
	/// </summary>
	public Machine ForThisThread()
	{
		var run = root;
		return Environment.CurrentManagedThreadId == run.thread ? run : run.ForOtherThread();
	}

	/// <summary>
	/// This run's machine for the current thread, which is not the run's own. A method of its own: the
	/// lambda's closure, written in <see cref="ForThisThread"/>, was made at every call of it, 24 bytes
	/// for every lambda call on the run's own thread too (#6).
	/// </summary>
	Machine ForOtherThread()
	{
		if (otherThreads is null)
			Interlocked.CompareExchange(ref otherThreads, new(), null);
		return otherThreads.GetOrAdd(Environment.CurrentManagedThreadId, static (_, run) => new Machine(run), this);
	}

	/// <summary>Takes <paramref name="size"/> slots at <see cref="Top"/> for a frame, and returns where they start.</summary>
	public int Push(int size)
	{
		var frame = Top;
		var top = frame + size;
		if (top > Stack.Length)
			Array.Resize(ref Stack, Math.Max(top, Math.Max(Stack.Length * 2, 64)));
		Top = top;
		return frame;
	}

	/// <summary>Gives back the frame <see cref="Push"/> took, cleared.</summary>
	public void Pop(int frame, int size)
	{
		Stack.AsSpan(frame, size).Clear();
		Top = frame;
	}
}
