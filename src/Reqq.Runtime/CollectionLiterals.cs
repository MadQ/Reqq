namespace Reqq.Runtime;

/// <summary>
/// The items of an array literal with a spread, <c>[..xs, 4]</c> (language design §4, <i>Array literals</i>), gathered in the
/// order they are written: the binder lowers such a literal to calls of these methods, so neither tier has anything of its
/// own for it. A literal without a spread knows its length and never uses one.
/// </summary>
/// <typeparam name="T">The literal's element type.</typeparam>
public sealed class LiteralBuilder<T>
{
	readonly List<T> items = [];

	/// <summary>Adds elements written one by one, between two spreads.</summary>
	/// <param name="elements">The elements.</param>
	/// <returns>This builder.</returns>
	public LiteralBuilder<T> AddElements(T[] elements)
	{
		items.AddRange(elements);
		return this;
	}

	/// <summary>Adds what an array holds, whose elements need no conversion; nothing for null, as <c>do over</c> it runs no passes (§5).</summary>
	/// <param name="array">The array.</param>
	/// <returns>This builder.</returns>
	public LiteralBuilder<T> AddArray(T[]? array)
	{
		if (array is not null)
			items.AddRange(array);
		return this;
	}

	/// <summary>Adds what a list holds, as <see cref="AddArray"/> does an array's.</summary>
	/// <param name="list">The list.</param>
	/// <returns>This builder.</returns>
	public LiteralBuilder<T> AddList(List<T>? list)
	{
		if (list is not null)
			items.AddRange(list);
		return this;
	}

	/// <summary>
	/// Adds what any other collection gives, by <paramref name="walk"/>: a lambda the binder makes, whose body is the
	/// <c>do over</c> that walks it, converting each item, so a spread takes what a loop takes and a run can be stopped in it.
	/// </summary>
	/// <typeparam name="TItems">The collection's type.</typeparam>
	/// <param name="collection">The collection.</param>
	/// <param name="walk">Gives each item to <see cref="Append"/>.</param>
	/// <returns>This builder.</returns>
	public LiteralBuilder<T> Walk<TItems>(TItems collection, Action<LiteralBuilder<T>, TItems> walk)
	{
		walk(this, collection);
		return this;
	}

	/// <summary>Adds one item.</summary>
	/// <param name="item">The item.</param>
	public void Append(T item) => items.Add(item);

	/// <summary>The items as an array.</summary>
	/// <returns>A new array.</returns>
	public T[] ToArray() => [.. items];

	/// <summary>The items as a list: the builder's own, which is not used again.</summary>
	/// <returns>The list.</returns>
	public List<T> ToList() => items;
}

/// <summary>A collection builder's method, <c>[CollectionBuilder]</c>'s, which takes a span: a delegate can, where no Reqq value can hold one.</summary>
/// <typeparam name="T">The element type.</typeparam>
/// <typeparam name="TCollection">The collection's type.</typeparam>
/// <param name="items">The elements.</param>
/// <returns>The collection.</returns>
public delegate TCollection SpanBuilder<T, out TCollection>(ReadOnlySpan<T> items);

/// <summary>What the binder calls to make a collection of the elements of an array or dictionary literal (language design §4).</summary>
public static class CollectionLiterals
{
	/// <summary>The collection a builder's method makes of a span of <paramref name="items"/>.</summary>
	/// <typeparam name="T">The element type.</typeparam>
	/// <typeparam name="TCollection">The collection's type.</typeparam>
	/// <param name="items">The elements.</param>
	/// <param name="builder">The builder's method.</param>
	/// <returns>The collection.</returns>
	public static TCollection Build<T, TCollection>(T[] items, SpanBuilder<T, TCollection> builder) => builder(items);

	/// <summary>The collection <paramref name="made"/>, given each of <paramref name="items"/> by <paramref name="add"/>, a call of its own <c>Add</c>.</summary>
	/// <typeparam name="T">The type its <c>Add</c> takes.</typeparam>
	/// <typeparam name="TCollection">The collection's type.</typeparam>
	/// <param name="made">The new collection.</param>
	/// <param name="items">The elements.</param>
	/// <param name="add">Adds one.</param>
	/// <returns><paramref name="made"/>.</returns>
	public static TCollection AddAll<T, TCollection>(TCollection made, T[] items, Action<TCollection, T> add)
	{
		foreach (var item in items)
			add(made, item);
		return made;
	}

	/// <summary>A dictionary of <paramref name="entries"/>, where the last entry of a key wins, as <c>d[key] = value</c> in turn does.</summary>
	/// <typeparam name="TKey">The type of the keys.</typeparam>
	/// <typeparam name="TValue">The type of the values.</typeparam>
	/// <param name="entries">The entries.</param>
	/// <returns>A new dictionary.</returns>
	public static Dictionary<TKey, TValue> Dictionary<TKey, TValue>(KeyValuePair<TKey, TValue>[] entries) where TKey : notnull =>
		Fill<TKey, TValue, Dictionary<TKey, TValue>>(new(entries.Length), entries);

	/// <summary><paramref name="made"/> with <paramref name="entries"/> set in turn, as <see cref="Dictionary"/> has them.</summary>
	/// <typeparam name="TKey">The type of the keys.</typeparam>
	/// <typeparam name="TValue">The type of the values.</typeparam>
	/// <typeparam name="TDictionary">The dictionary's type.</typeparam>
	/// <param name="made">The new dictionary.</param>
	/// <param name="entries">The entries.</param>
	/// <returns><paramref name="made"/>.</returns>
	public static TDictionary Fill<TKey, TValue, TDictionary>(TDictionary made, KeyValuePair<TKey, TValue>[] entries) where TDictionary : IDictionary<TKey, TValue>
	{
		foreach (var (key, value) in entries)
			made[key] = value;
		return made;
	}
}
