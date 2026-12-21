using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Array literals (language design §4): '[2, 3, 5]' is an array of its elements' common type, made by
// the BoundArrayCreation a 'params' argument already uses, so the tiers see nothing new. As with a
// tuple value, the binder keeps the elements as bound on it (CollectionElements) and makes the
// literal again for a declared collection type, element by element, in Convert and in overload
// resolution's Converts: an array, a list, a builder's call, or a BoundCollectionCreation that
// gives a class its elements by 'Add'. A literal with no type of its own ('[]', '[1, "a"]') waits for one as an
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
			var at = candidates.FindIndex(c => c == element.Type);
			if (at < 0)
				candidates.Add(element.Type);
			else
				candidates[at] = TypeSymbol.Merge(candidates[at], element.Type);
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

	/// <summary>
	/// The array of <paramref name="elements"/>, each converted to <paramref name="element"/>, keeping them as bound for a
	/// declared type: of <paramref name="type"/>, where it is one that says more than its elements (<c>array of dynamic</c>).
	/// </summary>
	BoundArrayCreation MakeArray(SyntaxNode syntax, ImmutableArray<BoundExpression> elements, TypeSymbol element, TypeSymbol? type = null) =>
		new(syntax, type ?? TypeSymbol.ArrayOf(element), [.. elements.Select(e => Convert(e, element, e.Syntax))])
		{
			CollectionElements = elements,
		};

	/// <summary>
	/// An array literal converted to a collection type element by element (language design §4), as C#
	/// converts a collection expression: <c>[1, 2]</c> to <c>array of long</c> is made of longs, where
	/// the array of ints it is on its own would not convert, and to <c>List of int</c> is a list.
	/// <see langword="null"/> for any other type, which the ordinary conversion of its own array type
	/// handles (to <c>object</c>, to the non-generic <c>IEnumerable</c>).
	/// </summary>
	BoundExpression? ConvertCollection(BoundExpression expression, TypeSymbol type) =>
		expression is BoundArrayCreation { CollectionElements: { IsDefault: false } elements } && CollectionTargetOf(type) is { } target
			? MakeCollection(expression.Syntax, elements, target, type)
			: null;

	/// <summary>The element type of a one-dimensional array type; <see langword="null"/> for any other type.</summary>
	static TypeSymbol? ArrayElementType(TypeSymbol type) =>
		type.Kind == TypeKind.Clr && type.ClrType.IsSZArray ? type.ElementType : null;

	static readonly ConcurrentDictionary<Type, CollectionTarget?> collectionTargets = new();

	/// <summary>
	/// What an array literal makes for <paramref name="type"/>, as C# makes a collection expression
	/// (language design §4), or <see langword="null"/> when it is no collection type:
	/// <list type="bullet">
	/// <item>an array type: the array;</item>
	/// <item><c>IEnumerable of T</c>, <c>IReadOnlyCollection of T</c>, <c>IReadOnlyList of T</c>: an array of <c>T</c>, which is all three;</item>
	/// <item><c>ICollection of T</c>, <c>IList of T</c>: a <c>List of T</c>, which can be changed as they can;</item>
	/// <item>a type with .NET's collection builder (<c>ImmutableArray of T</c>): its builder's method, by the overload that takes an array; for the nullable type of such a struct, the same, made nullable;</item>
	/// <item>a class that can be walked over, with a public constructor that takes nothing and a public <c>Add</c> that takes one element (<c>List of T</c>, <c>HashSet of T</c>): made, then given each element.</item>
	/// </list>
	/// </summary>
	static CollectionTarget? CollectionTargetOf(TypeSymbol type)
	{
		if (type.Kind != TypeKind.Clr)
			return null;
		var found = collectionTargets.GetOrAdd(type.ClrType, static clr =>
		{
			if (clr.IsSZArray)
				return new(CollectionKind.Array, TypeSymbol.From(clr.GetElementType()!));
			// As in C#, a nullable struct collection type takes what its struct does; only a builder makes a struct.
			if (Nullable.GetUnderlyingType(clr) is { } underlying)
				return Builder(underlying) is { } lifted ? lifted with { Lifted = true } : null;
			if (clr.IsInterface)
			{
				if (!clr.IsConstructedGenericType)
					return null;
				var definition = clr.GetGenericTypeDefinition();
				var element = TypeSymbol.From(clr.GenericTypeArguments[0]);
				if (definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyCollection<>) || definition == typeof(IReadOnlyList<>))
					return new(CollectionKind.ReadOnlyInterface, element);
				if (definition == typeof(ICollection<>) || definition == typeof(IList<>))
					return AddTarget(typeof(List<>).MakeGenericType(clr.GenericTypeArguments[0])) is { } list ? list with { Kind = CollectionKind.MutableInterface } : null;
				return null;
			}

			return Builder(clr) ?? AddTarget(clr);
		});

		// The names on the element type, which a lambda in the literal sees; made once per .NET type, the target has none.
		return found is not null && type.HasDetails && type.WithoutNullable.Arguments is [var written] && written.ClrType == found.Element.ClrType
			? found with { Element = written.Held }
			: found;

		// The overload of the builder's method that takes an array, where C#'s takes a span, which no Reqq value can hold.
		static CollectionTarget? Builder(Type clr)
		{
			if (!clr.IsConstructedGenericType || clr.GenericTypeArguments.Length != 1
				|| clr.GetGenericTypeDefinition().GetCustomAttribute<CollectionBuilderAttribute>() is not { } builder)
				return null;
			var element = clr.GenericTypeArguments[0];
			foreach (var method in builder.BuilderType.GetMethods(BindingFlags.Public | BindingFlags.Static))
			{
				if (method.Name != builder.MethodName || !method.IsGenericMethodDefinition || method.GetGenericArguments().Length != 1
					|| method.GetParameters() is not [{ ParameterType: { IsSZArray: true } array }] || array.GetElementType() != method.GetGenericArguments()[0])
					continue;
				var made = method.MakeGenericMethod(element);
				if (made.ReturnType == clr)
					return new(CollectionKind.Builder, TypeSymbol.From(element), Method: made);
			}

			return null;
		}

		// C#'s element type is the type walking over it gives, and Add must take it. The elements are
		// converted to Add's own parameter type, which may be wider ('object' for an 'IEnumerable of
		// int'): the IL tier passes them as they are, so an int must be boxed on the way.
		static CollectionTarget? AddTarget(Type clr)
		{
			if (clr.IsValueType || clr.IsAbstract || clr.ContainsGenericParameters || clr == typeof(string)
				|| !typeof(System.Collections.IEnumerable).IsAssignableFrom(clr) || clr.GetConstructor(Type.EmptyTypes) is not { } constructor)
				return null;
			Type? walked = null;
			foreach (var face in clr.GetInterfaces())
			{
				if (!face.IsConstructedGenericType || face.GetGenericTypeDefinition() != typeof(IEnumerable<>))
					continue;
				if (walked is not null)
				{
					walked = typeof(object);
					break;
				}

				walked = face.GenericTypeArguments[0];
			}

			MethodInfo? add;
			try
			{
				add = clr.GetMethod("Add", BindingFlags.Public | BindingFlags.Instance, [walked ?? typeof(object)]);
			}
			catch (AmbiguousMatchException)
			{
				// Two Add methods take the element equally well ('Add(IComparable)', 'Add(IFormattable)' for an
				// int): C# cannot pick one either, so the type is no target.
				return null;
			}

			return add is { IsGenericMethodDefinition: false } && add.GetParameters() is [{ ParameterType: { IsByRef: false, IsPointer: false } parameter }]
				? new(CollectionKind.Add, TypeSymbol.From(parameter), constructor, add)
				: null;
		}
	}

	/// <summary>
	/// The collection <paramref name="target"/> says to make of <paramref name="elements"/> for
	/// <paramref name="type"/>, each element converted to its element type. Everything but a class
	/// given its elements by <c>Add</c> is made of nodes the tiers already run.
	/// </summary>
	BoundExpression MakeCollection(SyntaxNode syntax, ImmutableArray<BoundExpression> elements, CollectionTarget target, TypeSymbol type)
	{
		switch (target.Kind)
		{
			case CollectionKind.Array:
				return MakeArray(syntax, elements, target.Element, type);
			case CollectionKind.ReadOnlyInterface:
				return new BoundConversion(syntax, MakeArray(syntax, elements, target.Element), type, ConversionKind.ImplicitReference, false);
			case CollectionKind.Builder:
			{
				var array = new BoundArrayCreation(syntax, TypeSymbol.From(target.Element.ClrType.MakeArrayType()), Converted(target.Element));
				var call = new BoundMethodCall(syntax, null, target.Method!, [array]);
				return target.Lifted ? Convert(call, type, syntax) : Retyped(call, type);
			}
			default:
			{
				var add = target.Method!;
				BoundExpression made = new BoundCollectionCreation(syntax, target.Kind == CollectionKind.Add ? type : TypeSymbol.From(target.Constructor!.DeclaringType!), target.Constructor!, add, Converted(target.Element));
				return target.Kind == CollectionKind.MutableInterface ? new BoundConversion(syntax, made, type, ConversionKind.ImplicitReference, false) : made;
			}
		}

		ImmutableArray<BoundExpression> Converted(TypeSymbol element) => [.. elements.Select(e => Convert(e, element, e.Syntax))];
	}

	/// <summary>The elements of an array literal, typed or not; default for any other expression.</summary>
	static ImmutableArray<BoundExpression> CollectionElements(BoundExpression expression) => expression switch
	{
		BoundArrayCreation { CollectionElements: { IsDefault: false } elements } => elements,
		BoundUnboundCollection collection => collection.Elements,
		_ => default,
	};

	/// <summary>
	/// The element type of a type an array literal can go to (<see cref="CollectionTargetOf"/>);
	/// <see langword="null"/> for any other type.
	/// </summary>
	static TypeSymbol? CollectionElementType(TypeSymbol type) => CollectionTargetOf(type)?.Element;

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

	/// <summary>Whether every element of <paramref name="collection"/> converts to the element type of the collection type <paramref name="type"/> (<see cref="CollectionTargetOf"/>).</summary>
	internal static bool CollectionConvertsTo(BoundUnboundCollection collection, TypeSymbol type) =>
		CollectionTargetOf(type) is { } target && collection.Elements.All(e => Converts(e, target.Element));

	/// <summary>
	/// An array literal with no type of its own converted to <paramref name="type"/>: the collection
	/// <see cref="CollectionTargetOf"/> says to make of its elements, for a collection type. To <c>object</c> or <c>dynamic</c> it needs the type it does
	/// not have, so the diagnostic says why it has none; anything else is RQ0102, as for any value.
	/// </summary>
	internal static BoundExpression ConvertCollectionTo(BoundUnboundCollection collection, TypeSymbol type, SyntaxNode where)
	{
		if (type.Kind == TypeKind.Error)
			return new BoundError(collection.Syntax);
		if (CollectionTargetOf(type) is { } target)
			return collection.Binder.MakeCollection(collection.Syntax, collection.Elements, target, type);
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
				// 'int and string', 'int, long and string': not '(int, string)', which reads as a tuple type.
				var types = new List<string>();
				foreach (var element in collection.Elements)
					if (element is not BoundUnboundFunction && element.Type.Kind != TypeKind.Error && !types.Contains(element.Type.Name))
						types.Add(element.Type.Name);
				var named = types.Count < 2 ? string.Join("", types) : string.Join(", ", types[..^1]) + " and " + types[^1];
				binder.Report(DiagnosticCode.NoCommonElementType, collection.Syntax, named);
				break;
			default:
				binder.Report(DiagnosticCode.UntypedCollection, collection.Syntax);
				break;
		}

		return new BoundError(collection.Syntax);
	}
}

/// <summary>How an array literal is made for a collection type (<see cref="BodyBinder"/>, <c>CollectionTargetOf</c>).</summary>
enum CollectionKind : byte
{
	/// <summary>An array of the element type.</summary>
	Array,

	/// <summary>An array of the element type, as the read-only interface every such array implements.</summary>
	ReadOnlyInterface,

	/// <summary>A <c>List of T</c> as <c>ICollection of T</c> or <c>IList of T</c>.</summary>
	MutableInterface,

	/// <summary>The type's collection builder method, given an array.</summary>
	Builder,

	/// <summary>The type made by its constructor, then given each element by <c>Add</c>.</summary>
	Add,
}

/// <summary>What an array literal makes for a collection type: how, of which element type, and the constructor and method that make it.</summary>
/// <remarks><see cref="Lifted"/>: made for the struct, then converted to the nullable type that was asked for.</remarks>
sealed record CollectionTarget(CollectionKind Kind, TypeSymbol Element, ConstructorInfo? Constructor = null, MethodInfo? Method = null, bool Lifted = false);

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
