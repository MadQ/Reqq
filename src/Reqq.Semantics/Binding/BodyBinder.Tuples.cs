using System.Collections.Immutable;
using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Tuple values (language design §4): '(1, "a")' is a ValueTuple, made by its constructor, so the
// tiers see an ordinary BoundObjectCreation. The binder keeps the elements as bound on it
// (TupleElements), and converts the value to another tuple type element by element from them, as
// C# does: in Convert, and in overload resolution's Converts. 'grid[x, y]' on an indexer that
// takes one tuple makes the arguments into that tuple (§4, Stems).
sealed partial class BodyBinder
{
	/// <summary>
	/// A tuple value, of its natural type: each element's own. An element with no type of its own,
	/// <c>null</c>, is RQ0119, as in C#, where a target tuple type would give it one; Reqq has no
	/// target-typed tuple values (yet), so the element is a variable that has a type.
	/// </summary>
	BoundExpression BindTuple(SyntaxNode node)
	{
		var elements = new List<BoundExpression>();
		var failed = false;
		foreach (var child in node.Children)
		{
			if (child.Kind == NodeKind.Token)
				continue;
			var element = BindExpression(child);
			if (element.Type.Kind == TypeKind.Null)
			{
				Report(DiagnosticCode.CannotInferFromNull, child, "a tuple element", "pass a variable that has a type instead, such as 'none as int? = null'");
				failed = true;
			}

			failed |= element.Type.Kind == TypeKind.Error;
			elements.Add(element);
		}

		return failed ? new BoundError(node) : MakeTuple(node, elements, [.. elements.Select(e => e.Type)]);
	}

	/// <summary>
	/// The tuple of <paramref name="elements"/>, each converted to its type in <paramref name="types"/>:
	/// a <c>ValueTuple</c> creation, its eighth argument holding the elements past the seventh as
	/// another, as C# nests them. The result keeps <paramref name="elements"/> as its
	/// <see cref="BoundObjectCreation.TupleElements"/>.
	/// </summary>
	BoundExpression MakeTuple(SyntaxNode syntax, IReadOnlyList<BoundExpression> elements, IReadOnlyList<TypeSymbol> types)
	{
		return Make(0);

		BoundObjectCreation Make(int start)
		{
			var count = elements.Count - start;
			var direct = Math.Min(count, Tuples.MaxDirect);
			var clrTypes = new Type[count];
			for (var i = 0; i < count; i++)
				clrTypes[i] = types[start + i].ClrType;
			var type = Tuples.Make(clrTypes);
			var constructor = type.GetConstructors().Single(c => c.GetParameters().Length == Math.Min(count, Tuples.MaxDirect + 1));
			var parameters = constructor.GetParameters();
			var arguments = ImmutableArray.CreateBuilder<BoundExpression>(parameters.Length);
			for (var i = 0; i < direct; i++)
				arguments.Add(Convert(elements[start + i], TypeSymbol.From(parameters[i].ParameterType), elements[start + i].Syntax));
			if (count > Tuples.MaxDirect)
				arguments.Add(Make(start + Tuples.MaxDirect));
			return new BoundObjectCreation(syntax, constructor, arguments.MoveToImmutable())
			{
				TupleElements = start == 0 ? [.. elements] : default,
			};
		}
	}

	/// <summary>
	/// <paramref name="expression"/> converted to <paramref name="type"/> element by element, when it
	/// is a tuple value and <paramref name="type"/> a tuple type of as many elements, or a nullable
	/// one; otherwise <see langword="null"/>, for the ordinary conversion. Each element reports its
	/// own conversion error.
	/// </summary>
	BoundExpression? ConvertTuple(BoundExpression expression, TypeSymbol type)
	{
		if (expression is not BoundObjectCreation { TupleElements: { IsDefault: false } elements })
			return null;
		if (type.IsNullableValue && TupleTargets(type.WithoutNullable, elements.Length) is not null)
		{
			// Already the underlying type: the ordinary conversion wraps it (and returning here
			// keeps the wrapped tuple, which still has its elements, from converting again).
			if (ReferenceEquals(expression.Type, type.WithoutNullable))
				return null;
			return Convert(ConvertTuple(expression, type.WithoutNullable) ?? expression, type, expression.Syntax);
		}
		return TupleTargets(type, elements.Length) is { } targets ? MakeTuple(expression.Syntax, elements, targets) : null;
	}

	/// <summary>
	/// An expression of a tuple type converted to another tuple type element by element, as C# does
	/// (language design §4): the target tuple made of the source's elements, each converted, with the
	/// source evaluated once, into a temporary unless it is a variable. A nullable target wraps it.
	/// </summary>
	BoundExpression ConvertTupleExpression(BoundExpression expression, TypeSymbol type, SyntaxNode where)
	{
		var target = type.IsNullableValue ? type.WithoutNullable : type;
		if (ReferenceEquals(expression.Type, target))
			return Convert(expression, type, where);
		var syntax = expression.Syntax;
		var assignments = ImmutableArray<BoundAssignment>.Empty;
		var source = expression;
		if (expression is not BoundVariable)
		{
			var temporary = Temporary(expression.Type);
			assignments = [new BoundAssignment(syntax, temporary, expression)];
			source = new BoundVariable(syntax, temporary);
		}

		var count = Tuples.ElementTypes(expression.Type.ClrType).Count;
		var elements = new List<BoundExpression>(count);
		for (var i = 0; i < count; i++)
			elements.Add(TupleElement(syntax, source, i));
		var made = MakeTuple(syntax, elements, TupleTargets(target, count)!);
		BoundExpression converted = assignments.IsEmpty ? made : new BoundSequence(syntax, assignments, made);
		return ReferenceEquals(target, type) ? converted : Convert(converted, type, where);
	}

