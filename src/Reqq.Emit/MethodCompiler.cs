using System.Reflection;
using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Emit;

/// <summary>
/// Compiles one method of a script: the top level (<see cref="CompiledScript.Run"/>) or a
/// procedure. Typed values are typed IL: an <c>int</c> variable is an <c>int</c> local and
/// <c>a + b</c> on it is <c>add.ovf</c>, the IL C# would produce. Only <c>dynamic</c> values are
/// <see cref="ReqqValue"/>s, so the operations on them are the runtime's, shared with the interpreter.
/// </summary>
/// <remarks>
/// Every statement that can fail first stores its number in a local; the method body is one
/// <c>try</c> whose handler gives a run-time error that place, Reqq's own or .NET's (see
/// <see cref="CompiledScript"/>). Control flow is branches: <c>leave</c>, <c>iterate</c> and
/// <c>jump</c> are <c>br</c>, <c>return</c> is a <c>leave</c> out of the <c>try</c>.
/// </remarks>
sealed partial class MethodCompiler
{
	readonly ScriptBuilder script;
	readonly ILGenerator il;
	readonly ProcedureSymbol? procedure;
	readonly Dictionary<VariableSymbol, LocalBuilder> locals = [];
	readonly Dictionary<LoopSymbol, (Label Break, Label Continue)> loops = [];
	readonly Dictionary<LabelSymbol, Label> labels = [];
	readonly Dictionary<Type, LocalBuilder> defaults = [];

	/// <summary>Temporaries no expression is using, by type: see <see cref="Rent"/>.</summary>
	readonly Dictionary<Type, Stack<LocalBuilder>> freeTemporaries = [];

	/// <summary>
	/// The hidden locals (<see cref="Hidden"/>, <see cref="Rent"/>) that the statement being emitted and
	/// the statements inside it have used, so a statement can clear them (#13), by the binder's rule.
	/// Only those that can keep an object reachable.
	/// </summary>
	readonly HiddenClearing<LocalBuilder> clearing = new();

	/// <summary>Every local of the method, in the order declared (<see cref="Declare"/>): what a step keeps while it waits.</summary>
	readonly List<LocalBuilder> declaredLocals = [];
	readonly LocalBuilder current;
	readonly LocalBuilder? result;
	readonly Label end;

	MethodCompiler(ScriptBuilder script, ILGenerator il, ProcedureSymbol? procedure, Type returnType)
	{
		this.script = script;
		this.il = il;
		this.procedure = procedure;
		current = Declare(typeof(int));
		result = returnType == typeof(void) ? null : Declare(returnType);
		end = il.DefineLabel();
	}

	/// <summary>The top level: returns its <c>exit</c> value, from wherever the <c>exit</c> was; without its trace points when not <paramref name="tracing"/>.</summary>
	public static void CompileTopLevel(ScriptBuilder script, ILGenerator il, BoundBlock main, bool tracing = true)
	{
		var compiler = new MethodCompiler(script, il, null, typeof(ReqqValue)) { tracing = tracing };
		compiler.CompileBody(main);
	}

	/// <summary>A procedure, with its parameters as the method's arguments 1 and up; without its trace points when not <paramref name="tracing"/>.</summary>
	public static void CompileProcedure(ScriptBuilder script, ILGenerator il, ProcedureSymbol procedure, bool tracing = true)
	{
		var compiler = new MethodCompiler(script, il, procedure, ScriptBuilder.ReturnTypeOf(procedure)) { tracing = tracing };
		compiler.CompileBody(procedure.Body);
	}

	/// <summary>
	/// The body in a <c>try</c> whose filter gives a run-time error the place of the running
	/// statement and never catches it, so the error is thrown once, however deep. A
	/// procedure first counts the call (RQ1003 past the limit, as the interpreter counts it), and a
	/// <c>finally</c> counts it off.
	/// </summary>
	void CompileBody(BoundBlock body)
	{
		Hide();
		MakeBoxes();
		if (procedure is not null)
		{
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Call, Members.Enter);
			il.BeginExceptionBlock();
		}

		il.BeginExceptionBlock();
		EmitBlock(body);

		il.BeginExceptFilterBlock();
		Hide();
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

