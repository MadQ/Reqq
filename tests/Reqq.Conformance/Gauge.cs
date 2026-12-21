namespace Reqq.Conformance;

/// <summary>
/// A host type for the cases in <c>cases/interop/type-call-cast*.reqq</c>, granted with
/// <c>-- grant: Reqq.Conformance.Gauge</c>: a type that both a constructor and an explicit
/// operator can make, so a case can show which one calling the type runs (numeric model §4).
/// </summary>
/// <remarks>
/// <see cref="Source"/> records which way each value was made, so the output shows the path taken,
/// not only a value both paths could give. No .NET type in the safe core has an explicit operator
/// from a type that none of its constructors takes, which is why the suite brings its own.
/// </remarks>
public sealed class Gauge
{
	/// <summary>The reading.</summary>
	public int Level { get; }

	/// <summary>How the value was made: <c>"constructor"</c> or <c>"operator"</c>.</summary>
	public string Source { get; }

	Gauge(int level, string source) => (Level, Source) = (level, source);

	/// <summary>The constructor: a level from an <see cref="int"/>.</summary>
	public Gauge(int level) : this(level, "constructor") { }

	/// <summary>
	/// The explicit operator from a <see cref="double"/>, which no constructor takes (a double does
	/// not convert to <see cref="int"/> implicitly). It rounds, so its result differs from a cast to
	/// <see cref="int"/> first, which would truncate.
	/// </summary>
	public static explicit operator Gauge(double level) => new((int)Math.Round(level, MidpointRounding.AwayFromZero), "operator");

	/// <summary>
	/// The explicit operator from a <see cref="long"/>. A constructor taking an <see cref="int"/> fits an
	/// <c>int</c> argument better, but not a <c>long</c>, which does not convert to <c>int</c> implicitly.
	/// </summary>
	public static explicit operator Gauge(long level) => new(checked((int)level), "operator");

	/// <inheritdoc/>
	public override string ToString() => $"{Level} by {Source}";
}