	/// <summary>
	/// <c>=</c> or <c>&lt;&gt;</c> on two tuples of as many elements (language design §4): element by
	/// element, each with Reqq's own <c>=</c> (so a null string still reads as <c>""</c>), joined with
	/// <c>and</c> for <c>=</c> and <c>or</c> for <c>&lt;&gt;</c>, which stop at the first that settles it,
	/// as C#'s tuple equality does. Both tuples are evaluated first, the left one first.
	/// <see langword="null"/> when the operands are not two such tuples.
	/// </summary>
	BoundExpression? BindTupleEquality(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		if (TupleCount(left.Type) is not { } count || TupleCount(right.Type) != count)
			return null;
		var assignments = ImmutableArray.CreateBuilder<BoundAssignment>();
		var l = Hold(left);
		var r = Hold(right);
		BoundExpression? result = null;
		for (var i = 0; i < count; i++)
		{
			var compared = BindBinary(node, op, TupleElement(node, l, i), TupleElement(node, r, i));
			if (compared.Type.Kind == TypeKind.Error)
				return new BoundError(node);
			compared = compared.Type.Kind == TypeKind.Dynamic ? FromDynamic(compared, TypeSymbol.Bool) : Convert(compared, TypeSymbol.Bool, node);
			result = result is null ? compared
				: new BoundBinary(node, op == BinaryOperator.Equal ? BinaryOperator.LogicalAnd : BinaryOperator.LogicalOr, result, compared, TypeSymbol.Bool, TypeSymbol.Bool, IsChecked, null);
		}

		return assignments.Count == 0 ? result : new BoundSequence(node, assignments.ToImmutable(), result!);

		BoundExpression Hold(BoundExpression operand)
		{
			if (operand is BoundVariable)
				return operand;
			var temporary = Temporary(operand.Type);
			assignments.Add(new BoundAssignment(operand.Syntax, temporary, operand));
			return new BoundVariable(operand.Syntax, temporary);
		}

		static int? TupleCount(TypeSymbol type) =>
			type.Kind == TypeKind.Clr && Tuples.IsTuple(type.ClrType) ? Tuples.ElementTypes(type.ClrType).Count : null;
	}

	/// <summary>The element types of <paramref name="type"/> when it is a tuple type of <paramref name="count"/> elements; otherwise <see langword="null"/>.</summary>
	internal static TypeSymbol[]? TupleTargets(TypeSymbol type, int count)
	{
		if (type.Kind != TypeKind.Clr || !Tuples.IsTuple(type.ClrType))
			return null;
		var elements = Tuples.ElementTypes(type.ClrType);
		return elements.Count == count ? [.. elements.Select(TypeSymbol.From)] : null;
	}

	/// <summary>
	/// <c>grid[x, y]</c> on a tuple key (language design §4, <i>Stems</i>): when no indexer takes
	/// <paramref name="arguments"/> as written and some take a single tuple of that many elements,
	/// the arguments as one tuple value and those indexers, for overload resolution to choose among
	/// as it would for <c>grid[(x, y)]</c>; otherwise <see langword="null"/>. A real indexer wins, as
	/// a real overload wins over a try-call. The run-time binder's <c>TupleKey</c> follows the same rule.
	/// </summary>
	(BoundExpression Value, List<PropertyInfo> Indexers)? TupleKey(SyntaxNode node, List<PropertyInfo> indexers, List<BoundExpression> arguments, List<SyntaxNode> argumentNodes)
	{
		if (arguments.Count < 2 || argumentNodes.Exists(a => a.Kind == NodeKind.NamedArgument)
			|| !CanBeTupleElements(arguments)
			|| indexers.Exists(p => p.GetIndexParameters().Length == arguments.Count))
			return null;
		var keyed = indexers.FindAll(p => p.GetIndexParameters() is [var key] && TupleTargets(TypeSymbol.From(key.ParameterType), arguments.Count) is not null);
		return keyed.Count == 0 ? null : (MakeTuple(node, arguments, [.. arguments.Select(NaturalElementType)]), keyed);
	}

	/// <summary>Whether <paramref name="arguments"/> can be made into a tuple value: none an error, a lambda or a method group, which have no type of their own to give it.</summary>
	internal static bool CanBeTupleElements(IEnumerable<BoundExpression> arguments) =>
		!arguments.Any(a => a.Type.Kind == TypeKind.Error || a is BoundUnboundFunction);

	/// <summary>
	/// An argument's type as an element of the tuple value <c>grid[x, y]</c> makes: its own, and
	/// <c>object</c> for <c>null</c>, which has none. Overload resolution converts the elements as
	/// written, so this only says what the value is until it is converted.
	/// </summary>
	internal static TypeSymbol NaturalElementType(BoundExpression argument) =>
		argument.Type.Kind == TypeKind.Null ? TypeSymbol.Object : argument.Type;
}
