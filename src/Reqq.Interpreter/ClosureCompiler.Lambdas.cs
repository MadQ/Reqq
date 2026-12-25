using System.Reflection;
using System.Runtime.CompilerServices;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Interpreter;

// Lambdas (.NET interop §2, Lambdas and delegates). A lambda's value is a real delegate of its
// type, made without Reflection.Emit: a Thunk instantiated for the delegate's parameter and return
// types, whose Invoke runs the lambda's closures in a frame of its own, as a procedure call does.
//
// A variable a lambda captures lives in a Cell, which its owner's frame holds in the variable's
// slot from the start of each call: every lambda made in that call shares it (by reference, as in
// C#), and it outlives the frame. A lambda's frame has one more slot, after its variables, for the
// cells it was made with (its LambdaSymbol.Captures, in order). Top-level variables need no cell:
// they live in Machine.Globals, which every lambda of the run reaches. In a program that may move to
// the IL tier, a captured variable lives in that tier's cell instead (VariableCell<T>, IsTyped), read
// through its virtual Load and Store, so a loop or a lambda that moves takes it over as it is.
sealed partial class ClosureCompiler
{
	/// <summary>The procedure or lambda whose body is being compiled; <see langword="null"/> for the top level. Says where a captured variable's cell is.</summary>
	ProcedureSymbol? context;

	/// <summary>Whether the program may move to the IL tier (<see cref="BoundProgram.MayMove"/>), so captured variables live in that tier's cells (<see cref="IsTyped"/>).</summary>
	bool typedCells;

	/// <summary>What each lambda compiled so far needs to run, so a lambda in a body compiled twice is compiled once.</summary>
	readonly Dictionary<LambdaSymbol, LambdaCode> lambdaCodes = [];

	/// <summary>
	/// The cell of a captured variable, from the body being compiled: in the variable's own slot when
	/// the body is its owner's, else among the cells the lambda was made with.
	/// </summary>
	Func<Machine, VariableCell> CellOf(VariableSymbol variable)
	{
		var slot = variable.Slot;
		if (ReferenceEquals(variable.Owner, context))
			return m => Unsafe.As<VariableCell>(m.Stack[m.Base + slot].AsReference)!;

		var lambda = (LambdaSymbol)context!;
		var closure = lambda.Variables.Count;
		var index = lambda.Captures.IndexOf(variable);
		return m => Unsafe.As<VariableCell[]>(m.Stack[m.Base + closure].AsReference)![index];
	}

	/// <summary>
	/// Whether a captured variable with an owner lives in the IL tier's cell (<see cref="VariableCell{T}"/>) rather than the
	/// interpreter's (<see cref="Cell"/>): in a program that may move (language design §11, Tiering), so a loop of its owner that
	/// moves, and the compiled code of a lambda that shares it, take the cell over as it is.
	/// </summary>
	bool IsTyped(VariableSymbol variable) => typedCells && variable.Owner is not null;

	/// <summary>Reads a captured variable with an owner from its cell (<see cref="CellOf"/>), of whichever kind it is (<see cref="IsTyped"/>).</summary>
	Eval<ReqqValue> CellLoad(VariableSymbol variable)
	{
		var cell = CellOf(variable);
		if (IsTyped(variable))
			return m => cell(m).Load();
		return m => Unsafe.As<Cell>(cell(m)).Value;
	}

	/// <summary>Writes a captured variable with an owner, where <see cref="CellLoad"/> reads it.</summary>
	Action<Machine, ReqqValue> CellStore(VariableSymbol variable)
	{
		var cell = CellOf(variable);
		if (IsTyped(variable))
			return (m, value) => cell(m).Store(value);
		return (m, value) => Unsafe.As<Cell>(cell(m)).Value = value;
	}

	/// <summary>
	/// What a call puts in the slot of each of a procedure's or a lambda's captured variables, in the order of <see cref="CapturedSlots"/>: a cell
	/// of the kind <see cref="IsTyped"/> says, holding what the slot held; null for the interpreter's own <see cref="Cell"/>.
	/// </summary>
	Func<ReqqValue, VariableCell>?[] CellMakers(ProcedureSymbol owner)
	{
		var makers = new List<Func<ReqqValue, VariableCell>?>();
		foreach (var variable in owner.Variables)
			if (variable.IsCaptured)
				makers.Add(IsTyped(variable) ? TypedCell(variable) : null);
		return [.. makers];
	}

	/// <summary>
	/// The cell of a variable an <c>interpret</c> lists, as the code gets it: a top-level variable's is in
	/// its slot (and may be another tier's, in code an <c>interpret</c> runs), any other's where
	/// <see cref="CellOf"/> finds it.
	/// </summary>
	Func<Machine, VariableCell> SharedCellOf(VariableSymbol variable)
	{
		var slot = variable.Slot;
		if (variable.Owner is null)
			return m => Unsafe.As<VariableCell>(m.Globals[slot].AsReference)!;
		return CellOf(variable);
	}

