namespace Reqq.Runtime.Tests;

/// <summary>
/// The run-time's numeric conversions, its <c>**</c>, and its <c>dynamic</c> operators. Reqq
/// promises C#'s numeric semantics, so the oracle is C# itself wherever C# has the operation: each
/// expected value is computed by a C# cast or operator on a variable (never a constant, which the
/// compiler would fold or reject), and the run time must agree with it. That is what makes these
/// more than a restatement of the code: the run time gets its results from .NET's generic math,
/// and a test fails where generic math and the compiler's casts part ways.
/// </summary>
public class OperationTests
{
	// ── Conversions ─────────────────────────────────────────────────────────────────

	/// <summary>
	/// An unchecked conversion gives what C#'s unchecked cast gives: an integer wraps
	/// (<c>300</c> to <c>byte</c> is 44, <c>-1</c> to <c>uint</c> is 4294967295), a <c>double</c>
	/// truncates toward zero and saturates out of range, NaN becomes 0 (C#'s rule since .NET 9).
	/// </summary>
	[Test]
	public async Task Unchecked_conversions_match_unchecked_casts()
	{
		int i300 = 300, minusOne = -1;
		double big = 1e10, nan = double.NaN, neg = -3.9;

		await Assert.That(Convert(ReqqValue.From(i300), NumericKind.Int32, NumericKind.Byte, isChecked: false).AsByte).IsEqualTo(unchecked((byte)i300));
		await Assert.That(Convert(ReqqValue.From(minusOne), NumericKind.Int32, NumericKind.UInt32, isChecked: false).AsUInt32).IsEqualTo(unchecked((uint)minusOne));
		await Assert.That(Convert(ReqqValue.From(big), NumericKind.Double, NumericKind.Int32, isChecked: false).AsInt32).IsEqualTo(unchecked((int)big));
		await Assert.That(Convert(ReqqValue.From(nan), NumericKind.Double, NumericKind.Int32, isChecked: false).AsInt32).IsEqualTo(unchecked((int)nan));
		await Assert.That(Convert(ReqqValue.From(neg), NumericKind.Double, NumericKind.Int64, isChecked: false).AsInt64).IsEqualTo(unchecked((long)neg));
		await Assert.That(Convert(ReqqValue.From(65), NumericKind.Int32, NumericKind.Char, isChecked: false).AsChar).IsEqualTo('A');
	}

	/// <summary>
	/// A checked conversion throws <see cref="OverflowException"/> where C#'s checked cast does: an
	/// integer that does not fit, a <c>double</c> out of range, and NaN. A conversion from
	/// <c>decimal</c> throws even unchecked, as C#'s does, which is why it never takes the
	/// truncating path.
	/// </summary>
	[Test]
	public async Task Overflowing_conversions_throw_where_CSharp_casts_do()
	{
		int i300 = 300;
		double big = 1e10, nan = double.NaN;
		decimal huge = 1e20m;

		await Assert.That(ErrorOf(() => checked((byte)i300))).IsEqualTo(nameof(OverflowException));
		await Assert.That(ErrorOf(() => Convert(ReqqValue.From(i300), NumericKind.Int32, NumericKind.Byte, isChecked: true))).IsEqualTo(nameof(OverflowException));
		await Assert.That(ErrorOf(() => Convert(ReqqValue.From(big), NumericKind.Double, NumericKind.Int32, isChecked: true))).IsEqualTo(nameof(OverflowException));
		await Assert.That(ErrorOf(() => Convert(ReqqValue.From(nan), NumericKind.Double, NumericKind.Int32, isChecked: true))).IsEqualTo(nameof(OverflowException));

		await Assert.That(ErrorOf(() => unchecked((int)huge))).IsEqualTo(nameof(OverflowException));
		await Assert.That(ErrorOf(() => Convert(ReqqValue.From(huge), NumericKind.Decimal, NumericKind.Int32, isChecked: false))).IsEqualTo(nameof(OverflowException));
	}

	// ── Power ───────────────────────────────────────────────────────────────────────

