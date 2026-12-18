using Reqq.Runtime;
using LambdaCode = Reqq.Interpreter.ClosureCompiler.LambdaCode;

namespace Reqq.Interpreter;

// The objects a lambda's delegate is bound to (see ClosureCompiler.Lambdas.cs). One generic class
// per arity, instantiated with the delegate's parameter and return types, so a delegate of any type
// with up to 16 parameters is a real delegate of that type, made without Reflection.Emit: Func and
// Action by their constructor, any other by MethodInfo.CreateDelegate. Under Native AOT an
// instantiation over value types must be kept by the host (a known gap, .NET interop §2).
//
// The arguments go into a span on the stack (a collection expression), so a call allocates nothing
// of its own beyond what the lambda's body does.

/// <summary>What every thunk does: an argument in as a value, the lambda run, the result out.</summary>
abstract class Thunk(LambdaCode code, Machine run, VariableCell[] cells)
{
	/// <summary>The thunk's <c>Func</c> or <c>Action</c> of its <c>Invoke</c>.</summary>
	public abstract Delegate Natural();

	/// <summary>
	/// The delegate this thunk was made for, the one the interpreter may call directly (#6). Another
	/// delegate over the thunk (a method group on it, or one made with <c>Delegate.CreateDelegate</c>)
	/// can bind another method, and is called through its <c>Invoke</c>.
	/// </summary>
	public Delegate Own = null!;

	protected ReqqValue Run(scoped ReadOnlySpan<ReqqValue> arguments) => code.Run(run, cells, arguments);

	/// <summary>
	/// The lambda called by the interpreter without its delegate (#6): <paramref name="arguments"/> as
	/// the caller holds them, converted to the delegate's parameter types, which is how <see cref="In"/>
	/// would hold them but for a <c>dynamic</c> parameter: that one's <c>object</c> becomes the inline
	/// primitive <c>dynamic</c> holds, here, since only the lambda knows which parameters are <c>dynamic</c>
	/// (a delegate's type at the call may be another, by variance). The result is as the lambda gave it.
	/// </summary>
	public ReqqValue Direct(scoped Span<ReqqValue> arguments)
	{
		if (code.HasDynamicParameters)
			for (var i = 0; i < arguments.Length; i++)
				if (code.IsDynamic(i))
					arguments[i] = ReqqValue.FromObject(arguments[i].ToObject());
		return code.Run(run, cells, arguments);
	}

	/// <summary>
	/// Argument <paramref name="parameter"/> as the lambda's parameter holds it: a value type inline
	/// (or as its box); a <c>dynamic</c> one as <c>dynamic</c> holds it; any other reference as itself.
	/// </summary>
	protected ReqqValue In<T>(T value, int parameter) =>
		typeof(T).IsValueType ? ReqqValue.Of(value)
		: code.IsDynamic(parameter) ? ReqqValue.FromObject(value)
		: ReqqValue.FromReference(value);

	protected static T Out<T>(ReqqValue value) => ReqqValue.To<T>(value);
}

/// <summary>The generic definitions of the thunks and of the delegates they make, by number of parameters.</summary>
static class Thunks
{
	public static readonly Type[] Funcs =
	[
		typeof(FuncThunk<>), typeof(FuncThunk<,>), typeof(FuncThunk<,,>), typeof(FuncThunk<,,,>), typeof(FuncThunk<,,,,>),
		typeof(FuncThunk<,,,,,>), typeof(FuncThunk<,,,,,,>), typeof(FuncThunk<,,,,,,,>), typeof(FuncThunk<,,,,,,,,>),
		typeof(FuncThunk<,,,,,,,,,>), typeof(FuncThunk<,,,,,,,,,,>), typeof(FuncThunk<,,,,,,,,,,,>), typeof(FuncThunk<,,,,,,,,,,,,>),
		typeof(FuncThunk<,,,,,,,,,,,,,>), typeof(FuncThunk<,,,,,,,,,,,,,,>), typeof(FuncThunk<,,,,,,,,,,,,,,,>), typeof(FuncThunk<,,,,,,,,,,,,,,,,>),
	];

