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
	/// <c>[]</c> takes the element type. With an entry, <c>key: value</c>, it is a dictionary literal.
	/// </summary>
	BoundExpression BindCollection(SyntaxNode node)
	{
		var elements = ImmutableArray.CreateBuilder<BoundExpression>();
		var failed = false;
		foreach (var child in node.Children)
		{
			if (child.Kind == NodeKind.Token)
				continue;
			var element = child.Kind switch
			{
				NodeKind.Spread => BindSpread(child),
				NodeKind.Entry => BindEntry(child),
				_ => BindValue(child),
			};
			failed |= Failed(element);
			elements.Add(element);
		}

		if (failed)
			return new BoundError(node);

		var bound = elements.ToImmutable();
		if (bound.Any(e => e is BoundEntry))
			return BindDictionary(node, bound);
		var (type, why) = CommonType(bound);
		return type is null ? new BoundUnboundCollection(node, this, bound, why)
			// A dynamic element is an object to .NET, and the array's type remembers it, as for 'array of dynamic'.
			: OfOwnType(bound, () => MakeArray(node, bound, type.Held, TypeSymbol.ArrayOf(type)));
	}

	/// <summary>
	/// What <paramref name="make"/> makes of a literal's <paramref name="elements"/> in their own common type: no enum is
	/// expected of a variable among them (RQ0208), unless a member's bare name is among them too.
	/// </summary>
	BoundExpression OfOwnType(ImmutableArray<BoundExpression> elements, Func<BoundExpression> make)
	{
		var names = new List<BoundUnboundEnum>();
		foreach (var element in elements)
			CollectNames(element, names);
		var saved = ownTypes;
		ownTypes = names.Count == 0;
		try
		{
			return make();
		}
		finally
		{
			ownTypes = saved;
		}
	}

	/// <summary>Whether an error was reported for <paramref name="value"/>, which has no type to go on with.</summary>
	static bool Failed(BoundExpression value) => value.Type.Kind == TypeKind.Error && value is not BoundUnboundFunction;

	/// <summary><c>..xs</c> in a literal: the items of <c>xs</c>, which is anything <c>do over</c> takes.</summary>
	BoundExpression BindSpread(SyntaxNode node)
	{
		var operand = node.Children[^1];
		var value = BindExpression(operand);
		if (value.Type.Kind == TypeKind.Error)
			return value;
		var (item, yielded, enumerator) = WalkOf(value, operand);
		return item.Kind == TypeKind.Error ? new BoundError(node) : new BoundSpread(node, value, item, yielded, enumerator);
	}

	/// <summary><c>key: value</c> in a literal.</summary>
	BoundExpression BindEntry(SyntaxNode node)
	{
		var (key, value) = (BindValue(node.Children[0]), BindValue(node.Children[^1]));
		return Failed(key) || Failed(value) ? new BoundError(node) : new BoundEntry(node, this, key, value);
	}

	/// <summary>
	/// A dictionary literal (language design §4): a <c>Dictionary</c> of its keys' common type and its values', found as an
	/// array literal's is. What is no entry must be one already, a <c>KeyValuePair</c> or a spread of those (RQ0206).
	/// </summary>
	BoundExpression BindDictionary(SyntaxNode node, ImmutableArray<BoundExpression> elements)
	{
		var keys = ImmutableArray.CreateBuilder<BoundExpression>(elements.Length);
		var values = ImmutableArray.CreateBuilder<BoundExpression>(elements.Length);
		var (known, ok) = (true, true);
		foreach (var element in elements)
		{
			if (element is BoundEntry entry)
			{
				keys.Add(entry.Key);
				values.Add(entry.Value);
				continue;
			}

			var spread = element as BoundSpread;
			var type = spread?.Item ?? element.Type;
			if (PairOf(type) is var (key, value))
			{
				keys.Add(new BoundDefault(element.Syntax, key));
				values.Add(new BoundDefault(element.Syntax, value));
			}
			else if (type.Kind == TypeKind.Dynamic)
			{
				known = false;
			}
			else
			{
				var name = element is BoundUnboundFunction and not BoundSpread ? element.Type.Name : $"a value of type '{type.Name}'";
				Report(DiagnosticCode.NotAnEntry, element.Syntax, spread is null ? $"this is {name}" : $"the items of this '..' are of type '{type.Name}'");
				ok = false;
			}
		}

		if (!ok)
			return new BoundError(node);
		if (!known)
			return new BoundUnboundCollection(node, this, elements, UntypedReason.DynamicEntry);

		var (keyType, whyKey) = CommonType(keys.ToImmutable());
		if (keyType is null)
			return new BoundUnboundCollection(node, this, elements, whyKey, "keys", keys.ToImmutable());
		var (valueType, whyValue) = CommonType(values.ToImmutable());
		if (valueType is null)
			return new BoundUnboundCollection(node, this, elements, whyValue, "values", values.ToImmutable());
		var dictionary = TypeSymbol.Constructed(typeof(Dictionary<,>).MakeGenericType(keyType.ClrType, valueType.ClrType), [keyType, valueType]);
		return CollectionTargetOf(dictionary) is { } target && elements.All(e => Converts(e, target.Element))
			? new BoundConversion(node, OfOwnType(elements, () => MakeCollection(node, elements, target, dictionary)), dictionary, ConversionKind.Identity, false) { CollectionElements = elements }
			// A KeyValuePair of other types than the entries': no value to take its parts from twice.
			: new BoundUnboundCollection(node, this, elements, UntypedReason.NoCommonType, "entries", elements);
	}

	/// <summary>The types of the key and the value when <paramref name="type"/> is a <c>KeyValuePair</c>.</summary>
	internal static (TypeSymbol Key, TypeSymbol Value)? PairOf(TypeSymbol type) =>
		type is { Kind: TypeKind.Clr, ClrType.IsConstructedGenericType: true } && type.ClrType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
			? (type.Arguments[0], type.Arguments[1])
			: null;

	/// <summary>
	/// The common type of <paramref name="elements"/>, or <see langword="null"/> and why there is none:
	/// no element with a type of its own (RQ0189), or types none of which takes the others (RQ0188, which
	/// lists them). <c>dynamic</c> takes everything, as C# has it. A spread counts as one of its items.
	/// </summary>
	static (TypeSymbol? Type, UntypedReason Why) CommonType(ImmutableArray<BoundExpression> elements)
	{
		var candidates = new List<TypeSymbol>();
		foreach (var element in elements)
		{
			var type = element is BoundSpread spread ? spread.Item : element.Type;
			if (element is BoundUnboundFunction and not BoundSpread || type.Kind == TypeKind.Null)
				continue;
			if (type.Kind == TypeKind.Dynamic)
				return elements.All(e => Converts(e, TypeSymbol.Object)) ? (TypeSymbol.Dynamic, UntypedReason.None) : (null, UntypedReason.NoCommonType);
			var at = candidates.FindIndex(c => c == type);
			if (at < 0)
				candidates.Add(type);
			else
				candidates[at] = TypeSymbol.Merge(candidates[at], type);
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
	BoundExpression MakeArray(SyntaxNode syntax, ImmutableArray<BoundExpression> elements, TypeSymbol element, TypeSymbol? type = null)
	{
		type ??= TypeSymbol.ArrayOf(element);
		if (!elements.Any(e => e is BoundSpread))
			return new BoundArrayCreation(syntax, type, [.. elements.Select(e => Convert(e, element, e.Syntax))])
			{
				CollectionElements = elements,
			};
		return Gather(syntax, elements, element, nameof(Runtime.LiteralBuilder<>.ToArray)) is { } array
			? new BoundConversion(syntax, array, type, ConversionKind.Identity, false) { CollectionElements = elements }
			: new BoundError(syntax);
	}

	/// <summary>
	/// The items of a literal with a spread, gathered by a <see cref="Runtime.LiteralBuilder{T}"/> in the order they are
	/// written, then what its method <paramref name="finish"/> gives. Assignments in a sequence, not a chain of calls, so a
	/// literal of many spreads nests no deeper than one of two. <see langword="null"/> when an element does not convert.
	/// </summary>
	BoundExpression? Gather(SyntaxNode syntax, ImmutableArray<BoundExpression> elements, TypeSymbol element, string finish)
	{
		var builder = TypeSymbol.From(typeof(Runtime.LiteralBuilder<>).MakeGenericType(element.ClrType));
		var temporary = Temporary(builder);
		var assignments = ImmutableArray.CreateBuilder<BoundAssignment>();
		assignments.Add(new(syntax, temporary, new BoundObjectCreation(syntax, builder.ClrType.GetConstructor(Type.EmptyTypes)!, [])));
		var plain = ImmutableArray.CreateBuilder<BoundExpression>();
		var ok = true;
		foreach (var e in elements)
		{
			if (e is not BoundSpread spread)
			{
				plain.Add(Convert(e, element, e.Syntax));
				continue;
			}

			Flush();
			if (!spread.ConvertsTo(element))
			{
				Report(DiagnosticCode.CannotConvert, spread.Syntax, spread.Item.Name, element.Name);
				ok = false;
				continue;
			}

			assignments.Add(new(spread.Syntax, temporary, Spread(spread)));
		}

		Flush();
		return ok ? new BoundSequence(syntax, assignments.ToImmutable(), Call(syntax, finish)) : null;

		void Flush()
		{
			if (plain.Count == 0)
				return;
			assignments.Add(new(syntax, temporary, Call(syntax, nameof(Runtime.LiteralBuilder<>.AddElements), new BoundArrayCreation(syntax, TypeSymbol.ArrayOf(element), plain.ToImmutable()))));
			plain.Clear();
		}

		BoundMethodCall Call(SyntaxNode at, string name, params ImmutableArray<BoundExpression> arguments) =>
			new(at, new BoundVariable(at, temporary), builder.ClrType.GetMethod(name)!, arguments);

		BoundExpression Spread(BoundSpread spread)
		{
			var (at, value) = (spread.Syntax, spread.Value);
			// The two common ones whole, when their items go in as they are. A type derived from List walks its own way.
			if (value.Type.Kind == TypeKind.Clr && spread.Item.ClrType == element.ClrType)
			{
				if (value.Type.ClrType.IsSZArray)
					return Call(at, nameof(Runtime.LiteralBuilder<>.AddArray), value);
				if (value.Type.ClrType == typeof(List<>).MakeGenericType(element.ClrType))
					return Call(at, nameof(Runtime.LiteralBuilder<>.AddList), value);
			}

			var walk = builder.ClrType.GetMethod(nameof(Runtime.LiteralBuilder<>.Walk))!.MakeGenericMethod(value.Type.ClrType);
			return new BoundMethodCall(at, new BoundVariable(at, temporary), walk,
				[value.Type.Kind == TypeKind.Dynamic ? Convert(value, TypeSymbol.Object, at) : value, Walker(spread, builder, element)]);
		}
	}

	/// <summary>
	/// The lambda that walks a spread: <c>do item over items</c>, each converted to <paramref name="element"/> and given to
	/// the builder. A lambda of its own, as an expression cannot hold a loop; it uses no variable but its parameters.
	/// </summary>
	BoundLambda Walker(BoundSpread spread, TypeSymbol builder, TypeSymbol element)
	{
		var at = spread.Syntax;
		var (lambda, binder, parameters) = Synthesized(at, typeof(Action<,>).MakeGenericType(builder.ClrType, spread.Value.Type.ClrType), builder, spread.Value.Type);
		var item = binder.Temporary(spread.Yielded);
		BoundExpression read = new BoundVariable(at, item);
		if (spread.Yielded != spread.Item)
			read = binder.ConvertExplicitly(read, spread.Item, at);
		var append = new BoundMethodCall(at, parameters[0], builder.ClrType.GetMethod(nameof(Runtime.LiteralBuilder<>.Append))!, [binder.ConvertItem(read, element, at)]);
		lambda.Body = new BoundBlock(at,
			[new BoundForEach(at, new LoopSymbol(null, null), item, parameters[1], new BoundBlock(at, [new BoundExpressionStatement(at, append)]), null, spread.Enumerator, null, null)]);
		return new BoundLambda(at, lambda);
	}

	/// <summary>A lambda the binder makes, of a delegate type that returns nothing, with its body still to come; its binder; and reads of its parameters.</summary>
	(LambdaSymbol Lambda, BodyBinder Binder, BoundVariable[] Parameters) Synthesized(SyntaxNode at, Type delegateType, params TypeSymbol[] types)
	{
		var lambda = new LambdaSymbol(at, owner)
		{
			DelegateType = TypeSymbol.From(delegateType),
			HasDeclaredReturnType = true,
			ReturnType = TypeSymbol.Void,
		};
		var binder = new BodyBinder(program, lambda, this);
		var parameters = ImmutableArray.CreateBuilder<ParameterSymbol>(types.Length);
		foreach (var type in types)
		{
			var parameter = new ParameterSymbol($"<p{parameters.Count}>", type, lambda, lambda.Variables.Count, null);
			lambda.Variables.Add(parameter);
			parameters.Add(parameter);
		}

		lambda.Parameters = parameters.MoveToImmutable();
		return (lambda, binder, [.. lambda.Parameters.Select(p => new BoundVariable(at, p))]);
	}

	/// <summary>
	/// Whether an item of a spread of type <paramref name="item"/> converts to the element type <paramref name="type"/>. One
	/// <c>KeyValuePair</c> goes to another by its parts, so a dictionary of ints spreads into one of longs.
	/// </summary>
	internal static bool ItemConverts(SyntaxNode syntax, TypeSymbol item, TypeSymbol type) =>
		PairOf(item) is var (key, value) && PairOf(type) is var (toKey, toValue)
			? ItemConverts(syntax, key, toKey) && ItemConverts(syntax, value, toValue)
			: Converts(new BoundDefault(syntax, item), type);

	/// <summary><paramref name="item"/>, a variable, converted as <see cref="ItemConverts"/> says.</summary>
	BoundExpression ConvertItem(BoundExpression item, TypeSymbol type, SyntaxNode at)
	{
		if (item.Type == type || PairOf(item.Type) is not var (key, value) || PairOf(type) is not var (toKey, toValue))
			return Convert(item, type, at);
		return MakePair(at, type, ConvertItem(Part("Key", key), toKey.Held, at), ConvertItem(Part("Value", value), toValue.Held, at));

		BoundExpression Part(string name, TypeSymbol part) =>
			Retyped(new BoundPropertyAccess(at, item, item.Type.ClrType.GetProperty(name)!, []), part);
	}

	/// <summary>A new <c>KeyValuePair</c>, the type <paramref name="pair"/>, of a key and a value already converted to its types.</summary>
	static BoundObjectCreation MakePair(SyntaxNode at, TypeSymbol pair, BoundExpression key, BoundExpression value) =>
		new(at, pair.ClrType.GetConstructor(pair.ClrType.GenericTypeArguments)!, [key, value], pair);

	/// <summary>Whether <paramref name="entry"/> converts to <paramref name="type"/>: a <c>KeyValuePair</c> its key and value convert to the parts of.</summary>
	internal static bool EntryConverts(BoundEntry entry, TypeSymbol type) =>
		PairOf(type) is var (key, value) && Converts(entry.Key, key.Held) && Converts(entry.Value, value.Held);

	/// <summary><paramref name="entry"/> as the <c>KeyValuePair</c> <paramref name="type"/>; RQ0102 for any other type.</summary>
	internal static BoundExpression ConvertEntry(BoundEntry entry, TypeSymbol type, SyntaxNode where)
	{
		var binder = entry.Binder;
		if (type.Kind == TypeKind.Error)
			return new BoundError(entry.Syntax);
		if (PairOf(type) is var (key, value))
			return MakePair(entry.Syntax, type, binder.Convert(entry.Key, key.Held, entry.Key.Syntax), binder.Convert(entry.Value, value.Held, entry.Value.Syntax));
		binder.Report(DiagnosticCode.CannotConvert, where, entry.Type.Name, type.Name);
		return new BoundError(entry.Syntax);
	}

	/// <summary>
	/// An array literal converted to a collection type element by element (language design §4), as C#
	/// converts a collection expression: <c>[1, 2]</c> to <c>array of long</c> is made of longs, where
	/// the array of ints it is on its own would not convert, and to <c>List of int</c> is a list.
	/// <see langword="null"/> for any other type, which the ordinary conversion of its own array type
	/// handles (to <c>object</c>, to the non-generic <c>IEnumerable</c>).
	/// </summary>
	BoundExpression? ConvertCollection(BoundExpression expression, TypeSymbol type) =>
		expression is not BoundUnboundCollection && CollectionElements(expression) is { IsDefault: false } elements && CollectionTargetOf(type) is { } target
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
	/// <item>a type with .NET's collection builder (<c>ImmutableArray of T</c>): its builder's method, by the overload that takes an array, else the one that takes a span; for the nullable type of such a struct, the same, made nullable;</item>
	/// <item><c>IDictionary of (K, V)</c>, <c>IReadOnlyDictionary of (K, V)</c>: a <c>Dictionary of (K, V)</c>;</item>
	/// <item>a class that is an <c>IDictionary of (K, V)</c>, with a public constructor that takes nothing (<c>Dictionary</c>, <c>SortedDictionary</c>): made, then each entry set;</item>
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
				if (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>))
					return DictionaryTarget(typeof(Dictionary<,>).MakeGenericType(clr.GenericTypeArguments));
				return Builder(clr);
			}

			return Builder(clr) ?? DictionaryTarget(clr) ?? AddTarget(clr);
		});

		if (found is null || !type.HasDetails)
			return found;

		// The names on the element type, which a lambda in the literal sees; made once per .NET type, the target has none.
		var written = type.WithoutNullable.Arguments;
		if (written is [var single] && single.ClrType == found.Element.ClrType)
			return found with { Element = single.Held };
		return written.Length == 2 && PairOf(found.Element) is var (k, v) && k.ClrType == written[0].ClrType && v.ClrType == written[1].ClrType
			? found with { Element = TypeSymbol.Constructed(found.Element.ClrType, written) }
			: found;

		// The builder's method C# calls takes a span, which no Reqq value can hold: its overload that takes an array where there
		// is one, else that method, given the span of an array (CollectionLiterals.Build).
		static CollectionTarget? Builder(Type clr)
		{
			if ((clr.IsConstructedGenericType ? clr.GetGenericTypeDefinition() : clr).GetCustomAttribute<CollectionBuilderAttribute>() is not { } builder)
				return null;
			CollectionTarget? bySpan = null;
			foreach (var candidate in builder.BuilderType.GetMethods(BindingFlags.Public | BindingFlags.Static))
			{
				if (candidate.Name != builder.MethodName || candidate.GetGenericArguments().Length != clr.GenericTypeArguments.Length)
					continue;
				var method = candidate.IsGenericMethodDefinition ? candidate.MakeGenericMethod(clr.GenericTypeArguments) : candidate;
				if (method.GetParameters() is not [{ ParameterType: var taken }] || !clr.IsAssignableFrom(method.ReturnType) || clr.IsValueType && method.ReturnType != clr)
					continue;
				if (taken.IsSZArray)
					return new(CollectionKind.Builder, TypeSymbol.From(taken.GetElementType()!), Method: method);
				if (taken.IsConstructedGenericType && taken.GetGenericTypeDefinition() == typeof(ReadOnlySpan<>))
					bySpan = new(CollectionKind.SpanBuilder, TypeSymbol.From(taken.GenericTypeArguments[0]), Method: method);
			}

			return bySpan;
		}

		// A class whose indexer sets an entry, by the interface every such class has: 'Dictionary', 'SortedList', 'ConcurrentDictionary'.
		static CollectionTarget? DictionaryTarget(Type clr)
		{
			if (clr.IsValueType || clr.IsAbstract || clr.ContainsGenericParameters || clr.GetConstructor(Type.EmptyTypes) is not { } constructor)
				return null;
			Type? pair = null;
			foreach (var face in clr.GetInterfaces())
			{
				if (!face.IsConstructedGenericType || face.GetGenericTypeDefinition() != typeof(IDictionary<,>))
					continue;
				if (pair is not null)
					return null;
				pair = typeof(KeyValuePair<,>).MakeGenericType(face.GenericTypeArguments);
			}

			return pair is null ? null : new(CollectionKind.Dictionary, TypeSymbol.From(pair), constructor);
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
				if (MakeArray(syntax, elements, target.Element) is not { Type.Kind: not TypeKind.Error } array)
					return new BoundError(syntax);
				var call = new BoundMethodCall(syntax, null, target.Method!, [array]);
				return call.Type == type ? Retyped(call, type) : Convert(call, type, syntax);
			}
			case CollectionKind.SpanBuilder:
			{
				if (MakeArray(syntax, elements, target.Element) is not { Type.Kind: not TypeKind.Error } array)
					return new BoundError(syntax);
				Type[] arguments = [target.Element.ClrType, target.Method!.ReturnType];
				var builder = new BoundDelegateCreation(syntax, null, target.Method, TypeSymbol.From(typeof(Runtime.SpanBuilder<,>).MakeGenericType(arguments)));
				var call = new BoundMethodCall(syntax, null, LiteralHelper(nameof(Runtime.CollectionLiterals.Build), arguments), [array, builder]);
				return call.Type == type ? Retyped(call, type) : Convert(call, type, syntax);
			}
			case CollectionKind.Dictionary:
			{
				if (MakeArray(syntax, elements, target.Element) is not { Type.Kind: not TypeKind.Error } entries)
					return new BoundError(syntax);
				var clr = target.Constructor!.DeclaringType!;
				var arguments = target.Element.ClrType.GenericTypeArguments;
				// An empty one, and any that is not .NET's own Dictionary, is made by its constructor, which grants nothing new.
				var call = clr.IsConstructedGenericType && clr.GetGenericTypeDefinition() == typeof(Dictionary<,>)
					? new BoundMethodCall(syntax, null, LiteralHelper(nameof(Runtime.CollectionLiterals.Dictionary), arguments), [entries])
					: new BoundMethodCall(syntax, null, LiteralHelper(nameof(Runtime.CollectionLiterals.Fill), [.. arguments, clr]), [new BoundObjectCreation(syntax, target.Constructor, []), entries]);
				return call.Type == type ? Retyped(call, type) : new BoundConversion(syntax, call, type, ConversionKind.ImplicitReference, false);
			}
			default:
			{
				var add = target.Method!;
				var collection = target.Kind == CollectionKind.Add ? type : TypeSymbol.From(target.Constructor!.DeclaringType!);
				if ((elements.Any(e => e is BoundSpread) ? AddSpread(collection, add) : new BoundCollectionCreation(syntax, collection, target.Constructor!, add, Converted(target.Element))) is not { } made)
					return new BoundError(syntax);
				return target.Kind == CollectionKind.MutableInterface ? new BoundConversion(syntax, made, type, ConversionKind.ImplicitReference, false) : made;
			}
		}

		ImmutableArray<BoundExpression> Converted(TypeSymbol element) => [.. elements.Select(e => Convert(e, element, e.Syntax))];

		// With a spread the elements are gathered first, then given to Add, by a lambda that calls it. A List is what gathered them.
		BoundExpression? AddSpread(TypeSymbol collection, MethodInfo add)
		{
			if (collection.ClrType == typeof(List<>).MakeGenericType(target.Element.ClrType))
				return Gather(syntax, elements, target.Element, nameof(Runtime.LiteralBuilder<>.ToList)) is { } list ? Retyped(list, collection) : null;
			if (Gather(syntax, elements, target.Element, nameof(Runtime.LiteralBuilder<>.ToArray)) is not { } items)
				return null;
			Type[] arguments = [target.Element.ClrType, collection.ClrType];
			var (lambda, _, parameters) = Synthesized(syntax, typeof(Action<,>).MakeGenericType(collection.ClrType, target.Element.ClrType), TypeSymbol.From(collection.ClrType), target.Element);
			lambda.Body = new BoundBlock(syntax, [new BoundExpressionStatement(syntax, new BoundMethodCall(syntax, parameters[0], add, [parameters[1]]))]);
			return Retyped(new BoundMethodCall(syntax, null, LiteralHelper(nameof(Runtime.CollectionLiterals.AddAll), arguments),
				[new BoundObjectCreation(syntax, target.Constructor!, []), items, new BoundLambda(syntax, lambda)]), collection);
		}
	}

	static MethodInfo LiteralHelper(string name, Type[] typeArguments) => typeof(Runtime.CollectionLiterals).GetMethod(name)!.MakeGenericMethod(typeArguments);

	/// <summary>The elements of an array literal, typed or not; default for any other expression.</summary>
	internal static ImmutableArray<BoundExpression> CollectionElements(BoundExpression expression) => expression switch
	{
		BoundArrayCreation { CollectionElements: { IsDefault: false } elements } => elements,
		// One with a spread, and a dictionary literal: the calls that make it.
		BoundConversion { CollectionElements: { IsDefault: false } elements } => elements,
		BoundUnboundCollection collection => collection.Elements,
		_ => default,
	};

	/// <summary>
	/// The element type of a type an array literal can go to (<see cref="CollectionTargetOf"/>);
	/// <see langword="null"/> for any other type.
	/// </summary>
	internal static TypeSymbol? CollectionElementType(TypeSymbol type) => CollectionTargetOf(type)?.Element;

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
			var compared = BetterElement(element);
			better |= compared > 0;
			worse |= compared < 0;
		}

		return better == worse ? 0 : better ? 1 : -1;

		// A spread by its items; an entry by its key and its value, neither worse.
		int BetterElement(BoundExpression element)
		{
			if (element is BoundSpread spread)
				return BetterConversion(new BoundDefault(spread.Syntax, spread.Item), e1, e2);
			if (element is not BoundEntry entry)
				return BetterConversion(element, e1, e2);
			if (PairOf(e1) is not var (k1, v1) || PairOf(e2) is not var (k2, v2))
				return 0;
			var (byKey, byValue) = (BetterConversion(entry.Key, k1, k2), BetterConversion(entry.Value, v1, v2));
			return byKey == 0 ? byValue : byValue == 0 || byValue == byKey ? byKey : 0;
		}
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
		if (ReportNames(collection))
			return new BoundError(collection.Syntax);
		collection.Binder.Report(DiagnosticCode.CannotConvert, where, collection.Type.Name, type.Name);
		return new BoundError(collection.Syntax);
	}

	/// <summary>Reports the names in <paramref name="collection"/> that are nothing in the script, where no enum is expected of them.</summary>
	static bool ReportNames(BoundUnboundCollection collection)
	{
		var names = new List<BoundUnboundEnum>();
		CollectNames(collection, names);
		foreach (var name in names)
			name.Natural();
		return names.Count > 0;
	}

	/// <summary>The types of <paramref name="values"/>, each once: 'int and string', 'int, long and string', not '(int, string)', which reads as a tuple type.</summary>
	static string TypeNames(ImmutableArray<BoundExpression> values)
	{
		var types = new List<string>();
		foreach (var element in values)
		{
			var type = element is BoundSpread spread ? spread.Item : element.Type;
			if (element is BoundEntry or not BoundSpread and BoundUnboundFunction || type.Kind == TypeKind.Error || types.Contains(type.Name))
				continue;
			types.Add(type.Name);
		}

		return types.Count < 2 ? string.Join("", types) : string.Join(", ", types[..^1]) + " and " + types[^1];
	}
	/// <summary>An array literal that has no type of its own, where one is needed: why it has none.</summary>
	internal static BoundExpression CollectionNatural(BoundUnboundCollection collection)
	{
		var binder = collection.Binder;
		if (ReportNames(collection))
			return new BoundError(collection.Syntax);
		switch (collection.Why)
		{
			case UntypedReason.DynamicEntry:
				binder.Report(DiagnosticCode.NotAnEntry, collection.Syntax, "a dynamic value does not say what its keys and values are, so declare the dictionary's type");
				break;
			case UntypedReason.NoCommonType:
				binder.Report(DiagnosticCode.NoCommonElementType, collection.Syntax, TypeNames(collection.Untyped), collection.Part);
				break;
			default:
				binder.Report(DiagnosticCode.UntypedCollection, collection.Syntax, collection.Part);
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

	/// <summary>The type's collection builder method, which takes only a span, given one of an array.</summary>
	SpanBuilder,

	/// <summary>The type made by its constructor, then given each entry by its indexer.</summary>
	Dictionary,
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

	/// <summary>A dictionary literal takes in entries of a <c>dynamic</c> value, whose types only a declared one says (RQ0206).</summary>
	DynamicEntry,
}

/// <summary>
/// An array literal with no type of its own, <c>[]</c> or <c>[1, "a"]</c>, before a declared type
/// gives it one (language design §4): an argument, or a value on its way to a conversion. Overload
/// resolution asks it what it converts to, as it asks an unbound lambda. Never in a bound program.
/// </summary>
sealed class BoundUnboundCollection(SyntaxNode syntax, BodyBinder binder, ImmutableArray<BoundExpression> elements, UntypedReason why,
	string? part = null, ImmutableArray<BoundExpression> untyped = default)
	: BoundUnboundFunction(syntax, TypeSymbol.UntypedCollection)
{
	/// <summary>The binder of the body the literal is written in.</summary>
	public BodyBinder Binder { get; } = binder;

	/// <summary>The elements, as bound.</summary>
	public ImmutableArray<BoundExpression> Elements { get; } = elements;

	/// <summary>Why it has no type of its own.</summary>
	public UntypedReason Why { get; } = why;

	/// <summary>For a dictionary literal, what has none: its <c>keys</c>, its <c>values</c> or its <c>entries</c>; <see langword="null"/> for an array literal.</summary>
	public string? Part { get; } = part;

	/// <summary>What has no common type: the elements, or a dictionary literal's keys or values.</summary>
	public ImmutableArray<BoundExpression> Untyped { get; } = untyped.IsDefault ? elements : untyped;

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

/// <summary>
/// <c>..xs</c>, an element of an array literal that stands for the items of <c>xs</c> (language design §4). Asked, as an
/// unbound lambda is, whether it converts to an element type: whether its items do. Only ever an element the binder keeps
/// of a literal, never in a bound program.
/// </summary>
sealed class BoundSpread(SyntaxNode syntax, BoundExpression value, TypeSymbol item, TypeSymbol yielded, EnumeratorInfo? enumerator)
	: BoundUnboundFunction(syntax, TypeSymbol.UntypedCollection)
{
	/// <summary>The collection.</summary>
	public BoundExpression Value { get; } = value;

	/// <summary>The type of its items.</summary>
	public TypeSymbol Item { get; } = item;

	/// <summary>The type the walk gives them as, which converts to <see cref="Item"/> explicitly.</summary>
	public TypeSymbol Yielded { get; } = yielded;

	/// <summary>How it is walked, as for a <see cref="BoundForEach"/>.</summary>
	public EnumeratorInfo? Enumerator { get; } = enumerator;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type) => BodyBinder.ItemConverts(Syntax, Item, type);

	/// <inheritdoc/>
	public override TypeSymbol? InferredReturnType(TypeSymbol delegateType) => null;

	/// <inheritdoc/>
	public override TypeSymbol[]? ExplicitParameterTypes => null;

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => throw new InvalidOperationException("A spread is many values: the literal it is in converts them.");

	/// <inheritdoc/>
	public override BoundExpression Natural() => throw new InvalidOperationException("A spread is many values: the literal it is in converts them.");
}

/// <summary>
/// <c>key: value</c>, an element of a dictionary literal (language design §4), which becomes the <c>KeyValuePair</c> its
/// literal's type takes. Only ever an element the binder keeps of a literal, never in a bound program.
/// </summary>
sealed class BoundEntry(SyntaxNode syntax, BodyBinder binder, BoundExpression key, BoundExpression value)
	: BoundUnboundFunction(syntax, TypeSymbol.UntypedEntry)
{
	/// <summary>The binder of the body the literal is written in.</summary>
	public BodyBinder Binder { get; } = binder;

	/// <summary>The key, as bound.</summary>
	public BoundExpression Key { get; } = key;

	/// <summary>The value, as bound.</summary>
	public BoundExpression Value { get; } = value;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type) => BodyBinder.EntryConverts(this, type);

	/// <inheritdoc/>
	public override TypeSymbol? InferredReturnType(TypeSymbol delegateType) => null;

	/// <inheritdoc/>
	public override TypeSymbol[]? ExplicitParameterTypes => null;

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => BodyBinder.ConvertEntry(this, type, where);

	/// <inheritdoc/>
	public override BoundExpression Natural() => throw new InvalidOperationException("An entry has no type but the one its literal gives it.");
}
