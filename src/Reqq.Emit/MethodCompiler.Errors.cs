using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;

namespace Reqq.Emit;

// try/catch and raise (language design §7, Errors), as the binder lowered them: BoundTryCatch,
// BoundRaise. try/finally is in EmitStatement, beside the other statements.
sealed partial class MethodCompiler
{
	/// <summary>How many <c>finally</c> blocks the statement being emitted is in: an <c>exit</c> there cannot be a <c>leave</c>.</summary>
	int finallyDepth;

	/// <summary>
	/// The body in a <c>try</c> with one exception filter per <c>catch</c>, in order. Each filter
	/// places the error (the method's own filter would not run once a
	/// <c>catch</c> here takes it), asks <see cref="Raising.Caught"/> what the script sees, tests its
	/// type, stores the variables and tests the <c>when</c>; an error in it counts as false, as
	/// the runtime has it. The interpreter's <c>ClosureCompiler.Choose</c> does the same, in the
	/// same order.
	/// <para>
	/// A handler only notes which <c>catch</c> took the error and leaves; the bodies come after the
	/// <c>try</c>, and the one chosen runs there. A .NET handler runs on top of the frames it is
	/// unwinding, which are popped only when it ends, so a <c>raise</c> in it would throw from there:
	/// with a <c>catch</c> that raises again at every level of a recursion, the stack grew by some
	/// 8.5 KB a level (<see href="https://github.com/MadQ/Reqq/issues/14">#14</see>). The interpreter's
	/// <c>ClosureCompiler.TryCatch</c> does the same.
	/// </para>
	/// </summary>
	void EmitTryCatch(BoundTryCatch statement)
	{
		var thrown = Hidden(typeof(object));
		// Which catch took the error, when there is more than one to choose between after the try.
		var which = statement.Catches.Length > 1 ? Hidden(typeof(int)) : null;
		var chosen = il.DefineLabel();
		var index = 0;
		var end = BeginRegion();
		EmitBlock(statement.Body);
		EndRegion(end);
		foreach (var c in statement.Catches)
		{
			var candidate = Hidden(c.ExceptionType);
			var no = il.DefineLabel();
			var done = il.DefineLabel();

			// The filter runs while the error is thrown, where nothing may leave: an await in it blocks its thread.
			il.BeginExceptFilterBlock();
			unsuspendable++;
			il.Emit(OpCodes.Stloc, thrown);
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldloc, thrown);
			il.Emit(OpCodes.Ldloc, current);
			il.Emit(OpCodes.Call, Members.Locate);
			il.Emit(OpCodes.Pop);
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldloc, thrown);
			il.Emit(OpCodes.Call, Members.Caught);
			il.Emit(OpCodes.Isinst, c.ExceptionType);
			il.Emit(OpCodes.Stloc, candidate);
			il.Emit(OpCodes.Ldloc, candidate);
			il.Emit(OpCodes.Brfalse, no);
			EmitStore(c.Caught, () => il.Emit(OpCodes.Ldloc, candidate));
			if (c.Store is { } store)
				EmitStatement(store);
			if (c.Filter is { } filter)
				EmitCondition(filter);
			else
				il.Emit(OpCodes.Ldc_I4_1);
			il.Emit(OpCodes.Br, done);
			il.MarkLabel(no);
			il.Emit(OpCodes.Ldc_I4_0);
			il.MarkLabel(done);
			unsuspendable--;

			// BeginCatchBlock ends the filter (endfilter); the handler starts with the exception on the stack.
			il.BeginCatchBlock(null!);
			il.Emit(OpCodes.Pop);
			if (which is not null)
			{
				il.Emit(OpCodes.Ldc_I4, index);
				il.Emit(OpCodes.Stloc, which);
			}

			il.Emit(OpCodes.Leave, chosen);
			index++;
		}

		il.EndExceptionBlock();
		var after = il.DefineLabel();
		il.Emit(OpCodes.Br, after);

		il.MarkLabel(chosen);
		if (which is null)
			EmitBlock(statement.Catches[0].Body);
		else
		{
			var bodies = new Label[statement.Catches.Length];
			for (var i = 0; i < bodies.Length; i++)
				bodies[i] = il.DefineLabel();
			il.Emit(OpCodes.Ldloc, which);
			il.Emit(OpCodes.Switch, bodies);
			for (var i = 0; i < bodies.Length; i++)
			{
				il.MarkLabel(bodies[i]);
				EmitBlock(statement.Catches[i].Body);
				il.Emit(OpCodes.Br, after);
			}
		}

		il.MarkLabel(after);
	}

	/// <summary><c>raise value</c>, thrown here (RQ1007 for null); a bare <c>raise</c> throws what its <c>catch</c> caught again, with its stack trace.</summary>
	void EmitRaise(BoundRaise raise)
	{
		Mark(raise);
		if (raise.Value is { } value)
		{
			Emit(value);
			il.Emit(OpCodes.Call, Members.Raise);
		}
		else
		{
			EmitLoad(raise.Rethrown!);
			il.Emit(OpCodes.Call, Members.Rethrow);
		}

		// Rethrow never returns; the throw after it ends the block for the verifier.
		il.Emit(OpCodes.Throw);
	}
}
