using System.Runtime.CompilerServices;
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
//
// Once the run has moved to the IL tier (language design §11, Tiering), a thunk asks the compiled script for the lambda's
// compiled delegate at its next call, and calls that from then on (Thunk.Moved): its own delegate, which the script and .NET
// code hold, stays the one it was.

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

	/// <summary>
	/// The lambda's compiled delegate, over the cells this one was made with, once the run has moved: the <c>Func</c> or <c>Action</c>
	/// of the thunk's own types (<see cref="CompiledScript.Lambda"/>), so an <c>Unsafe.As</c> to it is right. Null until then. Any
	/// thread may set it: two that do at once make two delegates that do the same.
	/// </summary>
	protected Delegate? Moved;

	/// <summary>Has the calls go to <paramref name="compiled"/> from now on; false when it has no code for the lambda, which stays interpreted.</summary>
	public bool MoveTo(CompiledScript compiled) => (Moved ??= compiled.Lambda(code.Index, cells)) is not null;

	/// <summary>A call of <see cref="Moved"/>, which is set, with <paramref name="arguments"/> as the interpreter holds them.</summary>
	public abstract ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments);

	protected ReqqValue Run(scoped ReadOnlySpan<ReqqValue> arguments) => code.Run(this, run, cells, arguments);

	/// <summary>
	/// The lambda called by the interpreter without its delegate (#6): <paramref name="arguments"/> as
	/// the caller holds them, converted to the delegate's parameter types, which is how <see cref="In"/>
	/// would hold them but for a <c>dynamic</c> parameter: that one's <c>object</c> becomes the inline
	/// primitive <c>dynamic</c> holds, here, since only the lambda knows which parameters are <c>dynamic</c>
	/// (a delegate's type at the call may be another, by variance). The result is as the lambda gave it.
	/// </summary>
	public ReqqValue Direct(scoped Span<ReqqValue> arguments)
	{
		if (Moved is not null)
			return CallMoved(arguments);
		if (code.HasDynamicParameters)
			for (var i = 0; i < arguments.Length; i++)
				if (code.IsDynamic(i))
					arguments[i] = ReqqValue.FromObject(arguments[i].ToObject());
		return code.Run(this, run, cells, arguments);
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

	/// <summary>What the compiled delegate returned, as the interpreter holds it.</summary>
	protected static ReqqValue Back<T>(T value) => typeof(T).IsValueType ? ReqqValue.Of(value) : ReqqValue.FromReference(value);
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
	public TResult Invoke() => Moved is { } moved ? Unsafe.As<Func<TResult>>(moved)() : Out<TResult>(Run([]));
	public override Delegate Natural() => new Func<TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<TResult>>(Moved!)());
}

sealed class FuncThunk<T1, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1) => Moved is { } moved ? Unsafe.As<Func<T1, TResult>>(moved)(a1) : Out<TResult>(Run([In(a1, 0)]));
	public override Delegate Natural() => new Func<T1, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, TResult>>(Moved!)(Out<T1>(arguments[0])));
}

sealed class FuncThunk<T1, T2, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2) => Moved is { } moved ? Unsafe.As<Func<T1, T2, TResult>>(moved)(a1, a2) : Out<TResult>(Run([In(a1, 0), In(a2, 1)]));
	public override Delegate Natural() => new Func<T1, T2, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1])));
}

sealed class FuncThunk<T1, T2, T3, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, TResult>>(moved)(a1, a2, a3) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2)]));
	public override Delegate Natural() => new Func<T1, T2, T3, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2])));
}

sealed class FuncThunk<T1, T2, T3, T4, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, TResult>>(moved)(a1, a2, a3, a4) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, TResult>>(moved)(a1, a2, a3, a4, a5) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, TResult>>(moved)(a1, a2, a3, a4, a5, a6) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]), Out<T13>(arguments[12])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]), Out<T13>(arguments[12]), Out<T14>(arguments[13])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13), In(a15, 14)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]), Out<T13>(arguments[12]), Out<T14>(arguments[13]), Out<T15>(arguments[14])));
}

sealed class FuncThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, TResult>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public TResult Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15, T16 a16) => Moved is { } moved ? Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, TResult>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16) : Out<TResult>(Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13), In(a15, 14), In(a16, 15)]));
	public override Delegate Natural() => new Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, TResult>(Invoke);
	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments) => Back(Unsafe.As<Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, TResult>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]), Out<T13>(arguments[12]), Out<T14>(arguments[13]), Out<T15>(arguments[14]), Out<T16>(arguments[15])));
}

sealed class ActionThunk(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke()
	{
		if (Moved is { } moved)
			Unsafe.As<Action>(moved)();
		else
			Run([]);
	}

	public override Delegate Natural() => new Action(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action>(Moved!)();
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1>>(moved)(a1);
		else
			Run([In(a1, 0)]);
	}

	public override Delegate Natural() => new Action<T1>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1>>(Moved!)(Out<T1>(arguments[0]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2>>(moved)(a1, a2);
		else
			Run([In(a1, 0), In(a2, 1)]);
	}

	public override Delegate Natural() => new Action<T1, T2>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3>>(moved)(a1, a2, a3);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4>>(moved)(a1, a2, a3, a4);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5>>(moved)(a1, a2, a3, a4, a5);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6>>(moved)(a1, a2, a3, a4, a5, a6);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7>>(moved)(a1, a2, a3, a4, a5, a6, a7);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]), Out<T13>(arguments[12]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]), Out<T13>(arguments[12]), Out<T14>(arguments[13]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13), In(a15, 14)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]), Out<T13>(arguments[12]), Out<T14>(arguments[13]), Out<T15>(arguments[14]));
		return ReqqValue.Null;
	}
}

sealed class ActionThunk<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(LambdaCode code, Machine run, VariableCell[] cells) : Thunk(code, run, cells)
{
	public void Invoke(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15, T16 a16)
	{
		if (Moved is { } moved)
			Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>>(moved)(a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16);
		else
			Run([In(a1, 0), In(a2, 1), In(a3, 2), In(a4, 3), In(a5, 4), In(a6, 5), In(a7, 6), In(a8, 7), In(a9, 8), In(a10, 9), In(a11, 10), In(a12, 11), In(a13, 12), In(a14, 13), In(a15, 14), In(a16, 15)]);
	}

	public override Delegate Natural() => new Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(Invoke);

	public override ReqqValue CallMoved(scoped ReadOnlySpan<ReqqValue> arguments)
	{
		Unsafe.As<Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>>(Moved!)(Out<T1>(arguments[0]), Out<T2>(arguments[1]), Out<T3>(arguments[2]), Out<T4>(arguments[3]), Out<T5>(arguments[4]), Out<T6>(arguments[5]), Out<T7>(arguments[6]), Out<T8>(arguments[7]), Out<T9>(arguments[8]), Out<T10>(arguments[9]), Out<T11>(arguments[10]), Out<T12>(arguments[11]), Out<T13>(arguments[12]), Out<T14>(arguments[13]), Out<T15>(arguments[14]), Out<T16>(arguments[15]));
		return ReqqValue.Null;
	}
}
