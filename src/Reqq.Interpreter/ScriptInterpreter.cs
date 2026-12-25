using System.Globalization;
using System.Runtime.CompilerServices;
using Reqq.Runtime;
using Reqq.Semantics.Binding;

namespace Reqq.Interpreter;

/// <summary>
/// The interpreter tier: runs a <see cref="BoundProgram"/> without generating code (language design
/// §11), so it also runs where dynamic code cannot.
/// </summary>
/// <remarks>
/// <para>
/// A program is first turned into closures, one per node of its bound tree (<see cref="ClosureCompiler"/>).
/// What the tree already says (which operator, on what type, checked or not, whether a variable is the
/// top level's) is settled then, once, so running a node is its work alone. The closures are kept as
/// long as the program is, and hold nothing of a run: a <see cref="Machine"/> does.
/// </para>
/// <para>
/// Every variable lives in a <see cref="ReqqValue"/> slot: the top level's in one array, each call's
/// in a frame of one stack per run, so a call allocates nothing. A procedure reaches the top-level
/// variables it exposes through the top level's array, so <c>expose</c> shares storage without boxes.
/// </para>
/// <para>
/// A statement returns a <see cref="Flow"/> that says how control leaves it: <c>leave</c>,
/// <c>iterate</c>, <c>jump</c> and <c>return</c> are statuses passed outward until the loop, block or
/// call they target takes them. Only <c>exit</c> inside a procedure call, which ends the script from
/// however deep, is an exception; at the top level it is a <c>return</c>.
/// </para>
/// <para>
/// Whether arithmetic is checked comes from each operator and conversion (<c>IsChecked</c> on the
/// bound node), as the IL tier reads it: the binder gives each the file's <c>#checked</c> (numeric
/// model §6). A program's <c>#culture</c> (<see cref="BoundProgram.Culture"/>) takes the place of the
/// culture the host gives the run, as the IL tier's does.
/// </para>
/// </remarks>
public static class ScriptInterpreter
{
	static readonly ConditionalWeakTable<BoundProgram, Code> Programs = new();

	/// <summary>
	/// Runs <paramref name="program"/>, writing what it says to <paramref name="output"/> and
	/// formatting with <paramref name="culture"/>, with <paramref name="arguments"/> for
	/// <c>parse arg</c> (none when null) and the handlers of the <c>address</c> environments it uses
	/// in <paramref name="environments"/>, in the order of <see cref="BoundProgram.Environments"/>. Returns the value of its <c>exit</c> (or top-level
	/// <c>return</c>), null when it has none. A run-time error is thrown with its place: a
	/// <see cref="ReqqException"/>, or the .NET exception C# would have thrown
	/// (<see cref="ScriptErrors.Locate"/>).
	/// </summary>
	/// <remarks>
	/// <paramref name="interpret"/> runs its <c>interpret</c>s (language design §9); a program that has one
	/// fails there when it is null. <paramref name="cancellationToken"/> cancels the run at its next loop
	/// pass, <c>jump</c>, call or <c>interpret</c>, and before it starts when it is already cancelled.
	/// A tiered run (language design §11, <i>Tiering</i>) is hot once it has made <paramref name="heat"/> of those checks:
	/// <paramref name="tierUp"/> starts compiling it then, and once the compile is done the run's procedure calls go to the
	/// compiled code. For that, <paramref name="program"/> must have been bound to move (<see cref="BoundProgram.MayMove"/>).
	/// <paramref name="threads"/> are where the bodies of its <c>async</c> calls run (<see cref="ScriptRun.Threads"/>); with none,
	/// each runs to its end on its caller's thread. The run waits for them before it ends (<see cref="ScriptRun.FinishCalls"/>).
	/// </remarks>
	/// <exception cref="InvalidOperationException">The program has compile-time errors.</exception>
	/// <exception cref="ArgumentException"><paramref name="environments"/> has fewer handlers than the program uses, or there is a
	/// <paramref name="tierUp"/> and the program was not bound to move.</exception>
	/// <exception cref="ReqqCanceledException">The run was cancelled, with the place it had got to.</exception>
	public static ReqqValue Run(BoundProgram program, TextWriter output, CultureInfo culture, string[]? arguments = null, Delegate[]? environments = null, InterpretCode? interpret = null, CancellationToken cancellationToken = default, ScriptTracer? tracer = null, int heat = 0, TierUp? tierUp = null, TextReader? input = null, ScriptThreadSource? threads = null, TextWriter? errors = null, Action<Exception>? dropped = null)
	{
		if (program.HasErrors)
			throw new InvalidOperationException("A program with errors cannot run.");
		// Its compiled script has no way in for the run (CompiledScript.Call), and its variables are not in the cells it takes over.
		if (tierUp is not null && !program.MayMove)
			throw new ArgumentException("A run can move to the IL tier only when its program was bound to move (Binder.BindTiered).", nameof(tierUp));

		var main = Programs.GetValue(program, ClosureCompiler.Compile);
		var machine = new Machine(output, program.Culture ?? culture, arguments ?? [], Environments(program, environments), program.Variables.Length, program.Syntax.Source, interpret);
		machine.ThisRun.Threads = threads;
		machine.Trace(tracer, program.NeedsTracer);
		machine.Read(input);
		machine.Warn(errors);
		machine.Drop(dropped);
		// Heat before Watch, as Heat may throw: nothing between Watch and the try may, or End would not lower the thread's
		// count of main bodies (ScriptRun.MainBodyHere).
		if (tierUp is not null)
			machine.Heat(heat, tierUp);
		machine.Watch(cancellationToken);
		try
		{
			machine.Check();
			var value = main(machine) == Flow.Return ? machine.ReturnValue : ReqqValue.Null;
			// The run waits for its async calls; one nobody awaited may end it with its error or exit (.NET interop §3, 5b).
			if (!machine.Exited)
				FinishCalls(machine, program);
			return value;
		}
		catch (ScriptExit exit) when (machine.Ends(exit))
		{
			// This run's own: a lambda of another run that a host called here ends that run, not this one (#12).
			return exit.Value;
		}
		catch (Exception error) when (machine.Locate(error))
		{
			throw; // never: Locate is a filter that says no
		}
		catch (Exception error) when (machine.Unwrap(error) is { } inner)
		{
			// exit or an error in a lambda that .NET code wrapped (List.Sort): the lambda's own filter gave the error its place.
			return ScriptErrors.Finish(inner);
		}
		finally
		{
			// After an exit or an error of the main body, which wins: the calls still finish before the run ends.
			machine.ThisRun.WaitForCalls();
			// A lambda a host kept and calls later cannot exit any more (RQ1008).
			machine.End();
		}
	}

