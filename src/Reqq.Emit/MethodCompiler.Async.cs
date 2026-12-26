using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Emit;

// Async bodies as state machines (.NET interop §3, slice 5c). Compiled code starts an async procedure or the body of a
// 'lam async' as a machine (ScriptBuilder.MachineOf) instead of the lambda the binder lowers the call to, and the body is
// a step: a method of the script that runs it from the start, or from the await it stopped at, to its end or its next
// real wait. There the step stores the body's variables in the machine's fields and returns; the next loads them back
// and goes on from that await. As a loop's compiled entry (MethodCompiler.Loops) moves a frame's variables in and out,
// the body itself keeps them in locals, as any method does.
//
// An await gives up the thread wherever it is in an expression (MethodCompiler.Ahead, slice 5c2), also in a try, a catch,
// a 'do using' and a 'do over': a step stops in a protected block by leaving it, its finally bodies skipped (stopping), and
// the next goes back in through each block's start, as IL cannot branch into one (BeginRegion). A finally that awaits runs
// after its block, as C# runs one (EmitAwaitingFinally), so it can stop there too. Only an await in a catch's when filter,
// which runs while the error is thrown, blocks the step's thread, as in 5b (Awaiting.Wait), which hands the caller back all
// the same.
sealed partial class MethodCompiler
{
	/// <summary>In a step of an async body's state machine, that machine; null in any other method.</summary>
	MachineBuilder? machine;

	/// <summary>Whether a parameter is the method's argument: not in a loop's entry, nor in a step, where it is a local.</summary>
	bool ParametersAreArguments => entry is null && machine is null;

	/// <summary>Where the step goes on after each await it stopped at, by its state less 1.</summary>
	readonly List<Label> resumes = [];

	/// <summary>Where a step that stops stores the variables and returns.</summary>
	Label save;

	/// <summary>
	/// How many places the statement being emitted is in where no await gives up the thread: a <c>catch</c>'s filter, which runs
	/// while the error is thrown, and a <c>finally</c> that runs as one (one that awaits runs after its block instead,
	/// <see cref="EmitAwaitingFinally"/>, so this guards only what the binder does not count as an <c>await</c> there).
	/// </summary>
	int unsuspendable;

	/// <summary>The protected blocks around what is being emitted that the step can stop in, innermost last (<see cref="BeginRegion"/>).</summary>
	readonly List<Region> regions = [];

	/// <summary>
	/// Set by a step that goes on after an await, until it is at that await: each protected block it passes on the way in then
	/// branches to its dispatch, not its first statement. Not kept in the machine: the step that goes on sets it.
	/// </summary>
	LocalBuilder resuming = null!;

	/// <summary>Set by a step that stops in a protected block: each <c>finally</c> on the way out skips its body. Never kept.</summary>
	LocalBuilder stopping = null!;

	/// <summary>
	/// A protected block a step can stop in: the label before it, which a step going on jumps to, as IL cannot branch into a
	/// protected block; its dispatch, where that step goes on to the await or to the entry of the block around it inside; and those,
	/// by state.
	/// </summary>
	sealed class Region(Label entry, Label dispatch, Label end)
	{
		public Label Entry { get; } = entry;
		public Label Dispatch { get; } = dispatch;
		public Label End { get; } = end;
		public List<(int State, Label Target)> Inner { get; } = [];
	}

	/// <summary>The number the last statement marked stored, which a step that goes on after an await stores again.</summary>
	int lastMark;

	/// <summary>
	/// The step of <paramref name="machine"/>, a method <c>bool ([closure,] machine)</c> of the script, into <paramref name="il"/>;
	/// without its trace points when not <paramref name="tracing"/>.
	/// </summary>
	public static void CompileStep(ScriptBuilder script, MachineBuilder machine, ILGenerator il, bool tracing = true)
	{
		var body = machine.Body;
		var compiler = new MethodCompiler(script, il, body, ScriptBuilder.ReturnTypeOf(body)) { machine = machine, tracing = tracing };
		compiler.CompileStepBody();
	}

