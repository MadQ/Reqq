using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Array literals (language design §4): '[2, 3, 5]' is an array of its elements' common type, made by
// the BoundArrayCreation a 'params' argument already uses, so the tiers see nothing new. As with a
// tuple value, the binder keeps the elements as bound on it (CollectionElements) and makes the
// literal again for a declared array type, element by element, in Convert and in overload
// resolution's Converts. A literal with no type of its own ('[]', '[1, "a"]') waits for one as an
// unbound lambda waits for its delegate type: BoundUnboundCollection.
sealed partial class BodyBinder
{
	/// <summary>
	/// An array literal: an array of its elements' common type, as C# finds one for <c>new[] { … }</c>:
	/// the type of an element that every other element's type converts to, and that every element,
	/// <c>null</c> included, converts to. With none, a <see cref="BoundUnboundCollection"/>, which a
	/// declared type can still give one, and which says why it has none (RQ0188, RQ0189) otherwise.
	/// The elements are bound as values on their way to a conversion, so a lambda or an inner
	/// <c>[]</c> takes the element type.
	/// </summary>
	BoundExpression BindCollection(SyntaxNode node)
	{
		var elements = ImmutableArray.CreateBuilder<BoundExpression>();
		var failed = false;
		foreach (var child in node.Children)
		{
			if (child.Kind == NodeKind.Token)
				continue;
			var element = BindValue(child);
			failed |= element.Type.Kind == TypeKind.Error && element is not BoundUnboundFunction;
			elements.Add(element);
		}

		if (failed)
			return new BoundError(node);

		var bound = elements.ToImmutable();
		var (type, why) = CommonType(bound);
		return type is null ? new BoundUnboundCollection(node, this, bound, why) : MakeArray(node, bound, type);
	}

	/// <summary>
	/// The common type of <paramref name="elements"/>, or <see langword="null"/> and why there is none:
	/// no element with a type of its own (RQ0189), types none of which takes the others (RQ0188, which
	/// lists them), or a <c>dynamic</c> element, which would make an array of <c>dynamic</c> (RQ0030).
	/// </summary>
	static (TypeSymbol? Type, UntypedReason Why) CommonType(ImmutableArray<BoundExpression> elements)
	{
		var candidates = new List<TypeSymbol>();
		foreach (var element in elements)
		{
			if (element is BoundUnboundFunction || element.Type.Kind == TypeKind.Null)
				continue;
			if (element.Type.Kind == TypeKind.Dynamic)
				return (null, UntypedReason.Dynamic);
			if (!candidates.Exists(c => c == element.Type))
				candidates.Add(element.Type);
		}

		if (candidates.Count == 0)
			return (null, UntypedReason.NoTypedElement);

		TypeSymbol? chosen = null;
		foreach (var candidate in candidates)
		{
			if (!candidates.TrueForAll(other => other == candidate || Conversions.ClassifyImplicit(other, candidate) != ConversionKind.None))
				continue;
			if (chosen is not null)
				return (null, UntypedReason.NoCommonType);
			chosen = candidate;
		}

		return chosen is not null && elements.All(e => Converts(e, chosen)) ? (chosen, UntypedReason.None) : (null, UntypedReason.NoCommonType);
	}

	/// <summary>The array of <paramref name="elements"/>, each converted to <paramref name="element"/>, keeping them as bound for a declared type.</summary>
	BoundArrayCreation MakeArray(SyntaxNode syntax, ImmutableArray<BoundExpression> elements, TypeSymbol element) =>
		new(syntax, TypeSymbol.From(element.ClrType.MakeArrayType()), [.. elements.Select(e => Convert(e, element, e.Syntax))])
		{
			CollectionElements = elements,
		};

	/// <summary>
	/// An array literal converted to an array type element by element (language design §4), as C#
	/// converts a collection expression: <c>[1, 2]</c> to <c>array of long</c> is made of longs, where
	/// the array of ints it is on its own would not convert. <see langword="null"/> for anything else,
	/// which the ordinary conversion of its own array type handles (to <c>object</c>, to
	/// <c>IEnumerable of int</c>).
	/// </summary>
	BoundExpression? ConvertCollection(BoundExpression expression, TypeSymbol type) =>
		expression is BoundArrayCreation { CollectionElements: { IsDefault: false } elements } && ArrayElementType(type) is { } element
			? MakeArray(expression.Syntax, elements, element)
			: null;

	/// <summary>The element type of a one-dimensional array type; <see langword="null"/> for any other type.</summary>
	static TypeSymbol? ArrayElementType(TypeSymbol type) =>
		type.Kind == TypeKind.Clr && type.ClrType.IsSZArray ? TypeSymbol.From(type.ClrType.GetElementType()!) : null;

	/// <summary>The elements of an array literal, typed or not; default for any other expression.</summary>
	static ImmutableArray<BoundExpression> CollectionElements(BoundExpression expression) => expression switch
	{
		BoundArrayCreation { CollectionElements: { IsDefault: false } elements } => elements,
		BoundUnboundCollection collection => collection.Elements,
		_ => default,
	};

