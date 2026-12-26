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
			Hide();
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
			{
				Point(filter.Syntax);
				EmitCondition(filter);
			}
			else
				il.Emit(OpCodes.Ldc_I4_1);
			il.Emit(OpCodes.Br, done);
			il.MarkLabel(no);
			Hide();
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

	/// <summary>
	/// The <c>try … finally</c>s that await (<see cref="BoundTryFinally.Awaits"/>) whose body is being emitted, innermost last:
	/// a branch out of one goes through its <c>finally</c> (<see cref="EmitOut"/>).
	/// </summary>
	readonly List<Deferral> deferrals = [];

	/// <summary>
	/// A <c>try</c> whose <c>finally</c> runs after it (<see cref="EmitAwaitingFinally"/>): the branches out of its body, by the
	/// number in <see cref="Pending"/> less 1, which the code after the <c>finally</c> takes; <see cref="Statement"/>'s
	/// <see cref="BoundTryFinally.BodyExits"/> says which branches leave the body.
	/// </summary>
	sealed class Deferral(BoundTryFinally statement, LocalBuilder pending, Label after)
	{
		public BoundTryFinally Statement { get; } = statement;
		public LocalBuilder Pending { get; } = pending;
		public Label After { get; } = after;
		public List<(Label Target, LoopExit? Exit)> Branches { get; } = [];
	}

	/// <summary>
	/// A branch to <paramref name="target"/>: a <c>leave</c>, which runs the <c>finally</c>s on the way; through the code after a
	/// <c>finally</c> that awaits, when it leaves that one's body, as <paramref name="exit"/> does when its loop or label is outside
	/// it, and the method's end (null) always does.
	/// </summary>
	void EmitOut(Label target, LoopExit? exit = null)
	{
		if (deferrals.Count > 0 && deferrals[^1] is var deferral && (exit is not { } e || deferral.Statement.BodyExits.Contains(e)))
		{
			deferral.Branches.Add((target, exit));
			il.Emit(OpCodes.Ldc_I4, deferral.Branches.Count);
			il.Emit(OpCodes.Stloc, deferral.Pending);
			il.Emit(OpCodes.Leave, deferral.After);
			return;
		}

		il.Emit(OpCodes.Leave, target);
	}

	/// <summary>
	/// A <c>try … finally</c> whose <c>finally</c> awaits, as C# compiles one: the body in a <c>try</c> whose <c>catch</c> takes any
	/// error, placed by its filter as it is thrown (the method's own filter would see it only when it is thrown again), and holds
	/// it; then the <c>finally</c> as code after the block, where a compiled body can stop at an await as anywhere else; then the
	/// error thrown again with its stack trace, or the branch out of the body that was taken (<see cref="EmitOut"/>). The
	/// interpreter's <c>TryFinally</c> does the same, so the <c>when</c> of a <c>catch</c> further out tests an error after this
	/// <c>finally</c> ran on both tiers.
	/// </summary>
	void EmitAwaitingFinally(BoundTryFinally statement)
	{
		var held = Hidden(typeof(Exception));
		var pending = Hidden(typeof(int));
		var thrown = Hidden(typeof(object));
		il.Emit(OpCodes.Ldnull);
		il.Emit(OpCodes.Stloc, held);
		il.Emit(OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Stloc, pending);

		var end = BeginRegion();
		var deferral = new Deferral(statement, pending, end);
		deferrals.Add(deferral);
		EmitBlock(statement.Body);
		deferrals.RemoveAt(deferrals.Count - 1);
		EndRegion(end);

		il.BeginExceptFilterBlock();
		Hide();
		il.Emit(OpCodes.Stloc, thrown);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldloc, thrown);
		il.Emit(OpCodes.Ldloc, current);
		il.Emit(OpCodes.Call, Members.Locate);
		il.Emit(OpCodes.Pop);
		il.Emit(OpCodes.Ldc_I4_1);
		il.BeginCatchBlock(null!);
		il.Emit(OpCodes.Isinst, typeof(Exception));
		il.Emit(OpCodes.Stloc, held);
		il.EndExceptionBlock();

		finallyDepth++;
		EmitBlock(statement.Finally);
		finallyDepth--;

		var clean = il.DefineLabel();
		il.Emit(OpCodes.Ldloc, held);
		il.Emit(OpCodes.Brfalse, clean);
		il.Emit(OpCodes.Ldloc, held);
		il.Emit(OpCodes.Call, Members.Rethrow);
		il.Emit(OpCodes.Throw);
		il.MarkLabel(clean);

		if (deferral.Branches.Count == 0)
			return;
		var on = il.DefineLabel();
		var cases = new Label[deferral.Branches.Count];
		for (var i = 0; i < cases.Length; i++)
			cases[i] = il.DefineLabel();
		il.Emit(OpCodes.Ldloc, pending);
		il.Emit(OpCodes.Ldc_I4_1);
		il.Emit(OpCodes.Sub);
		il.Emit(OpCodes.Switch, cases);
		il.Emit(OpCodes.Br, on);
		for (var i = 0; i < cases.Length; i++)
		{
			il.MarkLabel(cases[i]);
			var (target, exit) = deferral.Branches[i];
			EmitOut(target, exit);
		}

		il.MarkLabel(on);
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
