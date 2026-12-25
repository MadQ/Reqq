using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Interpreter;

/// <summary>
/// Turns a bound program into closures (see <see cref="ScriptInterpreter"/>): one per node, made
/// once, which does that node's work and calls the closures of its children.
/// </summary>
/// <remarks>
/// A closure captures only what the tree says (its children's closures, slots, operators, and its
/// statement for the place of an error), never anything of a run. A statement that can fail sets
/// <see cref="Machine.Current"/> first; <c>leave</c>, <c>iterate</c>, <c>jump</c> and labels cannot
/// fail, and do not.
/// </remarks>
sealed partial class ClosureCompiler
{
	readonly BoundProgram program;
	readonly Dictionary<ProcedureSymbol, Procedure> procedures = [];

	ClosureCompiler(BoundProgram program) => this.program = program;

	/// <summary>The closures of <paramref name="program"/>: its top level, which reaches its procedures through its calls.</summary>
	public static Code Compile(BoundProgram program)
	{
		var compiler = new ClosureCompiler(program) { traces = program.Traces, typedCells = program.MayMove };
		foreach (var loop in program.Loops)
			compiler.movable.Add(loop.Symbol, loop);
		for (var i = 0; i < program.Procedures.Length; i++)
			compiler.procedures.Add(program.Procedures[i], new Procedure(program.Procedures[i], i, compiler.CellMakers(program.Procedures[i])));

		// The bodies once every procedure has its holder: a body can call any of them, itself included.
		foreach (var procedure in program.Procedures)
		{
			compiler.context = procedure;
			(compiler.procedures[procedure].Body, compiler.procedures[procedure].Untraced) = compiler.Bodies(procedure.Body, procedure.SetsTrace);
		}

		compiler.context = null;
		var (traced, untraced) = compiler.Bodies(program.Main, program.MainSetsTrace);
		var main = untraced is null ? traced : m => BodyFor(m, traced, untraced)(m);

		// A variable an interpret gives this code starts as the cell it is given (ScriptInterpreter.RunInterpreted); one
		// an interpret of this program lists starts at its default, in a cell of its own.
		var defaults = SlotDefaults(program.Variables.Where(v => !v.IsGiven));
		var cells = program.Variables.Where(v => v is { IsCaptured: true, IsGiven: false }).Select(v => (v.Slot, Make: v.Replaces ? value => new ReplacingCell(value) : program.MayMove ? TypedCell(v) : null)).ToArray();
		if (defaults.Length == 0 && cells.Length == 0)
			return main;
		return m =>
		{
			foreach (var (slot, value) in defaults)
				m.Globals[slot] = value(m);
			foreach (var (slot, make) in cells)
				m.Globals[slot] = ReqqValue.FromReference(make is null ? new Cell(m.Globals[slot]) : make(m.Globals[slot]));
			return main(m);
		};
	}

	/// <summary>
	/// What makes the cell of <paramref name="variable"/> in a program that may move to the IL tier (<see cref="BoundProgram.MayMove"/>):
	/// the IL tier's own (<see cref="VariableSymbol.CellType"/>), so that code takes it over as it is. Its constructor is found
	/// once, here, not at every run.
	/// </summary>
	static Func<ReqqValue, VariableCell> TypedCell(VariableSymbol variable)
	{
		var make = typeof(ClosureCompiler).GetMethod(nameof(NewCell), BindingFlags.NonPublic | BindingFlags.Static)!
			.MakeGenericMethod(variable.Type!.StorageType).CreateDelegate<Func<VariableCell>>();
		return value =>
		{
			var cell = make();
			// A slot no default was given to holds nothing, which the cell's own default stands for.
			if (!value.IsNull)
				cell.Store(value);
			return cell;
		};
	}

	static VariableCell NewCell<T>() => new VariableCell<T>();

	/// <summary>What a call needs: the size of the callee's frame, the slots of its parameters, of its variables that start at a default (<see cref="SlotDefaults"/>) and of those that live in cells (<see cref="CapturedSlots"/>), and its body.</summary>
	sealed class Procedure
	{
		public readonly int FrameSize;
		public readonly int[] ParameterSlots;
		public readonly (int Slot, Eval<ReqqValue> Value)[] Defaults;
		public readonly int[] CapturedSlots;

