using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Emit;

// Awaits a step can stop at anywhere in an expression (.NET interop §3, slice 5c2). A step can stop only with nothing on the IL
// stack, and an expression is emitted onto the stack, so before a statement (or a condition) whose expression holds such an await
// is emitted, the step runs ahead: what the expression evaluates before each await, in the order the emission would, into locals,
// then the await itself, which can stop the step there (5c1's wait). The statement is then emitted as usual, and each expression
// that ran ahead is read from its local instead (Emit). The locals are the step's own, which it keeps in the machine's fields while
// it waits (CompileStepBody).
//
// What runs ahead does exactly what the emission would at that point, so the order of evaluation, and with it every side effect,
// trace line and error, is the interpreter's: a receiver is checked for null (RQ1004) when it is evaluated, before the arguments; the
// right operand of 'and', 'or' and 'otherwise', and the arguments of a read whose null receiver reads as empty, run ahead only when
// the emission would evaluate them. Constants and a value-type variable a member is used on by address are not moved: the first
// cannot change, the second is the variable itself, as in C#. An await this does not reach (one in a kind of expression it does
// not know) is emitted where it is and blocks the step's thread, as in slice 5b, with the same results.
sealed partial class MethodCompiler
{
	/// <summary>
	/// The expressions of the statements being emitted that ran ahead of them (<see cref="RunAhead"/>), each with the local its value
	/// is in, null for an await of no value. Kept until the statement that ran them ends, as the emission may read one twice (the
	/// right operand of an <c>and</c> on <c>bool?</c> is emitted in two branches).
	/// </summary>
	readonly Dictionary<BoundExpression, LocalBuilder?> ahead = new(ReferenceEqualityComparer.Instance);

	/// <summary>The expressions that ran ahead, in order, so that a statement ends only its own (<see cref="EndAhead"/>).</summary>
	readonly List<BoundExpression> aheadOrder = [];

	/// <summary>The expressions in <see cref="ahead"/> the emission has read.</summary>
	readonly HashSet<BoundExpression> aheadRead = new(ReferenceEqualityComparer.Instance);

	/// <summary>Whether an expression holds an await the step can stop at, by expression.</summary>
	readonly Dictionary<BoundExpression, bool> waits = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// An operand of an expression, in the order the emission evaluates them. <see cref="Use"/> is the member use it is the
	/// receiver of, checked for null as it is evaluated; <see cref="EmptyRead"/> says that a null one reads as empty, skipping the
	/// operands after it; <see cref="Site"/> is the dynamic site it is the receiver of.
	/// </summary>
	readonly record struct Operand(BoundExpression Expression, IBoundMemberUse? Use = null, bool EmptyRead = false, DynamicSite? Site = null);

	/// <summary>Whether the step can stop at an await in what is being emitted now: in a step, outside what keeps it from stopping.</summary>
	bool CanStop => machine is not null && unsuspendable == 0;

	/// <summary>Whether <paramref name="expression"/> holds an await <see cref="RunAhead"/> reaches.</summary>
	bool Waits(BoundExpression expression)
	{
		if (waits.TryGetValue(expression, out var known))
			return known;
		bool result;
		if (expression is BoundSequence { Await: not null })
		{
			result = true;
		}
		else
		{
			result = false;
			foreach (var operand in Operands(expression))
			{
				if (Waits(operand.Expression))
				{
					result = true;
					break;
				}
			}
		}

		waits[expression] = result;
		return result;
	}

