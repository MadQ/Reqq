using System.Collections;

namespace Reqq.Conformance;

/// <summary>
/// A collection that records what is done to it, for <c>array-literal-collections.reqq</c>. An array
/// literal made for a class with an <c>Add</c> method evaluates each element and adds it before it
/// evaluates the next, as C# does for a collection expression (language design §4); both tiers must
/// do it in that order. <see cref="Note"/> records an element's evaluation and <see cref="Add"/> its
/// addition, both in <see cref="Log"/>, so the case can print the order they happened in. The log is
/// static, so the case clears it first: both tiers run the case in one process.
/// </summary>
public sealed class Tally : IEnumerable<int>
{
	readonly List<int> items = [];

	/// <summary>What was evaluated and added, in order: <c>eval 1; add 1; …</c>.</summary>
	public static string Log = "";

	/// <summary>Adds <paramref name="item"/>, recording it.</summary>
	public void Add(int item)
	{
		Log += $"add {item}; ";
		items.Add(item);
	}

	/// <summary><paramref name="value"/> as it is, recording that it was evaluated.</summary>
	public static int Note(int value)
	{
		Log += $"eval {value}; ";
		return value;
	}

	/// <inheritdoc/>
	public IEnumerator<int> GetEnumerator() => items.GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// A collection that is walked over as ints but whose <c>Add</c> takes <c>object</c>, for
/// <c>array-literal-collections.reqq</c>. An array literal for it converts each element to
/// <c>Add</c>'s parameter type, not to the type walking gives, so an int is boxed on its way in;
/// passed as a bare int, the IL tier's call would not verify. <see cref="Kinds"/> names what each
/// added value arrived as, so the case shows they came in as ints.
/// </summary>
public sealed class Bag : IEnumerable<int>
{
	readonly List<int> items = [];

	/// <summary>The type names of the values added, in order, joined by blanks.</summary>
	public string Kinds { get; private set; } = "";

	/// <summary>Adds <paramref name="item"/>, an int as an object, recording its type name.</summary>
	public void Add(object item)
	{
		Kinds = (Kinds + " " + item.GetType().Name).TrimStart();
		items.Add((int)item);
	}

	/// <inheritdoc/>
	public IEnumerator<int> GetEnumerator() => items.GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// A collection walked over as ints with two <c>Add</c> methods that take an int equally well, for
/// <c>array-literal-collection-diagnostics.reqq</c>. Neither <see cref="IComparable"/> nor
/// <see cref="IFormattable"/> is more specific than the other, so no <c>Add</c> can be picked for
/// an element: C# rejects a collection expression for this type, and Reqq must report RQ0102 rather
/// than fail while it looks for the method (reflection's lookup throws on such a tie).
/// </summary>
public sealed class TwoAdds : IEnumerable<int>
{
	/// <summary>One of the two equally good ways in; never called.</summary>
	public void Add(IComparable item) { }

	/// <summary>The other; never called.</summary>
	public void Add(IFormattable item) { }

	/// <summary>Nothing: the type exists only to be refused.</summary>
	public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// Overloads that take collections, for the overload cases of <c>array-literal-collections.reqq</c>
/// and <c>array-literal-collection-diagnostics.reqq</c>. Each returns the name of the overload it is,
/// so a case prints which one an array literal went to (language design §4, as C# ranks a collection
/// expression's targets):
/// <list type="bullet">
/// <item><see cref="Of(List{int})"/> over <see cref="Of(IEnumerable{int})"/>: same element type, and a
/// <c>List of int</c> converts to an <c>IEnumerable of int</c>, not the other way;</item>
/// <item>both over <see cref="Of(object[])"/>: an int goes to <c>int</c> better than to <c>object</c>;</item>
/// <item><see cref="Either(int[])"/> and <see cref="Either(List{int})"/>: same element type, and neither
/// type converts to the other, so a literal is ambiguous between them, with a type of its own
/// (<c>[1]</c>) as much as without (<c>[]</c>).</item>
/// </list>
/// </summary>
public static class Pick
{
	/// <summary>Named "List".</summary>
	public static string Of(List<int> items) => "List";

	/// <summary>Named "IEnumerable".</summary>
	public static string Of(IEnumerable<int> items) => "IEnumerable";

	/// <summary>Named "objects".</summary>
	public static string Of(object[] items) => "objects";

	/// <summary>Named "array"; ambiguous with <see cref="Either(List{int})"/> for any literal.</summary>
	public static string Either(int[] items) => "array";

	/// <summary>Named "List"; ambiguous with <see cref="Either(int[])"/> for any literal.</summary>
	public static string Either(List<int> items) => "List";
}
