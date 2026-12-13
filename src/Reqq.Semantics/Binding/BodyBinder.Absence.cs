using System.Collections;
using System.Reflection;
using Reqq.Semantics.Symbols;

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
	/// <paramref name="text"/> read as text: <c>text otherwise ""</c>, so that a null string reads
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
}