		/// <summary>For each of <see cref="CapturedSlots"/>, what makes its cell; null for the interpreter's own (<see cref="CellMakers"/>).</summary>
		public readonly Func<ReqqValue, VariableCell>?[] CellMakers;
		public Code Body = static m => Flow.Normal;
		/// <summary>The body's copy without tracing, run while the setting is off; null for a body compiled once (<see cref="Bodies"/>).</summary>
		public Code? Untraced;

		/// <summary>The procedure's number in the program, by which a run that has moved calls its compiled code (<see cref="CompiledScript.Call"/>).</summary>
		public readonly int Index;

		public Procedure(ProcedureSymbol symbol, int index, Func<ReqqValue, VariableCell>?[] cellMakers)
		{
			Index = index;
			FrameSize = symbol.Variables.Count;
			Defaults = SlotDefaults(symbol.Variables);
			CapturedSlots = ClosureCompiler.CapturedSlots(symbol);
			CellMakers = cellMakers;
			ParameterSlots = new int[symbol.Parameters.Length];
			for (var i = 0; i < ParameterSlots.Length; i++)
				ParameterSlots[i] = symbol.Parameters[i].Slot;
		}
	}

	// ── Statements ──────────────────────────────────────────────────────────────────

	Code Statement(BoundStatement statement)
	{
		nesting++;
		var code = StatementCode(statement);
		// As Nested, for a statement.
		return nesting-- % CheckedLevels != 0 ? code : m =>
		{
			System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
			return code(m);
		};
	}

	Code StatementCode(BoundStatement statement) => (tracing ? statement : BoundTraced.Untraced(statement)) switch
	{
		BoundBlock block => Block(block),
		BoundAssignment assignment => Assignment(assignment),
		BoundMemberAssignment assignment => MemberAssignment(assignment),
		BoundExpressionStatement expression => ExpressionStatement(expression),
		BoundSay say => Say(say),
		BoundIf branch => If(branch),
		BoundLoop loop => Loop(loop),
		BoundForEach forEach => ForEach(forEach),
		BoundSelect select => Select(select),
		BoundTryFinally protectedBlock => TryFinally(protectedBlock),
		BoundTryCatch tried => TryCatch(tried),
		BoundRaise raise => Raise(raise),
		BoundLeave leave => Leave(leave.Loop),
		BoundIterate iterate => Iterate(iterate.Loop),
		BoundLabelStatement => static m => Flow.Normal,
		BoundJump jump => Jump(jump),
		BoundReturn ret => Return(ret),
		BoundExit exit => Exit(exit),
		BoundInterpret interpret => Interpret(interpret),
		// A body compiled without tracing has no trace: one would have made it a body that sets the setting.
		BoundTrace trace => tracing ? Trace(trace) : static m => Flow.Normal,
		BoundTracePoint point => tracing ? TracePoint(point, static m => Flow.Normal) : static m => Flow.Normal,
		// While the setting is off nothing pauses: a pause is due only after a clause was shown.
		BoundPause pause => tracing ? Pause(pause) : static m => Flow.Normal,
		_ => throw new InvalidOperationException($"Not a statement the interpreter knows: {statement.GetType().Name}."),
	};

	/// <summary>The statements in order. A <c>jump</c> to a label of this block continues after the label; one to a label further out leaves.</summary>
	Code Block(BoundBlock block)
	{
		var statements = block.Statements;
		if (statements.Length == 0)
			return static m => Flow.Normal;
		// A clause's trace point goes into the closure of what follows it, so tracing does not cost a block per clause.
		if (statements[0] is BoundTracePoint point && !HasLabel(statements))
		{
			var rest = Block(new BoundBlock(block.Syntax, statements[1..]));
			return tracing ? TracePoint(point, rest) : rest;
		}

		var code = new Code[statements.Length];
		Dictionary<LabelSymbol, int>? labels = null;
		for (var i = 0; i < statements.Length; i++)
		{
			code[i] = Statement(statements[i]);
			if (statements[i] is BoundLabelStatement label)
				(labels ??= []).TryAdd(label.Label, i);
		}

		if (labels is null)
		{
			if (code.Length == 1)
				return code[0];
			return m =>
			{
				foreach (var statement in code)
				{
					var flow = statement(m);
					if (flow != Flow.Normal)
						return flow;
				}

				return Flow.Normal;
			};
		}

		return m =>
		{
			for (var i = 0; i < code.Length; i++)
			{
				var flow = code[i](m);
				if (flow == Flow.Normal)
					continue;
				if (flow == Flow.Jump && labels.TryGetValue(m.FlowLabel!, out var at))
				{
					i = at; // the loop's i++ moves past the label
					continue;
				}

				return flow;
			}

			return Flow.Normal;
		};
	}

