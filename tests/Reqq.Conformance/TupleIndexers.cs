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

/// <summary>
/// Two overloads that differ only in the tuple type they take, for
/// <c>cases/types/tuple-conversions-variables.reqq</c>, granted with
/// <c>-- grant: Reqq.Conformance.Pairs</c>. A pair of ints converts to both, element by element
/// (language design §4), and overload resolution must prefer <c>(long, long)</c>, which converts to
/// <c>(double, double)</c> where the reverse does not, as C# ranks them. No granted .NET type has
/// such a pair of overloads. Each says which one ran.
/// </summary>
public static class Pairs
{
	/// <summary>The better target for a pair of ints.</summary>
	public static string Pick((long, long) pair) => $"long {pair.Item1 + pair.Item2}";

	/// <summary>The worse target, which a pair of doubles needs.</summary>
	public static string Pick((double, double) pair) => $"double {pair.Item1 + pair.Item2}";

	/// <summary>A pair and a factor, which a call with a <c>dynamic</c> factor chooses when it runs, converting a pair of ints there.</summary>
	public static long Scale((long, long) pair, int factor) => (pair.Item1 + pair.Item2) * factor;
}

/// <summary>
/// A class with a tuple field, for <c>tuple-element-writes.reqq</c>: a value-type field of an object
/// is a variable, as in C#, so <c>holder.Point.X = 5</c> changes the holder's own field. The field
/// names its elements (C# keeps <c>X</c> and <c>Y</c> in <c>TupleElementNamesAttribute</c>), so the case
/// writes through names read from .NET too. <see cref="Counted"/> counts its reads, to show that what
/// holds the field is evaluated once, and <see cref="Shared"/> is a static tuple field, which has no
/// receiver at all.
/// </summary>
public sealed class Holder
{
	static readonly Holder one = new();

	/// <summary>A tuple field with element names.</summary>
	public (int X, int Y) Point = (1, 2);

	/// <summary>A static tuple field.</summary>
	public static (int, int) Shared = (3, 4);

	/// <summary>How many times <see cref="Counted"/> was read.</summary>
	public static int Reads;

	/// <summary>The one holder, counting each read in <see cref="Reads"/>.</summary>
	public static Holder Counted
	{
		get
		{
			Reads++;
			return one;
		}
	}
}
