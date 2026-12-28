using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// 'select value', whose 'when's test that value (language design §7), and 'select' where a value goes: 'x = select … when test to value … end'.
// The value tested is read once and held, as that of a 'change' is. A select that is a value has the common type of its values, as an array
// literal has of its elements; where a type is expected, each value converts to it.
sealed partial class BodyBinder
{
	/// <summary>The value that the select at <paramref name="select"/>, an instruction or a value, tests; null when each <c>when</c> is a condition of its own.</summary>
	internal static SyntaxNode? SubjectOf(SyntaxNode select) =>
		select.Children is [var first, ..] && first.Kind is not (NodeKind.When or NodeKind.Otherwise or NodeKind.ChangeWhen or NodeKind.ChangeOtherwise or NodeKind.End or NodeKind.Skipped)
			? first
			: null;

	/// <summary>
	/// The value at <paramref name="subject"/> in a hidden variable, which until <see cref="Release"/> is what a pattern after <c>when</c>
	/// tests, and what a dot with nothing before it is of.
	/// </summary>
	BoundAssignment Hold(SyntaxNode subject)
	{
		var value = BindExpression(subject);
		if (value.Type.Kind == TypeKind.Null)
			value = Convert(value, TypeSymbol.Object, subject);
		// Not a Temporary: a lambda in a value may use it, and go on after the select.
		var held = new VariableSymbol($"<h{temporaries++}>", value.Type, owner is null ? VariableKind.TopLevel : VariableKind.Local, owner, slots.Count);
		slots.Add(held);
		blockVariables.Add((ItemName, held));
		return new BoundAssignment(subject, held, value);
	}

	/// <summary>What a <c>change</c> or a <c>select</c> of this body tests here; null outside one.</summary>
	internal VariableSymbol? HeldValue => BlockVariable(ItemName);

	/// <summary>What <paramref name="bind"/> binds, with <paramref name="held"/> what a dot with nothing before it is of, unless it is null.</summary>
	internal T WithHeld<T>(VariableSymbol? held, Func<T> bind)
	{
		if (held is null || HeldValue == held)
			return bind();
		blockVariables.Add((ItemName, held));
		try
		{
			return bind();
		}
		finally
		{
			blockVariables.RemoveAt(blockVariables.Count - 1);
		}
	}
	/// <summary>Ends the reach of what <see cref="Hold"/> held.</summary>
	void Release(VariableSymbol held)
	{
		blockVariables.RemoveAt(blockVariables.Count - 1);
		// As a temporary is, when no lambda has it. One in a value of the select may only be bound later: BindStatement looks again.
		if (!held.IsCaptured && !held.IsHoisted && HoldsReference(held.Type!))
			clearing.Use(held);
	}

	/// <summary>A <c>select</c> where a value goes: of its values' common type, or a <see cref="BoundUnboundSelect"/> when they have none.</summary>
	BoundExpression BindSelectValue(SyntaxNode node)
	{
		var held = SubjectOf(node) is { } subject ? Hold(subject) : null;
		var tests = ImmutableArray.CreateBuilder<BoundExpression>();
		var values = ImmutableArray.CreateBuilder<BoundExpression>();
		var failed = held?.Variable.Type!.Kind == TypeKind.Error;
		var hasOtherwise = false;
		string? otherwiseTrace = null;
		traceDepth++;
		foreach (var child in node.Children)
		{
			if (child.Kind == NodeKind.ChangeWhen)
			{
				var test = BindWhenTest(child);
				failed |= test.Type.Kind == TypeKind.Error;
				tests.Add(test);
			}
			else if (child.Kind == NodeKind.ChangeOtherwise)
			{
				hasOtherwise = true;
				if (Traces)
					otherwiseTrace = TraceText(child.Span.Start, child.Span.End);
			}
			else
			{
				continue;
			}

			var value = BindValue(child.Children[^1]);
			failed |= Failed(value);
			values.Add(value);
		}

		traceDepth--;
		if (held is not null)
			Release(held.Variable);
		if (failed || tests.Count == 0)
			return new BoundError(node); // with no 'when', the parser has reported it

		return OfParts(new SelectParts(node, this, held, tests.ToImmutable(), values.ToImmutable(), hasOtherwise, otherwiseTrace));
	}

	/// <summary>An <c>if</c> where a value goes: a select with one <c>when</c>, and the <c>else</c> for its <c>otherwise</c>.</summary>
	BoundExpression BindIfValue(SyntaxNode node)
	{
		if (node.Children is not [var testNode, var to, var valueNode, var other, var otherNode])
			return new BoundError(node);
		traceDepth++;
		var test = testNode.IsMissing ? new BoundError(testNode) : BindCondition(testNode);
		if (Traces && test.Type.Kind != TypeKind.Error)
			test = TraceTest(test, node.Token.Start, testNode);
		var otherTrace = Traces ? TraceText(other.Span.Start, otherNode.Span.End) : null;
		BoundExpression[] values = [BindValue(valueNode), BindValue(otherNode)];
		traceDepth--;
		if (test.Type.Kind == TypeKind.Error || Array.Exists(values, Failed) || to.IsMissing || other.IsMissing)
			return new BoundError(node);
		return OfParts(new SelectParts(node, this, null, [test], [.. values], true, otherTrace));
	}

	/// <summary>The select of <paramref name="parts"/>, of its values' common type, or a <see cref="BoundUnboundSelect"/> when they have none.</summary>
	BoundExpression OfParts(SelectParts parts) =>
		CommonType(parts.Values).Type is { } type
			? OfOwnType(parts.Values, () => MakeSelect(parts, type))
			: new BoundUnboundSelect(parts);