	/// <summary>
	/// The body, then the finally block however the body ends: a flow it returns (leave, jump,
	/// return, exit) or an exception passes through C#'s own finally. An error's place is taken by
	/// an exception filter before any finally runs, so the finally block does not move it.
	/// </summary>
	Code TryFinally(BoundTryFinally statement)
	{
		var body = Statement(statement.Body);
		finallyDepth++;
		var @finally = Statement(statement.Finally);
		finallyDepth--;
		if (!statement.Awaits)
		{
			return m =>
			{
				try
				{
					return body(m);
				}
				finally
				{
					@finally(m);
				}
			};
		}

		// A finally that awaits runs after the block, as C# and the IL tier run one (BoundTryFinally.Awaits): an error is
		// placed as it is thrown, held, and thrown again after the finally, which so runs before a 'when' further out tests it.
		return m =>
		{
			Exception? held = null;
			var flow = default(Flow);
			try
			{
				flow = body(m);
			}
			catch (Exception error) when (Placed(m, error))
			{
				held = error;
			}

			@finally(m);
			if (held is not null)
				throw Raising.Rethrow(held);
			return flow;
		};

		static bool Placed(Machine m, Exception error)
		{
			m.Locate(error);
			return true;
		}
	}

	Code Assignment(BoundAssignment assignment)
	{
		var value = Expression(assignment.Value);
		var slot = assignment.Variable.Slot;
		if (assignment.Variable is { IsCaptured: true, Owner: null })
		{
			var store = Store(assignment.Variable);
			return m =>
			{
				m.Current = assignment;
				store(m, value(m));
				return Flow.Normal;
			};
		}

		if (assignment.Variable.IsCaptured)
		{
			var store = CellStore(assignment.Variable);
			return m =>
			{
				m.Current = assignment;
				store(m, value(m));
				return Flow.Normal;
			};
		}

		if (assignment.Variable.Owner is null)
		{
			return m =>
			{
				m.Current = assignment;
				m.Globals[slot] = value(m);
				return Flow.Normal;
			};
		}

		return m =>
		{
			m.Current = assignment;
			// The value first: a call in it can grow the stack, and m.Stack[…] = would write to the old one.
			var result = value(m);
			m.Stack[m.Base + slot] = result;
			return Flow.Normal;
		};
	}

	Code ExpressionStatement(BoundExpressionStatement statement)
	{
		var expression = Expression(statement.Expression);
		return m =>
		{
			m.Current = statement;
			expression(m);
			return Flow.Normal;
		};
	}

	Code Say(BoundSay say)
	{
		if (say.IsWarning)
		{
			var warning = say.Value is null ? static m => ReqqValue.FromObject("") : Expression(say.Value);
			return m =>
			{
				m.Current = say;
				m.ThisRun.Warn(m.Output, ReqqText.Format(warning(m), m.Culture));
				return Flow.Normal;
			};
		}

		if (say.Value is null)
		{
			return m =>
			{
				m.Current = say;
				ScriptOutput.Say(m.Output, "");
				return Flow.Normal;
			};
		}

		var value = Expression(say.Value);
		if (say.IsEcho)
		{
			return m =>
			{
				m.Current = say;
				var said = value(m);
				if (!said.IsNull)
					ScriptOutput.Say(m.Output, ReqqText.Format(said, m.Culture));
				return Flow.Normal;
			};
		}

		return m =>
		{
			m.Current = say;
			ScriptOutput.Say(m.Output, ReqqText.Format(value(m), m.Culture));
			return Flow.Normal;
		};
	}