	/// <summary>
	/// <see cref="ScriptRun.FinishCalls"/> at the end of <paramref name="program"/>'s main body, its last statement, where the
	/// IL tier places a cancellation of the wait too (<c>ScriptBuilder</c>): the last statement run would differ between them.
	/// </summary>
	static void FinishCalls(Machine machine, BoundProgram program)
	{
		if (program.MainEnd is not { } end)
		{
			machine.ThisRun.FinishCalls(program.Syntax.Source.Path, 0, 0);
			return;
		}

		var (path, position) = program.Syntax.Source.GetPlace(end.Span.Start);
		machine.ThisRun.FinishCalls(path, position.Line + 1, position.Character + 1);
	}

	/// <summary>
	/// Runs <paramref name="program"/>, the code of an <c>interpret</c>, in the run of
	/// <paramref name="context"/> (language design §9), with the handlers of the <c>address</c>
	/// environments it uses in <paramref name="environments"/>. Nothing is caught here: its <c>exit</c>
	/// ends the script, and its errors, recorded as the run's but with no place, get the place of the
	/// <c>interpret</c> as they unwind through it. A <c>return</c> at its top level ends the code alone.
	/// <paramref name="given"/> are the cells of the variables the <c>interpret</c>'s lists give it, which
	/// it shares (<see cref="Binder.BindInterpreted"/>), and <paramref name="interpret"/> runs the
	/// <c>interpret</c>s of the code itself.
	/// </summary>
	/// <exception cref="InvalidOperationException">The program has compile-time errors.</exception>
	/// <exception cref="ArgumentException"><paramref name="environments"/> has fewer handlers than the program uses.</exception>
	public static void RunInterpreted(BoundProgram program, Delegate[] environments, InterpretContext context, VariableCell[] given, InterpretCode? interpret)
	{
		if (program.HasErrors)
			throw new InvalidOperationException("A program with errors cannot run.");

		var main = Programs.GetValue(program, ClosureCompiler.Compile);
		// The code formats in the script's culture unless it names its own.
		if (program.Culture is { } own)
			context = new InterpretContext(context.Output, own, context.Arguments, context.Run, context.Depth);
		var machine = new Machine(context, Environments(program, environments), program.Variables.Length, program.Syntax.Source, interpret);
		// The run's tracer, shared with the script; one of the run's own when a host's context came without.
		machine.Trace(context.Run.Tracer, program.Traces);
		// The given variables are the code's first, in the order of the list that gives them (Binder.BindInterpreted).
		for (var i = 0; i < given.Length; i++)
			machine.Globals[i] = ReqqValue.FromReference(given[i]);
		main(machine);
	}

