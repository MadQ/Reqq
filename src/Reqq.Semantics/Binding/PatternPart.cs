using System.Numerics;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// A part of an <c>is</c> pattern as what it says of a value, for the warnings that a part changes nothing (RQ0214) and that
/// a pattern gives one answer to every value (RQ0215). It is asked of sample values, not reasoned about: one of each constant,
/// between each two and past both ends, of each mix of the types that a value could have.
/// </summary>
abstract class PatternPart(SyntaxNode node)
{
	/// <summary>Where it is.</summary>
	public SyntaxNode Node { get; } = node;

	/// <summary>Its text, when that is not its node's.</summary>
	public string? Label { get; init; }

	/// <summary>Whether it is true of <paramref name="sample"/>.</summary>
	public abstract bool Holds(in Sample sample);

	/// <summary>A type.</summary>
	public sealed class Type(SyntaxNode node, TypeSymbol type) : PatternPart(node)
	{
		public System.Type Tested { get; } = Nullable.GetUnderlyingType(type.ClrType) ?? type.ClrType;
		public int Index;
		public override bool Holds(in Sample sample) => (sample.Types & 1 << Index) != 0;
	}

	/// <summary><c>null</c>.</summary>
	public sealed class Null(SyntaxNode node) : PatternPart(node)
	{
		public override bool Holds(in Sample sample) => sample.Kind == SampleKind.Null;
	}

	/// <summary>A comparison with a constant.</summary>
	public sealed class Compared(SyntaxNode node, BinaryOperator op, object constant) : PatternPart(node)
	{
		public BinaryOperator Operator { get; } = op;
		public object Constant { get; } = constant;

		/// <summary>The constant on the number line, when it is a number, a character or an enum's member.</summary>
		public decimal? Number { get; } = NumberOf(constant);

		public override bool Holds(in Sample sample)
		{
			// A null text reads as "", which no constant here is (FindUseless), so null is unequal to each of them too.
			if (Number is not { } number)
				return (sample.Kind == SampleKind.Other && Equals(sample.Value, Constant)) == (Operator == BinaryOperator.Equal);
			// NaN, null and what is no number are unequal to every number, and neither above nor below.
			if (sample.Kind != SampleKind.Number)
				return Operator == BinaryOperator.NotEqual;
			return Operator switch
			{
				BinaryOperator.Equal => sample.Number == number,
				BinaryOperator.NotEqual => sample.Number != number,
				BinaryOperator.Less => sample.Number < number,
				BinaryOperator.LessOrEqual => sample.Number <= number,
				BinaryOperator.Greater => sample.Number > number,
				_ => sample.Number >= number,
			};
		}

		static decimal? NumberOf(object value)
		{
			switch (value)
			{
				case char c:
					return c;
				case Enum e:
					value = Convert.ChangeType(e, Enum.GetUnderlyingType(e.GetType()), System.Globalization.CultureInfo.InvariantCulture);
					break;
				case string or bool:
					return null;
			}

			try
			{
				// A constant no decimal holds exactly is left out: two of them could seem equal.
				return value switch
				{
					double d => (double)(decimal)d == d ? (decimal)d : null,
					float f => (float)(decimal)f == f ? (decimal)f : null,
					Half h => (decimal)(double)h,
					BigInteger b => (decimal)b,
					Int128 i => (decimal)i,
					UInt128 u => (decimal)u,
					IConvertible c => c.ToDecimal(System.Globalization.CultureInfo.InvariantCulture),
					_ => null,
				};
			}
			catch (OverflowException)
			{
				return null;
			}
		}
	}

	/// <summary><c>not</c> another part.</summary>
	public sealed class Not(SyntaxNode node, PatternPart part) : PatternPart(node)
	{
		public PatternPart Part { get; } = part;
		public override bool Holds(in Sample sample) => !Part.Holds(sample);
	}

	/// <summary>Parts joined by <c>and</c> or <c>or</c>.</summary>
	public sealed class Several(SyntaxNode node, bool isAnd, List<PatternPart> parts) : PatternPart(node)
	{
		public bool IsAnd { get; } = isAnd;
		public List<PatternPart> Parts { get; } = parts;

		/// <summary>The part left out for a moment, to see whether it is missed.</summary>
		public int Without = -1;

		public override bool Holds(in Sample sample)
		{
			for (var i = 0; i < Parts.Count; i++)
				if (i != Without && Parts[i].Holds(sample) != IsAnd)
					return !IsAnd;
			return IsAnd;
		}
	}

	/// <summary>A part that nothing is known of: a pattern with one gets no warning.</summary>
	public sealed class Unknown(SyntaxNode node) : PatternPart(node)
	{
		public override bool Holds(in Sample sample) => throw new InvalidOperationException();
	}

	public enum SampleKind : byte { Null, Number, Other }

	/// <summary>A value to ask the parts of: what it is, and which of the tested types it has.</summary>
	public readonly record struct Sample(SampleKind Kind, int Types, decimal Number = 0, object? Value = null);

