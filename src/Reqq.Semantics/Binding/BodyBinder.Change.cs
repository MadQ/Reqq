using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// 'change target when test to value' (language design §7, Changing a value): the value is read once and held, and what tests it and
// assigns the new one is a select, so the tiers see nothing new.
sealed partial class BodyBinder
{
	/// <summary>
	/// A <c>change</c>. The object and the index of the target are evaluated once, as for <c>+=</c>, then its value is read, which the
	/// tests and the new values see as <c>.name</c>. The first test that is true assigns its value, else <c>otherwise</c> does; when
	/// there is none, nothing is assigned.
	/// </summary>
	BoundStatement? BindChange(SyntaxNode clause)
	{
		var children = clause.Children;
		var statements = ImmutableArray.CreateBuilder<BoundStatement>();
		var (current, assign) = BindChangeTarget(children[0], statements);
		var type = current?.Type ?? TypeSymbol.Error;

		// Not a Temporary: a lambda in a new value may use it, and go on after the clause ('to xs.Where(…)').
		var held = new VariableSymbol($"<h{temporaries++}>", type, owner is null ? VariableKind.TopLevel : VariableKind.Local, owner, slots.Count);
		slots.Add(held);
		if (current is not null)
			statements.Add(new BoundAssignment(children[0], held, current));

		var cases = ImmutableArray.CreateBuilder<BoundWhen>();
		BoundStatement? otherwise = null;
		blockVariables.Add((ItemName, held));
		traceDepth++;
		foreach (var child in children)
		{
			if (child.Kind == NodeKind.ChangeWhen)
			{
				var parts = child.Children;
				var to = Array.FindIndex(parts, p => p.Kind == NodeKind.Token);
				var testNode = parts[to < 0 ? ^1 : to - 1];
				var test = testNode.IsMissing ? new BoundError(testNode) : BindCondition(testNode);
				if (Traces)
					test = TraceTest(test, child.Span.Start, testNode);
				if (NewValue(child, parts[^1]) is { } assignment)
					cases.Add(new BoundWhen(test, assignment));
			}
			else if (child.Kind == NodeKind.ChangeOtherwise)
			{
				otherwise = NewValue(child, child.Children[^1]);
				if (Traces && otherwise is not null)
					otherwise = new BoundBlock(child, [Point(TraceSetting.All, child, child.Span.End), otherwise]);
			}
		}

		traceDepth--;
		blockVariables.RemoveAt(blockVariables.Count - 1);
		// As a temporary is, when no lambda has it.
		if (!held.IsCaptured && !held.IsHoisted && HoldsReference(type))
			clearing.Use(held);

		statements.Add(new BoundSelect(clause, cases.ToImmutable(), otherwise ?? new BoundBlock(clause, [])));
		return new BoundBlock(clause, statements.ToImmutable());

		BoundStatement? NewValue(SyntaxNode at, SyntaxNode node)
		{
			var value = BindValue(node);
			return assign?.Invoke(at, value, node);
		}
	}

	/// <summary>
	/// The value of a <c>change</c>'s target, and what assigns it a new one, given the clause's part that does, the value and its node;
	/// nothing after a diagnostic. What has to be evaluated once goes to <paramref name="once"/>.
	/// </summary>
	(BoundExpression? Current, Func<SyntaxNode, BoundExpression, SyntaxNode, BoundStatement?>? Assign) BindChangeTarget(SyntaxNode target, ImmutableArray<BoundStatement>.Builder once)
	{
		if (target.IsMissing)
			return default;
		if (target.Kind is NodeKind.MemberAccess or NodeKind.Index)
		{
			if (BindAssignmentTarget(target, once) is not { } place)
				return default;
			if (place is BoundDynamicOperation { Site: DynamicBinder read } dynamic)
				return (place, (at, value, node) =>
				{
					value = Natural(value);
					if (value.Type.Kind == TypeKind.Error)
						return null;
					var write = read.ForWrite(value.Type.Kind == TypeKind.Dynamic ? null : value);
					return new BoundExpressionStatement(at,
						new BoundDynamicOperation(at, write, dynamic.Receiver, [.. dynamic.Arguments, Result(Convert(value, TypeSymbol.Dynamic, node))]));
				});
			return (place, (at, value, node) =>
			{
				value = Convert(value, place.Type, node);
				// A 'dynamic' element is read as 'dynamic' and written as the object it is.
				var written = Written(place);
				return MemberAssignment(at, written, Result(ReferenceEquals(written, place) ? value : Convert(value, written.Type, node)));
			});
		}

		if (target.Kind != NodeKind.Name)
		{
			BindExpression(target);
			return default; // the parser has reported it
		}

		var name = target.Text;
		if (FindExposed(name) is { } exposed)
		{
			if (!Settable(name, exposed, target))
				return default;
			var type = TypeSymbol.From(exposed.Type);
			return (ReadExposed(target, name, exposed.Type), (at, value, node) => SetExposed(at, name, exposed.Type, Result(Convert(value, type, node))));
		}

		var variable = Lookup(name);
		MeanVariable(target);
		if (AssignsConstant(name, target) || variable is not null && !Writable(variable, target))
			return default;
		if (variable?.Type is null)
		{
			Report(DiagnosticCode.UndefinedName, target, name);
			return default;
		}

		return (new BoundVariable(target, variable), (at, value, node) => new BoundAssignment(at, variable, Result(Convert(value, variable.Type, node))));

		BoundExpression Result(BoundExpression value) => Traces ? new BoundTraced(value.Syntax, value, null) : value;
	}

	/// <summary>The value a <c>change</c> tests, where a pattern after its <c>when</c> leaves it out.</summary>
	BoundExpression BindChanged(SyntaxNode node) =>
		BlockVariable(ItemName) is { Type.Kind: not TypeKind.Error } held ? new BoundVariable(node, held) : new BoundError(node);
}
