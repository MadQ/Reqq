namespace Reqq.Conformance;

/// <summary>
/// A type with an indexer of two ints and one of a tuple of two ints, for
/// <c>cases/types/tuple-key-indexers.reqq</c>, granted with <c>-- grant: Reqq.Conformance.Board</c>.
/// No granted .NET type has both, and the case needs both to show that <c>b[x, y]</c> is the
/// two-index indexer whenever there is one (language design §4, <i>Stems</i>): the tuple key only
/// fills in where no indexer takes the arguments as written. Each indexer says which one ran.
/// </summary>
public sealed class Board
{
	/// <summary>The two-index indexer, which <c>b[x, y]</c> calls.</summary>
	public string this[int x, int y] => $"indexes {x} {y}";

	/// <summary>The tuple indexer, which only <c>b[(x, y)]</c> calls.</summary>
	public string this[(int X, int Y) key] => $"tuple {key.X} {key.Y}";
}

/// <summary>
/// A type with two tuple indexers of the same arity, for <c>cases/types/tuple-key-indexers.reqq</c>,
/// granted with <c>-- grant: Reqq.Conformance.TwoKeys</c>. <c>k[x, y]</c> chooses between them by
/// overload resolution of <c>(x, y)</c>, as <c>k[(x, y)]</c> would, typed or dynamic, rather than
/// taking whichever comes first. Each indexer says which one ran.
/// </summary>
public sealed class TwoKeys
{
	/// <summary>The indexer for a pair of ints.</summary>
	public string this[(int, int) key] => "ints";

	/// <summary>The indexer for a pair of strings.</summary>
	public string this[(string, string) key] => "strings";
}