	Code If(BoundIf branch)
	{
		var condition = Condition(branch.Condition);
		var then = Statement(branch.Then);
		if (branch.Else is null)
		{
			return m =>
			{
				m.Current = branch;
				return condition(m) ? then(m) : Flow.Normal;
			};
		}

		var otherwise = Statement(branch.Else);
		return m =>
		{
			m.Current = branch;
			return condition(m) ? then(m) : otherwise(m);
		};
	}

	/// <summary>
	/// The shape <see cref="BoundLoop"/> describes: test, body, (iterate lands here) bottom test,
	/// increment. The tests run again after the body's statements: an error in one happens in the loop's
	/// statement, not the body's last one.
	/// </summary>
	Code Loop(BoundLoop loop)
	{
		var moves = movable.GetValueOrDefault(loop.Loop);
		var frameSize = moves?.FrameSize ?? 0;
		var initializer = loop.Initializer is { } i ? Statement(i) : null;
		var condition = loop.Condition is { } c ? Condition(c) : null;
		var body = Statement(loop.Body);
		var increment = loop.Increment is { } n ? Statement(n) : null;
		var bottom = loop.BottomCondition is { } b ? Condition(b) : null;
		var symbol = loop.Loop;
		return m =>
		{
			m.Current = loop;
			initializer?.Invoke(m);
			while (true)
			{
				// Every pass, before the test, as compiled code checks it: a cancelled run stops at the loop.
				m.Current = loop;
				m.Check();
				// A run that has moved to the IL tier goes on with the rest of the loop there, from this pass (language design §11,
				// Tiering, slice 3), when the loop can move.
				if (moves is not null && m.Compiled() is { } compiled)
					return Resume(m, compiled, moves, frameSize);
				if (condition is not null && !condition(m))
					break;

				var flow = body(m);
				if (flow != Flow.Normal)
				{
					if (flow == Flow.Leave && m.FlowLoop == symbol)
						break;
					if (flow != Flow.Iterate || m.FlowLoop != symbol)
						return flow;
				}

				// The bottom test before the step, as Rexx's 'do i = 1 to 5 until x': it sees the pass just run.
				if (bottom is not null)
				{
					m.Current = loop;
					if (!bottom(m))
						break;
				}

				increment?.Invoke(m);
			}

			return Flow.Normal;
		};
	}

	/// <summary>The loops a run can move to the IL tier at a pass (<see cref="BoundProgram.Loops"/>, <see cref="BoundProgram.Movable"/>), by their symbol.</summary>
	readonly Dictionary<LoopSymbol, MovableLoop> movable = [];

	/// <summary>
	/// The rest of <paramref name="moved"/>, run by its compiled code (<see cref="CompiledScript.Resume"/>) with the variables of
	/// the frame it is in, which that code takes and gives back; then the flow that goes on from how it ended, as the interpreted
	/// loop would have given it. A procedure's frame goes as a copy: compiled code can call an interpreted lambda, whose frame can
	/// grow <see cref="Machine.Stack"/> into a new array. An error leaves the frame as it was, which nothing reads after it.
	/// </summary>
	static Flow Resume(Machine m, CompiledScript compiled, MovableLoop moved, int frameSize)
	{
		int code;
		ReqqValue returned;
		if (moved.Owner is null)
		{
			code = compiled.Resume(moved.Index, m.Globals, 0, out returned);
		}
		else
		{
			var frame = m.Stack.AsSpan(m.Base, frameSize).ToArray();
			code = compiled.Resume(moved.Index, frame, 0, out returned);
			frame.CopyTo(m.Stack, m.Base);
		}

		switch (code)
		{
			case CompiledScript.LoopEnded:
				return Flow.Normal;
			case CompiledScript.LoopReturned:
				m.ReturnValue = returned;
				return Flow.Return;
		}

		var exit = moved.Exits[code - CompiledScript.FirstLoopExit];
		switch (exit.Kind)
		{
			case LoopExitKind.Leave:
				m.FlowLoop = (LoopSymbol)exit.Target;
				return Flow.Leave;
			case LoopExitKind.Iterate:
				m.FlowLoop = (LoopSymbol)exit.Target;
				return Flow.Iterate;
			default:
				m.FlowLabel = (LabelSymbol)exit.Target;
				return Flow.Jump;
		}
	}

