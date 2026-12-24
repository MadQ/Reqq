using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Emit;

// A loop's compiled entry (language design §11, Tiering, slice 3): the code an interpreted run moves to at a pass of a
// loop that can move (MovableLoop), which runs the rest of that loop. It is a method of the script of its own, with the
// frame's variables as its locals: it takes them from the interpreter's slots, and gives them back however the loop ends
// but by an error, with a number for how it ended (CompiledScript.Resume). In it, a parameter is a local like any other
// variable, and a top-level variable in a cell is the script's field, which it took over when the run moved. A procedure's
// variable in a cell stays in that cell, which the entry takes from its slot (slice 3b), and so do the variables a lambda
// shares with the code around it, whose cells are in the last slot of its frame.
sealed partial class MethodCompiler
{
	/// <summary>In a loop's compiled entry (<see cref="CompileLoopEntry"/>), that loop; null in any other method.</summary>
	MovableLoop? entry;

	/// <summary>
	/// The entry of <paramref name="loop"/>, a method <c>int (ReqqValue[] slots, int frame, out ReqqValue returned)</c>
	/// (<see cref="CompiledScript.Resume"/>); without its trace points when not <paramref name="tracing"/>.
	/// </summary>
	public static void CompileLoopEntry(ScriptBuilder script, ILGenerator il, MovableLoop loop, bool tracing = true)
	{
		var compiler = new MethodCompiler(script, il, loop.Owner, typeof(int)) { tracing = tracing, entry = loop };
		compiler.CompileEntry();
	}

	/// <summary>
	/// The frame's variables taken, the loop from the test of the pass it moved at, in a <c>try</c> whose filter places an
	/// error as <see cref="CompileBody"/>'s does, and the variables given back. A loop's entry is not a call: it counts none.
	/// </summary>
	void CompileEntry()
	{
		var loop = entry!;
		// Twice through, in and out: materialized once.
		VariableSymbol[] variables = [.. loop.FrameVariables(script.Program)];
		il.Emit(OpCodes.Ldarg_3);
		il.Emit(OpCodes.Initobj, typeof(ReqqValue));
		foreach (var variable in variables)
		{
			EmitSlotAddress(variable);
			il.Emit(OpCodes.Ldobj, typeof(ReqqValue));
			il.Emit(OpCodes.Call, Members.Argument.MakeGenericMethod(ClrTypeOf(variable.Type!)));
			il.Emit(OpCodes.Stloc, LocalOf(variable));
		}

		// The cells of its own shared variables, as they are: lambdas the interpreter made before the move share them.
		foreach (var variable in loop.Cells)
		{
			var box = BoxOf(variable);
			EmitSlotAddress(variable);
			il.Emit(OpCodes.Call, Members.AsReference);
			il.Emit(OpCodes.Castclass, box);
			var local = Declare(box);
			il.Emit(OpCodes.Stloc, local);
			boxes[variable] = local;
		}

		// A lambda's: those of the variables around it, which its compiled body would take from its closure (EmitBox).
		if (procedure is LambdaSymbol { Captures: { Count: > 0 } captures } lambda)
		{
			var cells = Declare(typeof(VariableCell[]));
			EmitSlotAddress(lambda.Variables.Count);
			il.Emit(OpCodes.Call, Members.AsReference);
			il.Emit(OpCodes.Castclass, typeof(VariableCell[]));
			il.Emit(OpCodes.Stloc, cells);
			for (var i = 0; i < captures.Count; i++)
			{
				var box = BoxOf(captures[i]);
				il.Emit(OpCodes.Ldloc, cells);
				il.Emit(OpCodes.Ldc_I4, i);
				il.Emit(OpCodes.Ldelem_Ref);
				il.Emit(OpCodes.Castclass, box);
				var local = Declare(box);
				il.Emit(OpCodes.Stloc, local);
				boxes[captures[i]] = local;
			}
		}

		il.BeginExceptionBlock();
		var start = clearing.Enter();
		if (loop.Loop is BoundForEach walk)
			EmitForEach(walk, resumed: true);
		else
			EmitLoop((BoundLoop)loop.Loop, resumed: true);
		foreach (var local in clearing.Exit(start, ClearingShape.Loop, loop: loop.Symbol))
			Clear(local);
		il.Emit(OpCodes.Ldc_I4, CompiledScript.LoopEnded);
		il.Emit(OpCodes.Stloc, result!);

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

		il.MarkLabel(end);
		foreach (var variable in variables)
		{
			EmitSlotAddress(variable);
			il.Emit(OpCodes.Ldloc, LocalOf(variable));
			il.Emit(OpCodes.Call, Members.Result.MakeGenericMethod(ClrTypeOf(variable.Type!)));
			il.Emit(OpCodes.Stobj, typeof(ReqqValue));
		}

		il.Emit(OpCodes.Ldloc, result!);
		il.Emit(OpCodes.Ret);
	}

	/// <summary>Pushes the address of <paramref name="variable"/>'s slot: <c>ref slots[frame + slot]</c>.</summary>
	void EmitSlotAddress(VariableSymbol variable) => EmitSlotAddress(variable.Slot);

	void EmitSlotAddress(int slot)
	{
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldc_I4, slot);
		il.Emit(OpCodes.Add);
		il.Emit(OpCodes.Ldelema, typeof(ReqqValue));
	}

	/// <summary>A branch out of a moved loop to somewhere outside it: its number for the interpreter, which goes on from there.</summary>
	void EmitLoopExit(LoopExit exit)
	{
		var index = entry is null ? -1 : entry.Exits.IndexOf(exit);
		if (index < 0)
			throw new InvalidOperationException($"A {exit.Kind} to {exit.Target.Name}, which is not around it.");
		il.Emit(OpCodes.Ldc_I4, CompiledScript.FirstLoopExit + index);
		il.Emit(OpCodes.Stloc, result!);
		EmitOut(end);
	}

	/// <summary>
	/// A <c>return</c> in a moved loop: its value, as the interpreter holds it, for the interpreter to return (from the procedure,
	/// or as the top level's value). The value waits in a local, not on the stack: an expression may open a <c>try</c>.
	/// </summary>
	void EmitLoopReturn(BoundExpression? value)
	{
		if (value is not null)
		{
			var type = ClrTypeOf(value.Type);
			Emit(value);
			if (type != typeof(void))
			{
				var spilled = Spill(type);
				il.Emit(OpCodes.Ldarg_3);
				il.Emit(OpCodes.Ldloc, spilled);
				Free(spilled);
				il.Emit(OpCodes.Call, Members.Result.MakeGenericMethod(type));
				il.Emit(OpCodes.Stobj, typeof(ReqqValue));
			}
		}

		il.Emit(OpCodes.Ldc_I4, CompiledScript.LoopReturned);
		il.Emit(OpCodes.Stloc, result!);
		EmitOut(end);
	}
}
