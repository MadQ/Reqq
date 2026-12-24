using System.Collections.Immutable;
using System.Reflection;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Async procedures and lambdas (.NET interop §3, slice 5b), lowered here, so that neither tier has code of its own for
// them: a call of an async procedure is AsyncCalls.Start(run, body), where body is a lambda of no parameters that calls the
// procedure with the arguments the call evaluated first, into hidden variables; 'lam async (x) …' is 'lam (x)' whose body
// starts its own the same way. Inside, an async procedure's body is bound as any other: its 'return' gives a T, and only
// its callers see the Task of T.
sealed partial class BodyBinder
{
	static readonly MethodInfo StartGiving = Array.Find(typeof(AsyncCalls).GetMethods(), m => m.Name == nameof(AsyncCalls.Start) && m.IsGenericMethodDefinition)!;
	static readonly MethodInfo StartNothing = typeof(AsyncCalls).GetMethod(nameof(AsyncCalls.Start), [typeof(ScriptRun), typeof(Action)])!;

	/// <summary>What a call of a body that gives <paramref name="returns"/> gives when it is async: <c>Task</c> for nothing, <c>Task of T</c> for a T.</summary>
	internal static TypeSymbol TaskOf(TypeSymbol returns) => returns.Kind switch
	{
		TypeKind.Error => returns,
		TypeKind.Void => TypeSymbol.From(typeof(Task)),
		_ => TypeSymbol.Constructed(typeof(Task<>).MakeGenericType(returns.ClrType), [returns]),
	};

	/// <summary>What an async body gives when it comes as a <paramref name="type"/>: nothing for <c>Task</c>, T for <c>Task of T</c>, null for any other type.</summary>
	static TypeSymbol? TaskResult(TypeSymbol type) =>
		type.ClrType == typeof(Task) ? TypeSymbol.Void
		: type.ClrType.IsGenericType && type.ClrType.GetGenericTypeDefinition() == typeof(Task<>) ? type.Arguments[0]
		: null;

	/// <summary>
	/// A call of <paramref name="procedure"/> with its <paramref name="arguments"/>, bound in the order of its parameters. For an
	/// async one: the arguments into hidden variables, so they are evaluated here, as the call's, and an error in one is the
	/// caller's; then the body started, as a lambda that calls the procedure with them.
	/// </summary>
	BoundExpression CallProcedure(SyntaxNode syntax, ProcedureSymbol procedure, ImmutableArray<BoundExpression> arguments, SyntaxNode callee)
	{
		var returns = program.ReturnTypeOf(procedure, callee);
		// Its body is bound at its first call also when its type is declared: a variable it exposes that nothing has assigned by
		// then is RQ0100 either way (language design §7).
		program.EnsureBoundAtCall(procedure);
		if (procedure is LambdaSymbol { Holder: not null } nested)
			return CallNested(syntax, nested, arguments, returns, callee);
		if (!procedure.IsAsync || returns.Kind == TypeKind.Error)
			return new BoundCall(syntax, procedure, arguments, returns);

		var body = new LambdaSymbol(syntax, owner);
		var before = ImmutableArray.CreateBuilder<BoundAssignment>(arguments.Length);
		var passed = ImmutableArray.CreateBuilder<BoundExpression>(arguments.Length);
		foreach (var argument in arguments)
		{
			if (argument is BoundLiteral)
			{
				passed.Add(argument);
				continue;
			}

			var hidden = Temporary(argument.Type);
			before.Add(new BoundAssignment(argument.Syntax, hidden, argument));
			// The body reads it before its caller goes on (AsyncCalls.Begin), so one variable serves every call made here.
			if (owner is null)
			{
				hidden.IsHoisted = true;
			}
			else
			{
				hidden.IsCaptured = true;
				body.Captures.Add(hidden);
			}

			passed.Add(new BoundVariable(argument.Syntax, hidden));
		}

		var start = Start(syntax, body, procedure, passed.MoveToImmutable(), returns);
		return before.Count == 0 ? start : new BoundSequence(syntax, before.DrainToImmutable(), start);
	}

