using System.Reflection;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

sealed partial class BodyBinder
{
	static readonly MethodInfo WaitMethod = typeof(Awaiting).GetMethod(nameof(Awaiting.Wait))!;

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
			return new BoundError(node);
		if (operand.Type.Kind == TypeKind.Dynamic)
			return new BoundDynamicOperation(node, new AwaitSite(Text(operandNode)), operand, [Convert(new BoundScriptRun(node), TypeSymbol.Dynamic, node)]);

		var isNull = operand.Type.Kind == TypeKind.Null;
		var why = isNull ? "it has no type to find GetAwaiter() on" : "it has no GetAwaiter()";
		var pattern = isNull || operand is BoundUnboundFunction ? null : Awaitable.Find(operand.Type.ClrType, out why);
		if (pattern is null)
		{
			Report(DiagnosticCode.NotAwaitable, operandNode, isNull ? "null" : operand.Type.Name, why);
			return new BoundError(node);
		}

		var awaiter = Temporary(TypeSymbol.From(pattern.Awaiter));
		var getAwaiter = new BoundMethodCall(node, operand, pattern.GetAwaiter, []) { Action = "await it" };
		var read = new BoundVariable(node, awaiter);
		var wait = new BoundMethodCall(node, null, WaitMethod.MakeGenericMethod(pattern.Awaiter),
			[read, new BoundPropertyAccess(node, read, pattern.IsCompleted, []), new BoundScriptRun(node)]);
		return new BoundSequence(node, [new BoundAssignment(node, awaiter, getAwaiter)], new BoundMethodCall(node, wait, pattern.GetResult, []));
	}
}