	/// <summary>The test of a <c>when</c> whose value follows a <c>to</c>, traced.</summary>
	BoundExpression BindWhenTest(SyntaxNode when)
	{
		var parts = when.Children;
		var to = Array.FindIndex(parts, p => p.Kind == NodeKind.Token);
		var node = parts[to < 0 ? ^1 : to - 1];
		var test = node.IsMissing ? new BoundError(node) : BindCondition(node);
		return Traces && test.Type.Kind != TypeKind.Error ? TraceTest(test, when.Span.Start, node) : test;
	}

	/// <summary>The select of <paramref name="parts"/> as one of <paramref name="type"/>, to which each value is converted, or diagnostics say which can't be.</summary>
	internal BoundExpression MakeSelect(SelectParts parts, TypeSymbol type)
	{
		if (type.Kind == TypeKind.Error)
			return new BoundError(parts.Syntax);
		var values = Array.ConvertAll([.. parts.Values], v => Convert(v, type, v.Syntax));
		if (Array.Exists(values, v => v.Type.Kind == TypeKind.Error))
			return new BoundError(parts.Syntax);
		var otherwise = parts.HasOtherwise ? values[^1] : null;
		if (otherwise is not null && parts.OtherwiseTrace is { } text)
			otherwise = new BoundTraced(otherwise.Syntax, otherwise, text);
		return new BoundSelectValue(parts.Syntax, parts.Held, [.. parts.Tests.Zip(values, (test, value) => new BoundSelectCase(test, value))], otherwise, type) { Parts = parts };
	}

	/// <summary>What the select <paramref name="expression"/> is was made of; null for anything else.</summary>
	internal static SelectParts? PartsOf(BoundExpression expression) => expression switch
	{
		BoundSelectValue select => select.Parts,
		BoundUnboundSelect select => select.Parts,
		_ => null,
	};

	/// <summary>
	/// <paramref name="argument"/> as a call that is resolved when it runs sees it. A select in it, or in a tuple or a collection literal in it, is a
	/// value of its type there: which of its values it gave, and whether that one was a constant, nothing tells then.
	/// </summary>
	internal static BoundExpression AtRunTime(BoundExpression argument)
	{
		switch (argument)
		{
			case BoundSelectValue select:
				select.Parts = null;
				break;
			case BoundEntry entry:
				AtRunTime(entry.Key);
				AtRunTime(entry.Value);
				break;
			case BoundObjectCreation { TupleElements: { IsDefault: false } elements }:
				foreach (var element in elements)
					AtRunTime(element);
				break;
			case var _ when CollectionElements(argument) is { IsDefault: false } elements:
				foreach (var element in elements)
					AtRunTime(element);
				break;
		}

		return argument;
	}

	/// <summary>RQ0229 for a select nothing gives a type, or what is wrong with the enum members' names in it.</summary>
	internal static BoundExpression SelectNatural(BoundUnboundSelect select)
	{
		var parts = select.Parts;
		var names = new List<BoundUnboundEnum>();
		CollectNames(select, names);
		foreach (var name in names)
			name.Natural();
		if (names.Count == 0)
			parts.Binder.Report(DiagnosticCode.UntypedSelect, parts.Syntax, parts.Values.All(v => v is BoundUnboundFunction || v.Type.Kind == TypeKind.Null) ? null : TypeNames(parts.Values),
				parts.Syntax.Kind == NodeKind.IfValue ? "if" : "select");
		return new BoundError(parts.Syntax);
	}
}

/// <summary>What a <c>select</c> that is a value is made of, before its type is known: its tests are bound, its values as they are bound without one.</summary>
/// <param name="Syntax">The select.</param>
/// <param name="Binder">The binder of the body it is written in.</param>
/// <param name="Held">What keeps the value it tests, if there is one.</param>
/// <param name="Tests">The test of each <c>when</c>.</param>
/// <param name="Values">The value of each <c>when</c>, then that of the <c>otherwise</c>.</param>
/// <param name="HasOtherwise">Whether the last value is an <c>otherwise</c>'s.</param>
/// <param name="OtherwiseTrace">The lines a trace shows for the <c>otherwise</c>; null when the program can't trace.</param>
sealed record SelectParts(SyntaxNode Syntax, BodyBinder Binder, BoundAssignment? Held, ImmutableArray<BoundExpression> Tests, ImmutableArray<BoundExpression> Values,
	bool HasOtherwise, string? OtherwiseTrace);

/// <summary>
/// A <c>select</c> whose values have no common type (<c>1</c> and <c>"a"</c>, only <c>null</c>, lambdas, or names of an enum's members), before a
/// conversion gives each the type expected. Gone from the bound tree once one has; where none does, RQ0229.
/// </summary>
sealed class BoundUnboundSelect(SelectParts parts) : BoundUnboundFunction(parts.Syntax, parts.Syntax.Kind == NodeKind.IfValue ? TypeSymbol.UntypedIf : TypeSymbol.UntypedSelect)
{
	/// <summary>What it is made of.</summary>
	public SelectParts Parts { get; } = parts;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type) => Parts.Values.All(v => BodyBinder.Converts(v, type));

	/// <inheritdoc/>
	public override TypeSymbol? InferredReturnType(TypeSymbol delegateType) => null;

	/// <inheritdoc/>
	public override TypeSymbol[]? ExplicitParameterTypes => null;

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => Parts.Binder.MakeSelect(Parts, type);

	/// <inheritdoc/>
	public override BoundExpression Natural() => BodyBinder.SelectNatural(this);
}