	/// <summary>
	/// <c>do x over items</c>: an array's elements, a string's characters, or what the collection's
	/// enumerator gives, which is disposed however the loop ends; a null collection runs no passes (§5).
	/// A walk over an array or a string that can move (language design §11, Tiering, slice 3b) hands the
	/// rest of it to compiled code after a pass's check, with the collection and the next index in the
	/// loop's variables (<see cref="BoundForEach.Items"/>), where that code takes them from.
	/// </summary>
	Code ForEach(BoundForEach loop)
	{
		var moves = movable.GetValueOrDefault(loop.Loop);
		var frameSize = moves?.FrameSize ?? 0;
		var storeItems = moves is not null ? Store(loop.Items!) : null;
		var storeIndex = moves is not null ? Store(loop.Index!) : null;
		var collection = Expression(loop.Collection);
		var body = Statement(loop.Body);
		var bottom = loop.BottomCondition is { } b ? Condition(b) : null;
		var symbol = loop.Loop;
		var slot = loop.Element.Slot;
		var global = loop.Element.Owner is null;
		var cell = loop.Element.IsCaptured && !global ? CellStore(loop.Element) : null;
		var shared = loop.Element.IsCaptured && global ? Store(loop.Element) : null;
		var elementIsReference = IsReference(loop.Element.Type!);
		if (loop.Enumerator is { } info)
		{
			// The enumerator is a box for a struct one: MoveNext changes that box, as C# changes its local.
			var getEnumerator = MethodInvoker.Create(info.GetEnumerator);
			// An extension GetEnumerator (.NET interop §2) is given the collection.
			var extension = info.GetEnumerator.IsStatic;
			var moveNext = MethodInvoker.Create(info.MoveNext);
			var current = MethodInvoker.Create(info.Current);
			var wrap = Wrap(loop.Element.Type!);
			return m =>
			{
				m.Current = loop;
				if (collection(m).ToObject() is not { } items)
					return Flow.Normal;
				var enumerator = (extension ? Invoke(getEnumerator, null, [items]) : Invoke(getEnumerator, items)) ?? throw new NullReferenceException();
				try
				{
					while ((bool)Invoke(moveNext, enumerator)!)
					{
						if (Pass(m, wrap(Invoke(current, enumerator)), null, 0) is { } flow)
							return flow;
						m.Current = loop;
					}

					return Flow.Normal;
				}
				finally
				{
					// What each EnumeratorDisposal comes to once the enumerator exists.
					(enumerator as IDisposable)?.Dispose();
				}
			};
		}

		return m =>
		{
			m.Current = loop;
			switch (collection(m).ToObject())
			{
				case null:
					return Flow.Normal;
				case string text:
					for (var i = 0; i < text.Length; i++)
						if (Pass(m, ReqqValue.From(text[i]), text, i + 1) is { } flow)
							return flow;
					return Flow.Normal;
				case byte[] bytes:
					for (var i = 0; i < bytes.Length; i++)
						if (Pass(m, ReqqValue.From(bytes[i]), bytes, i + 1) is { } flow)
							return flow;
					return Flow.Normal;
				case Array array when array.GetType().IsSZArray:
					// A zero-based vector only: the binder walks a typed multi-dimensional array with its enumerator, and any other
					// array (one of rank 1 whose lower bound is not 0 too) goes on to IEnumerable below, as the IL tier walks it.
					for (var i = 0; i < array.Length; i++)
					{
						var item = array.GetValue(i);
						if (Pass(m, elementIsReference ? ReqqValue.FromReference(item) : ReqqValue.FromObject(item), array, i + 1) is { } flow)
							return flow;
					}

					return Flow.Normal;
				case System.Collections.IEnumerable items:
					// Only a dynamic collection gets here; C#'s foreach disposes the enumerator, as dynamic's does.
					foreach (var item in items)
					{
						if (Pass(m, ReqqValue.FromObject(item), null, 0) is { } flow)
							return flow;
						m.Current = loop;
					}

					return Flow.Normal;
				case var other:
					throw DynamicOperations.NotACollection(other);
			}
		};

		// One pass: null to go on, or the flow that ends the loop (Normal for a leave of this loop). A walk by index gives its
		// collection and the next element's index, which a pass that moves hands over.
		Flow? Pass(Machine m, ReqqValue value, object? walked, int next)
		{
			if (cell is not null)
				cell(m, value); // one cell for the whole loop: every lambda made in it shares the variable
			else if (shared is not null)
				shared(m, value); // a top-level variable an interpret lists
			else if (global)
				m.Globals[slot] = value;
			else
				m.Stack[m.Base + slot] = value;
			// After the element is stored, as compiled code checks it, so a finally that reads it agrees on both tiers.
			m.Current = loop;
			m.Check();
			// A run that has moved goes on with the rest of the walk in compiled code, from this pass's body, as Loop does.
			if (moves is not null && m.Compiled() is { } compiled)
			{
				storeItems!(m, ReqqValue.FromReference(walked));
				storeIndex!(m, ReqqValue.From(next));
				return Resume(m, compiled, moves, frameSize);
			}

			var flow = body(m);
			if (flow == Flow.Leave && m.FlowLoop == symbol)
				return Flow.Normal;
			if (flow is not (Flow.Normal or Flow.Iterate) || (flow == Flow.Iterate && m.FlowLoop != symbol))
				return flow;
			if (bottom is not null)
			{
				m.Current = loop;
				if (!bottom(m))
					return Flow.Normal;
			}

			return null;
		}
	}

