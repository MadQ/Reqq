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
