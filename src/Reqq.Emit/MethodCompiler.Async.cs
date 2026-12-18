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
// An await gives up the thread wherever it is in an expression (MethodCompiler.Ahead, slice 5c2), outside any try, catch,
// finally, 'do using' and 'do over'. Any other blocks the step's thread, as in 5b (Awaiting.Wait), which hands the caller back
// all the same.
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

	/// <summary>How many protected blocks and walks the statement being emitted is in: no await there gives up the thread.</summary>
	int unsuspendable;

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
		save = il.DefineLabel();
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
	/// </summary>
	void EmitStop() => il.Emit(OpCodes.Br, save);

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