	/// <summary>The slots of the variables of <paramref name="owner"/> that lambdas capture, which a call puts in cells.</summary>
	static int[] CapturedSlots(ProcedureSymbol owner)
	{
		List<int>? slots = null;
		foreach (var variable in owner.Variables)
			if (variable.IsCaptured)
				(slots ??= []).Add(variable.Slot);
		return slots is null ? [] : [.. slots];
	}

	/// <summary>A lambda: a new delegate each time, with the cells of its captured variables as they are here.</summary>
	Eval<ReqqValue> Lambda(BoundLambda node)
	{
		var lambda = node.Lambda;
		// Once per lambda: the body it is in may be compiled twice, with tracing and without (Bodies).
		if (!lambdaCodes.TryGetValue(lambda, out var code))
		{
			// Its number and its loops', before its body is compiled, whose loops look themselves up.
			var moves = program.MayMove ? program.Movable(lambda) : null;
			if (moves is not null)
				foreach (var loop in moves.Loops)
					movable.Add(loop.Symbol, loop);
			var outer = context;
			context = lambda;
			(Code Traced, Code? Untraced) bodies;
			try
			{
				bodies = Bodies(lambda.Body, lambda.SetsTrace);
			}
			finally
			{
				context = outer;
			}

			lambdaCodes[lambda] = code = new LambdaCode(lambda, bodies.Traced, bodies.Untraced, CellMakers(lambda), moves?.Index ?? -1);
		}

		var captures = lambda.Captures;
		if (captures.Count == 0)
			return m => ReqqValue.FromReference(code.Create(m, []));

		var cells = new Func<Machine, VariableCell>[captures.Count];
		for (var i = 0; i < cells.Length; i++)
			cells[i] = CellOf(captures[i]);
		return m =>
		{
			var closure = new VariableCell[cells.Length];
			for (var i = 0; i < closure.Length; i++)
				closure[i] = cells[i](m);
			return ReqqValue.FromReference(code.Create(m, closure));
		};
	}

	/// <summary>What a lambda's delegate needs to run it, made once per lambda: its frame's shape, its body, and the thunk type for its delegate type.</summary>
	internal sealed class LambdaCode
	{
		readonly int frameSize;
		readonly int closureSlot;
		readonly int[] parameterSlots;
		readonly (int Slot, Eval<ReqqValue> Value)[] defaults;
		readonly int[] capturedSlots;

		/// <summary>For each of <see cref="capturedSlots"/>, what makes its cell; null for the interpreter's own (<see cref="CellMakers"/>).</summary>
		readonly Func<ReqqValue, VariableCell>?[] cellMakers;

		/// <summary>The lambda's number, by which a run that has moved asks for its compiled delegate (<see cref="CompiledScript.Lambda"/>); -1 in a program that cannot move.</summary>
		public readonly int Index;

		readonly Code body;
		readonly Code? untraced;

		/// <summary>Bit <c>i</c> set: parameter <c>i</c> is <c>dynamic</c>, an <c>object</c> to .NET whose primitive values are held inline.</summary>
		readonly ulong dynamicParameters;

		readonly Type delegateType;
		readonly ConstructorInvoker newThunk;
		readonly MethodInfo invoke;

		/// <summary>Whether the delegate type is the thunk's own <c>Func</c> or <c>Action</c>, which it makes without reflection.</summary>
		readonly bool natural;

		public LambdaCode(LambdaSymbol lambda, Code body, Code? untraced, Func<ReqqValue, VariableCell>?[] cellMakers, int index)
		{
			this.cellMakers = cellMakers;
			Index = index;
			this.body = body;
			this.untraced = untraced;
			frameSize = lambda.Variables.Count + 1;
			closureSlot = lambda.Variables.Count;
			defaults = SlotDefaults(lambda.Variables);
			capturedSlots = CapturedSlots(lambda);
			parameterSlots = new int[lambda.Parameters.Length];
			for (var i = 0; i < parameterSlots.Length; i++)
			{
				parameterSlots[i] = lambda.Parameters[i].Slot;
				if (lambda.Parameters[i].Type!.Kind == TypeKind.Dynamic)
					dynamicParameters |= 1UL << i;
			}

			delegateType = lambda.DelegateType.ClrType;
			var signature = delegateType.GetMethod("Invoke")!;
			var types = new List<Type>(parameterSlots.Length + 1);
			foreach (var parameter in signature.GetParameters())
				types.Add(parameter.ParameterType);
			var n = types.Count;
			Type thunk;
			if (signature.ReturnType == typeof(void))
			{
				thunk = n == 0 ? typeof(ActionThunk) : Thunks.Actions[n].MakeGenericType([.. types]);
				natural = n == 0 ? delegateType == typeof(Action) : delegateType.IsGenericType && delegateType.GetGenericTypeDefinition() == Thunks.ActionTypes[n];
			}
			else
			{
				types.Add(signature.ReturnType);
				thunk = Thunks.Funcs[n].MakeGenericType([.. types]);
				natural = delegateType.IsGenericType && delegateType.GetGenericTypeDefinition() == Thunks.FuncTypes[n];
			}

			newThunk = ConstructorInvoker.Create(thunk.GetConstructors()[0]);
			invoke = thunk.GetMethod("Invoke")!;
		}

