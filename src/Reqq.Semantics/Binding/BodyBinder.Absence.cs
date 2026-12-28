using System.Collections;
using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Absence reads as empty (language design §5). A null string or sequence is never replaced: the
// binder rewrites the places that read it as text or as a sequence, so both tiers run one tree
// and cannot disagree. What a read of text is: a method of a string, and a comparison of two.
// What a read of a sequence is: its Count or Length, an indexer, an array element (concatenation,
// interpolation and 'do over' already read null as empty in the tiers), and the receiver of an
// extension method whose 'this' is a sequence (EmptyElementOf, in BodyBinder.Members.cs). Everything
// else that meets a null, a write or a member of any other object, stays RQ1004.
sealed partial class BodyBinder
{
	/// <summary>
	/// <paramref name="text"/> read as text: <c>text default ""</c>, so that a null string reads
	/// as <c>""</c>. What is never null is left as it is: a non-null literal, a concatenation and an
	/// interpolated string.
	/// </summary>
	static BoundExpression ReadAsText(BoundExpression text) =>
		text is BoundLiteral { Value: not null } or BoundConcatenation or BoundInterpolatedString
			? text
			: new BoundCoalesce(text.Syntax, text, new BoundLiteral(text.Syntax, "", TypeSymbol.String), TypeSymbol.String);

	/// <summary>
	/// Whether a null value of <paramref name="type"/> reads as an empty sequence: an array, a
	/// string, anything enumerable, async included (§5's list). A value type is never null, so it
	/// never needs to.
	/// </summary>
	static bool ReadsAsSequence(TypeSymbol type)
	{
		if (type.Kind != TypeKind.Clr || type.ClrType.IsValueType)
			return false;
		var clr = type.ClrType;
		return clr.IsArray || typeof(IEnumerable).IsAssignableFrom(clr) || IsAsyncEnumerable(clr) || clr.GetInterfaces().Any(IsAsyncEnumerable);

		static bool IsAsyncEnumerable(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>);
	}

	/// <summary>
	/// Whether <paramref name="property"/>, of a sequence, counts its elements: <c>Count</c> or
	/// <c>Length</c>, whose default, 0, is what an empty sequence answers. No other member's default
	/// is its empty answer (<c>IsEmpty</c> would read <c>false</c>), so the others stay RQ1004.
	/// </summary>
	static bool CountsElements(PropertyInfo property) =>
		property.Name is "Count" or "Length"
		&& property.GetIndexParameters().Length == 0
		&& (property.PropertyType == typeof(int) || property.PropertyType == typeof(long));

	/// <summary>
	/// What a declaration with no value starts as (language design §4, <i>Initialization</i>): a
	/// sequence, a string among them, starts empty, unless its type syntax says it may be null (<c>string?</c>, <c>List? of int</c>, which
	/// the bound type no longer shows) or it has no empty value to make (<c>IGrouping</c>, a LINQ
	/// result); anything else starts at <see cref="DefaultValue"/>, null for those two.
	/// </summary>
	BoundExpression StartingValue(SyntaxNode clause, SyntaxNode? typeNode, TypeSymbol type)
	{
		if (typeNode is { Kind: NodeKind.DefaultValue } dictionary)
			return type.Kind == TypeKind.Error ? BindError(dictionary.Children[^1]) : NewDefaultDictionary(dictionary, type);
		if (typeNode is { } said && ReadsAsSequence(type) && SaysNullable(said))
			return type == TypeSymbol.String ? new BoundLiteral(clause, null, type) : DefaultValue(clause, type);
		if (typeNode is not { } node || type == TypeSymbol.String || !ReadsAsSequence(type))
			return DefaultValue(clause, type);
		// No empty value: null, which every read of a sequence takes as empty anyway (§5).
		return EmptyOf(clause, type.ClrType) is { } empty ? Convert(empty, type, node) : DefaultValue(clause, type);

		// 'string?', 'List?' and 'List? of int' say so; 'List of int?' is about the elements.
		static bool SaysNullable(SyntaxNode node) =>
			node.Kind == NodeKind.Nullable || node.Kind == NodeKind.Generic && node.Children[0].Kind == NodeKind.Nullable;
	}