	/// <summary>
	/// The operands of <paramref name="expression"/>, in the order its emission evaluates them; none for an expression
	/// <see cref="RunAhead"/> does not look into, whose awaits then block. Those it handles itself (an await, <c>and</c>,
	/// <c>or</c>, <c>otherwise</c>, a <c>select</c>) are listed too, for <see cref="Waits"/>.
	/// </summary>
	static List<Operand> Operands(BoundExpression expression)
	{
		var list = new List<Operand>();
		switch (expression)
		{
			case BoundUnary node:
				list.Add(new(node.Operand));
				break;
			case BoundBinary node:
				list.Add(new(node.Left));
				list.Add(new(node.Right));
				break;
			case BoundConversion node:
				list.Add(new(node.Operand));
				break;
			case BoundConcatenation node:
				list.Add(new(node.Left));
				list.Add(new(node.Right));
				break;
			case BoundCall node:
				foreach (var argument in node.Arguments)
					list.Add(new(argument));
				break;
			case BoundInterpolatedString node:
				foreach (var part in node.Parts)
					if (part.Value is { } value)
						list.Add(new(value));
				break;
			case BoundIsNull node:
				list.Add(new(node.Operand));
				break;
			case BoundIsType node:
				list.Add(new(node.Operand));
				break;
			case BoundCoalesce node:
				list.Add(new(node.Left));
				list.Add(new(node.Right));
				break;
			case BoundSelectValue node:
				if (node.Held is { } held)
					list.Add(new(held.Value));
				foreach (var (condition, value) in node.Cases)
				{
					list.Add(new(condition));
					list.Add(new(value));
				}

				if (node.Otherwise is { } otherwise)
					list.Add(new(otherwise));
				break;
			case BoundFieldAccess { Receiver: { } receiver } node:
				list.Add(new(receiver, node));
				break;
			case BoundPropertyAccess node:
				if (node.Receiver is { } owner)
					list.Add(new(owner, node, node.NullReadsAsEmpty));
				foreach (var argument in node.Arguments)
					list.Add(new(argument));
				break;
			case BoundArrayElement node:
				list.Add(new(node.Array, node, node.NullReadsAsEmpty));
				foreach (var index in node.Indices)
					list.Add(new(index));
				break;
			case BoundMethodCall { Starts: { } starts }:
				foreach (var argument in starts.Arguments)
					list.Add(new(argument));
				break;
			case BoundMethodCall node:
				if (node.Receiver is { } target)
					list.Add(new(target, node));
				foreach (var argument in node.Arguments)
					list.Add(new(argument));
				break;
			case BoundDelegateCreation { Receiver: { } receiver } node:
				list.Add(new(receiver, node));
				break;
			case BoundLiftedOperator node:
				foreach (var operand in node.Operands)
					list.Add(new(operand));
				break;
			case BoundObjectCreation node:
				foreach (var argument in node.Arguments)
					list.Add(new(argument));
				break;
			case BoundOrNull node:
				list.Add(new(node.Condition));
				break;
			case BoundSequence node:
				foreach (var assignment in node.Assignments)
					list.Add(new(assignment.Value));
				if (node.Await is null)
					list.Add(new(node.Value));
				break;
			case BoundArrayCreation node:
				foreach (var element in node.Elements)
					list.Add(new(element));
				break;
			case BoundCollectionCreation node:
				foreach (var element in node.Elements)
					list.Add(new(element));
				break;
			case BoundDynamicOperation node:
				if (node.Receiver is { } subject)
					list.Add(new(subject, Site: node.Site, EmptyRead: node.Site.NullReadsAsEmpty));
				foreach (var argument in node.Arguments)
					list.Add(new(argument));
				break;
			case BoundTraced node:
				list.Add(new(node.Value));
				break;
		}

		return list;
	}

	/// <summary>
	/// The operands of what an assignment to a member stores to, then the value, in the order <see cref="EmitMemberAssignment"/>
	/// evaluates them; its receiver is checked for null, never read as empty.
	/// </summary>
	static List<Operand> Operands(BoundMemberAssignment assignment)
	{
		var list = new List<Operand>();
		switch (assignment.Target)
		{
			case BoundFieldAccess { Receiver: { } receiver } access:
				list.Add(new(receiver, access));
				break;
			case BoundPropertyAccess access:
				if (access.Receiver is { } owner)
					list.Add(new(owner, access));
				foreach (var argument in access.Arguments)
					list.Add(new(argument));
				break;
			case BoundArrayElement element:
				list.Add(new(element.Array, element));
				foreach (var index in element.Indices)
					list.Add(new(index));
				break;
		}

		list.Add(new(assignment.Value));
		return list;
	}