		public bool IsDynamic(int parameter) => (dynamicParameters >> parameter & 1) != 0;

		public bool HasDynamicParameters => dynamicParameters != 0;

		/// <summary>A delegate of the lambda's type, for <paramref name="run"/>, with <paramref name="cells"/>.</summary>
		public Delegate Create(Machine run, VariableCell[] cells)
		{
			var thunk = (Thunk)newThunk.Invoke(this, run, cells);
			var made = natural ? thunk.Natural() : invoke.CreateDelegate(delegateType, thunk);
			thunk.Own = made;
			return made;
		}

		/// <summary>
		/// One call of the lambda, as <see cref="ClosureCompiler.Call"/> runs a procedure: a frame with the
		/// arguments, the defaults and the cells, the depth checked, the body, the frame given back. Once the run
		/// has moved, it is a call of the lambda's compiled code, and <paramref name="thunk"/> goes there by itself from then on.
		/// </summary>
		public ReqqValue Run(Thunk thunk, Machine run, VariableCell[] cells, scoped ReadOnlySpan<ReqqValue> arguments)
		{
			var m = run.ForThisThread();
			// Counted before the filter below, as compiled code counts it (Enter): the error then has no place,
			// and the statement that called out gives it one, in whichever run that is (#12).
			if (m.Depth == ReqqException.MaxCallDepth)
				throw m.CallTooDeep();
			// Before the filter too: the statement that called out places it, as it places RQ1003.
			m.Check();
			// The limit and the check come first, as in a procedure's call; the compiled lambda counts the call itself.
			if (m.Compiled() is { } compiled && thunk.MoveTo(compiled))
				return thunk.CallMoved(arguments);
			RuntimeHelpers.EnsureSufficientExecutionStack();

			var frame = m.Push(frameSize);
			var caller = m.Base;
			var depth = m.Depth;
			var statement = m.Current;
			try
			{
				var stack = m.Stack;
				for (var i = 0; i < arguments.Length; i++)
					stack[frame + parameterSlots[i]] = arguments[i];
				foreach (var (slot, value) in defaults)
					stack[frame + slot] = value(m);
				for (var i = 0; i < capturedSlots.Length; i++)
				{
					var held = stack[frame + capturedSlots[i]];
					stack[frame + capturedSlots[i]] = ReqqValue.FromReference(cellMakers[i] is { } make ? make(held) : new Cell(held));
				}

				stack[frame + closureSlot] = ReqqValue.FromReference(cells);

				m.Base = frame;
				m.Depth = depth + 1;
				var result = BodyFor(m, body, untraced)(m) == Flow.Return ? m.ReturnValue : ReqqValue.Null;
				m.ReturnValue = default;
				return result;
			}
			catch (Exception error) when (m.Locate(error))
			{
				// The place, here: on another thread the run's own filter never sees the statement that failed, and .NET code
				// that called the lambda may wrap the error (List.Sort), which the run then unwraps (ScriptErrors).
				throw; // never: Locate is a filter that says no
			}
			finally
			{
				// The caller's statement again, however the lambda ended: .NET code that catches what the lambda threw and throws
				// its own (List.Sort) throws it at the statement that called that code, as the IL tier's local for it says.
				m.Current = statement;
				m.Base = caller;
				m.Depth = depth;
				m.Pop(frame, frameSize);
			}
		}
	}
}

/// <summary>
/// Where a captured variable lives: shared by its owner's frame, every lambda made in that call and the
/// code of the <c>interpret</c>s that list it, and outliving them. The interpreter reads <see cref="Value"/>
/// directly; <see cref="VariableCell"/> is for code that may also get the IL tier's cells.
/// </summary>
sealed class Cell(ReqqValue value) : VariableCell
{
	public ReqqValue Value = value;

	public override ReqqValue Load() => Value;

	public override void Store(ReqqValue value) => Value = value;
}

/// <summary>
/// Where a REPL entry keeps a top-level variable that takes the place of a session variable (<see cref="VariableSymbol.Replaces"/>): it knows whether
/// the entry has assigned it, as one that failed first must not cost the session the value it had.
/// </summary>
sealed class ReplacingCell(ReqqValue value) : VariableCell
{
	ReqqValue value = value;

	/// <summary>Whether anything was stored here since the entry started.</summary>
	public bool IsAssigned { get; private set; }

	public override ReqqValue Load() => value;

	public override void Store(ReqqValue value)
	{
		this.value = value;
		IsAssigned = true;
	}
}
