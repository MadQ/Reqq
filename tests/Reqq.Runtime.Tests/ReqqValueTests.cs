using System.Runtime.CompilerServices;

namespace Reqq.Runtime.Tests;

/// <summary>
/// The layout of <see cref="ReqqValue"/> (numeric model §7): 16 bytes, primitives inline behind a
/// type tag, everything else as a reference. The conformance suite runs whole programs through it,
/// but it cannot see what these check: the size, the exact bits a primitive comes back with, and
/// which values are held inline and which as references.
/// </summary>
public class ReqqValueTests
{
	/// <summary>
	/// The struct is 16 bytes: a reference and 64 bits. The design chose this layout over a
	/// 24-byte one with a kind field (numeric model §7) because 16 bytes travel in two registers;
	/// a field added later would quietly undo that, so the size is pinned here.
	/// </summary>
	[Test]
	public async Task Is_16_bytes() =>
		await Assert.That(Unsafe.SizeOf<ReqqValue>()).IsEqualTo(16);

	/// <summary>
	/// Each primitive comes back from the bits exactly as it went in, with its tag. The values are
	/// the ones a wrong reinterpretation breaks: the extremes of signed types (sign extension in
	/// the 64 bits), <c>ulong.MaxValue</c> (all bits set), <c>-0.0</c> (only its sign bit differs
	/// from <c>0.0</c>, so it is compared by bits), a NaN with a payload (a float conversion would
	/// lose it) and the smallest <c>float</c>.
	/// </summary>
	[Test]
	public async Task Primitives_come_back_exactly()
	{
		await Assert.That(ReqqValue.From(int.MinValue).AsInt32).IsEqualTo(int.MinValue);
		await Assert.That(ReqqValue.From(-1).AsInt32).IsEqualTo(-1);
		await Assert.That(ReqqValue.From(long.MinValue).AsInt64).IsEqualTo(long.MinValue);
		await Assert.That(ReqqValue.From(ulong.MaxValue).AsUInt64).IsEqualTo(ulong.MaxValue);
		await Assert.That(ReqqValue.From(sbyte.MinValue).AsSByte).IsEqualTo(sbyte.MinValue);
		await Assert.That(ReqqValue.From(short.MinValue).AsInt16).IsEqualTo(short.MinValue);
		await Assert.That(ReqqValue.From(nint.MinValue).AsNInt).IsEqualTo(nint.MinValue);
		await Assert.That(ReqqValue.From('￿').AsChar).IsEqualTo('￿');
		await Assert.That(ReqqValue.From(true).AsBoolean).IsTrue();
		await Assert.That(ReqqValue.From(float.Epsilon).AsSingle).IsEqualTo(float.Epsilon);
		await Assert.That(ReqqValue.From(Half.MaxValue).AsHalf).IsEqualTo(Half.MaxValue);
		await Assert.That(BitConverter.DoubleToUInt64Bits(ReqqValue.From(-0.0).AsDouble)).IsEqualTo(BitConverter.DoubleToUInt64Bits(-0.0));

		var payloadNaN = BitConverter.UInt64BitsToDouble(0x7FF8_0000_DEAD_BEEF);
		await Assert.That(BitConverter.DoubleToUInt64Bits(ReqqValue.From(payloadNaN).AsDouble)).IsEqualTo(0x7FF8_0000_DEAD_BEEFUL);

		await Assert.That(ReqqValue.From(-1).Tag).IsSameReferenceAs(TypeTag.Int32);
		await Assert.That(ReqqValue.From(-1).Numeric).IsEqualTo(NumericKind.Int32);
	}

	/// <summary>
	/// <see cref="ReqqValue.FromObject"/> unboxes a primitive into the inline form (what a
	/// <c>dynamic</c> value holds), while <see cref="ReqqValue.FromReference"/> keeps the very box,
	/// so an <c>object</c> variable that holds a boxed <c>int</c> still holds that box, and C#'s
	/// reference equality on it gives what it gives in C#. Both box back to an equal <c>int</c>.
	/// </summary>
	[Test]
	public async Task FromObject_unboxes_but_FromReference_keeps_the_box()
	{
		object box = 5;
		var dynamicValue = ReqqValue.FromObject(box);
		var objectValue = ReqqValue.FromReference(box);

		await Assert.That(dynamicValue.Tag).IsSameReferenceAs(TypeTag.Int32);
		await Assert.That(dynamicValue.AsInt32).IsEqualTo(5);
		await Assert.That(objectValue.Tag).IsNull();
		await Assert.That(objectValue.ToObject()).IsSameReferenceAs(box);
		await Assert.That(dynamicValue.ToObject()).IsEqualTo(box);
	}

	/// <summary>
	/// <c>decimal</c> and strings are not inline: they are held as references, have no tag, and still
	/// report their numeric kind (decimal) or none (string). Null has no type at all.
	/// </summary>
	[Test]
	public async Task Decimal_and_strings_are_references()
	{
		var money = ReqqValue.From(1.25m);
		await Assert.That(money.Tag).IsNull();
		await Assert.That(money.Numeric).IsEqualTo(NumericKind.Decimal);
		await Assert.That(money.AsDecimal).IsEqualTo(1.25m);

		var text = ReqqValue.FromReference("text");
		await Assert.That(text.Numeric).IsEqualTo(NumericKind.None);
		await Assert.That(text.RuntimeType).IsEqualTo(typeof(string));

		await Assert.That(ReqqValue.Null.IsNull).IsTrue();
		await Assert.That(ReqqValue.Null.RuntimeType).IsNull();
	}
}
