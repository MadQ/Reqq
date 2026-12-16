namespace Reqq.Runtime;

/// <summary>
/// A dictionary whose indexer reads a missing key as <see cref="Default"/>: what a script's
/// <c>Dictionary of (K, V) default v</c> makes, Reqq's stem with its default value (language design
/// §4, <i>Stems are replaced by indexed collections</i>).
/// </summary>
/// <remarks>
/// <para>
/// Reading a missing key returns the default and does not add it: writes never invent values (§5).
/// <c>count[w] = count[w] + 1</c> writes, so it adds the key. The default is one value, given for every
/// missing key, so a mutable one (a list) is shared by them all.
/// </para>
/// <para>
/// The indexer hides <see cref="Dictionary{TKey, TValue}"/>'s rather than overriding it, which it
/// cannot: code that sees the value as a <see cref="Dictionary{TKey, TValue}"/> or an
/// <see cref="IDictionary{TKey, TValue}"/>, .NET's own or a script's variable of that type, gets C#'s
/// indexer, which throws <see cref="KeyNotFoundException"/>. That is the design: a missing key reads
/// as the default only where the script asked for one.
/// </para>
/// </remarks>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TValue">The type of the values.</typeparam>
/// <param name="defaultValue">What a missing key reads as.</param>
public sealed class DefaultDictionary<TKey, TValue>(TValue defaultValue) : Dictionary<TKey, TValue>
	where TKey : notnull
{
	/// <summary>What a missing key reads as.</summary>
	public TValue Default { get; } = defaultValue;

	/// <summary>The value of <paramref name="key"/>, or <see cref="Default"/> when there is none; setting it adds or replaces the entry.</summary>
	/// <param name="key">The key.</param>
	public new TValue this[TKey key]
	{
		get => TryGetValue(key, out var value) ? value : Default;
		set => base[key] = value;
	}
}