		if (procedure is null)
		{
			// exit inside a procedure, or inside a finally at the top level, unwinds to here: this run's
			// own only, so a lambda of another run that a host calls here ends that run, not this one (#12).
			il.BeginExceptFilterBlock();
			il.Emit(OpCodes.Stloc, error);
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldloc, error);
			il.Emit(OpCodes.Call, Members.Ends);
			il.BeginCatchBlock(null!);
			il.Emit(OpCodes.Castclass, typeof(ScriptExit));
			il.Emit(OpCodes.Callvirt, Members.ExitValue);
			il.Emit(OpCodes.Stloc, result!);
		}

		il.EndExceptionBlock();
		if (procedure is not null)
		{
			il.BeginFinallyBlock();
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Call, Members.Exit);
			il.EndExceptionBlock();
		}

		il.MarkLabel(end);
		if (result is not null)
			il.Emit(OpCodes.Ldloc, result);
		il.Emit(OpCodes.Ret);
	}

	// ── Statements ──────────────────────────────────────────────────────────────────

	/// <summary>Records that <paramref name="statement"/> is running, for the place of an error; returns its number.</summary>
	int Mark(BoundStatement statement)
	{
		var number = script.AddPlace(statement.Syntax);
		if (IsOfTheBinders(statement))
			Hide();
		else
			Point(statement.Syntax);
		Mark(number);
		return number;
	}

	void Mark(int number)
	{
		lastMark = number;
		il.Emit(OpCodes.Ldc_I4, number);
		il.Emit(OpCodes.Stloc, current);
	}

	/// <summary>The check for cancellation (<see cref="CompiledScript.Check"/>), at the statement last marked.</summary>
	void EmitCheck()
	{
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Call, Members.Check);
	}

	void EmitBlock(BoundBlock block)
	{
		if (IsOneClause(block))
			Point(block.Syntax);
		foreach (var statement in block.Statements)
			EmitStatement(statement);
	}

	/// <summary>
	/// A statement, followed by clearing the hidden locals emitting it used (#13), as the binder clears
	/// its hidden variables (#11): a script's method usually runs once and unoptimized, and there a
	/// local keeps what it holds until the method returns. A loop or a <c>try</c> also clears those of
	/// the statements inside it whose own clearing a branch or a caught error could skip, and a
	/// statement that ends the flow is followed by nothing (<see cref="HiddenClearing{T}"/>). Clearing a
	/// local of an enclosing statement that is still in use cannot happen: it was used before this
	/// statement began, and a pooled local in use is not in the pool.
	/// </summary>
	void EmitStatement(BoundStatement statement)
	{
		if (!tracing)
			statement = BoundTraced.Untraced(statement);
		var start = clearing.Enter();
		var aheadStart = aheadOrder.Count;
		var pointOffset = lastPointOffset;
		LeadAhead(statement);
		EmitStatementKind(statement);
		// More than one way leads here, and the last clause inside was not run on each. Not for one the binder made for a part of a clause.
		if (statement is BoundIf or BoundLoop or BoundForEach or BoundSelect or BoundTryCatch or BoundTryFinally && lastPointOffset != pointOffset)
			Hide();
		EndAhead(aheadStart);
		switch (statement)
		{
			case BoundLeave leave:
				clearing.Branch(leave.Loop);
				break;
			case BoundIterate iterate:
				clearing.Branch(iterate.Loop);
				break;
			case BoundJump jump:
				clearing.Branch(jump.Label);
				break;
		}

		var (shape, loop) = statement switch
		{
			BoundLoop l => (ClearingShape.Loop, (object?)l.Loop),
			BoundForEach f => (ClearingShape.Loop, f.Loop),
			BoundTryCatch or BoundTryFinally => (ClearingShape.Try, null),
			_ => (ClearingShape.Ordinary, null),
		};
		var endsFlow = statement is BoundLeave or BoundIterate or BoundJump or BoundReturn or BoundExit or BoundRaise;

		foreach (var local in clearing.Exit(start, shape, endsFlow, loop))
			Clear(local);
	}

	/// <summary>Lets go of what <paramref name="local"/> holds: null, or a struct's default.</summary>
	void Clear(LocalBuilder local)
	{
		if (local.LocalType.IsValueType)
		{
			il.Emit(OpCodes.Ldloca, local);
			il.Emit(OpCodes.Initobj, local.LocalType);
		}
		else
		{
			il.Emit(OpCodes.Ldnull);
			il.Emit(OpCodes.Stloc, local);
		}
	}

	void EmitStatementKind(BoundStatement statement)
	{
		switch (statement)
		{
			case BoundBlock block:
				EmitBlock(block);
				break;
			case BoundAssignment assignment:
				Mark(assignment);
				EmitStore(assignment.Variable, () => Emit(assignment.Value));
				break;
			case BoundMemberAssignment assignment:
				Mark(assignment);
				EmitMemberAssignment(assignment);
				break;
			case BoundExpressionStatement expression:
				Mark(expression);
				Emit(expression.Expression);
				if (ClrTypeOf(expression.Expression.Type) != typeof(void))
					il.Emit(OpCodes.Pop);
				break;
			case BoundSay say:
				Mark(say);
				il.Emit(OpCodes.Ldarg_0);
				if (!say.IsWarning)
					il.Emit(OpCodes.Ldfld, Members.Output);
				if (say.Value is { } value)
					EmitFormat(value);
				else
					il.Emit(OpCodes.Ldstr, "");
				il.Emit(OpCodes.Call, say.IsWarning ? Members.Warn : Members.Say);
				break;
			case BoundIf branch:
			{
				Mark(branch);
				var otherwise = il.DefineLabel();
				var done = il.DefineLabel();
				EmitCondition(branch.Condition);
				il.Emit(OpCodes.Brfalse, otherwise);
				EmitStatement(branch.Then);
				il.Emit(OpCodes.Br, done);
				il.MarkLabel(otherwise);
				if (branch.Else is { } elseBranch)
					EmitStatement(elseBranch);
				il.MarkLabel(done);
				break;
			}
			case BoundLoop loop:
				EmitLoop(loop);
				break;
			case BoundForEach forEach:
				EmitForEach(forEach);
				break;
			case BoundSelect select:
				EmitSelect(select);
				break;
			case BoundTryFinally { Awaits: true } awaiting:
				EmitAwaitingFinally(awaiting);
				break;
			case BoundTryFinally protectedBlock:
				// Every way out of the body is a leave (below, and EmitReturn), which runs the finally; a step that stops in the body
				// leaves too, and the finally skips its body then (SkipWhenStopping).
			{
				var end = BeginRegion();
				EmitBlock(protectedBlock.Body);
				EndRegion(end);
				il.BeginFinallyBlock();
				Hide();
				var skip = SkipWhenStopping();
				finallyDepth++;
				unsuspendable++;
				EmitBlock(protectedBlock.Finally);
				unsuspendable--;
				finallyDepth--;
				if (skip is { } skipped)
					il.MarkLabel(skipped);
				il.EndExceptionBlock();
				break;
			}
			case BoundTryCatch tried:
				EmitTryCatch(tried);
				break;
			case BoundRaise raise:
				EmitRaise(raise);
				break;
			// leave, not br: a 'do over' that disposes its enumerator is a try block, which only
			// leave may exit (running its finally). Within one block leave is a plain branch, and a
			// jump never enters a block, since a label is visible only in its own block and inner ones.
			case BoundLeave leave:
				Point(leave.Syntax);
				if (loops.TryGetValue(leave.Loop, out var left))
					EmitOut(left.Break, new(LoopExitKind.Leave, leave.Loop));
				else
					EmitLoopExit(new(LoopExitKind.Leave, leave.Loop));
				break;
			case BoundIterate iterate:
				Point(iterate.Syntax);
				if (loops.TryGetValue(iterate.Loop, out var iterated))
					EmitOut(iterated.Continue, new(LoopExitKind.Iterate, iterate.Loop));
				else
					EmitLoopExit(new(LoopExitKind.Iterate, iterate.Loop));
				break;
			case BoundLabelStatement label:
				il.MarkLabel(LabelOf(label.Label));
				break;
			case BoundJump jump:
				// A jump back is a loop, so every jump checks for cancellation, as the interpreter's does.
				Mark(jump);
				EmitCheck();
				if (entry is not null && entry.Exits.Contains(new(LoopExitKind.Jump, jump.Label)))
					EmitLoopExit(new(LoopExitKind.Jump, jump.Label));
				else
					EmitOut(LabelOf(jump.Label), new(LoopExitKind.Jump, jump.Label));
				break;
			case BoundReturn ret:
				Mark(ret);
				EmitReturn(ret.Value);
				break;
			case BoundExit exit:
			{
				Mark(exit);
				// No leave may leave a finally (ECMA-335 III.3.46): there, exit throws as it does in a
				// procedure, and the top level's catch of ScriptExit gives the value.
				if (exit.Value is { } code)
				{
					Emit(code);
					EmitToValue(code.Type);
				}
				else
				{
					EmitDefault(typeof(ReqqValue));
				}

				// In a moved loop's code it throws too: the top level it ends is the interpreter's (CompileLoopEntry).
				if (procedure is not null || finallyDepth > 0 || entry is not null)
				{
					// This run's exit, or RQ1008 in a lambda a host kept past the run's end (#12). The value
					// waits in a local, not under it on the stack: an expression may open a try, which needs it empty.
					var exitValue = Spill(typeof(ReqqValue));
					il.Emit(OpCodes.Ldarg_0);
					il.Emit(OpCodes.Ldloc, exitValue);
					Free(exitValue);
					il.Emit(OpCodes.Call, Members.Exiting);
					il.Emit(OpCodes.Throw);
				}
				else
				{
					// The main body's own exit, which wins over one in an async call nobody awaited.
					il.Emit(OpCodes.Ldarg_0);
					il.Emit(OpCodes.Call, Members.Exits);
					il.Emit(OpCodes.Stloc, result!);
					EmitOut(end);
				}

				break;
			}
			case BoundInterpret interpret:
				// The code runs on the interpreter, through CompiledScript.Interpret, which counts it as a call.
				// The code waits in a local, not on top of the script on the stack: an expression may open a try, which needs it empty.
				Mark(interpret);
				Emit(interpret.Code);
				var text = Spill(typeof(string));
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Ldloc, text);
				Free(text);
				il.Emit(interpret.Abutment ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
				il.Emit(interpret.IsChecked ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
				il.Emit(OpCodes.Ldc_I4, interpret.List);
				// The boxes of the variables its lists give the code, which shares them.
				il.Emit(OpCodes.Ldc_I4, interpret.Variables.Length);
				il.Emit(OpCodes.Newarr, typeof(VariableCell));
				for (var i = 0; i < interpret.Variables.Length; i++)
				{
					il.Emit(OpCodes.Dup);
					il.Emit(OpCodes.Ldc_I4, i);
					EmitBox(interpret.Variables[i]);
					il.Emit(OpCodes.Stelem_Ref);
				}

				il.Emit(OpCodes.Call, Members.Interpret);
				break;
			// A body emitted without tracing has no trace: one would have made it a body that sets the setting.
			case BoundTrace trace:
				if (tracing)
					EmitTrace(trace);
				break;
			case BoundTracePoint point:
				if (tracing)
					EmitTracePoint(point);
				break;
			// While the setting is off nothing pauses: a pause is due only after a clause was shown.
			case BoundPause pause:
				if (tracing)
					EmitPause(pause);
				break;
			default:
				throw new InvalidOperationException($"Not a statement the IL tier knows: {statement.GetType().Name}.");
		}
	}

	Label LabelOf(LabelSymbol label)
	{
		if (!labels.TryGetValue(label, out var target))
			labels[label] = target = il.DefineLabel();
		return target;
	}

	void EmitReturn(BoundExpression? value)
	{
		if (entry is not null)
		{
			EmitLoopReturn(value);
			return;
		}

		if (procedure is null)
		{
			// A top-level return ends the script like exit.
			if (value is not null)
			{
				Emit(value);
				EmitToValue(value.Type);
			}
			else
			{
				EmitDefault(typeof(ReqqValue));
			}

			il.Emit(OpCodes.Stloc, result!);
		}
		else if (value is not null)
		{
			Emit(value);
			if (result is not null)
				il.Emit(OpCodes.Stloc, result);
			else if (ClrTypeOf(value.Type) != typeof(void))
				il.Emit(OpCodes.Pop);
		}

		EmitOut(end);
	}

	/// <summary>
	/// The shape <see cref="BoundLoop"/> describes: test, body, (iterate lands here) bottom test, increment. A loop
	/// <paramref name="resumed"/> by a run that moved to this tier at one of its passes (<see cref="CompileLoopEntry"/>) starts at
	/// that pass's test: its initializer ran, and so did the pass's check, on the interpreter.
	/// </summary>
	void EmitLoop(BoundLoop loop, bool resumed = false)
	{
		var number = script.AddPlace(loop.Syntax);
		Point(loop.Syntax);
		Mark(number);
		var top = il.DefineLabel();
		var test = il.DefineLabel();
		var exit = il.DefineLabel();
		var next = il.DefineLabel();
		loops[loop.Loop] = (exit, next);

		if (resumed)
			il.Emit(OpCodes.Br, test);
		else if (loop.Initializer is { } initializer)
			EmitStatement(initializer);

		il.MarkLabel(top);
		// The test runs again after the body: an error in it is the loop's, not the body's last statement's.
		// So is the check for cancellation, every pass before the test, as the interpreter makes it.
		Point(loop.Syntax, again: true);
		Mark(number);
		EmitCheck();
		il.MarkLabel(test);
		if (loop.Condition is { } condition)
		{
			Ahead(condition);
			EmitCondition(condition);
			il.Emit(OpCodes.Brfalse, exit);
		}

		EmitStatement(loop.Body);
		il.MarkLabel(next);
		// The bottom test before the step, as the interpreter makes it: it sees the pass just run.
		if (loop.BottomCondition is { } bottom)
		{
			PointBottom(loop.Syntax, bottom.Syntax);
			Mark(number);
			Ahead(bottom);
			EmitCondition(bottom);
			il.Emit(OpCodes.Brfalse, exit);
		}

		if (loop.Increment is { } increment)
		{
			// The step is of the header, where the next pass stops anyway.
			Hide();
			lastPoint = increment.Syntax.Span;
			EmitStatement(increment);
		}

		il.Emit(OpCodes.Br, top);
		il.MarkLabel(exit);
	}

	/// <summary>
	/// <c>do x over items</c>: an index over a string or an array; an enumerator, disposed in a
	/// <c>finally</c>, over any other collection. A null collection runs no passes. In a program bound to move, the walk over
	/// an array or a string is in the binder's variables (<see cref="BoundForEach.Items"/>), so a loop <paramref name="resumed"/>
	/// by a run that moved at one of its passes (<see cref="CompileLoopEntry"/>) starts at that pass's body: the interpreter
	/// stored its element, counted it, and made its check.
	/// </summary>
	void EmitForEach(BoundForEach loop, bool resumed = false)
	{
		var number = script.AddPlace(loop.Syntax);
		Point(loop.Syntax);
		Mark(number);
		var top = il.DefineLabel();
		var exit = il.DefineLabel();
		var next = il.DefineLabel();
		loops[loop.Loop] = (exit, next);

		var type = loop.Collection.Type;
		if (resumed && loop.Items is null)
			throw new InvalidOperationException("Only a walk over an array or a string can be resumed.");
		if (!resumed)
			Emit(loop.Collection);
		if (type.Kind == TypeKind.Dynamic)
		{
			il.Emit(OpCodes.Call, Members.Elements);
			il.Emit(OpCodes.Callvirt, Members.GetEnumerator);
			var enumerator = Hidden(typeof(IEnumerator<ReqqValue>));
			il.Emit(OpCodes.Stloc, enumerator);
			EmitEnumeration(loop, number, top, exit, next, enumerator, Members.MoveNext, Members.Current, EnumeratorDisposal.Always);
			return;
		}

		if (loop.Enumerator is { } info)
		{
			var clrType = type.ClrType;
			var collection = Hidden(clrType);
			il.Emit(OpCodes.Stloc, collection);
			if (!clrType.IsValueType)
			{
				il.Emit(OpCodes.Ldloc, collection);
				il.Emit(OpCodes.Brfalse, exit);
			}

			if (info.GetEnumerator.IsStatic)
			{
				// An extension GetEnumerator (.NET interop §2) is given the collection, boxed for a this parameter that is no struct.
				// An empty nullable struct is a null collection, which runs no passes, as the interpreter's null check says.
				if (Nullable.GetUnderlyingType(clrType) is not null)
				{
					il.Emit(OpCodes.Ldloca, collection);
					il.Emit(OpCodes.Call, clrType.GetProperty(nameof(Nullable<int>.HasValue))!.GetMethod!);
					il.Emit(OpCodes.Brfalse, exit);
				}

				il.Emit(OpCodes.Ldloc, collection);
				if (clrType.IsValueType && !info.GetEnumerator.GetParameters()[0].ParameterType.IsValueType)
					il.Emit(OpCodes.Box, clrType);
				il.Emit(OpCodes.Call, info.GetEnumerator);
			}
			else
			{
				CallOn(collection, info.GetEnumerator);
			}

			var enumerator = Hidden(info.Type);
			il.Emit(OpCodes.Stloc, enumerator);
			EmitEnumeration(loop, number, top, exit, next, enumerator, info.MoveNext, info.Current, info.Disposal);
			return;
		}

		// A string or an array: an index, with nothing to dispose; in the loop's own variables when a run can move at its pass (ScriptBuilder.Moves), else in locals.
		{
			var clrType = type.ClrType;
			Action loadItems, loadIndex;
			Action<Action> storeItems, storeIndex;
			if (loop is { Items: { } items, Index: { } counter } && script.Moves(loop))
			{
				loadItems = () => EmitLoad(items);
				loadIndex = () => EmitLoad(counter);
				storeItems = value => EmitStore(items, value);
				storeIndex = value => EmitStore(counter, value);
			}
			else
			{
				var collection = Hidden(clrType);
				var index = Declare(typeof(int));
				loadItems = () => il.Emit(OpCodes.Ldloc, collection);
				loadIndex = () => il.Emit(OpCodes.Ldloc, index);
				storeItems = value => { value(); il.Emit(OpCodes.Stloc, collection); };
				storeIndex = value => { value(); il.Emit(OpCodes.Stloc, index); };
			}

			var body = il.DefineLabel();
			if (resumed)
			{
				il.Emit(OpCodes.Br, body);
			}
			else
			{
				// The collection is on the stack: into a local first, as a store of a field puts the script under it.
				var spilled = Spill(clrType);
				storeItems(() => il.Emit(OpCodes.Ldloc, spilled));
				Free(spilled);
				loadItems();
				il.Emit(OpCodes.Brfalse, exit);
				storeIndex(() => il.Emit(OpCodes.Ldc_I4_0));
			}

			il.MarkLabel(top);
			Point(loop.Syntax, again: true);
			loadIndex();
			loadItems();
			if (clrType == typeof(string))
			{
				il.Emit(OpCodes.Callvirt, Members.StringLength);
			}
			else
			{
				il.Emit(OpCodes.Ldlen);
				il.Emit(OpCodes.Conv_I4);
			}

			il.Emit(OpCodes.Bge, exit);
			EmitStore(loop.Element, () =>
			{
				loadItems();
				loadIndex();
				if (clrType == typeof(string))
					il.Emit(OpCodes.Callvirt, Members.StringChars);
				else
					il.Emit(OpCodes.Ldelem, clrType.GetElementType()!);
			});
			// The next element's index before the check, so a pass that moves hands the walk over as it stands after this pass's element.
			storeIndex(() =>
			{
				loadIndex();
				il.Emit(OpCodes.Ldc_I4_1);
				il.Emit(OpCodes.Add);
			});
			Mark(number);
			EmitCheck();
			il.MarkLabel(body);
		}

		EmitStatement(loop.Body);
		il.MarkLabel(next);
		if (loop.BottomCondition is { } bottom)
		{
			PointBottom(loop.Syntax, bottom.Syntax);
			Mark(number);
			EmitCondition(bottom);
			il.Emit(OpCodes.Brfalse, exit);
		}

		il.Emit(OpCodes.Br, top);
		il.MarkLabel(exit);
	}

	/// <summary>
	/// The passes over <paramref name="enumerator"/> in a <c>try</c> whose <c>finally</c> disposes it,
	/// as C#'s <c>foreach</c> does; with nothing to dispose (<see cref="EnumeratorDisposal.None"/>), no <c>try</c>. The loop's own exits leave the block; a struct enumerator stays in
	/// its local, never boxed, so MoveNext changes the enumerator the next pass reads.
	/// </summary>
	void EmitEnumeration(BoundForEach loop, int number, Label top, Label exit, Label next, LocalBuilder enumerator,
		MethodInfo moveNext, MethodInfo current, EnumeratorDisposal disposal)
	{
		var done = il.DefineLabel();
		// Nothing to dispose, nothing to protect: the loop's leaves then branch as br would.
		var protect = disposal != EnumeratorDisposal.None;
		var end = protect ? BeginRegion() : default;
		il.MarkLabel(top);
		Point(loop.Syntax, again: true);
		Mark(number);
		CallOn(enumerator, moveNext);
		il.Emit(OpCodes.Brfalse, done);
		EmitStore(loop.Element, () => CallOn(enumerator, current));
		// After the element is stored, as the interpreter checks it.
		Mark(number);
		EmitCheck();
		EmitStatement(loop.Body);
		il.MarkLabel(next);
		if (loop.BottomCondition is { } bottom)
		{
			PointBottom(loop.Syntax, bottom.Syntax);
			Mark(number);
			EmitCondition(bottom);
			il.Emit(OpCodes.Brfalse, done);
		}

		il.Emit(OpCodes.Br, top);
		il.MarkLabel(done);
		if (!protect)
		{
			il.MarkLabel(exit);
			return;
		}

		il.Emit(OpCodes.Leave, exit);
		EndRegion(end);

		il.BeginFinallyBlock();
		Hide();
		// A step that stops in the walk leaves it: the enumerator is not done, and the next step goes on with it.
		var stopped = SkipWhenStopping();
		var skip = il.DefineLabel();
		var type = enumerator.LocalType;
		switch (disposal)
		{
			case EnumeratorDisposal.Always when type.IsValueType:
				il.Emit(OpCodes.Ldloca, enumerator);
				il.Emit(OpCodes.Constrained, type);
				il.Emit(OpCodes.Callvirt, Members.Dispose);
				break;
			case EnumeratorDisposal.Always:
				il.Emit(OpCodes.Ldloc, enumerator);
				il.Emit(OpCodes.Brfalse, skip);
				il.Emit(OpCodes.Ldloc, enumerator);
				il.Emit(OpCodes.Callvirt, Members.Dispose);
				break;
			case EnumeratorDisposal.WhenDisposable:
			{
				var disposable = Hidden(typeof(IDisposable));
				il.Emit(OpCodes.Ldloc, enumerator);
				il.Emit(OpCodes.Isinst, typeof(IDisposable));
				il.Emit(OpCodes.Stloc, disposable);
				il.Emit(OpCodes.Ldloc, disposable);
				il.Emit(OpCodes.Brfalse, skip);
				il.Emit(OpCodes.Ldloc, disposable);
				il.Emit(OpCodes.Callvirt, Members.Dispose);
				break;
			}
		}

		il.MarkLabel(skip);
		if (stopped is { } stops)
			il.MarkLabel(stops);
		il.EndExceptionBlock();
		il.MarkLabel(exit);
	}

	/// <summary>
	/// Calls the instance member <paramref name="method"/> on the value in <paramref name="local"/>:
	/// on a struct in place (its own method directly, an interface's through <c>constrained.</c>), so
	/// it is never boxed or copied; on a reference with <c>callvirt</c>.
	/// </summary>
	void CallOn(LocalBuilder local, MethodInfo method)
	{
		var type = local.LocalType;
		if (!type.IsValueType)
		{
			il.Emit(OpCodes.Ldloc, local);
			il.Emit(OpCodes.Callvirt, method);
		}
		else if (method.DeclaringType == type)
		{
			il.Emit(OpCodes.Ldloca, local);
			il.Emit(OpCodes.Call, method);
		}
		else
		{
			il.Emit(OpCodes.Ldloca, local);
			il.Emit(OpCodes.Constrained, type);
			il.Emit(OpCodes.Callvirt, method);
		}
	}

	void EmitSelect(BoundSelect select)
	{
		var number = Mark(select);
		var done = il.DefineLabel();
		foreach (var when in select.Cases)
		{
			var next = il.DefineLabel();
			// The condition is the select's, as the interpreter places it, not the last statement of the body before it: an await in
			// it marks this again when the step goes on (AwaitAhead). At run time the select's number is still current here.
			lastMark = number;
			Point(when.Condition.Syntax, again: true);
			Ahead(when.Condition);
			EmitCondition(when.Condition);
			il.Emit(OpCodes.Brfalse, next);
			EmitStatement(when.Body);
			il.Emit(OpCodes.Br, done);
			il.MarkLabel(next);
		}

		if (select.Otherwise is { } otherwise)
		{
			EmitStatement(otherwise);
		}
		else
		{
			Point(select.Syntax, again: true);
			Mark(number);
			il.Emit(OpCodes.Call, Members.NoMatchingWhen);
			il.Emit(OpCodes.Throw);
		}

		il.MarkLabel(done);
	}

	// ── Variables ───────────────────────────────────────────────────────────────────

	void EmitLoad(VariableSymbol variable)
	{
		if (variable.IsCaptured)
		{
			EmitBox(variable);
			il.Emit(OpCodes.Ldfld, ValueOf(variable));
		}
		else if (variable is ParameterSymbol parameter && ParametersAreArguments)
		{
			il.Emit(OpCodes.Ldarg, ArgumentOf(parameter));
		}
		else if (script.FieldOf(variable) is { } field)
		{
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldfld, field);
		}
		else
		{
			il.Emit(OpCodes.Ldloc, LocalOf(variable));
		}
	}

	void EmitStore(VariableSymbol variable, Action emitValue)
	{
		if (variable.IsCaptured)
		{
			EmitBox(variable);
			emitValue();
			il.Emit(OpCodes.Stfld, ValueOf(variable));
		}
		else if (variable is ParameterSymbol parameter && ParametersAreArguments)
		{
			emitValue();
			il.Emit(OpCodes.Starg, ArgumentOf(parameter));
		}
		else if (script.FieldOf(variable) is { } field)
		{
			il.Emit(OpCodes.Ldarg_0);
			emitValue();
			il.Emit(OpCodes.Stfld, field);
		}
		else
		{
			emitValue();
			il.Emit(OpCodes.Stloc, LocalOf(variable));
		}
	}

	LocalBuilder LocalOf(VariableSymbol variable)
	{
		if (!locals.TryGetValue(variable, out var local))
		{
			locals[variable] = local = Declare(ClrTypeOf(variable.Type!));
			Name(local, variable);
		}

		return local;
	}

	/// <summary>The .NET type that holds a value of <paramref name="type"/> in IL: <see cref="ReqqValue"/> for <c>dynamic</c> (<see cref="TypeSymbol.StorageType"/>).</summary>
	public static Type ClrTypeOf(TypeSymbol type) => type.StorageType;

	// ── Expressions ─────────────────────────────────────────────────────────────────

	/// <summary>Pushes the value of <paramref name="expression"/>, of <see cref="ClrTypeOf"/> its type.</summary>
	void Emit(BoundExpression expression)
	{
		if (EmitKept(expression))
			return;
		switch (expression)
		{
			case BoundVariable variable:
				EmitLoad(variable.Variable);
				break;
			case BoundLambda lambda:
				EmitLambda(lambda);
				break;
			case BoundLiteral literal:
				EmitConstant(literal.Value, literal.Type);
				break;
			case BoundBytes bytes:
				// A fresh array each time, so the literal never changes.
				il.Emit(OpCodes.Ldstr, Convert.ToHexString(bytes.Value.AsSpan()));
				il.Emit(OpCodes.Call, Members.FromHexString);
				break;
			case BoundUnary unary:
				EmitUnary(unary);
				break;
			case BoundBinary binary:
				EmitBinary(binary);
				break;
			case BoundConversion conversion:
				EmitConversion(conversion);
				break;
			case BoundConcatenation concatenation:
				EmitFormat(concatenation.Left);
				il.Emit(OpCodes.Ldstr, concatenation.Separator);
				EmitFormat(concatenation.Right);
				il.Emit(OpCodes.Call, Members.Concat3);
				break;
			case BoundCall call:
				il.Emit(OpCodes.Ldarg_0);
				foreach (var argument in call.Arguments)
					Emit(argument);
				il.Emit(OpCodes.Call, script.MethodOf(call.Procedure));
				break;
			case BoundInterpolatedString interpolated:
				EmitInterpolation(interpolated);
				break;
			case BoundIsNull isNull:
				EmitIsNull(isNull);
				break;
			case BoundIsType isType:
				EmitIsType(isType);
				break;
			case BoundCoalesce coalesce:
				EmitCoalesce(coalesce);
				break;
			case BoundSelectValue select:
				EmitSelectValue(select);
				break;
			case BoundDefault node:
				EmitDefault(ClrTypeOf(node.Type));
				break;
			case BoundScriptArguments:
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Ldfld, Members.Arguments);
				break;
			case BoundPulledLine:
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Call, Members.Pull);
				break;
			case BoundScriptRun:
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Call, Members.ThisRun);
				break;
			case BoundScriptCulture:
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Ldfld, Members.Culture);
				break;
			case BoundEnvironment node:
				script.CheckEnvironment(node);
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Ldfld, Members.Environments);
				il.Emit(OpCodes.Ldc_I4, node.Index);
				il.Emit(OpCodes.Ldelem_Ref);
				il.Emit(OpCodes.Castclass, ClrTypeOf(node.Type));
				break;
			case BoundFieldAccess access:
				EmitFieldAccess(access);
				break;
			case BoundPropertyAccess access:
				EmitPropertyAccess(access);
				break;
			case BoundArrayElement element:
				EmitArrayElement(element, null);
				break;
			case BoundMethodCall { Starts: { } starts }:
				EmitStart(starts);
				break;
			case BoundMethodCall call:
				EmitMemberCall(call, call.Method, call.Arguments, []);
				break;
			case BoundDelegateCreation creation:
				EmitDelegateCreation(creation);
				break;
			case BoundLiftedOperator lifted:
				EmitLiftedOperator(lifted);
				break;
			case BoundObjectCreation creation:
			{
				var references = EmitArguments(creation.Constructor, creation.Arguments);
				il.Emit(OpCodes.Newobj, creation.Constructor);
				WriteBack(references);
				break;
			}
			case BoundOrNull orNull:
				EmitOrNull(orNull);
				break;
			case BoundSequence sequence:
				// Named arguments evaluated in the order written: stores to temporaries, which leave the stack as it was.
				// Not marked as statements, so an error is still reported at the call's own place, as in the interpreter.
				EmitSequenceStores(sequence);
				Emit(sequence.Value);
				break;
			case BoundArrayCreation creation:
				EmitArrayCreation(creation);
				break;
			case BoundCollectionCreation creation:
				EmitCollectionCreation(creation);
				break;
			case BoundDynamicOperation operation:
				EmitDynamicOperation(operation);
				break;
			case BoundTraced traced:
				if (tracing)
					EmitTraced(traced);
				else
					Emit(traced.Value);
				break;
			case BoundTraceSetting:
				EmitTracer();
				il.Emit(OpCodes.Callvirt, Members.TraceKeep);
				break;
			default:
				throw new InvalidOperationException($"Not an expression the IL tier knows: {expression.GetType().Name}.");
		}
	}

	/// <summary>A condition: a <c>bool</c>. The binder converts a <c>dynamic</c> one (a loop's test on a dynamic control variable) by a site.</summary>
	void EmitCondition(BoundExpression condition) => Emit(condition);

	/// <summary>The text of <paramref name="expression"/>'s value, as <see cref="ReqqText.Format"/> writes it in the script's culture.</summary>
	void EmitFormat(BoundExpression expression)
	{
		Emit(expression);
		EmitToValue(expression.Type);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldfld, Members.Culture);
		il.Emit(OpCodes.Call, Members.Format);
	}

	void EmitInterpolation(BoundInterpolatedString interpolated)
	{
		var handler = Rent(typeof(System.Runtime.CompilerServices.DefaultInterpolatedStringHandler));
		il.Emit(OpCodes.Ldloca, handler);
		il.Emit(OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Ldc_I4, interpolated.Parts.Length);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldfld, Members.Culture);
		il.Emit(OpCodes.Call, Members.HandlerConstructor);
		foreach (var part in interpolated.Parts)
		{
			il.Emit(OpCodes.Ldloca, handler);
			if (part.Value is { } value)
			{
				Emit(value);
				EmitToValue(value.Type);
				il.Emit(OpCodes.Ldc_I4, part.Alignment ?? 0);
				if (part.Format is { } format)
					il.Emit(OpCodes.Ldstr, format);
				else
					il.Emit(OpCodes.Ldnull);
				il.Emit(OpCodes.Call, Members.AppendFormatted);
			}
			else
			{
				il.Emit(OpCodes.Ldstr, part.Text!);
				il.Emit(OpCodes.Call, Members.AppendLiteral);
			}
		}

		il.Emit(OpCodes.Ldloca, handler);
		il.Emit(OpCodes.Call, Members.ToStringAndClear);
		Free(handler);
	}

	void EmitIsNull(BoundIsNull isNull)
	{
		var type = isNull.Operand.Type;
		Emit(isNull.Operand);
		if (type.Kind == TypeKind.Dynamic)
		{
			CallOnValue(typeof(ReqqValue), Members.IsNull);
		}
		else if (type.IsNullableValue)
		{
			CallOnValue(type.ClrType, Members.Nullable(type.ClrType, "get_HasValue"));
			EmitNot();
		}
		else if (type.Kind != TypeKind.Clr || !type.ClrType.IsValueType)
		{
			il.Emit(OpCodes.Ldnull);
			il.Emit(OpCodes.Ceq);
		}
		else
		{
			// A value type is never null (the binder has warned).
			il.Emit(OpCodes.Pop);
			il.Emit(OpCodes.Ldc_I4_0);
		}

		if (isNull.Negated)
			EmitNot();
	}

	void EmitIsType(BoundIsType isType)
	{
		var type = isType.Operand.Type;
		var target = isType.TestType.WithoutNullable.ClrType;
		Emit(isType.Operand);
		if (type.Kind == TypeKind.Clr && !type.ClrType.IsValueType)
		{
			il.Emit(OpCodes.Isinst, target);
			il.Emit(OpCodes.Ldnull);
			il.Emit(OpCodes.Cgt_Un);
		}
		else
		{
			EmitToValue(type);
			il.Emit(OpCodes.Ldtoken, target);
			il.Emit(OpCodes.Call, Members.GetTypeFromHandle);
			il.Emit(OpCodes.Call, Members.IsOfType);
		}

		if (isType.Negated)
			EmitNot();
	}

	void EmitSelectValue(BoundSelectValue select)
	{
		var result = Rent(ClrTypeOf(select.Type));
		StoreSelectValue(select, result);
		il.Emit(OpCodes.Ldloc, result);
		Free(result);
	}

	/// <summary>
	/// The value of <paramref name="select"/> in <paramref name="result"/>: a local, not the stack, where the verifier would merge values of two
	/// classes to their common base class rather than to the select's type. What waits runs ahead where the step can stop, which is only when
	/// this does (<see cref="RunSelectAhead"/>).
	/// </summary>
	void StoreSelectValue(BoundSelectValue select, LocalBuilder result, bool isAhead = false)
	{
		var done = il.DefineLabel();
		if (select.Held is { } held)
		{
			if (isAhead)
				RunAhead(held.Value);
			EmitStore(held.Variable, () => Emit(held.Value));
		}

		foreach (var (condition, value) in select.Cases)
		{
			var next = il.DefineLabel();
			if (isAhead)
				RunAhead(condition);
			EmitCondition(condition);
			il.Emit(OpCodes.Brfalse, next);
			Store(value);
			il.MarkLabel(next);
		}

		if (select.Otherwise is { } otherwise)
		{
			Store(otherwise);
		}
		else
		{
			il.Emit(OpCodes.Call, Members.NoMatchingWhen);
			il.Emit(OpCodes.Throw);
		}

		il.MarkLabel(done);

		void Store(BoundExpression value)
		{
			if (isAhead)
				RunAhead(value);
			Emit(value);
			il.Emit(OpCodes.Stloc, result);
			il.Emit(OpCodes.Br, done);
		}
	}
	void EmitCoalesce(BoundCoalesce coalesce)
	{
		var left = coalesce.Left;
		var type = left.Type;
		var done = il.DefineLabel();
		var useRight = il.DefineLabel();
		if (type.Kind == TypeKind.Dynamic)
		{
			var value = Spill(left);
			il.Emit(OpCodes.Ldloca, value);
			il.Emit(OpCodes.Call, Members.IsNull);
			il.Emit(OpCodes.Brtrue, useRight);
			il.Emit(OpCodes.Ldloc, value);
			il.Emit(OpCodes.Br, done);
			Free(value);
		}
		else if (type.IsNullableValue)
		{
			var value = Spill(left);
			il.Emit(OpCodes.Ldloca, value);
			il.Emit(OpCodes.Call, Members.Nullable(type.ClrType, "get_HasValue"));
			il.Emit(OpCodes.Brfalse, useRight);
			if (coalesce.Type.IsNullableValue)
			{
				// a otherwise b with b a T?: the result is the T? itself.
				il.Emit(OpCodes.Ldloc, value);
			}
			else
			{
				il.Emit(OpCodes.Ldloca, value);
				il.Emit(OpCodes.Call, Members.Nullable(type.ClrType, "GetValueOrDefault"));
			}

			il.Emit(OpCodes.Br, done);
			Free(value);
		}
		else if (coalesce.Type.Kind == TypeKind.Clr && coalesce.Type.ClrType.IsInterface)
		{
			// The arms can be two classes that meet only in the interface ('items otherwise <empty array>' as an
			// IEnumerable): the verifier merges the stack at 'done' to their common base class, object, so the
			// result goes through a local of its own type instead, as C# does.
			var result = Rent(coalesce.Type.ClrType);
			Emit(left);
			il.Emit(OpCodes.Dup);
			il.Emit(OpCodes.Stloc, result);
			il.Emit(OpCodes.Brtrue, done);
			Emit(coalesce.Right);
			il.Emit(OpCodes.Stloc, result);
			il.MarkLabel(done);
			il.Emit(OpCodes.Ldloc, result);
			Free(result);
			return;
		}
		else
		{
			Emit(left);
			il.Emit(OpCodes.Dup);
			il.Emit(OpCodes.Brtrue, done);
			il.Emit(OpCodes.Pop);
		}

		il.MarkLabel(useRight);
		Emit(coalesce.Right);
		il.MarkLabel(done);
	}

	// ── Constants ───────────────────────────────────────────────────────────────────

	void EmitConstant(object? value, TypeSymbol type)
	{
		if (type.Kind == TypeKind.Dynamic)
		{
			if (value is null)
			{
				EmitDefault(typeof(ReqqValue));
			}
			else
			{
				var own = TypeSymbol.From(value.GetType());
				EmitConstant(value, own);
				EmitToDynamic(own);
			}

			return;
		}

		var clrType = type.Kind == TypeKind.Clr ? type.ClrType : typeof(object);
		if (value is null)
		{
			EmitDefault(clrType);
			return;
		}

		if (Nullable.GetUnderlyingType(clrType) is { } underlying)
		{
			EmitPrimitive(value, underlying);
			il.Emit(OpCodes.Newobj, Members.NullableConstructor(clrType));
		}
		else if (!clrType.IsValueType)
		{
			// A constant of a reference type (object x = 5, object s = "text") is its value's own constant, boxed when that is a value type.
			var own = value.GetType();
			EmitPrimitive(value, own);
			if (own.IsValueType)
				il.Emit(OpCodes.Box, own);
		}
		else
		{
			EmitPrimitive(value, clrType);
		}
	}

	/// <summary>A constant of the primitive type <paramref name="type"/> (or a string); any other value type only as its default.</summary>
	void EmitPrimitive(object value, Type type)
	{
		var invariant = System.Globalization.CultureInfo.InvariantCulture;
		if (type == typeof(nint))
		{
			// A folded constant is already an IntPtr, which is not IConvertible (issue 9).
			il.Emit(OpCodes.Ldc_I8, value is nint n ? (long)n : System.Convert.ToInt64(value, invariant));
			il.Emit(OpCodes.Conv_I);
			return;
		}

		if (type == typeof(nuint))
		{
			il.Emit(OpCodes.Ldc_I8, unchecked((long)(value is nuint u ? (ulong)u : System.Convert.ToUInt64(value, invariant))));
			il.Emit(OpCodes.Conv_U);
			return;
		}

		switch (Type.GetTypeCode(type))
		{
			case TypeCode.Boolean:
				il.Emit((bool)value ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
				return;
			case TypeCode.Char:
				il.Emit(OpCodes.Ldc_I4, (int)System.Convert.ToChar(value, invariant));
				return;
			case TypeCode.SByte or TypeCode.Int16 or TypeCode.Int32:
				il.Emit(OpCodes.Ldc_I4, System.Convert.ToInt32(value, invariant));
				return;
			case TypeCode.Byte or TypeCode.UInt16:
				il.Emit(OpCodes.Ldc_I4, (int)System.Convert.ToUInt32(value, invariant));
				return;
			case TypeCode.UInt32:
				il.Emit(OpCodes.Ldc_I4, unchecked((int)System.Convert.ToUInt32(value, invariant)));
				return;
			case TypeCode.Int64:
				il.Emit(OpCodes.Ldc_I8, System.Convert.ToInt64(value, invariant));
				return;
			case TypeCode.UInt64:
				il.Emit(OpCodes.Ldc_I8, unchecked((long)System.Convert.ToUInt64(value, invariant)));
				return;
			case TypeCode.Single:
				il.Emit(OpCodes.Ldc_R4, System.Convert.ToSingle(value, invariant));
				return;
			case TypeCode.Double:
				il.Emit(OpCodes.Ldc_R8, System.Convert.ToDouble(value, invariant));
				return;
			case TypeCode.Decimal:
				var bits = decimal.GetBits(System.Convert.ToDecimal(value, invariant));
				il.Emit(OpCodes.Ldc_I4, bits[0]);
				il.Emit(OpCodes.Ldc_I4, bits[1]);
				il.Emit(OpCodes.Ldc_I4, bits[2]);
				il.Emit(bits[3] < 0 ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
				il.Emit(OpCodes.Ldc_I4, (bits[3] >> 16) & 0xFF);
				il.Emit(OpCodes.Newobj, Members.DecimalConstructor);
				return;
			case TypeCode.String:
				il.Emit(OpCodes.Ldstr, (string)value);
				return;
		}

		if (type.IsValueType && value.Equals(Activator.CreateInstance(type)))
		{
			EmitDefault(type);
			return;
		}

		throw new InvalidOperationException($"No IL constant for a {type.Name}.");
	}

	void EmitDefault(Type type)
	{
		if (!type.IsValueType)
		{
			il.Emit(OpCodes.Ldnull);
			return;
		}

		// One temporary per type serves every default: it is dead as soon as it is loaded.
		if (!defaults.TryGetValue(type, out var temporary))
			defaults[type] = temporary = Declare(type);
		il.Emit(OpCodes.Ldloca, temporary);
		il.Emit(OpCodes.Initobj, type);
		il.Emit(OpCodes.Ldloc, temporary);
	}

	// ── Values for the runtime ──────────────────────────────────────────────────────

	/// <summary>
	/// Turns the value of <paramref name="type"/> on the stack into a <see cref="ReqqValue"/> held as the
	/// interpreter holds it: a primitive inline, a reference type's value as the reference (a box
	/// included), a <c>T?</c> as null or its <c>T</c>.
	/// </summary>
	void EmitToValue(TypeSymbol type)
	{
		switch (type.Kind)
		{
			case TypeKind.Dynamic:
				return;
			case TypeKind.Null:
				il.Emit(OpCodes.Pop);
				EmitDefault(typeof(ReqqValue));
				return;
		}

		var clrType = type.ClrType;
		if (Nullable.GetUnderlyingType(clrType) is { } underlying)
			il.Emit(OpCodes.Call, Members.FromNullable.MakeGenericMethod(underlying));
		else if (clrType.IsValueType)
			il.Emit(OpCodes.Call, Members.Of.MakeGenericMethod(clrType));
		else
			il.Emit(OpCodes.Call, Members.FromReference);
	}

	/// <summary>
	/// Turns the value of <paramref name="type"/> on the stack into a <c>dynamic</c> value: as
	/// <see cref="EmitToValue"/>, except that a box held by a reference type becomes the inline
	/// primitive, since a dynamic value's operations look at its type tag.
	/// </summary>
	void EmitToDynamic(TypeSymbol type)
	{
		if (type.Kind == TypeKind.Clr && !type.ClrType.IsValueType)
			il.Emit(OpCodes.Call, Members.FromObject);
		else
			EmitToValue(type);
	}

	/// <summary>Stores the value on the stack in a temporary of its type (<see cref="Rent"/>) and returns it.</summary>
	LocalBuilder Spill(Type type)
	{
		var local = Rent(type);
		il.Emit(OpCodes.Stloc, local);
		return local;
	}

	/// <summary>
	/// A temporary of <paramref name="type"/>: one an earlier expression gave back, or a new local.
	/// The renter gives it back with <see cref="Free"/> after the last instruction it emits that uses
	/// it. Expressions nest and never jump into one another, and every use of a temporary follows
	/// the store that gave it its value, so a temporary freed in emission order is dead in every
	/// path that could reach its next renter. Without this, a method gets a local per operator.
	/// </summary>
	LocalBuilder Rent(Type type) =>
		Used(freeTemporaries.TryGetValue(type, out var free) && free.TryPop(out var local) ? local : Declare(type));

	/// <summary>A new local of the compiler's own, which the statement using it clears when it is done (<see cref="EmitStatement"/>).</summary>
	LocalBuilder Hidden(Type type) => Used(Declare(type));

	/// <summary>A new local of the method: every local is declared here, so a step knows them all (<see cref="declaredLocals"/>).</summary>
	LocalBuilder Declare(Type type)
	{
		var local = il.DeclareLocal(type);
		declaredLocals.Add(local);
		return local;
	}

	/// <summary>Records that the statement being emitted uses <paramref name="local"/>, if it can keep an object reachable.</summary>
	LocalBuilder Used(LocalBuilder local)
	{
		if (TypeSymbol.HoldsReference(local.LocalType))
			clearing.Use(local);
		return local;
	}

	void Free(LocalBuilder local)
	{
		if (!freeTemporaries.TryGetValue(local.LocalType, out var free))
			freeTemporaries[local.LocalType] = free = new Stack<LocalBuilder>();
		free.Push(local);
	}

	LocalBuilder Spill(BoundExpression expression)
	{
		Emit(expression);
		return Spill(ClrTypeOf(expression.Type));
	}

	/// <summary>Calls the instance member <paramref name="method"/> of the value type <paramref name="type"/> on the value on the stack.</summary>
	void CallOnValue(Type type, MethodInfo method)
	{
		var local = Spill(type);
		il.Emit(OpCodes.Ldloca, local);
		il.Emit(OpCodes.Call, method);
		Free(local);
	}

	void EmitBool(bool value) => il.Emit(value ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

	void EmitNot()
	{
		il.Emit(OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Ceq);
	}

	// ── Operators ───────────────────────────────────────────────────────────────────

	void EmitUnary(BoundUnary unary)
	{
		var type = unary.Operand.Type;
		if (unary.Site is { } site)
		{
			EmitSite(site);
			Emit(unary.Operand);
			il.Emit(OpCodes.Callvirt, Members.SiteUnary);
			return;
		}

		if (!type.IsNullableValue)
		{
			Emit(unary.Operand);
			EmitUnaryCore(unary.Operator, type, unary.IsChecked);
			return;
		}

		// A lifted operator: null stays null.
		var nullable = type.ClrType;
		var isNull = il.DefineLabel();
		var done = il.DefineLabel();
		var value = Spill(unary.Operand);
		il.Emit(OpCodes.Ldloca, value);
		il.Emit(OpCodes.Call, Members.Nullable(nullable, "get_HasValue"));
		il.Emit(OpCodes.Brfalse, isNull);
		il.Emit(OpCodes.Ldloca, value);
		il.Emit(OpCodes.Call, Members.Nullable(nullable, "GetValueOrDefault"));
		Free(value);
		EmitUnaryCore(unary.Operator, type.WithoutNullable, unary.IsChecked);
		il.Emit(OpCodes.Newobj, Members.NullableConstructor(nullable));
		il.Emit(OpCodes.Br, done);
		il.MarkLabel(isNull);
		EmitDefault(nullable);
		il.MarkLabel(done);
	}

	void EmitUnaryCore(UnaryOperator op, TypeSymbol type, bool isChecked)
	{
		switch (op)
		{
			case UnaryOperator.Plus:
				return;
			case UnaryOperator.LogicalNot:
				EmitNot();
				return;
			case UnaryOperator.Complement:
				il.Emit(OpCodes.Not);
				return;
		}

		switch (type.Numeric)
		{
			case NumericKind.Decimal:
				il.Emit(OpCodes.Call, Members.DecimalOperator("op_UnaryNegation"));
				return;
			case NumericKind.Single or NumericKind.Double:
				il.Emit(OpCodes.Neg);
				return;
			case var _ when !isChecked:
				il.Emit(OpCodes.Neg);
				return;
			default:
				// Checked negation is 0 - x with overflow, as C# compiles checked(-x).
				var operand = Spill(type.ClrType);
				EmitZero(type.Numeric);
				il.Emit(OpCodes.Ldloc, operand);
				il.Emit(OpCodes.Sub_Ovf);
				Free(operand);
				return;
		}
	}

	void EmitZero(NumericKind kind)
	{
		il.Emit(OpCodes.Ldc_I4_0);
		if (kind is NumericKind.Int64 or NumericKind.UInt64)
			il.Emit(OpCodes.Conv_I8);
		else if (kind is NumericKind.NInt or NumericKind.NUInt)
			il.Emit(OpCodes.Conv_I);
	}

	void EmitBinary(BoundBinary binary)
	{
		var op = binary.Operator;
		var type = binary.OperandType;
		if (op is BinaryOperator.LogicalAnd or BinaryOperator.LogicalOr)
		{
			EmitLogical(binary);
			return;
		}

		if (binary.Site is { } site)
		{
			EmitSite(site);
			Emit(binary.Left);
			Emit(binary.Right);
			il.Emit(OpCodes.Callvirt, Members.SiteBinary);
			return;
		}

		if (type.IsNullableValue)
		{
			EmitLifted(binary);
			return;
		}

		Emit(binary.Left);
		Emit(binary.Right);
		EmitBinaryCore(op, type, binary.IsChecked);
	}

	/// <summary>
	/// C#'s lifted operators on <c>T?</c>: with both values present, the operator of <c>T</c>; with
	/// either one null, <c>=</c> and <c>&lt;&gt;</c> compare the nulls, other comparisons are false,
	/// and the rest are null.
	/// </summary>
	void EmitLifted(BoundBinary binary)
	{
		var op = binary.Operator;
		var leftType = binary.Left.Type.ClrType;
		var rightType = binary.Right.Type.ClrType;
		var rightIsNullable = binary.Right.Type.IsNullableValue;
		var someNull = il.DefineLabel();
		var done = il.DefineLabel();

		var left = Spill(binary.Left);
		var right = Spill(binary.Right);
		il.Emit(OpCodes.Ldloca, left);
		il.Emit(OpCodes.Call, Members.Nullable(leftType, "get_HasValue"));
		il.Emit(OpCodes.Brfalse, someNull);
		if (rightIsNullable)
		{
			il.Emit(OpCodes.Ldloca, right);
			il.Emit(OpCodes.Call, Members.Nullable(rightType, "get_HasValue"));
			il.Emit(OpCodes.Brfalse, someNull);
		}

		il.Emit(OpCodes.Ldloca, left);
		il.Emit(OpCodes.Call, Members.Nullable(leftType, "GetValueOrDefault"));
		if (rightIsNullable)
		{
			il.Emit(OpCodes.Ldloca, right);
			il.Emit(OpCodes.Call, Members.Nullable(rightType, "GetValueOrDefault"));
		}
		else
		{
			il.Emit(OpCodes.Ldloc, right);
		}

		EmitBinaryCore(op, binary.OperandType.WithoutNullable, binary.IsChecked);
		if (binary.Type.IsNullableValue)
			il.Emit(OpCodes.Newobj, Members.NullableConstructor(binary.Type.ClrType));
		il.Emit(OpCodes.Br, done);

		il.MarkLabel(someNull);
		switch (op)
		{
			case BinaryOperator.Equal or BinaryOperator.NotEqual:
				// At least one is null: equal when both are, not equal when one has a value.
				il.Emit(OpCodes.Ldloca, left);
				il.Emit(OpCodes.Call, Members.Nullable(leftType, "get_HasValue"));
				if (rightIsNullable)
				{
					il.Emit(OpCodes.Ldloca, right);
					il.Emit(OpCodes.Call, Members.Nullable(rightType, "get_HasValue"));
				}
				else
				{
					il.Emit(OpCodes.Ldc_I4_1);
				}

				il.Emit(OpCodes.Or);
				if (op == BinaryOperator.Equal)
					EmitNot();
				break;
			case BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual:
				il.Emit(OpCodes.Ldc_I4_0);
				break;
			default:
				EmitDefault(binary.Type.ClrType);
				break;
		}

		il.MarkLabel(done);
		Free(left);
		Free(right);
	}

	/// <summary>The operator on two values of <paramref name="type"/> (for a shift, the count an <c>int</c>) on the stack.</summary>
	void EmitBinaryCore(BinaryOperator op, TypeSymbol type, bool isChecked)
	{
		if (type.IsNumeric)
		{
			EmitNumeric(op, type.Numeric, type.ClrType, isChecked);
			return;
		}

		if (type == TypeSymbol.Bool)
		{
			// = compares; <> and xor are the same test on bools.
			il.Emit(OpCodes.Ceq);
			if (op != BinaryOperator.Equal)
				EmitNot();
			return;
		}

		if (type == TypeSymbol.String)
		{
			// Ordinal, as Reqq compares strings (numeric model §5).
			il.Emit(OpCodes.Call, Members.CompareOrdinal);
			il.Emit(OpCodes.Ldc_I4_0);
			EmitComparison(op, unsigned: false, floating: false);
			return;
		}

		// Reference equality on two reference types, as C# allows it.
		il.Emit(OpCodes.Ceq);
		if (op == BinaryOperator.NotEqual)
			EmitNot();
	}

	void EmitNumeric(BinaryOperator op, NumericKind kind, Type clrType, bool isChecked)
	{
		if (kind == NumericKind.Decimal)
		{
			var method = op switch
			{
				BinaryOperator.Add => "op_Addition",
				BinaryOperator.Subtract => "op_Subtraction",
				BinaryOperator.Multiply => "op_Multiply",
				BinaryOperator.Divide => "op_Division",
				BinaryOperator.Remainder => "op_Modulus",
				BinaryOperator.Equal => "op_Equality",
				BinaryOperator.NotEqual => "op_Inequality",
				BinaryOperator.Less => "op_LessThan",
				BinaryOperator.LessOrEqual => "op_LessThanOrEqual",
				BinaryOperator.Greater => "op_GreaterThan",
				BinaryOperator.GreaterOrEqual => "op_GreaterThanOrEqual",
				_ => null,
			};
			il.Emit(OpCodes.Call, method is null ? PowerOrThrow(op, Members.DecimalPower) : Members.DecimalOperator(method));
			return;
		}

		var floating = kind is NumericKind.Single or NumericKind.Double;
		var unsigned = kind is NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt;
		switch (op)
		{
			case BinaryOperator.Add:
				il.Emit(floating || !isChecked ? OpCodes.Add : unsigned ? OpCodes.Add_Ovf_Un : OpCodes.Add_Ovf);
				return;
			case BinaryOperator.Subtract:
				il.Emit(floating || !isChecked ? OpCodes.Sub : unsigned ? OpCodes.Sub_Ovf_Un : OpCodes.Sub_Ovf);
				return;
			case BinaryOperator.Multiply:
				il.Emit(floating || !isChecked ? OpCodes.Mul : unsigned ? OpCodes.Mul_Ovf_Un : OpCodes.Mul_Ovf);
				return;
			case BinaryOperator.Divide:
				il.Emit(unsigned ? OpCodes.Div_Un : OpCodes.Div);
				return;
			case BinaryOperator.Remainder:
				il.Emit(unsigned ? OpCodes.Rem_Un : OpCodes.Rem);
				return;
			case BinaryOperator.Power:
				if (floating)
				{
					il.Emit(OpCodes.Call, kind == NumericKind.Single ? Members.SinglePow : Members.DoublePow);
				}
				else
				{
					EmitBool(isChecked);
					il.Emit(OpCodes.Call, Members.IntegerPower.MakeGenericMethod(clrType));
				}

				return;
			case BinaryOperator.BitwiseAnd:
				il.Emit(OpCodes.And);
				return;
			case BinaryOperator.BitwiseOr:
				il.Emit(OpCodes.Or);
				return;
			case BinaryOperator.Xor:
				il.Emit(OpCodes.Xor);
				return;
			case BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight:
				// The count is masked to the type's width, as C# masks it.
				var width = kind switch
				{
					NumericKind.Int64 or NumericKind.UInt64 => 64,
					NumericKind.NInt or NumericKind.NUInt => IntPtr.Size * 8,
					_ => 32,
				};
				il.Emit(OpCodes.Ldc_I4, width - 1);
				il.Emit(OpCodes.And);
				il.Emit(op == BinaryOperator.ShiftLeft ? OpCodes.Shl
					: op == BinaryOperator.ShiftRight && !unsigned ? OpCodes.Shr
					: OpCodes.Shr_Un);
				return;
			default:
				EmitComparison(op, unsigned, floating);
				return;
		}
	}

	static MethodInfo PowerOrThrow(BinaryOperator op, MethodInfo power) =>
		op == BinaryOperator.Power ? power : throw new InvalidOperationException($"No predefined operator {op} on decimal.");

	/// <summary>
	/// A comparison of the two values on the stack, as C# compiles it: <c>&lt;=</c> is "not greater",
	/// with the unordered form on floating point so that NaN compares false.
	/// </summary>
	void EmitComparison(BinaryOperator op, bool unsigned, bool floating)
	{
		switch (op)
		{
			case BinaryOperator.Equal:
				il.Emit(OpCodes.Ceq);
				break;
			case BinaryOperator.NotEqual:
				il.Emit(OpCodes.Ceq);
				EmitNot();
				break;
			case BinaryOperator.Less:
				il.Emit(unsigned ? OpCodes.Clt_Un : OpCodes.Clt);
				break;
			case BinaryOperator.Greater:
				il.Emit(unsigned ? OpCodes.Cgt_Un : OpCodes.Cgt);
				break;
			case BinaryOperator.LessOrEqual:
				il.Emit(unsigned || floating ? OpCodes.Cgt_Un : OpCodes.Cgt);
				EmitNot();
				break;
			case BinaryOperator.GreaterOrEqual:
				il.Emit(unsigned || floating ? OpCodes.Clt_Un : OpCodes.Clt);
				EmitNot();
				break;
			default:
				throw new InvalidOperationException($"Not a comparison: {op}.");
		}
	}

	/// <summary>
	/// <c>and</c> and <c>or</c> on <c>bool</c>, short-circuit. On <c>bool?</c> they are three-valued
	/// like C#'s <c>&amp;</c> and <c>|</c>, still skipping the right side when the left one settles the
	/// result. On <c>dynamic</c> a <c>bool</c> left side short-circuits; anything else is the operator
	/// of both run-time types.
	/// </summary>
	void EmitLogical(BoundBinary binary)
	{
		var isAnd = binary.Operator == BinaryOperator.LogicalAnd;
		var type = binary.OperandType;
		var done = il.DefineLabel();
		if (type.Kind == TypeKind.Dynamic)
		{
			var settled = il.DefineLabel();
			var left = Spill(binary.Left);
			il.Emit(OpCodes.Ldloc, left);
			il.Emit(isAnd ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
			il.Emit(OpCodes.Call, Members.Settles);
			il.Emit(OpCodes.Brtrue, settled);
			EmitSite(binary.Site!);
			il.Emit(OpCodes.Ldloc, left);
			Emit(binary.Right);
			il.Emit(OpCodes.Callvirt, Members.SiteBinary);
			il.Emit(OpCodes.Br, done);
			il.MarkLabel(settled);
			il.Emit(OpCodes.Ldloc, left);
			il.MarkLabel(done);
			Free(left);
			return;
		}

		if (!type.IsNullableValue)
		{
			Emit(binary.Left);
			il.Emit(OpCodes.Dup);
			il.Emit(isAnd ? OpCodes.Brfalse : OpCodes.Brtrue, done);
			il.Emit(OpCodes.Pop);
			Emit(binary.Right);
			il.MarkLabel(done);
			return;
		}

		// bool?: false and …, true or … settle it; with a null left side, a right side of false (and)
		// or true (or) settles it, anything else is null.
		var nullable = type.ClrType;
		var leftIsNull = il.DefineLabel();
		var takeRight = il.DefineLabel();
		var isNull = il.DefineLabel();
		var leftValue = Spill(binary.Left);
		il.Emit(OpCodes.Ldloca, leftValue);
		il.Emit(OpCodes.Call, Members.Nullable(nullable, "get_HasValue"));
		il.Emit(OpCodes.Brfalse, leftIsNull);
		il.Emit(OpCodes.Ldloca, leftValue);
		il.Emit(OpCodes.Call, Members.Nullable(nullable, "GetValueOrDefault"));
		il.Emit(isAnd ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Beq, takeRight);
		il.Emit(OpCodes.Ldloc, leftValue);
		il.Emit(OpCodes.Br, done);
		Free(leftValue);

		il.MarkLabel(takeRight);
		Emit(binary.Right);
		il.Emit(OpCodes.Br, done);

		il.MarkLabel(leftIsNull);
		var rightValue = Spill(binary.Right);
		il.Emit(OpCodes.Ldloca, rightValue);
		il.Emit(OpCodes.Call, Members.Nullable(nullable, "get_HasValue"));
		il.Emit(OpCodes.Brfalse, isNull);
		il.Emit(OpCodes.Ldloca, rightValue);
		il.Emit(OpCodes.Call, Members.Nullable(nullable, "GetValueOrDefault"));
		il.Emit(isAnd ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Beq, isNull);
		il.Emit(OpCodes.Ldloc, rightValue);
		il.Emit(OpCodes.Br, done);
		Free(rightValue);

		il.MarkLabel(isNull);
		EmitDefault(nullable);
		il.MarkLabel(done);
	}

	// ── Conversions ─────────────────────────────────────────────────────────────────

	void EmitConversion(BoundConversion conversion)
	{
		var from = conversion.Operand.Type;
		var to = conversion.Type;
		switch (conversion.Kind)
		{
			case ConversionKind.Identity:
				Emit(conversion.Operand);
				return;
			case ConversionKind.ImplicitNumeric or ConversionKind.ImplicitConstant or ConversionKind.ExplicitNumeric:
				Emit(conversion.Operand);
				EmitNumericConversion(from.Numeric, to.Numeric, conversion.IsChecked);
				return;
			case ConversionKind.ImplicitNullable:
				EmitToNullable(conversion);
				return;
			case ConversionKind.ExplicitNullable:
				Emit(conversion.Operand);
				CallOnValue(from.ClrType, Members.Nullable(from.ClrType, "get_Value"));
				return;
			case ConversionKind.ExplicitEnum when to.IsNullableValue:
				EmitToNullable(conversion);
				return;
			case ConversionKind.Unboxing:
				Emit(conversion.Operand);
				il.Emit(OpCodes.Unbox_Any, to.ClrType);
				return;
			case ConversionKind.ExplicitReference:
				Emit(conversion.Operand);
				il.Emit(OpCodes.Castclass, to.ClrType);
				return;
			case ConversionKind.ExplicitEnum:
				// On the stack an enum is its underlying number, so this is a numeric conversion.
				Emit(conversion.Operand);
				EmitNumericConversion(NumericOf(from), NumericOf(to), conversion.IsChecked);
				return;
			case ConversionKind.NullLiteral:
				Emit(conversion.Operand);
				il.Emit(OpCodes.Pop);
				EmitDefault(ClrTypeOf(to));
				return;
			case ConversionKind.ToObject or ConversionKind.Boxing:
				Emit(conversion.Operand);
				if (from.Kind == TypeKind.Clr && from.ClrType.IsValueType)
					il.Emit(OpCodes.Box, from.ClrType);
				return;
			case ConversionKind.ImplicitReference:
				Emit(conversion.Operand);
				return;
			case ConversionKind.ToDynamic:
				Emit(conversion.Operand);
				EmitToDynamic(from);
				return;
			case ConversionKind.FromDynamic:
				EmitSite(conversion.Site!);
				Emit(conversion.Operand);
				if (conversion.ReadsText)
					Emit(new BoundScriptCulture(conversion.Syntax));
				il.Emit(OpCodes.Callvirt, conversion.ReadsText ? Members.SiteCast : Members.SiteConvert);
				il.Emit(OpCodes.Call, Members.To.MakeGenericMethod(to.ClrType));
				return;
			default:
				throw new InvalidOperationException($"Not a conversion the IL tier knows: {conversion.Kind}.");
		}
	}

	/// <summary>The numeric kind of a number, or of an enum's underlying number, which is what an enum is on the stack.</summary>
	static NumericKind NumericOf(TypeSymbol type) =>
		Conversions.IsEnum(type) ? Conversions.UnderlyingOf(type).Numeric : type.Numeric;

	/// <summary><c>T</c> or <c>U?</c> to <c>T?</c>: the value converted and wrapped; null stays null.</summary>
	void EmitToNullable(BoundConversion conversion)
	{
		var from = conversion.Operand.Type;
		var to = conversion.Type;
		var fromKind = NumericOf(from.WithoutNullable);
		var toKind = NumericOf(to.WithoutNullable);
		if (!from.IsNullableValue)
		{
			Emit(conversion.Operand);
			EmitNumericConversion(fromKind, toKind, conversion.IsChecked);
			il.Emit(OpCodes.Newobj, Members.NullableConstructor(to.ClrType));
			return;
		}

		var isNull = il.DefineLabel();
		var done = il.DefineLabel();
		var value = Spill(conversion.Operand);
		il.Emit(OpCodes.Ldloca, value);
		il.Emit(OpCodes.Call, Members.Nullable(from.ClrType, "get_HasValue"));
		il.Emit(OpCodes.Brfalse, isNull);
		il.Emit(OpCodes.Ldloca, value);
		il.Emit(OpCodes.Call, Members.Nullable(from.ClrType, "GetValueOrDefault"));
		Free(value);
		EmitNumericConversion(fromKind, toKind, conversion.IsChecked);
		il.Emit(OpCodes.Newobj, Members.NullableConstructor(to.ClrType));
		il.Emit(OpCodes.Br, done);
		il.MarkLabel(isNull);
		EmitDefault(to.ClrType);
		il.MarkLabel(done);
	}

	/// <summary>
	/// C#'s numeric conversion of the value on the stack, as C# compiles it: <c>conv.ovf.*</c> for a
	/// checked narrowing, <c>conv.*</c> otherwise, and <c>decimal</c>'s operators (which throw on
	/// overflow either way). Nothing for two types that are not both numeric, or the same.
	/// </summary>
	void EmitNumericConversion(NumericKind from, NumericKind to, bool isChecked)
	{
		if (from == to || from == NumericKind.None || to == NumericKind.None)
			return;

		if (to == NumericKind.Decimal)
		{
			// decimal has no conversion from nint and nuint: C# widens them to long and ulong first.
			if (from == NumericKind.NInt)
			{
				il.Emit(OpCodes.Conv_I8);
				from = NumericKind.Int64;
			}
			else if (from == NumericKind.NUInt)
			{
				il.Emit(OpCodes.Conv_U8);
				from = NumericKind.UInt64;
			}

			var fromType = ClrTypeOf(from);
			var name = from is NumericKind.Single or NumericKind.Double ? "op_Explicit" : "op_Implicit";
			il.Emit(OpCodes.Call, Members.DecimalOperator(name, fromType));
			return;
		}

		if (from == NumericKind.Decimal)
		{
			if (to is NumericKind.NInt or NumericKind.NUInt)
			{
				var wide = to == NumericKind.NInt ? typeof(long) : typeof(ulong);
				il.Emit(OpCodes.Call, Members.DecimalOperator("op_Explicit", wide, toDecimal: false));
				il.Emit(to == NumericKind.NInt ? OpCodes.Conv_Ovf_I : OpCodes.Conv_Ovf_U_Un);
				return;
			}

			il.Emit(OpCodes.Call, Members.DecimalOperator("op_Explicit", ClrTypeOf(to), toDecimal: false));
			return;
		}

		var fromFloating = from is NumericKind.Single or NumericKind.Double;
		var fromUnsigned = from is NumericKind.Byte or NumericKind.UInt16 or NumericKind.Char or NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt;
		if (to is NumericKind.Single or NumericKind.Double)
		{
			if (from is NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt)
				il.Emit(OpCodes.Conv_R_Un);
			il.Emit(to == NumericKind.Single ? OpCodes.Conv_R4 : OpCodes.Conv_R8);
			return;
		}

		if (fromFloating)
		{
			// Unchecked, a floating-point value saturates into the target's own range: conv.u8 for ulong, as C# compiles (ulong)d.
			il.Emit(isChecked ? ConvOvf(to, unsigned: false) : Conv(to, fromUnsigned: to is NumericKind.UInt64 or NumericKind.NUInt));
			return;
		}

		if (!isChecked || NumericKinds.IsImplicit(from, to))
			il.Emit(Conv(to, fromUnsigned));
		else
			il.Emit(ConvOvf(to, fromUnsigned));
	}

	static Type ClrTypeOf(NumericKind kind) => kind switch
	{
		NumericKind.SByte => typeof(sbyte),
		NumericKind.Byte => typeof(byte),
		NumericKind.Int16 => typeof(short),
		NumericKind.UInt16 => typeof(ushort),
		NumericKind.Char => typeof(char),
		NumericKind.Int32 => typeof(int),
		NumericKind.UInt32 => typeof(uint),
		NumericKind.NInt => typeof(nint),
		NumericKind.NUInt => typeof(nuint),
		NumericKind.Int64 => typeof(long),
		NumericKind.UInt64 => typeof(ulong),
		NumericKind.Single => typeof(float),
		NumericKind.Double => typeof(double),
		NumericKind.Decimal => typeof(decimal),
		_ => throw new InvalidOperationException($"Not a numeric type: {kind}."),
	};

	/// <summary>The unchecked conversion to an integer type: truncating, or widening with the source's sign.</summary>
	static OpCode Conv(NumericKind to, bool fromUnsigned) => to switch
	{
		NumericKind.SByte => OpCodes.Conv_I1,
		NumericKind.Byte => OpCodes.Conv_U1,
		NumericKind.Int16 => OpCodes.Conv_I2,
		NumericKind.UInt16 or NumericKind.Char => OpCodes.Conv_U2,
		NumericKind.Int32 => OpCodes.Conv_I4,
		NumericKind.UInt32 => OpCodes.Conv_U4,
		NumericKind.Int64 or NumericKind.UInt64 => fromUnsigned ? OpCodes.Conv_U8 : OpCodes.Conv_I8,
		NumericKind.NInt or NumericKind.NUInt => fromUnsigned ? OpCodes.Conv_U : OpCodes.Conv_I,
		_ => throw new InvalidOperationException($"Not an integer type: {to}."),
	};

	/// <summary>The checked conversion to an integer type, from a signed or floating-point value or (<paramref name="unsigned"/>) an unsigned one.</summary>
	static OpCode ConvOvf(NumericKind to, bool unsigned) => to switch
	{
		NumericKind.SByte => unsigned ? OpCodes.Conv_Ovf_I1_Un : OpCodes.Conv_Ovf_I1,
		NumericKind.Byte => unsigned ? OpCodes.Conv_Ovf_U1_Un : OpCodes.Conv_Ovf_U1,
		NumericKind.Int16 => unsigned ? OpCodes.Conv_Ovf_I2_Un : OpCodes.Conv_Ovf_I2,
		NumericKind.UInt16 or NumericKind.Char => unsigned ? OpCodes.Conv_Ovf_U2_Un : OpCodes.Conv_Ovf_U2,
		NumericKind.Int32 => unsigned ? OpCodes.Conv_Ovf_I4_Un : OpCodes.Conv_Ovf_I4,
		NumericKind.UInt32 => unsigned ? OpCodes.Conv_Ovf_U4_Un : OpCodes.Conv_Ovf_U4,
		NumericKind.Int64 => unsigned ? OpCodes.Conv_Ovf_I8_Un : OpCodes.Conv_Ovf_I8,
		NumericKind.UInt64 => unsigned ? OpCodes.Conv_Ovf_U8_Un : OpCodes.Conv_Ovf_U8,
		NumericKind.NInt => unsigned ? OpCodes.Conv_Ovf_I_Un : OpCodes.Conv_Ovf_I,
		NumericKind.NUInt => unsigned ? OpCodes.Conv_Ovf_U_Un : OpCodes.Conv_Ovf_U,
		_ => throw new InvalidOperationException($"Not an integer type: {to}."),
	};
}