	/// <summary>
	/// The step: counted as a call, from its first statement or from the await <see cref="AsyncCalls.Machine{T}.State"/> says,
	/// with the variables taken from the machine's fields; in a <c>try</c> whose filter places an error as
	/// <see cref="CompileBody"/>'s does. It returns true at the body's end, its value stored, and false when it stops at an await.
	/// </summary>
	void CompileStepBody()
	{
		var m = machine!;
		var body = procedure!;
		Hide();
		save = il.DefineLabel();
		// Declared directly, not kept (Declare): each step starts them afresh.
		resuming = il.DeclareLocal(typeof(bool));
		stopping = il.DeclareLocal(typeof(bool));
		var restore = il.DefineLabel();
		var suspended = il.DefineLabel();

		// Every variable of the body in a local, declared before the body is emitted, so the steps store and load them all;
		// the parameters' in the machine's fields the start stored them in.
		var held = new List<(LocalBuilder Local, System.Reflection.FieldInfo Field)>();
		foreach (var variable in body.Variables)
		{
			if (variable.IsCaptured || script.FieldOf(variable) is not null)
				continue;
			var field = variable is ParameterSymbol parameter
				? m.Parameters[body.Parameters.IndexOf(parameter)]
				: m.Field(variable, ClrTypeOf(variable.Type!));
			held.Add((LocalOf(variable), field));
		}

		// The calls the interpreter counts on the body's thread: a procedure's two, the lambda the binder starts and the
		// procedure that lambda calls (BodyBinder.Async), and a 'lam async' body's one, itself. RQ1003 then comes at the same
		// depth on both tiers.
		var frames = body is LambdaSymbol ? 1 : 2;
		var first = il.DefineLabel();
		var counted = il.DefineLabel();
		il.Emit(OpCodes.Ldarg, m.MachineArgument);
		il.Emit(OpCodes.Ldfld, m.State);
		il.Emit(OpCodes.Brfalse, first);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldc_I4, frames);
		il.Emit(OpCodes.Call, Members.Reenter);
		il.Emit(OpCodes.Br, counted);
		il.MarkLabel(first);
		// The first step is the call, counted and checked as the interpreter's calls are, in turn.
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldc_I4, frames);
		il.Emit(OpCodes.Call, Members.EnterFrames);
		il.MarkLabel(counted);

		il.BeginExceptionBlock();
		il.BeginExceptionBlock();
		il.Emit(OpCodes.Ldarg, m.MachineArgument);
		il.Emit(OpCodes.Ldfld, m.State);
		il.Emit(OpCodes.Brtrue, restore);
		foreach (var parameter in body.Parameters)
		{
			if (parameter.IsCaptured)
				continue;
			il.Emit(OpCodes.Ldarg, m.MachineArgument);
			il.Emit(OpCodes.Ldfld, m.Parameters[body.Parameters.IndexOf(parameter)]);
			il.Emit(OpCodes.Stloc, LocalOf(parameter));
		}

		MakeBoxes();
		var boxed = new List<(LocalBuilder Local, System.Reflection.FieldInfo Field)>();
		foreach (var (variable, local) in boxes)
			boxed.Add((local, m.Field(variable, local.LocalType)));
		var declared = locals.Count;

		EmitBlock(body.Body);
		il.Emit(OpCodes.Leave, end);
		Hide();

		if (locals.Count != declared)
			throw new InvalidOperationException($"The async body {body.Name} uses a variable that is not among its own.");

		// What the body keeps in locals while it waits: its variables, in the fields that hold them (the parameters' in those the
		// start stored them in), and the compiler's own locals (what ran ahead of a statement, an enumerator, a caught error), each in
		// a field of its own. A ref struct (an interpolation's handler) cannot be a field, and is never alive across an await: what
		// runs ahead runs before it is made.
		var kept = new List<(LocalBuilder Local, System.Reflection.FieldInfo Field)>(held.Concat(boxed));
		var named = new HashSet<LocalBuilder>(kept.Select(k => k.Local));
		foreach (var local in declaredLocals)
			if (!named.Contains(local) && !local.LocalType.IsByRefLike)
				kept.Add((local, m.Field(local)));

		// A later step: the variables back, and on from the await it stopped at.
		il.MarkLabel(restore);
		foreach (var (local, field) in kept)
		{
			il.Emit(OpCodes.Ldarg, m.MachineArgument);
			il.Emit(OpCodes.Ldfld, field);
			il.Emit(OpCodes.Stloc, local);
		}

		// No await that stops, no switch: an empty one is no IL a reader takes, and no state but 0 can come.
		if (resumes.Count > 0)
		{
			il.Emit(OpCodes.Ldc_I4_1);
			il.Emit(OpCodes.Stloc, resuming);
			il.Emit(OpCodes.Ldarg, m.MachineArgument);
			il.Emit(OpCodes.Ldfld, m.State);
			il.Emit(OpCodes.Ldc_I4_1);
			il.Emit(OpCodes.Sub);
			il.Emit(OpCodes.Switch, resumes.ToArray());
		}

		il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)!);
		il.Emit(OpCodes.Throw);

		// A step that stops: the variables kept for the next.
		il.MarkLabel(save);
		foreach (var (local, field) in kept)
		{
			il.Emit(OpCodes.Ldarg, m.MachineArgument);
			il.Emit(OpCodes.Ldloc, local);
			il.Emit(OpCodes.Stfld, field);
		}

		il.Emit(OpCodes.Leave, suspended);

		il.BeginExceptFilterBlock();
		var error = Declare(typeof(object));
		il.Emit(OpCodes.Stloc, error);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldloc, error);
		il.Emit(OpCodes.Ldloc, current);
		il.Emit(OpCodes.Call, Members.Locate);
		// The filter always says no, so its handler never runs; IL still needs one.
		il.BeginCatchBlock(null!);
		il.Emit(OpCodes.Pop);
		il.Emit(OpCodes.Rethrow);
		il.EndExceptionBlock();
		il.BeginFinallyBlock();
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldc_I4, frames);
		il.Emit(OpCodes.Call, Members.ExitFrames);
		il.EndExceptionBlock();

		il.MarkLabel(end);
		if (result is not null)
		{
			il.Emit(OpCodes.Ldarg, m.MachineArgument);
			il.Emit(OpCodes.Ldloc, result);
			// A dynamic value as the object a Task of object gives, as a lambda's Invoke gives it (ScriptBuilder.LambdaOf).
			if (result.LocalType != m.Result.FieldType)
			{
				il.Emit(OpCodes.Stloc, result);
				il.Emit(OpCodes.Ldloca, result);
				il.Emit(OpCodes.Call, Members.ToObject);
			}

			il.Emit(OpCodes.Stfld, m.Result);
		}

		il.Emit(OpCodes.Ldc_I4_1);
		il.Emit(OpCodes.Ret);
		il.MarkLabel(suspended);
		il.Emit(OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Ret);
	}

	/// <summary>
	/// Stops the step at an await, its state stored: to where it stores the variables and returns, with nothing on the stack.
	/// From a protected block it leaves, with <see cref="stopping"/> set, so that no <c>finally</c> on the way runs its body:
	/// the block is not over, and the next step goes on in it.
	/// </summary>
	void EmitStop()
	{
		if (regions.Count == 0)
		{
			il.Emit(OpCodes.Br, save);
			return;
		}

		il.Emit(OpCodes.Ldc_I4_1);
		il.Emit(OpCodes.Stloc, stopping);
		il.Emit(OpCodes.Leave, save);
	}

	/// <summary>
	/// The state the next await is given, and the label it goes on at, <paramref name="resume"/>: the step's dispatch takes it to
	/// the entry of the outermost protected block around it, whose dispatch takes it on inside, until the innermost takes it there.
	/// </summary>
	int AddResume(Label resume)
	{
		var state = resumes.Count + 1;
		var target = resume;
		for (var i = regions.Count - 1; i >= 0; i--)
		{
			regions[i].Inner.Add((state, target));
			target = regions[i].Entry;
		}

		resumes.Add(target);
		return state;
	}

	/// <summary>
	/// Begins a protected block: in a step that can stop in it, after the label a step going on jumps to, and with the branch to its
	/// dispatch as its first instruction. Returns the block's end label, as <see cref="ILGenerator.BeginExceptionBlock"/> does.
	/// </summary>
	Label BeginRegion()
	{
		if (!CanStop)
			return il.BeginExceptionBlock();
		var entry = il.DefineLabel();
		il.MarkLabel(entry);
		Hide();
		var end = il.BeginExceptionBlock();
		var region = new Region(entry, il.DefineLabel(), end);
		il.Emit(OpCodes.Ldloc, resuming);
		il.Emit(OpCodes.Brtrue, region.Dispatch);
		regions.Add(region);
		return end;
	}

	/// <summary>
	/// Ends the protected body begun with <see cref="BeginRegion"/>, whose flow has left it or does now: then its dispatch, which a
	/// step going on in it reaches from its first instruction, still inside it.
	/// </summary>
	void EndRegion(Label end)
	{
		if (regions.Count == 0 || regions[^1].End != end)
			return;
		var region = regions[^1];
		regions.RemoveAt(regions.Count - 1);
		il.Emit(OpCodes.Leave, end);
		il.MarkLabel(region.Dispatch);
		Hide();
		if (region.Inner.Count > 0)
		{
			var wrong = il.DefineLabel();
			var table = new Label[region.Inner[^1].State];
			Array.Fill(table, wrong);
			foreach (var (state, target) in region.Inner)
				table[state - 1] = target;
			il.Emit(OpCodes.Ldarg, machine!.MachineArgument);
			il.Emit(OpCodes.Ldfld, machine.State);
			il.Emit(OpCodes.Ldc_I4_1);
			il.Emit(OpCodes.Sub);
			il.Emit(OpCodes.Switch, table);
			il.MarkLabel(wrong);
		}

		il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)!);
		il.Emit(OpCodes.Throw);
	}

	/// <summary>
	/// The start of a <c>finally</c> a step can leave by stopping (<see cref="EmitStop"/>): its body skipped then, to the label
	/// returned, which the caller marks at the end of the <c>finally</c>. Null where no step stops.
	/// </summary>
	Label? SkipWhenStopping()
	{
		if (machine is null)
			return null;
		var skip = il.DefineLabel();
		il.Emit(OpCodes.Ldloc, stopping);
		il.Emit(OpCodes.Brtrue, skip);
		return skip;
	}

	/// <summary>
	/// The start of an async body (<see cref="BoundAsyncStart"/>) as its state machine: made with the run, the script, and the
	/// closure of a lambda's body or the procedure's arguments, then started, which gives its task.
	/// </summary>
	void EmitStart(BoundAsyncStart starts)
	{
		var m = script.MachineOf(starts.Procedure ?? starts.Body);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Call, Members.ThisRun);
		il.Emit(OpCodes.Newobj, m.Constructor);
		il.Emit(OpCodes.Dup);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Stfld, m.Script);
		if (m.Closure is { } closure)
		{
			il.Emit(OpCodes.Dup);
			EmitClosure(starts.Body);
			il.Emit(OpCodes.Stfld, closure);
		}

		for (var i = 0; i < starts.Arguments.Length; i++)
		{
			il.Emit(OpCodes.Dup);
			Emit(starts.Arguments[i]);
			il.Emit(OpCodes.Stfld, m.Parameters[i]);
		}

		il.Emit(OpCodes.Callvirt, m.Start);
	}
}
