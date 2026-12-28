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
	/// A tuple value, of its natural type: each element's own (<c>dynamic</c> included), with the
	/// names <c>x: 1</c> gives the elements, or a variable or member written as one. An element with no type of its own,
	/// <c>null</c>, is RQ0119, as in C#, where a target tuple type would give it one; Reqq has no
	/// target-typed tuple values (yet), so the element is a variable that has a type.
	/// </summary>
	BoundExpression BindTuple(SyntaxNode node)
	{
		var elements = new List<BoundExpression>();
		var names = new List<(string? Name, SyntaxNode? Explicit)>();
		var failed = false;
		foreach (var child in node.Children)
		{
			if (child.Kind == NodeKind.Token)
				continue;
			// 'x: 1' names the element; a variable or a member names it after itself, as in C# (language design §4).
			var valueNode = child.Kind == NodeKind.NamedArgument ? child.Children[^1] : child;
			names.Add(child.Kind switch
			{
				NodeKind.NamedArgument => (child.Text, child),
				NodeKind.Name => (child.Text, null),
				NodeKind.MemberAccess when child.Children[^1] is { Kind: NodeKind.Name, IsMissing: false } member => (member.Text, null),
				_ => (null, null),
			});
			var element = BindExpression(valueNode);
			if (element.Type.Kind == TypeKind.Null)
			{
				Report(DiagnosticCode.CannotInferFromNull, valueNode, "a tuple element", "pass a variable that has a type instead, such as 'none as int? = null'");
				failed = true;
			}

			failed |= element.Type.Kind == TypeKind.Error;
			elements.Add(element);
		}

		var elementNames = ElementNames(names);
		if (program.Word is { } word && elementNames is not null)
		{
			var i = 0;
			foreach (var child in node.Children)
				if (child.Kind != NodeKind.Token && elementNames[i++] is not null && child.Kind == NodeKind.Name)
					word.ElementNamed(child);
		}

		return failed ? new BoundError(node) : MakeTuple(node, elements, [.. elements.Select(e => e.Type)], elementNames);
	}

	/// <summary>
	/// The names of a tuple's elements (language design §4), or <see langword="null"/> when none has
	/// one. A name written for an element, <c>x: 1</c> or <c>x as int</c>, is RQ0186 when another
	/// element has it, when it is <c>ItemN</c> for another position, or when every tuple has a member
	/// of that name; a name taken from a variable or a member that would be any of those is dropped
	/// without a word, as C# drops it, and so are two such names that are the same.
	/// </summary>
	string?[]? ElementNames(List<(string? Name, SyntaxNode? Explicit)> names)
	{
		var result = new string?[names.Count];
		var any = false;
		for (var i = 0; i < names.Count; i++)
		{
			if (names[i] is not (string name, SyntaxNode at))
				continue;
			var why = ItemNumber(name) is { } n && n != i + 1 ? $"it is the name of element {n}"
				: ReservedElementNames.Contains(name) ? "every tuple has a member of that name"
				: Array.IndexOf(result, name) >= 0 ? "another element of the tuple has that name"
				: null;
			if (why is not null)
			{
				Report(DiagnosticCode.TupleElementName, at, name, why);
				continue;
			}

			result[i] = name;
			any = true;
		}

		for (var i = 0; i < names.Count; i++)
		{
			if (names[i] is not (string name, null))
				continue;
			var clashes = ItemNumber(name) is { } n && n != i + 1 || ReservedElementNames.Contains(name) || Array.IndexOf(result, name) >= 0
				|| names.FindAll(other => other is (string o, null) && o == name).Count > 1;
			if (!clashes)
			{
				result[i] = name;
				any = true;
			}
		}

		return any ? result : null;
	}

	/// <summary>The members of every tuple that an element name would hide, which C# disallows too.</summary>
	static readonly HashSet<string> ReservedElementNames = ["CompareTo", "Deconstruct", "Equals", "GetHashCode", "Rest", "ToString"];

	/// <summary>
	/// The tuple of <paramref name="elements"/>, each converted to its type in <paramref name="types"/>:
	/// a <c>ValueTuple</c> creation, its eighth argument holding the elements past the seventh as
	/// another, as C# nests them. The result keeps <paramref name="elements"/> as its
	/// <see cref="BoundObjectCreation.TupleElements"/>.
	/// </summary>
	BoundExpression MakeTuple(SyntaxNode syntax, IReadOnlyList<BoundExpression> elements, IReadOnlyList<TypeSymbol> types, IReadOnlyList<string?>? names = null)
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
				arguments.Add(ConvertPlain(elements[start + i], TypeSymbol.From(parameters[i].ParameterType), elements[start + i].Syntax));
			if (count > Tuples.MaxDirect)
				arguments.Add(Make(start + Tuples.MaxDirect));
			// The whole tuple is of its own tuple type, which keeps its names and 'dynamic' elements.
			return new BoundObjectCreation(syntax, constructor, arguments.MoveToImmutable(), start == 0 ? TypeSymbol.Tuple(types, names) : null)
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
			if (expression.Type == type.WithoutNullable)
				return null;
			return Convert(ConvertTuple(expression, type.WithoutNullable) ?? expression, type, expression.Syntax);
		}
		return TupleTargets(type, elements.Length) is { } targets ? MakeTuple(expression.Syntax, elements, targets) : null;
	}

	/// <summary>
	/// An expression of a tuple type converted to another tuple type element by element, as C# does
	/// (language design §4): the target tuple made of the source's elements, each converted, with the
	/// source evaluated once, into a temporary unless it is a variable. A nullable target wraps it, and
	/// takes a nullable source's null as null (C#'s lifted conversion).
	/// </summary>
	BoundExpression ConvertTupleExpression(BoundExpression expression, TypeSymbol type, SyntaxNode where)
	{
		var target = type.IsNullableValue ? type.WithoutNullable : type;
		if (expression.Type == target)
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

		if (expression.Type.IsNullableValue)
		{
			var value = Convert(new BoundConversion(syntax, source, expression.Type.WithoutNullable, ConversionKind.ExplicitNullable, false), type, where);
			if (value.Type.Kind == TypeKind.Error)
				return value;
			var orNull = new BoundOrNull(syntax, new BoundIsNull(syntax, source, negated: true), value);
			return assignments.IsEmpty ? orNull : new BoundSequence(syntax, assignments, orNull);
		}

		var count = expression.Type.TupleElements.Length;
		var elements = new List<BoundExpression>(count);
		for (var i = 0; i < count; i++)
			elements.Add(TupleElement(syntax, source, i));
		var made = MakeTuple(syntax, elements, TupleTargets(target, count)!);
		BoundExpression converted = assignments.IsEmpty ? made : new BoundSequence(syntax, assignments, made);
		return type.IsNullableValue ? Convert(converted, type, where) : converted;
	}

	/// <summary>
	/// <c>=</c> or <c>&lt;&gt;</c> on two tuples of as many elements (language design §4): element by
	/// element, each with Reqq's own <c>=</c> (so a null string still reads as <c>""</c>), joined with
	/// <c>and</c> for <c>=</c> and <c>or</c> for <c>&lt;&gt;</c>, which stop at the first that settles it,
	/// as C#'s tuple equality does. Both tuples are evaluated first, the left one first. Either may be a
	/// nullable tuple: two nulls are equal, and a null equals no tuple.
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
			var compared = BindBinary(node, op, TupleElement(node, ValueOf(l), i), TupleElement(node, ValueOf(r), i));
			if (compared.Type.Kind == TypeKind.Error)
				return new BoundError(node);
			compared = compared.Type.Kind == TypeKind.Dynamic ? FromDynamic(compared, TypeSymbol.Bool) : Convert(compared, TypeSymbol.Bool, node);
			result = result is null ? compared : op == BinaryOperator.Equal ? And(result, compared) : Or(result, compared);
		}

		var (leftNullable, rightNullable) = (l.Type.IsNullableValue, r.Type.IsNullableValue);
		if (leftNullable && rightNullable)
		{
			result = op == BinaryOperator.Equal
				? Or(And(IsNull(l), IsNull(r)), And(And(HasValue(l), HasValue(r)), result!))
				: Or(And(IsNull(l), HasValue(r)), And(HasValue(l), Or(IsNull(r), result!)));
		}
		else if (leftNullable || rightNullable)
		{
			var nullable = leftNullable ? l : r;
			result = op == BinaryOperator.Equal ? And(HasValue(nullable), result!) : Or(IsNull(nullable), result!);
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

		BoundExpression And(BoundExpression a, BoundExpression b) => new BoundBinary(node, BinaryOperator.LogicalAnd, a, b, TypeSymbol.Bool, TypeSymbol.Bool, IsChecked, null);
		BoundExpression Or(BoundExpression a, BoundExpression b) => new BoundBinary(node, BinaryOperator.LogicalOr, a, b, TypeSymbol.Bool, TypeSymbol.Bool, IsChecked, null);
		BoundExpression IsNull(BoundExpression a) => new BoundIsNull(node, a, negated: false);
		BoundExpression HasValue(BoundExpression a) => new BoundIsNull(node, a, negated: true);

		static BoundExpression ValueOf(BoundExpression tuple) =>
			tuple.Type.IsNullableValue ? new BoundConversion(tuple.Syntax, tuple, tuple.Type.WithoutNullable, ConversionKind.ExplicitNullable, false) : tuple;

		static int? TupleCount(TypeSymbol type) => type.WithoutNullable is { IsTuple: true } tuple ? tuple.TupleElements.Length : null;
	}

	/// <summary>The element types of <paramref name="type"/> when it is a tuple type of <paramref name="count"/> elements; otherwise <see langword="null"/>.</summary>
	internal static TypeSymbol[]? TupleTargets(TypeSymbol type, int count)
	{
		if (!type.IsTuple)
			return null;
		var elements = type.TupleElements;
		return elements.Length == count ? [.. elements] : null;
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