	/// <summary>
	/// <c>**</c> on integers multiplies exactly (numeric model §5): <c>3 ** 4</c> is 81 and
	/// <c>0 ** 0</c> is 1, as in mathematics and <c>Math.Pow</c>. Checked, <c>2 ** 31</c> overflows an
	/// <c>int</c>; unchecked it wraps to <c>int.MinValue</c>, the same as multiplying 2 by itself 31
	/// times unchecked (computed here as the oracle). A negative exponent is RQ1001.
	/// </summary>
	[Test]
	public async Task Integer_power_is_exact_and_checked()
	{
		await Assert.That(Power(3, 4, isChecked: true).AsInt32).IsEqualTo(81);
		await Assert.That(Power(0, 0, isChecked: true).AsInt32).IsEqualTo(1);
		await Assert.That(ErrorOf(() => Power(2, 31, isChecked: true))).IsEqualTo(nameof(OverflowException));

		var wrapped = 1;
		for (var i = 0; i < 31; i++)
			wrapped = unchecked(wrapped * 2);
		await Assert.That(Power(2, 31, isChecked: false).AsInt32).IsEqualTo(wrapped);

		await Assert.That(ErrorOf(() => Power(2, -1, isChecked: true))).IsEqualTo("RQ1001");

		static ReqqValue Power(int a, int b, bool isChecked) =>
			Arithmetic.Binary(BinaryOperator.Power, ReqqValue.From(a), ReqqValue.From(b), NumericKind.Int32, isChecked);
	}

	/// <summary>
	/// <c>**</c> on <c>decimal</c> is exact for a whole-number exponent and divides for a negative
	/// one: <c>1.5m ** 2</c> is exactly 2.25 and <c>2m ** -2</c> exactly 0.25, which a detour through
	/// <c>double</c> would not promise. A fractional exponent has no exact result and is RQ1001.
	/// <c>2m ** -96</c> is 0: 2^96 is one past <see cref="decimal.MaxValue"/>, so it overflows before
	/// 1 can be divided by it, yet the true result (about 1.26e-29) is under half of <c>decimal</c>'s
	/// smallest step and rounds to 0. It used to be an <see cref="OverflowException"/>. The mirror
	/// case, <c>0.5m ** -200</c>, is 2^200, far past the range: <see cref="OverflowException"/>, not
	/// the <see cref="DivideByZeroException"/> that dividing by the rounded-away 0.5^200 would give.
	/// </summary>
	[Test]
	public async Task Decimal_power_is_exact_for_whole_exponents()
	{
		await Assert.That(Power(1.5m, 2m).AsDecimal).IsEqualTo(2.25m);
		await Assert.That(Power(2m, -2m).AsDecimal).IsEqualTo(0.25m);
		await Assert.That(Power(2m, -96m).AsDecimal).IsEqualTo(0m);
		await Assert.That(ErrorOf(() => Power(0.5m, -200m))).IsEqualTo(nameof(OverflowException));
		await Assert.That(ErrorOf(() => Power(2m, 0.5m))).IsEqualTo("RQ1001");

		static ReqqValue Power(decimal a, decimal b) =>
			Arithmetic.Binary(BinaryOperator.Power, ReqqValue.From(a), ReqqValue.From(b), NumericKind.Decimal, isChecked: true);
	}

	/// <summary>
	/// A shift masks its count to the type's width, as C# does: <c>1 shl 33</c> on an <c>int</c>
	/// shifts by 1, not 33. The oracle is C#'s own <c>&lt;&lt;</c> on a variable count.
	/// </summary>
	[Test]
	public async Task Shifts_mask_their_count_as_CSharp_does()
	{
		int one = 1, count = 33;
		var shifted = Arithmetic.Binary(BinaryOperator.ShiftLeft, ReqqValue.From(one), ReqqValue.From(count), NumericKind.Int32, isChecked: true);
		await Assert.That(shifted.AsInt32).IsEqualTo(one << count);
	}

	// ── Dynamic operators ───────────────────────────────────────────────────────────

	/// <summary>
	/// A dynamic operator promotes its operands as C# does for the same static types, and the
	/// result has the promoted type. Each row is a rule people get wrong: <c>uint + int</c> is a
	/// <c>long</c> (neither type holds the other's values), <c>char + char</c> and
	/// <c>byte + byte</c> are <c>int</c>s, <c>float + double</c> a <c>double</c>, <c>int + decimal</c>
	/// a <c>decimal</c>. The expected types are those of the same C# expressions, written out.
	/// </summary>
	[Test]
	public async Task Dynamic_operators_promote_as_CSharp_does()
	{
		await Assert.That(Add(ReqqValue.From(1u), ReqqValue.From(-2)).Numeric).IsEqualTo(Kind(1u + -2));
		await Assert.That(Add(ReqqValue.From('a'), ReqqValue.From('b')).Numeric).IsEqualTo(Kind('a' + 'b'));
		await Assert.That(Add(ReqqValue.From((byte)1), ReqqValue.From((byte)2)).Numeric).IsEqualTo(Kind((byte)1 + (byte)2));
		await Assert.That(Add(ReqqValue.From(1.5f), ReqqValue.From(2.5)).Numeric).IsEqualTo(Kind(1.5f + 2.5));
		await Assert.That(Add(ReqqValue.From(1), ReqqValue.From(2.5m)).Numeric).IsEqualTo(Kind(1 + 2.5m));
		await Assert.That(Add(ReqqValue.From(1u), ReqqValue.From(-2)).AsInt64).IsEqualTo(-1L);

		static NumericKind Kind<T>(T value) => NumericKinds.Of(typeof(T));
	}

