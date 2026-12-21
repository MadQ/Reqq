using System.Reflection;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

sealed partial class BodyBinder
{
	static readonly MethodInfo WaitMethod = typeof(Awaiting).GetMethod(nameof(Awaiting.Wait))!;

	/// <summary>How many <c>await</c>s have been bound: a <c>finally</c> that bound any is one that awaits (<see cref="BoundTryFinally.Awaits"/>).</summary>
	int awaits;

	/// <summary>
	/// <c>await value</c> (.NET interop §2, <i>Awaiting</i>), which blocks the script until the value is
	/// done. Lowered to C#'s awaitable pattern around <see cref="Awaiting.Wait{TAwaiter}"/>:
	/// <c>&lt;a&gt; = value.GetAwaiter()</c>, then <c>Awaiting.Wait(&lt;a&gt;, &lt;a&gt;.IsCompleted, &lt;run&gt;).GetResult()</c>,
	/// where <c>&lt;run&gt;</c> is the run, so that cancelling it ends the wait.
	/// Both tiers see only calls and a sequence, as for <c>do using</c>, so they cannot disagree about
	/// it. A <c>dynamic</c> value goes to an <see cref="AwaitSite"/>, which does the same with its
	/// run-time type.
	/// </summary>
	BoundExpression BindAwait(SyntaxNode node)
	{
		var operandNode = node.Children[0];
		var operand = BindExpression(operandNode);
		if (operand is BoundError || operand.Type.Kind == TypeKind.Error)
		{
			awaits++;
			return new BoundError(node);
		}

		return AwaitValue(node, operandNode, operand);
	}

	/// <summary>
	/// The wait for <paramref name="operand"/>, bound already, at <paramref name="node"/>: what <c>await</c> does with its
	/// value (<see cref="BindAwait"/>), and an <c>address</c> command with the task its handler returns (language design §8).
	/// A value with no awaitable pattern is <see cref="DiagnosticCode.NotAwaitable"/>, reported at <paramref name="operandNode"/>.
	/// </summary>
	BoundExpression AwaitValue(SyntaxNode node, SyntaxNode operandNode, BoundExpression operand)
	{
		awaits++;
		if (operand.Type.Kind == TypeKind.Dynamic)
			return new BoundDynamicOperation(node, new AwaitSite(Text(operandNode)), operand, [Convert(new BoundScriptRun(node), TypeSymbol.Dynamic, node)]);

		var isNull = operand.Type.Kind == TypeKind.Null;
		var why = isNull ? "it has no type to find GetAwaiter() on" : "it has no GetAwaiter()";
		var pattern = isNull || operand is BoundUnboundFunction ? null : Awaitable.Find(operand.Type.ClrType, out why);
		TypeSymbol[]? typeArguments = null;
		// No GetAwaiter() of its own: an extension method's, as in C# (.NET interop §2).
		if (pattern is null && why == Awaitable.NoGetAwaiter && !isNull && operand is not BoundUnboundFunction)
		{
			if (PatternExtension("GetAwaiter", operand, out var ambiguous) is { Method: MethodInfo extension } found)
			{
				pattern = Awaitable.Of(extension, out why);
				typeArguments = found.TypeArguments;
			}
			else
				why = ambiguous ?? why;
		}
		if (pattern is null)
		{
			Report(DiagnosticCode.NotAwaitable, operandNode, isNull ? "null" : operand.Type.Name, why);
			return new BoundError(node);
		}

		// A task is kept to be given to the wait, so the run knows which of its async calls an await saw (.NET interop §3, 5b);
		// no async call gives anything else, so another awaitable is not.
		var before = System.Collections.Immutable.ImmutableArray.CreateBuilder<BoundAssignment>(2);
		BoundExpression awaited = Convert(new BoundLiteral(node, null, TypeSymbol.Null), TypeSymbol.Object, node);
		if (typeof(Task).IsAssignableFrom(operand.Type.ClrType))
		{
			var task = Temporary(operand.Type);
			before.Add(new BoundAssignment(node, task, operand));
			operand = new BoundVariable(node, task);
			awaited = Convert(operand, TypeSymbol.Object, node);
		}

		var awaiter = Temporary(DeclaredTypes.OfReturn(pattern.GetAwaiter, operand.Type, typeArguments));
		var getAwaiter = PatternCall(node, operand, pattern.GetAwaiter, "await it");
		var read = new BoundVariable(node, awaiter);
		before.Add(new BoundAssignment(node, awaiter, getAwaiter));
		var wait = new BoundMethodCall(node, null, WaitMethod.MakeGenericMethod(pattern.Awaiter),
			[read, new BoundPropertyAccess(node, read, pattern.IsCompleted, []), new BoundScriptRun(node), awaited]);
		return Retyped(new BoundSequence(node, before.DrainToImmutable(), new BoundMethodCall(node, wait, pattern.GetResult, []))
		{
			Await = new(awaiter, wait.Arguments[1], awaited, new BoundMethodCall(node, read, pattern.GetResult, [])),
		}, DeclaredTypes.OfReturn(pattern.GetResult, awaiter.Type));
	}
}