	/// <summary>
	/// The element type of a type an array literal can go to: an array type, or an interface every
	/// array of its element type implements (<c>IEnumerable of T</c>, <c>IReadOnlyList of T</c>, …);
	/// <see langword="null"/> for any other type.
	/// </summary>
	static TypeSymbol? CollectionElementType(TypeSymbol type)
	{
		if (ArrayElementType(type) is { } element)
			return element;
		if (type.Kind != TypeKind.Clr || !type.ClrType.IsInterface || !type.ClrType.IsConstructedGenericType)
			return null;
		var definition = type.ClrType.GetGenericTypeDefinition();
		return definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyCollection<>) || definition == typeof(IReadOnlyList<>)
			|| definition == typeof(ICollection<>) || definition == typeof(IList<>)
			? TypeSymbol.From(type.ClrType.GenericTypeArguments[0])
			: null;
	}

	/// <summary>
	/// Which of two collection types an array literal goes to better, as C# ranks a collection
	/// expression's targets: the one whose element type every element converts to no worse and one
	/// better (<c>[1, 2]</c> prefers <c>IEnumerable of int</c> to <c>array of object</c>); 0 when that
	/// settles nothing, or either is not a collection type, for the ordinary ranking of the two types.
	/// </summary>
	static int BetterCollectionConversion(ImmutableArray<BoundExpression> elements, TypeSymbol t1, TypeSymbol t2)
	{
		if (CollectionElementType(t1) is not { } e1 || CollectionElementType(t2) is not { } e2 || e1 == e2)
			return 0;
		var (better, worse) = (false, false);
		foreach (var element in elements)
		{
			var compared = BetterConversion(element, e1, e2);
			better |= compared > 0;
			worse |= compared < 0;
		}

		return better == worse ? 0 : better ? 1 : -1;
	}

	/// <summary>Whether every element of <paramref name="collection"/> converts to the element type of the array type <paramref name="type"/>.</summary>
	internal static bool CollectionConvertsTo(BoundUnboundCollection collection, TypeSymbol type) =>
		ArrayElementType(type) is { } element && collection.Elements.All(e => Converts(e, element));

	/// <summary>
	/// An array literal with no type of its own converted to <paramref name="type"/>: the array of its
	/// elements when that is an array type. To <c>object</c> or <c>dynamic</c> it needs the type it does
	/// not have, so the diagnostic says why it has none; anything else is RQ0102, as for any value.
	/// </summary>
	internal static BoundExpression ConvertCollectionTo(BoundUnboundCollection collection, TypeSymbol type, SyntaxNode where)
	{
		if (type.Kind == TypeKind.Error)
			return new BoundError(collection.Syntax);
		if (ArrayElementType(type) is { } element)
			return collection.Binder.MakeArray(collection.Syntax, collection.Elements, element);
		if (type.Kind == TypeKind.Dynamic || type == TypeSymbol.Object)
			return CollectionNatural(collection);
		collection.Binder.Report(DiagnosticCode.CannotConvert, where, collection.Type.Name, type.Name);
		return new BoundError(collection.Syntax);
	}

	/// <summary>An array literal that has no type of its own, where one is needed: why it has none.</summary>
	internal static BoundExpression CollectionNatural(BoundUnboundCollection collection)
	{
		var binder = collection.Binder;
		switch (collection.Why)
		{
			case UntypedReason.Dynamic:
				binder.NotSupported(collection.Syntax, "an array of dynamic");
				break;
			case UntypedReason.NoCommonType:
				var types = collection.Elements.Where(e => e is not BoundUnboundFunction && e.Type.Kind != TypeKind.Error)
					.Select(e => e.Type.Name).Distinct();
				binder.Report(DiagnosticCode.NoCommonElementType, collection.Syntax, string.Join(", ", types));
				break;
			default:
				binder.Report(DiagnosticCode.UntypedCollection, collection.Syntax);
				break;
		}

		return new BoundError(collection.Syntax);
	}
}

/// <summary>Why an array literal has no type of its own (<see cref="BodyBinder"/>, <c>CommonType</c>).</summary>
enum UntypedReason : byte
{
	/// <summary>It has one.</summary>
	None,

	/// <summary>No element has a type of its own: <c>[]</c>, <c>[null]</c>, a lambda (RQ0189).</summary>
	NoTypedElement,

	/// <summary>Its elements' types have no one that every element converts to: <c>[1, "a"]</c>, <c>[1, null]</c> (RQ0188).</summary>
	NoCommonType,

	/// <summary>An element is <c>dynamic</c>, which would make an array of <c>dynamic</c> (RQ0030).</summary>
	Dynamic,
}

/// <summary>
/// An array literal with no type of its own, <c>[]</c> or <c>[1, "a"]</c>, before a declared type
/// gives it one (language design §4): an argument, or a value on its way to a conversion. Overload
/// resolution asks it what it converts to, as it asks an unbound lambda. Never in a bound program.
/// </summary>
sealed class BoundUnboundCollection(SyntaxNode syntax, BodyBinder binder, ImmutableArray<BoundExpression> elements, UntypedReason why)
	: BoundUnboundFunction(syntax, TypeSymbol.UntypedCollection)
{
	/// <summary>The binder of the body the literal is written in.</summary>
	public BodyBinder Binder { get; } = binder;

	/// <summary>The elements, as bound.</summary>
	public ImmutableArray<BoundExpression> Elements { get; } = elements;

	/// <summary>Why it has no type of its own.</summary>
	public UntypedReason Why { get; } = why;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type) => BodyBinder.CollectionConvertsTo(this, type);

	/// <inheritdoc/>
	public override TypeSymbol? InferredReturnType(TypeSymbol delegateType) => null;

	/// <inheritdoc/>
	public override TypeSymbol[]? ExplicitParameterTypes => null;

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => BodyBinder.ConvertCollectionTo(this, type, where);

	/// <inheritdoc/>
	public override BoundExpression Natural() => BodyBinder.CollectionNatural(this);
}