	Code Select(BoundSelect select)
	{
		var conditions = new Eval<bool>[select.Cases.Length];
		var bodies = new Code[select.Cases.Length];
		for (var i = 0; i < conditions.Length; i++)
		{
			conditions[i] = Condition(select.Cases[i].Condition);
			bodies[i] = Statement(select.Cases[i].Body);
		}

		var otherwise = select.Otherwise is { } o ? Statement(o) : null;
		return m =>
		{
			m.Current = select;
			for (var i = 0; i < conditions.Length; i++)
				if (conditions[i](m))
					return bodies[i](m);
			if (otherwise is not null)
				return otherwise(m);
			m.Current = select;
			throw ReqqErrors.NoMatchingWhen();
		};
	}

	static Code Leave(LoopSymbol loop) => m =>
	{
		m.FlowLoop = loop;
		return Flow.Leave;
	};

	static Code Iterate(LoopSymbol loop) => m =>
	{
		m.FlowLoop = loop;
		return Flow.Iterate;
	};

	/// <summary><c>jump</c>, which checks for cancellation first: a <c>jump</c> back is a loop.</summary>
	static Code Jump(BoundJump jump)
	{
		var label = jump.Label;
		return m =>
		{
			m.Current = jump;
			m.Check();
			m.FlowLabel = label;
			return Flow.Jump;
		};
	}

	Code Return(BoundReturn ret)
	{
		var value = ret.Value is { } v ? Expression(v) : null;
		return m =>
		{
			m.Current = ret;
			m.ReturnValue = value is null ? ReqqValue.Null : value(m);
			return Flow.Return;
		};
	}

	Code Exit(BoundExit exit)
	{
		var value = exit.Value is { } v ? Expression(v) : null;
		// A finally drops what its block returns (TryFinally), so an exit there throws, at the top
		// level too, as on the IL tier, where no leave may leave a finally.
		var inFinally = finallyDepth > 0;
		return m =>
		{
			m.Current = exit;
			var result = value is null ? ReqqValue.Null : value(m);
			if (m.Depth > 0 || inFinally)
				throw m.Exiting(result);
			// It checks as the thrown one does (Machine.Exiting): every exit is a check (language design §7, Cancellation).
			m.Check();
			// At the top level there is no call to unwind: exit is a top-level return, as on the IL tier.
			m.ReturnValue = result;
			m.Exited = true;
			// The run ends with this exit, as with one its top level caught: the finally blocks it returns through run to their ends.
			m.ThisRun.ExitCaught();
			return Flow.Return;
		};
	}