	/// <summary>
	/// Runs ahead of <paramref name="statement"/> what it evaluates first, when that holds an await the step can stop at; the
	/// statement is marked first, so an error there is its own.
	/// </summary>
	void LeadAhead(BoundStatement statement)
	{
		if (!CanStop)
			return;
		switch (statement)
		{
			case BoundMemberAssignment assignment:
			{
				var operands = Operands(assignment);
				if (operands.Exists(operand => Waits(operand.Expression)))
				{
					Mark(statement);
					RunAhead(operands);
				}

				return;
			}
		}

		var lead = statement switch
		{
			BoundExpressionStatement s => s.Expression,
			BoundAssignment s => s.Value,
			BoundReturn s => s.Value,
			BoundExit s => s.Value,
			BoundRaise s => s.Value,
			BoundSay s => s.Value,
			BoundIf s => s.Condition,
			BoundForEach s => s.Collection,
			_ => null,
		};
		if (lead is not null && Waits(lead))
		{
			Mark(statement);
			RunAhead(lead);
		}
	}

	/// <summary>Runs ahead a condition a statement evaluates on its own, with nothing on the stack (a <c>when</c>'s, a loop's).</summary>
	void Ahead(BoundExpression condition)
	{
		if (CanStop && Waits(condition))
			RunAhead(condition);
	}

	/// <summary>
	/// Emits what <paramref name="expression"/> evaluates up to and including its last await the step can stop at, keeping each
	/// value its emission will read in <see cref="ahead"/>.
	/// </summary>
	void RunAhead(BoundExpression expression)
	{
		if (!Waits(expression))
			return;
		switch (expression)
		{
			case BoundSequence { Await: not null } wait:
				RunAhead(Operands(wait));
				AwaitAhead(wait);
				return;
			case BoundBinary { Operator: BinaryOperator.LogicalAnd or BinaryOperator.LogicalOr } logical:
				RunLogicalAhead(logical);
				return;
			case BoundCoalesce coalesce:
				RunCoalesceAhead(coalesce);
				return;
			case BoundSelectValue select:
				RunSelectAhead(select);
				return;
			default:
				RunAhead(Operands(expression));
				return;
		}
	}

	/// <summary>
	/// Runs <paramref name="operands"/> ahead: each before the last that waits kept whole, that one run ahead itself. A receiver
	/// read as empty that is null skips the rest, as its emission does.
	/// </summary>
	void RunAhead(List<Operand> operands)
	{
		var last = operands.FindLastIndex(operand => Waits(operand.Expression));
		if (last < 0)
			return;
		Label? skip = null;
		for (var i = 0; i < last; i++)
			Keep(operands[i], ref skip);
		RunAhead(operands[last].Expression);
		if (skip is { } label)
			il.MarkLabel(label);
	}

	/// <summary>
	/// Evaluates <paramref name="operand"/> now into a local the emission reads it from: a receiver checked as its emission checks
	/// it, a null one that reads as empty branching to <paramref name="skip"/>. A constant, and a value-type variable used by address,
	/// are left where they are.
	/// </summary>
	void Keep(Operand operand, ref Label? skip)
	{
		var expression = operand.Expression;
		if (operand.Use is not null && expression is BoundVariable && ClrTypeOf(expression.Type).IsValueType)
			return;
		if (operand.Use is null && operand.Site is null && expression is BoundLiteral or BoundBytes or BoundDefault or BoundByReference
			or BoundScriptRun or BoundScriptCulture or BoundScriptArguments or BoundEnvironment or BoundLambda)
			return;

		RunAhead(expression);
		var type = ClrTypeOf(expression.Type);
		var isReceiver = (operand.Use is not null || operand.Site is not null) && !(type.IsValueType && operand.Site is null);

		// An await kept itself as it ran; a receiver is still checked below.
		if (!ahead.TryGetValue(expression, out var local))
		{
			if (operand.Site is { } receiving && !operand.EmptyRead)
			{
				// As the emission receives it (DynamicSite.Receive): a null one is RQ1004 here, before the arguments.
				EmitSite(receiving);
				Emit(expression);
				il.Emit(OpCodes.Call, Members.SiteReceive);
				KeepValue(expression, type);
				return;
			}

			Emit(expression);
			local = KeepValue(expression, type);
		}
		else if (operand.Site is { } receiving && !operand.EmptyRead)
		{
			EmitSite(receiving);
			il.Emit(OpCodes.Ldloc, local!);
			il.Emit(OpCodes.Call, Members.SiteReceive);
			il.Emit(OpCodes.Pop);
			return;
		}

		if (!isReceiver)
			return;

		var present = il.DefineLabel();
		if (operand.Site is not null)
		{
			il.Emit(OpCodes.Ldloca, local!);
			il.Emit(OpCodes.Call, Members.IsNull);
			il.Emit(OpCodes.Brfalse, present);
		}
		else
		{
			il.Emit(OpCodes.Ldloc, local!);
			il.Emit(OpCodes.Brtrue, present);
		}

		if (operand.EmptyRead)
		{
			skip ??= il.DefineLabel();
			il.Emit(OpCodes.Br, skip.Value);
		}
		else
		{
			il.Emit(OpCodes.Ldstr, operand.Use!.ReceiverText);
			il.Emit(OpCodes.Ldstr, operand.Use.Action);
			il.Emit(OpCodes.Call, Members.NullReceiver);
			il.Emit(OpCodes.Throw);
		}

		il.MarkLabel(present);
	}