	/// <summary>
	/// An empty <paramref name="type"/>, the first way of §4's that works: a public parameterless
	/// constructor (of the obvious class, for a collection interface), an empty array, or the type's
	/// own public static <c>Empty</c>. <see langword="null"/> when none does.
	/// </summary>
	static BoundExpression? EmptyOf(SyntaxNode syntax, Type type)
	{
		if (type.IsArray)
		{
			if (type.IsSZArray)
				return new BoundArrayCreation(syntax, TypeSymbol.From(type), []);
			// A multi-dimensional one of no elements: a length of 0 for each dimension.
			var rank = type.GetArrayRank();
			return type.GetConstructor([.. Enumerable.Repeat(typeof(int), rank)]) is { } lengths
				? new BoundObjectCreation(syntax, lengths, [.. Enumerable.Repeat(new BoundLiteral(syntax, 0, TypeSymbol.Int), rank)])
				: null;
		}


		var made = type.IsInterface ? ObviousClass(type) : type;
		if (made is { IsAbstract: false } && made.GetConstructor(Type.EmptyTypes) is { } constructor)
			return new BoundObjectCreation(syntax, constructor, []);

		// Its own Empty only: a static inherited from a base is not the type's (and the sandbox
		// reaches only the statics of granted types, .NET interop §2).
		const BindingFlags own = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
		if (type.GetField("Empty", own) is { } field && field.FieldType == type)
			return new BoundFieldAccess(syntax, null, field);
		if (type.GetProperty("Empty", own) is { GetMethod.IsPublic: true } property && property.PropertyType == type && property.GetIndexParameters().Length == 0)
			return new BoundPropertyAccess(syntax, null, property, []);
		return null;
	}

	/// <summary>
	/// <c>Dictionary of (K, V) default v</c> (language design §4, <i>Stems</i>): a new
	/// <see cref="Runtime.DefaultDictionary{TKey, TValue}"/>, whose missing keys read as <c>v</c>. Its
	/// static type is that type, so the binder calls its indexer, which gives the default; as a
	/// <c>Dictionary</c> it has C#'s.
	/// </summary>
	BoundExpression BindDefaultDictionary(SyntaxNode node) =>
		DefaultDictionaryType(node) is { } type ? NewDefaultDictionary(node, type) : BindError(node.Children[^1]);

	/// <summary>The value is bound for its own diagnostics, as the error already reported leaves nothing to put it in.</summary>
	BoundExpression BindError(SyntaxNode value)
	{
		BindValue(value);
		return new BoundError(value);
	}

	/// <summary>A new <paramref name="type"/>, a default dictionary, whose default is <paramref name="node"/>'s value converted to its value type.</summary>
	BoundExpression NewDefaultDictionary(SyntaxNode node, TypeSymbol type)
	{
		var valueType = type.Arguments[1];
		var valueNode = node.Children[^1];
		var value = Convert(BindValue(valueNode), valueType.Held, valueNode);
		return new BoundObjectCreation(node, type.ClrType.GetConstructor([valueType.ClrType])!, [value], type);
	}

	/// <summary>
	/// The default dictionary of what <paramref name="node"/>'s <c>default</c> follows, which must be
	/// a <c>Dictionary of (K, V)</c> type, without <c>?</c>; otherwise RQ0182 and <see langword="null"/>. After a value,
	/// a variable that holds a dictionary too, <c>default</c> is the operator, and never comes here.
	/// </summary>
	TypeSymbol? DefaultDictionaryType(SyntaxNode node)
	{
		var dictionary = node.Children[0];
		var type = dictionary.Kind == NodeKind.Generic ? BindType(dictionary) : null;
		if (type is { Kind: TypeKind.Error })
			return null;
		// 'Dictionary? of (K, V)' would say the variable may be null, where 'default' always makes a dictionary.
		var nullable = dictionary.Kind == NodeKind.Generic && dictionary.Children[0].Kind == NodeKind.Nullable;
		if (nullable || type is not { Kind: TypeKind.Clr, ClrType: { IsGenericType: true } clr } || clr.GetGenericTypeDefinition() != typeof(Dictionary<,>))
		{
			Report(DiagnosticCode.DefaultNotDictionary, dictionary);
			return null;
		}

		return TypeSymbol.Constructed(typeof(Runtime.DefaultDictionary<,>).MakeGenericType(clr.GetGenericArguments()), type.Arguments);
	}

	/// <summary>
	/// The class a declared collection interface starts as (§4): a <c>List</c> for the list-like
	/// ones, a <c>Dictionary</c> for the dictionaries, a <c>HashSet</c> for the sets, all in the
	/// safe core. <see langword="null"/> for any other interface.
	/// </summary>
	static Type? ObviousClass(Type face)
	{
		if (!face.IsGenericType)
			return face == typeof(IEnumerable) || face == typeof(ICollection) || face == typeof(IList) ? typeof(List<object>)
				: face == typeof(IDictionary) ? typeof(Dictionary<object, object>)
				: null;

		var definition = face.GetGenericTypeDefinition();
		var arguments = face.GetGenericArguments();
		Type? made =
			definition == typeof(IEnumerable<>) || definition == typeof(ICollection<>) || definition == typeof(IList<>)
			|| definition == typeof(IReadOnlyCollection<>) || definition == typeof(IReadOnlyList<>) ? typeof(List<>)
			: definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>) ? typeof(Dictionary<,>)
			: definition == typeof(ISet<>) || definition == typeof(IReadOnlySet<>) ? typeof(HashSet<>)
			: null;
		return made?.MakeGenericType(arguments);
	}
}