	/// <summary>
	/// <c>interpret</c>: the host compiles the code and runs it on a machine of its own in this run
	/// (<see cref="InterpretCode"/>), counted as a call, as the IL tier counts it, so code that
	/// interprets itself without end is RQ1003. The count is this machine's too while the code runs, for
	/// a lambda of the script that the code calls.
	/// </summary>
	Code Interpret(BoundInterpret statement)
	{
		var code = Typed<string?>(statement.Code);
		var abutment = statement.Abutment;
		var isChecked = statement.IsChecked;
		var list = statement.List;
		var given = new Func<Machine, VariableCell>[statement.Variables.Length];
		for (var i = 0; i < given.Length; i++)
			given[i] = SharedCellOf(statement.Variables[i]);
		return m =>
		{
			m.Current = statement;
			var text = code(m) ?? "";
			VariableCell[] cells = given.Length == 0 ? [] : new VariableCell[given.Length];
			for (var i = 0; i < cells.Length; i++)
				cells[i] = given[i](m);
			RunInterpreted(m, text, abutment, isChecked, list, cells);
			return Flow.Normal;
		};
	}

	/// <summary>
	/// Runs <paramref name="text"/> as the code of an <c>interpret</c>, or a line typed at a pause, with <paramref name="cells"/>:
	/// counted as a call, so code that interprets itself without end is RQ1003, as on the IL tier (<see cref="CompiledScript"/>).
	/// </summary>
	static void RunInterpreted(Machine m, string text, bool abutment, bool isChecked, int list, VariableCell[] cells)
	{
		var interpret = m.Interpret ?? throw new InvalidOperationException("The script interprets code, and its host gave it nothing to interpret code with.");
		var depth = m.Depth;
		if (depth == ReqqException.MaxCallDepth)
			throw ReqqErrors.CallTooDeep();
		m.Check();
		System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
		m.Depth = depth + 1;
		try
		{
			interpret(text, abutment, isChecked, list, cells, m.Interpreting(depth + 1));
		}
		finally
		{
			m.Depth = depth;
		}
	}

	/// <summary>A condition: a <c>bool</c>. The binder converts a <c>dynamic</c> one (a loop's test on a dynamic control variable) by a site.</summary>
	Eval<bool> Condition(BoundExpression condition) => Bool(condition);

	// ── Variables ───────────────────────────────────────────────────────────────────

	// A variable without an owner is the top level's, also when a procedure or a lambda reads it; a
	// captured one is in a cell (ClosureCompiler.Lambdas.cs); any other is in the running frame. A
	// top-level variable an interpret lists has its cell in its slot, and in the code that interpret runs
	// that cell may be the IL tier's (VariableCell<T>), so it is read through VariableCell, not as a Cell.
	Eval<ReqqValue> Load(VariableSymbol variable)
	{
		var slot = variable.Slot;
		if (variable is { IsCaptured: true, Owner: null })
			return m => Unsafe.As<VariableCell>(m.Globals[slot].AsReference)!.Load();

		if (variable.IsCaptured)
			return CellLoad(variable);

		if (variable.Owner is null)
			return m => m.Globals[slot];
		return m => m.Stack[m.Base + slot];
	}

	/// <summary>Writes a variable, wherever <see cref="Load"/> reads it from.</summary>
	Action<Machine, ReqqValue> Store(VariableSymbol variable)
	{
		var slot = variable.Slot;
		if (variable is { IsCaptured: true, Owner: null })
			return (m, value) => Unsafe.As<VariableCell>(m.Globals[slot].AsReference)!.Store(value);

		if (variable.IsCaptured)
			return CellStore(variable);

		if (variable.Owner is null)
			return (m, value) => m.Globals[slot] = value;
		return (m, value) => m.Stack[m.Base + slot] = value;
	}

	/// <summary>Whether values of the type are held as references (see <see cref="ReqqValue"/>): reference types, <c>object</c> included.</summary>
	static bool IsReference(TypeSymbol type) => type.Kind == TypeKind.Clr && !type.ClrType.IsValueType;
}
