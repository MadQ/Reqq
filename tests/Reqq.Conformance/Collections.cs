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