	public static readonly Type[] FuncTypes =
	[
		typeof(Func<>), typeof(Func<,>), typeof(Func<,,>), typeof(Func<,,,>), typeof(Func<,,,,>),
		typeof(Func<,,,,,>), typeof(Func<,,,,,,>), typeof(Func<,,,,,,,>), typeof(Func<,,,,,,,,>),
		typeof(Func<,,,,,,,,,>), typeof(Func<,,,,,,,,,,>), typeof(Func<,,,,,,,,,,,>), typeof(Func<,,,,,,,,,,,,>),
		typeof(Func<,,,,,,,,,,,,,>), typeof(Func<,,,,,,,,,,,,,,>), typeof(Func<,,,,,,,,,,,,,,,>), typeof(Func<,,,,,,,,,,,,,,,,>),
	];

	/// <summary>Index 0 is unused: <see cref="ActionThunk"/> is not generic.</summary>
	public static readonly Type[] Actions =
	[
		typeof(ActionThunk), typeof(ActionThunk<>), typeof(ActionThunk<,>), typeof(ActionThunk<,,>), typeof(ActionThunk<,,,>),
		typeof(ActionThunk<,,,,>), typeof(ActionThunk<,,,,,>), typeof(ActionThunk<,,,,,,>), typeof(ActionThunk<,,,,,,,>),
		typeof(ActionThunk<,,,,,,,,>), typeof(ActionThunk<,,,,,,,,,>), typeof(ActionThunk<,,,,,,,,,,>), typeof(ActionThunk<,,,,,,,,,,,>),
		typeof(ActionThunk<,,,,,,,,,,,,>), typeof(ActionThunk<,,,,,,,,,,,,,>), typeof(ActionThunk<,,,,,,,,,,,,,,>), typeof(ActionThunk<,,,,,,,,,,,,,,,>),
	];

	/// <summary>Index 0 is unused: <see cref="Action"/> is not generic.</summary>
	public static readonly Type[] ActionTypes =
	[
		typeof(Action), typeof(Action<>), typeof(Action<,>), typeof(Action<,,>), typeof(Action<,,,>),
		typeof(Action<,,,,>), typeof(Action<,,,,,>), typeof(Action<,,,,,,>), typeof(Action<,,,,,,,>),
		typeof(Action<,,,,,,,,>), typeof(Action<,,,,,,,,,>), typeof(Action<,,,,,,,,,,>), typeof(Action<,,,,,,,,,,,>),
		typeof(Action<,,,,,,,,,,,,>), typeof(Action<,,,,,,,,,,,,,>), typeof(Action<,,,,,,,,,,,,,,>), typeof(Action<,,,,,,,,,,,,,,,>),
	];
}

sealed class FuncThunk<TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke() => Out<TResult>(Run([]));
	public override Delegate Natural() => new Func<TResult>(Invoke);
}

sealed class FuncThunk<T1, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1) => Out<TResult>(Run([In(a1, 0)]));
	public override Delegate Natural() => new Func<T1, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2) => Out<TResult>(Run([In(a1, 0), In(a2, 1)]));
	public override Delegate Natural() => new Func<T1, T2, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2)]));
	public override Delegate Natural() => new Func<T1, T2, T3, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13), In(a15, 14)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, TResult>(Invoke);
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15, T16 a16) => Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13), In(a15, 14), In(a16, 15)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, TResult>(Invoke);
}

sealed class ActionThunk(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke() => Run([]);
	public override Delegate Natural() => new Action(Invoke);
}

sealed class ActionThunk<T1>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1) => Run([In(a1, 0)]);
	public override Delegate Natural() => new Action<T1>(Invoke);
}

sealed class ActionThunk<T1, T2>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2) => Run([In(a1, 0), In(a2, 1)]);
	public override Delegate Natural() => new Action<T1, T2>(Invoke);
}

sealed class ActionThunk<T1, T2, T3>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3) => Run([In(a1, 0), In(a2, 1), In(a3, 2)]);
	public override Delegate Natural() => new Action<T1, T2, T3>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13), In(a15, 14)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(Invoke);
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15, T16 a16) => Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13), In(a15, 14), In(a16, 15)]);
	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(Invoke);
}