	/// <summary>Evaluates <paramref name="expression"/> now, a constant too, into a local the emission reads it from, which it returns.</summary>
	LocalBuilder KeepWhole(BoundExpression expression)
	{
		RunAhead(expression);
		// An await kept itself as it ran.
		if (ahead.TryGetValue(expression, out var kept))
			return kept!;
		Emit(expression);
		return KeepValue(expression, ClrTypeOf(expression.Type));
	}

	/// <summary>Stores the value of <paramref name="expression"/> on the stack in a local of <paramref name="type"/> the emission reads it from.</summary>
	LocalBuilder KeepValue(BoundExpression expression, Type type)
	{
		var local = Rent(type);
		il.Emit(OpCodes.Stloc, local);
		Ahead(expression, local);
		return local;
	}

	void Ahead(BoundExpression expression, LocalBuilder? local)
	{
		ahead.Add(expression, local);
		aheadOrder.Add(expression);
	}

	/// <summary><c>and</c> and <c>or</c>: the left operand kept, then the right one run ahead only where the emission evaluates it.</summary>
	void RunLogicalAhead(BoundBinary binary)
	{
		if (!Waits(binary.Right))
		{
			RunAhead(binary.Left);
			return;
		}

		var left = KeepWhole(binary.Left);
		var isAnd = binary.Operator == BinaryOperator.LogicalAnd;
		var type = binary.OperandType;
		var skip = il.DefineLabel();
		if (type.Kind == TypeKind.Dynamic)
		{
			// As EmitLogical: a bool left side that settles it skips the right one.
			il.Emit(OpCodes.Ldloc, left);
			il.Emit(isAnd ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
			il.Emit(OpCodes.Call, Members.Settles);
			il.Emit(OpCodes.Brtrue, skip);
		}
		else if (type.IsNullableValue)
		{
			// The right side runs when the left is null, or true for 'and', false for 'or'.
			var right = il.DefineLabel();
			il.Emit(OpCodes.Ldloca, left);
			il.Emit(OpCodes.Call, Members.Nullable(type.ClrType, "get_HasValue"));
			il.Emit(OpCodes.Brfalse, right);
			il.Emit(OpCodes.Ldloca, left);
			il.Emit(OpCodes.Call, Members.Nullable(type.ClrType, "GetValueOrDefault"));
			il.Emit(isAnd ? OpCodes.Brfalse : OpCodes.Brtrue, skip);
			il.MarkLabel(right);
		}
		else
		{
			il.Emit(OpCodes.Ldloc, left);
			il.Emit(isAnd ? OpCodes.Brfalse : OpCodes.Brtrue, skip);
		}

		RunAhead(binary.Right);
		il.MarkLabel(skip);
	}

	/// <summary><c>otherwise</c>: the left operand kept, then the right one run ahead only when the left is null, as the emission does.</summary>
	void RunCoalesceAhead(BoundCoalesce coalesce)
	{
		if (!Waits(coalesce.Right))
		{
			RunAhead(coalesce.Left);
			return;
		}

		var left = KeepWhole(coalesce.Left);
		var type = coalesce.Left.Type;
		var skip = il.DefineLabel();
		if (type.Kind == TypeKind.Dynamic)
		{
			il.Emit(OpCodes.Ldloca, left);
			il.Emit(OpCodes.Call, Members.IsNull);
			il.Emit(OpCodes.Brfalse, skip);
		}
		else if (type.IsNullableValue)
		{
			il.Emit(OpCodes.Ldloca, left);
			il.Emit(OpCodes.Call, Members.Nullable(type.ClrType, "get_HasValue"));
			il.Emit(OpCodes.Brtrue, skip);
		}
		else
		{
			il.Emit(OpCodes.Ldloc, left);
			il.Emit(OpCodes.Brtrue, skip);
		}

		RunAhead(coalesce.Right);
		il.MarkLabel(skip);
	}

	/// <summary>A <c>select</c> that is a value, whole: which of its values is evaluated is known only once its conditions are.</summary>
	void RunSelectAhead(BoundSelectValue select)
	{
		var result = Rent(ClrTypeOf(select.Type));
		StoreSelectValue(select, result, isAhead: true);
		Ahead(select, result);
	}
	/// <summary>
	/// <paramref name="wait"/>, its operands already run: when what it awaits is not done, the step stops here, and the next goes
	/// on from here, at the statement last marked. Its value is kept for the emission.
	/// </summary>
	void AwaitAhead(BoundSequence wait)
	{
		var m = machine!;
		var parts = wait.Await!;
		var number = lastMark;
		EmitSequenceStores(wait);
		var ready = il.DefineLabel();
		Emit(parts.IsCompleted);
		il.Emit(OpCodes.Brtrue, ready);

		var resume = il.DefineLabel();
		var state = AddResume(resume);
		il.Emit(OpCodes.Ldarg, m.MachineArgument);
		EmitAddress(parts.Awaiter);
		il.Emit(OpCodes.Call, m.Await(ClrTypeOf(parts.Awaiter.Type!)));
		il.Emit(OpCodes.Ldarg, m.MachineArgument);
		il.Emit(OpCodes.Ldc_I4, state);
		il.Emit(OpCodes.Stfld, m.State);
		EmitStop();

		il.MarkLabel(resume);
		// At the await: the blocks entered from here on are entered afresh.
		il.Emit(OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Stloc, resuming);
		Mark(number);
		il.Emit(OpCodes.Ldarg, m.MachineArgument);
		il.Emit(OpCodes.Call, m.Resumed);

		il.MarkLabel(ready);
		// What the await saw, as Awaiting.Wait tells the run.
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Call, Members.ThisRun);
		Emit(parts.Awaited);
		il.Emit(OpCodes.Callvirt, Members.Observe);
		Emit(parts.Result);
		var type = ClrTypeOf(parts.Result.Type);
		if (type == typeof(void))
			Ahead(wait, null);
		else
			KeepValue(wait, type);
	}

	/// <summary>
	/// Reads <paramref name="expression"/> from its local when it ran ahead (<see cref="RunAhead"/>); false when it did not, and
	/// is to be emitted.
	/// </summary>
	bool EmitKept(BoundExpression expression)
	{
		if (ahead.Count == 0 || !ahead.TryGetValue(expression, out var local))
			return false;
		aheadRead.Add(expression);
		if (local is not null)
			il.Emit(OpCodes.Ldloc, local);
		return true;
	}

	/// <summary>
	/// Ends the expressions that ran ahead since <paramref name="start"/>, when the statement that ran them has been emitted: each
	/// must have been read, and its local is given back.
	/// </summary>
	void EndAhead(int start)
	{
		for (var i = start; i < aheadOrder.Count; i++)
		{
			var expression = aheadOrder[i];
			if (!aheadRead.Remove(expression))
				throw new InvalidOperationException($"An expression that ran ahead of its statement was never read: {expression.GetType().Name}.");
			if (ahead.Remove(expression, out var local) && local is not null)
				Free(local);
		}

		aheadOrder.RemoveRange(start, aheadOrder.Count - start);
	}
}