	/// <summary>What <paramref name="whole"/>'s warning is about, or null for none.</summary>
	/// <param name="whole">The whole pattern.</param>
	/// <param name="subject">The type of the values tested.</param>
	/// <param name="always">The one answer the pattern gives, when it gives one.</param>
	/// <param name="list">The parts <paramref name="part"/> is one of, when it is a part that changes nothing.</param>
	/// <param name="part">Its index there.</param>
	public static bool FindUseless(PatternPart whole, TypeSymbol subject, out bool? always, out Several? list, out int part)
	{
		always = null;
		list = null;
		part = -1;
		var types = new List<Type>();
		var constants = new List<Compared>();
		var lists = new List<Several>();
		if (!Collect(whole) || lists.Count == 0 || types.Count > 8 || constants.Count > 64)
			return false;

		var distinct = types.Select(t => t.Tested).Distinct().ToArray();
		foreach (var type in types)
			type.Index = Array.IndexOf(distinct, type.Tested);
		// Text and numbers are never on one line, and characters are on it only among themselves: '65' and 'A' are not one value to every type.
		var numbers = constants.Where(c => c.Number is not null).ToArray();
		if (numbers.Any(n => n.Constant is char) && numbers.Any(n => n.Constant is not char)
			|| constants.Any(c => c.Number is null && (c.Operator is not (BinaryOperator.Equal or BinaryOperator.NotEqual) || c.Constant is not (string or bool) || c.Constant is "")))
			return false;

		// Nor are two constants that no value can equal both of, equal as they may look: 1 and DayOfWeek.Monday, 5m and 5.0.
		var kinds = numbers.DistinctBy(n => n.Constant.GetType()).ToArray();
		if (kinds.Any(a => kinds.Any(b => !DynamicOperations.IsComparable(a.Constant, b.Constant))))
			return false;

		var samples = Samples(subject, distinct, constants, [.. numbers.Select(n => n.Number!.Value).Distinct().Order()]);
		var answers = new bool[samples.Count];
		for (var i = 0; i < answers.Length; i++)
			answers[i] = whole.Holds(samples[i]);
		if (!answers.Contains(!answers[0]))
		{
			always = answers[0];
			return true;
		}

		foreach (var several in lists)
			for (var i = several.Parts.Count - 1; i >= 0; i--)
			{
				several.Without = i;
				var same = true;
				for (var s = 0; same && s < answers.Length; s++)
					same = whole.Holds(samples[s]) == answers[s];
				several.Without = -1;
				if (same)
				{
					list = several;
					part = i;
					return true;
				}
			}

		return false;

		bool Collect(PatternPart at)
		{
			switch (at)
			{
				case Unknown:
					return false;
				case Type type:
					types.Add(type);
					return true;
				case Compared compared:
					constants.Add(compared);
					return true;
				case Not not:
					return Collect(not.Part);
				case Several several:
					if (several.Parts.Count > 1)
						lists.Add(several);
					return several.Parts.TrueForAll(Collect);
				default:
					return true;
			}
		}
	}

	static List<Sample> Samples(TypeSymbol subject, System.Type[] types, List<Compared> constants, decimal[] numbers)
	{
		var samples = new List<Sample>();
		if (subject.CanBeNull)
			samples.Add(new(SampleKind.Null, 0));
		var exact = subject.Kind == TypeKind.Clr && IsFinal(subject.WithoutNullable.ClrType) ? subject.WithoutNullable.ClrType : null;
		var mixes = new List<int>();
		for (var mix = 0; mix < 1 << types.Length; mix++)
			if (exact is null ? CanBe(mix, types) : mix == TypesOf(exact))
				mixes.Add(mix);

		foreach (var mix in mixes)
		{
			// Something that equals no constant, NaN among it: but every int is on the number line.
			if (numbers.Length == 0 || exact is null || !TypeSymbol.From(exact).IsNumeric || exact == typeof(double) || exact == typeof(float) || exact == typeof(Half))
				samples.Add(new(SampleKind.Other, mix));
			foreach (var number in Points(numbers))
				samples.Add(new(SampleKind.Number, mix, number));
		}

		// A text or a bool is of one type, which is known.
		foreach (var value in constants.Where(c => c.Number is null).Select(c => c.Constant).Distinct())
			samples.Add(new(SampleKind.Other, TypesOf(value.GetType()), Value: value));
		return samples;

		int TypesOf(System.Type type)
		{
			var mix = 0;
			for (var i = 0; i < types.Length; i++)
				if (types[i].IsAssignableFrom(type))
					mix |= 1 << i;
			return mix;
		}
	}

	/// <summary>Whether one object could have exactly the types of <paramref name="mix"/> among <paramref name="types"/>.</summary>
	static bool CanBe(int mix, System.Type[] types)
	{
		for (var i = 0; i < types.Length; i++)
		{
			if ((mix & 1 << i) == 0)
				continue;
			for (var j = 0; j < types.Length; j++)
			{
				if (i == j)
					continue;
				var (a, b) = (types[i], types[j]);
				var has = (mix & 1 << j) != 0;
				if (b.IsAssignableFrom(a) ? !has : has && !a.IsAssignableFrom(b) && (IsFinal(a) || IsFinal(b) || !a.IsInterface && !b.IsInterface && !(IsVariant(a) && IsVariant(b))))
					return false;
			}
		}

		// Whatever is not null is an object.
		return !types.Where((t, i) => t == typeof(object) && (mix & 1 << i) == 0).Any();
	}

	/// <summary>Whether a value of <paramref name="type"/> has that very type, so that its other types are known.</summary>
	static bool IsFinal(System.Type type) => type.IsValueType || type.IsSealed && !IsVariant(type);

	/// <summary>Whether <paramref name="type"/> is an array or a delegate: sealed, but an array of object may be one of string, and an Action of object is an Action of string.</summary>
	static bool IsVariant(System.Type type) => type.IsArray || type.IsAssignableTo(typeof(Delegate));

	/// <summary>Each of <paramref name="numbers"/>, one between each two, and one past each end.</summary>
	static IEnumerable<decimal> Points(decimal[] numbers)
	{
		for (var i = 0; i < numbers.Length; i++)
		{
			if (i == 0 && numbers[i] > decimal.MinValue + 1)
				yield return numbers[i] - 1;
			yield return numbers[i];
			if (i + 1 < numbers.Length)
				yield return numbers[i] / 2 + numbers[i + 1] / 2;
			else if (numbers[i] < decimal.MaxValue - 1)
				yield return numbers[i] + 1;
		}
	}
}
