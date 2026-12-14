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
	/// </summary>
	void EmitTryCatch(BoundTryCatch statement)
	{
		var thrown = il.DeclareLocal(typeof(object));
		il.BeginExceptionBlock();
		EmitBlock(statement.Body);
		foreach (var c in statement.Catches)
		{
			var candidate = il.DeclareLocal(c.ExceptionType);
			var no = il.DefineLabel();
			var done = il.DefineLabel();

			il.BeginExceptFilterBlock();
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

			// BeginCatchBlock ends the filter (endfilter); the handler starts with the exception on the stack.
			il.BeginCatchBlock(null!);
			il.Emit(OpCodes.Pop);
			EmitBlock(c.Body);
		}

		il.EndExceptionBlock();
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