	/// <summary>
	/// Where C# has no operator for two operand types, neither does a dynamic operation: it is
	/// RQ1002. <c>ulong + int</c> is ambiguous in C# (CS0034: no type holds both ranges),
	/// <c>decimal + double</c> has no promotion (CS0019), and <c>+</c> on two strings is not
	/// concatenation in Reqq (numeric model §5).
	/// </summary>
	[Test]
	public async Task Dynamic_operators_without_a_CSharp_operator_are_RQ1002()
	{
		await Assert.That(ErrorOf(() => Add(ReqqValue.From(1ul), ReqqValue.From(1)))).IsEqualTo("RQ1002");
		await Assert.That(ErrorOf(() => Add(ReqqValue.From(1m), ReqqValue.From(1.0)))).IsEqualTo("RQ1002");
		await Assert.That(ErrorOf(() => Add(ReqqValue.FromReference("a"), ReqqValue.FromReference("b")))).IsEqualTo("RQ1002");
	}

	/// <summary>
	/// <summary>
	/// <c>=</c> on two dynamic <c>Half</c> values is IEEE equality, as C#'s <c>Half ==</c> is: NaN is
	/// not equal to itself. <c>Half</c> has no <see cref="NumericKind"/>, so it takes the generic
	/// equality path, where <c>object.Equals</c> would call NaN equal to NaN. The oracle is C#'s own
	/// <c>==</c> on the same values; 1 = 1 checks that ordinary values still compare equal.
	/// </summary>
	[Test]
	public async Task Dynamic_Half_equality_is_IEEE_equality()
	{
		Half nan = Half.NaN, otherNan = Half.NaN, one = (Half)1, otherOne = (Half)1;
		await Assert.That(Equal(nan, otherNan)).IsEqualTo(nan == otherNan);
		await Assert.That(Equal(one, otherOne)).IsEqualTo(one == otherOne);

		static bool Equal(Half a, Half b) =>
			DynamicOperations.Binary(BinaryOperator.Equal, ReqqValue.From(a), ReqqValue.From(b), isChecked: true).AsBoolean;
	}

	/// A dynamic value converts to a static type the way C# converts a <c>dynamic</c>: by an
	/// implicit conversion of its run-time type. <c>int</c> to <c>long</c> widens; <c>long</c> to
	/// <c>int</c> has only an explicit conversion and fails; null goes to <c>int?</c> but not to
	/// <c>int</c>. Failures are <see cref="InvalidCastException"/>, the .NET exception for a
	/// conversion that does not exist (language design §7, run-time errors).
	/// </summary>
	[Test]
	public async Task Dynamic_values_convert_implicitly_or_not_at_all()
	{
		await Assert.That(DynamicOperations.ConvertTo(ReqqValue.From(5), typeof(long)).AsInt64).IsEqualTo(5L);
		await Assert.That(ErrorOf(() => DynamicOperations.ConvertTo(ReqqValue.From(5L), typeof(int)))).IsEqualTo(nameof(InvalidCastException));
		await Assert.That(DynamicOperations.ConvertTo(ReqqValue.Null, typeof(int?)).IsNull).IsTrue();
		await Assert.That(ErrorOf(() => DynamicOperations.ConvertTo(ReqqValue.Null, typeof(int)))).IsEqualTo(nameof(InvalidCastException));
	}

	static ReqqValue Convert(ReqqValue value, NumericKind from, NumericKind to, bool isChecked) =>
		NumericConversions.Convert(value, from, to, isChecked);

	static ReqqValue Add(ReqqValue left, ReqqValue right) =>
		DynamicOperations.Binary(BinaryOperator.Add, left, right, isChecked: true);

	/// <summary>What <paramref name="action"/> throws: a <see cref="ReqqException"/>'s ID, another exception's type name, or <c>"none"</c>.</summary>
	static string ErrorOf<T>(Func<T> action)
	{
		try
		{
			action();
			return "none";
		}
		catch (ReqqException e)
		{
			return e.Id;
		}
		catch (Exception e)
		{
			return e.GetType().Name;
		}
	}
}
