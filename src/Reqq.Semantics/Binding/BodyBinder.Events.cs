using System.Reflection;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Events, and + and - on delegates (.NET interop §2, Events and delegate arithmetic): both lowered
// here to calls of methods the tiers already know how to call, the event's add and remove
// accessors and Delegate.Combine and Remove, so neither tier has anything of its own to do and
// they cannot disagree.
sealed partial class BodyBinder
{
	/// <summary>The target of a compound assignment being bound, which may name an event: <c>button.Click += handler</c>.</summary>
	SyntaxNode? eventSite;

	bool IsEventSite(SyntaxNode node) => eventSite is { } site && site.Equals(node);

	/// <summary>
	/// An event named where it can be used, on the left of <c>+=</c> or <c>-=</c>; anywhere else
	/// RQ0160, as in C# outside the type that declares it, which alone can read or raise it.
	/// </summary>
	BoundExpression ReadEvent(SyntaxNode node, BoundExpression? receiver, EventInfo @event)
	{
		if (IsEventSite(node))
			return new BoundEventAccess(node, receiver, @event);
		Report(DiagnosticCode.EventUse, node, @event.Name);
		return new BoundError(node);
	}

	/// <summary>
	/// <c>target += handler</c> or <c>target -= handler</c> on an event: a call of its add or remove
	/// accessor with the handler converted to the event's delegate type, so a lambda or a method
	/// group takes that type. The receiver is evaluated once, as any call's is.
	/// </summary>
	BoundStatement? BindEventAssignment(SyntaxNode clause, BoundEventAccess target, SyntaxNode valueNode)
	{
		var handler = Convert(BindValue(valueNode), target.Type, valueNode);
		var accessor = clause.TokenKind == TokenKind.PlusEquals ? target.Event.AddMethod : target.Event.RemoveMethod;
		if (handler is BoundError)
			return null;
		if (accessor is not { IsPublic: true })
		{
			// C# gives every event both; a type from another language may not.
			Unsupported(target.Syntax, $"'{target.Event.Name}' without a public {(clause.TokenKind == TokenKind.PlusEquals ? "add" : "remove")} accessor");
			return null;
		}
		if (Unusable(accessor) is { } why)
		{
			// A static abstract or static virtual interface event, as for methods and properties.
			Unsupported(target.Syntax, $"'{target.Event.Name}': {why}");
			return null;
		}
		return new BoundExpressionStatement(clause, new BoundMethodCall(clause, target.Receiver, accessor, [handler]));
	}

	/// <summary>
	/// <c>d1 + d2</c> and <c>d1 - d2</c> on a delegate type, as C# has them: both operands of that
	/// type (a lambda, a method group or null converts to it), combined or removed by
	/// <see cref="Delegate.Combine(Delegate, Delegate)"/> and <see cref="Delegate.Remove"/>, and the
	/// result cast back. <see langword="null"/> when neither operand is of a delegate type.
	/// </summary>
	BoundExpression? BindDelegateBinary(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		if (op is not (BinaryOperator.Add or BinaryOperator.Subtract))
			return null;
		// Text and a delegate: '+' does not concatenate (RQ0106), which says more than a failed conversion would.
		if (left.Type == TypeSymbol.String || right.Type == TypeSymbol.String)
			return null;
		// A dynamic operand: the run-time site's (DynamicOperatorBinder.DelegatePlan), which holds its
		// value to exactly the delegate type, as here. A conversion would let a variant delegate through
		// for Delegate.Combine to refuse with an ArgumentException.
		if (left.Type.Kind == TypeKind.Dynamic || right.Type.Kind == TypeKind.Dynamic)
			return null;
		var type = left.Type.IsDelegate ? left.Type : right.Type.IsDelegate ? right.Type : null;
		if (type is null)
			return null;
		// The other operand one that can be the delegate: a delegate, a lambda or a method group, or
		// anything that converts to its type implicitly (null, a user-defined conversion), as C#'s
		// predefined 'D operator +(D, D)' takes it. Anything else ('total + f', a call's parentheses
		// forgotten) has no operator, RQ0105 as in C# and as the run-time site says, not a conversion
		// error on the operand that is fine.
		var other = left.Type.IsDelegate ? right : left;
		LookWhereTo(other.Syntax, type);
		if (!(other.Type.IsDelegate || other is BoundUnboundFunction or BoundError
			|| Conversions.ClassifyImplicit(other.Type, type, null) != ConversionKind.None))
			return null;
		// Two delegates of different types: C# converts one by variance (Action of object to Action
		// of string), and Delegate.Combine then throws, as it takes delegates of one type only. Refused
		// here instead, where it is written.
		if (left.Type.IsDelegate && right.Type.IsDelegate && left.Type != right.Type)
		{
			Report(DiagnosticCode.CannotConvert, right.Syntax, right.Type.Name, left.Type.Name);
			return new BoundError(node);
		}
		if (left is BoundError || right is BoundError)
			return new BoundError(node);

		var l = Convert(left, type, left.Syntax);
		var r = Convert(right, type, right.Syntax);
		if (l is BoundError || r is BoundError)
			return new BoundError(node);

		var method = op == BinaryOperator.Add ? CombineMethod : RemoveMethod;
		var call = new BoundMethodCall(node, null, method, [Convert(l, DelegateType, node), Convert(r, DelegateType, node)]);
		return new BoundConversion(node, call, type, ConversionKind.ExplicitReference, false);
	}

	static readonly TypeSymbol DelegateType = TypeSymbol.From(typeof(Delegate));
	// Delegate.Combine and Remove behind a check of the run-time types: a delegate held through
	// variance passes the check above and would reach them as another type (DynamicOperations.CombineDelegates).
	static readonly MethodInfo CombineMethod = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.CombineDelegates))!;
	static readonly MethodInfo RemoveMethod = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.RemoveDelegate))!;
}

/// <summary>
/// An event on the left of <c>+=</c> or <c>-=</c>, for <see cref="BodyBinder"/> to turn into a
/// call of its add or remove accessor. It never leaves the binder: no tier sees one.
/// </summary>
sealed class BoundEventAccess(SyntaxNode syntax, BoundExpression? receiver, EventInfo @event)
	: BoundExpression(syntax, TypeSymbol.From(@event.EventHandlerType!))
{
	/// <summary>The object whose event it is; <see langword="null"/> for a static event.</summary>
	public BoundExpression? Receiver { get; } = receiver;

	/// <summary>The event.</summary>
	public EventInfo Event { get; } = @event;
}