	/// <summary>
	/// A call of the async <paramref name="procedure"/> in the lambda a procedure's name converts to (<see cref="ConvertProcedureGroup"/>):
	/// <paramref name="arguments"/> read the parameters of <paramref name="enclosing"/>, which the body started takes with it.
	/// </summary>
	BoundExpression StartFromDelegate(SyntaxNode at, LambdaSymbol enclosing, ProcedureSymbol procedure, ImmutableArray<BoundExpression> arguments)
	{
		var returns = program.ReturnTypeOf(procedure, at);
		var body = new LambdaSymbol(at, enclosing);
		foreach (var parameter in enclosing.Parameters)
		{
			parameter.IsCaptured = true;
			body.Captures.Add(parameter);
		}

		return Start(at, body, procedure, arguments, returns);
	}

	/// <summary><paramref name="body"/> made the lambda that calls <paramref name="procedure"/> with <paramref name="arguments"/>, and started.</summary>
	static BoundExpression Start(SyntaxNode syntax, LambdaSymbol body, ProcedureSymbol procedure, ImmutableArray<BoundExpression> arguments, TypeSymbol returns)
	{
		var call = new BoundCall(syntax, procedure, arguments, returns);
		body.Parameters = [];
		body.ReturnType = returns;
		body.HasDeclaredReturnType = true;
		body.Body = new BoundBlock(syntax, [returns.Kind == TypeKind.Void ? new BoundExpressionStatement(syntax, call) : new BoundReturn(syntax, call)]);
		return StartLambda(syntax, body, procedure, arguments);
	}

	/// <summary>
	/// <c>AsyncCalls.Start(run, body)</c>, for a <paramref name="body"/> whose return type is known: a Func of it, or an Action.
	/// Marked with what it starts (<see cref="BoundMethodCall.Starts"/>): <paramref name="procedure"/> with
	/// <paramref name="arguments"/>, or with none the body itself, an async lambda's.
	/// </summary>
	static BoundExpression StartLambda(SyntaxNode syntax, LambdaSymbol body, ProcedureSymbol? procedure = null, ImmutableArray<BoundExpression> arguments = default)
	{
		var returns = body.ReturnType!;
		var gives = returns.Kind != TypeKind.Void;
		body.DelegateType = TypeSymbol.From(gives ? typeof(Func<>).MakeGenericType(returns.ClrType) : typeof(Action));
		var start = gives ? StartGiving.MakeGenericMethod(returns.ClrType) : StartNothing;
		return Retyped(new BoundMethodCall(syntax, null, start, [new BoundScriptRun(syntax), new BoundLambda(syntax, body)])
		{
			Starts = new(body, procedure, arguments.IsDefault ? [] : arguments),
		}, TaskOf(returns));
	}

	/// <summary>
	/// The body of <c>lam async</c>, which this binder binds (its owner is the lambda): its clauses or expression become the body
	/// of a lambda of no parameters, which uses the lambda's as it would any variable around it, and the lambda returns that
	/// body started. With a delegate type, the type's result says what the body gives (RQ0201 when it is not a Task); without,
	/// the body's, as a Task.
	/// </summary>
	BoundBlock BindAsyncLambdaBody(LambdaShape shape, SyntaxNode syntax)
	{
		var outer = (LambdaSymbol)owner!;
		var inner = new LambdaSymbol(syntax, outer) { Parameters = [] };
		if (outer.HasDeclaredReturnType)
		{
			if (TaskResult(outer.ReturnType!) is not { } gives)
			{
				Report(DiagnosticCode.AsyncNotTask, syntax, "The lambda", outer.DelegateType.Name);
				outer.ReturnType = TypeSymbol.Error;
				return BoundBlock.Empty;
			}

			inner.ReturnType = gives;
			inner.HasDeclaredReturnType = true;
			// For the body's messages, which name its delegate type.
			inner.DelegateType = TypeSymbol.From(gives.Kind == TypeKind.Void ? typeof(Action) : typeof(Func<>).MakeGenericType(gives.ClrType));
		}

		var binder = new BodyBinder(program, inner, this);
		inner.Body = binder.BindLambdaBody(shape, syntax);
		// As a lambda's own (BindLambda): the body is the one that may set the trace.
		if (program.KeepsTraceSetting && inner.SetsTrace)
			inner.Body = binder.KeepTraceSetting(syntax, inner.Body);
		if (inner.ReturnType is not { Kind: not TypeKind.Error })
		{
			outer.ReturnType = TypeSymbol.Error;
			return BoundBlock.Empty;
		}

		if (!outer.HasDeclaredReturnType)
			outer.ReturnType = TaskOf(inner.ReturnType);
		return new BoundBlock(syntax, [new BoundReturn(syntax, StartLambda(syntax, inner))]);
	}
}