	/// <summary>
	/// Runs a REPL entry (language design §13), bound by <see cref="Binder.BindEntry"/>: with the session's
	/// variables, <paramref name="given"/>, in its first slots, on a machine of its own that writes to
	/// <paramref name="output"/>. When the run ends, an error included, <paramref name="cells"/> (one per
	/// variable of the program) gets the cell of each variable the entry defines
	/// (<see cref="BoundProgram.EntryVariables"/>), so what it assigned before an error is kept.
	/// </summary>
	/// <returns>Whether the entry ran <c>exit</c>, which ends the session; its value is <paramref name="exitValue"/>.</returns>
	/// <exception cref="InvalidOperationException">The program has errors.</exception>
	/// <remarks>
	/// <paramref name="cancellation"/> is the session's, shared by all its entries, and watches
	/// <paramref name="cancellationToken"/> while this entry runs: a lambda an earlier entry made is
	/// stopped with this one (<see cref="RunCancellation"/>).
	/// </remarks>
	/// <exception cref="ReqqCanceledException"><paramref name="cancellationToken"/> cancelled the entry, as it cancels a run (<see cref="Run"/>).</exception>
	public static bool RunEntry(BoundProgram program, TextWriter output, CultureInfo culture, Delegate[]? environments, VariableCell[] given, VariableCell?[] cells, InterpretCode? interpret, RunCancellation cancellation, ScriptTracer? tracer, CancellationToken cancellationToken, TextReader? input, TextWriter? errors, ScriptThreadSource? threads, Action<Exception>? dropped, out ReqqValue exitValue)
	{
		if (program.HasErrors)
			throw new InvalidOperationException("A program with errors cannot run.");

		var main = Programs.GetValue(program, ClosureCompiler.Compile);
		var machine = new Machine(output, program.Culture ?? culture, [], Environments(program, environments), program.Variables.Length, program.Syntax.Source, interpret, cancellation);
		machine.ThisRun.Threads = threads;
		// The session's tracer, whose setting an entry leaves for the entries after it.
		machine.Trace(tracer, program.NeedsTracer);
		machine.Read(input);
		machine.Warn(errors);
		machine.Drop(dropped);
		for (var i = 0; i < given.Length; i++)
			machine.Globals[i] = ReqqValue.FromReference(given[i]);
		exitValue = ReqqValue.Null;
		machine.Watch(cancellationToken);
		try
		{
			machine.Check();
			// return at the top level ends the entry, as it ends interpreted code: only exit ends the session.
			main(machine);
			// As in Run: the entry waits for its async calls.
			if (!machine.Exited)
				FinishCalls(machine, program);
			exitValue = machine.Exited ? machine.ReturnValue : ReqqValue.Null;
			return machine.Exited;
		}
		catch (ScriptExit exit) when (machine.Ends(exit))
		{
			exitValue = exit.Value;
			return true;
		}
		catch (Exception error) when (machine.Locate(error))
		{
			throw; // never: Locate is a filter that says no
		}
		catch (Exception error) when (machine.Unwrap(error) is { } inner)
		{
			// As in Run: exit or an error in a lambda that .NET code wrapped.
			exitValue = ScriptErrors.Finish(inner);
			return true;
		}
		finally
		{
			// The main closure puts each one in a cell when it starts (ClosureCompiler.Compile).
			machine.ThisRun.WaitForCalls();
			// One that was to replace a session variable and was never assigned replaces nothing.
			foreach (var variable in program.EntryVariables)
				cells[variable.Slot] = machine.Globals[variable.Slot].AsReference is VariableCell cell and not ReplacingCell { IsAssigned: false } ? cell : null;
			machine.End();
		}
	}

	/// <summary>The run's handlers, checked before it starts rather than failing at its first command.</summary>
	static Delegate[] Environments(BoundProgram program, Delegate[]? environments)
	{
		environments ??= [];
		if (environments.Length < program.Environments.Length)
			throw new ArgumentException($"The program sends commands to {program.Environments.Length} environment(s) ({string.Join(", ", program.Environments)}), and {environments.Length} handler(s) were given.", nameof(environments));
		return environments;
	}
}
