using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Reqq.Runtime;

/// <summary>
/// A value of any type in 16 bytes (numeric model §7): a reference slot and 64 bits. The
/// reference slot holds <see langword="null"/> for null, a <see cref="TypeTag"/> for a primitive
/// stored inline in the bits, or any other object as the value itself.
/// </summary>
/// <remarks>
/// <para>
/// Primitives (<c>bool</c>, <c>char</c>, the integers, <c>float</c>, <c>double</c>, <c>Half</c>)
/// are inline, so holding one allocates nothing. <c>decimal</c>, strings and every other type are
/// in the reference slot. A <c>T?</c> needs no representation of its own: null, or a <c>T</c>.
/// </para>
/// <para>
/// One rule keeps <c>object</c> honest: a value of a reference type (<c>object</c> included) holds
/// the reference itself, made with <see cref="FromReference"/>, so a boxed <c>int</c> in an
/// <c>object</c> stays that box and reference equality means what it does in C#. Values of value
/// types and of <c>dynamic</c> hold primitives inline; <see cref="FromObject"/> unboxes them.
/// </para>
/// <para>
/// The <c>As…</c> accessors reinterpret the bits without checking the tag: the bound tree's types
/// say which accessor is right, and checking again would cost every operation a compare.
/// </para>
/// </remarks>
[DebuggerDisplay("{DebuggerText,nq}")]
public readonly struct ReqqValue
{
	readonly object? obj;
	readonly ulong bits;

	ReqqValue(object? obj, ulong bits)
	{
		this.obj = obj;
		this.bits = bits;
	}

	/// <summary>Null.</summary>
	public static ReqqValue Null => default;

	/// <summary>Whether it is null.</summary>
	public bool IsNull => obj is null;

	/// <summary>The tag of an inline primitive; <see langword="null"/> for null or a reference.</summary>
	public TypeTag? Tag => obj as TypeTag;

	/// <summary>The type of the value it holds; <see langword="null"/> for null.</summary>
	public Type? RuntimeType => obj is TypeTag tag ? tag.ClrType : obj?.GetType();

	/// <summary>The numeric kind of the value it holds: <see cref="NumericKind.None"/> for null and for anything but a predefined numeric type.</summary>
	public NumericKind Numeric => obj switch
	{
		TypeTag tag => tag.Numeric,
		decimal => NumericKind.Decimal,
		_ => NumericKind.None,
	};

	// ── Making values ───────────────────────────────────────────────────────────────

	// One per primitive type; the parameter says which.
	public static ReqqValue From(bool value) => new(TypeTag.Boolean, value ? 1UL : 0UL);
	public static ReqqValue From(char value) => new(TypeTag.Char, value);
	public static ReqqValue From(sbyte value) => new(TypeTag.SByte, (ulong)value);
	public static ReqqValue From(byte value) => new(TypeTag.Byte, value);
	public static ReqqValue From(short value) => new(TypeTag.Int16, (ulong)value);
	public static ReqqValue From(ushort value) => new(TypeTag.UInt16, value);
	public static ReqqValue From(int value) => new(TypeTag.Int32, (ulong)value);
	public static ReqqValue From(uint value) => new(TypeTag.UInt32, value);
	public static ReqqValue From(long value) => new(TypeTag.Int64, (ulong)value);
	public static ReqqValue From(ulong value) => new(TypeTag.UInt64, value);
	public static ReqqValue From(nint value) => new(TypeTag.NInt, (ulong)value);
	public static ReqqValue From(nuint value) => new(TypeTag.NUInt, value);
	public static ReqqValue From(float value) => new(TypeTag.Single, BitConverter.SingleToUInt32Bits(value));
	public static ReqqValue From(double value) => new(TypeTag.Double, BitConverter.DoubleToUInt64Bits(value));
	public static ReqqValue From(Half value) => new(TypeTag.Half, BitConverter.HalfToUInt16Bits(value));
	public static ReqqValue From(decimal value) => new(value, 0);

	/// <summary>
	/// A value of a reference type, held as the reference itself, a box included. For values of
	/// <c>object</c>, strings, arrays and other reference types.
	/// </summary>
	public static ReqqValue FromReference(object? value) => new(value, 0);

	/// <summary>
	/// A value of a value type or of <c>dynamic</c>: a boxed primitive is unboxed into the inline
	/// form, anything else is held as it is.
	/// </summary>
	public static ReqqValue FromObject(object? value) => value switch
	{
		null => default,
		bool v => From(v),
		char v => From(v),
		sbyte v => From(v),
		byte v => From(v),
		short v => From(v),
		ushort v => From(v),
		int v => From(v),
		uint v => From(v),
		long v => From(v),
		ulong v => From(v),
		nint v => From(v),
		nuint v => From(v),
		float v => From(v),
		double v => From(v),
		Half v => From(v),
		_ => new(value, 0),
	};

	/// <summary>
	/// A value of <typeparamref name="T"/>, for the generic arithmetic: the JIT keeps only the
	/// branch of the type it compiles for, so this costs what the matching <c>From</c> does.
	/// </summary>
	public static ReqqValue Of<T>(T value)
	{
		if (typeof(T) == typeof(bool)) return From(Unsafe.As<T, bool>(ref value));
		if (typeof(T) == typeof(char)) return From(Unsafe.As<T, char>(ref value));
		if (typeof(T) == typeof(sbyte)) return From(Unsafe.As<T, sbyte>(ref value));
		if (typeof(T) == typeof(byte)) return From(Unsafe.As<T, byte>(ref value));
		if (typeof(T) == typeof(short)) return From(Unsafe.As<T, short>(ref value));
		if (typeof(T) == typeof(ushort)) return From(Unsafe.As<T, ushort>(ref value));
		if (typeof(T) == typeof(int)) return From(Unsafe.As<T, int>(ref value));
		if (typeof(T) == typeof(uint)) return From(Unsafe.As<T, uint>(ref value));
		if (typeof(T) == typeof(long)) return From(Unsafe.As<T, long>(ref value));
		if (typeof(T) == typeof(ulong)) return From(Unsafe.As<T, ulong>(ref value));
		if (typeof(T) == typeof(nint)) return From(Unsafe.As<T, nint>(ref value));
		if (typeof(T) == typeof(nuint)) return From(Unsafe.As<T, nuint>(ref value));
		if (typeof(T) == typeof(float)) return From(Unsafe.As<T, float>(ref value));
		if (typeof(T) == typeof(double)) return From(Unsafe.As<T, double>(ref value));
		if (typeof(T) == typeof(Half)) return From(Unsafe.As<T, Half>(ref value));
		if (typeof(T) == typeof(decimal)) return From(Unsafe.As<T, decimal>(ref value));
		return FromObject(value);
	}

	/// <summary>A value of <c>T?</c>: null, or the <typeparamref name="T"/> inline, as <see cref="Of"/> holds it (no box).</summary>
	public static ReqqValue FromNullable<T>(T? value) where T : struct =>
		value.HasValue ? Of(value.GetValueOrDefault()) : default;

	/// <summary>
	/// The value as a <typeparamref name="T"/> it is known to be: the reverse of <see cref="Of"/>,
	/// for the IL tier's conversions out of <c>dynamic</c>. A primitive is read from the bits, anything
	/// else is cast (a <c>T?</c> included).
	/// </summary>
	public static T To<T>(ReqqValue value)
	{
		if (typeof(T) == typeof(bool)) { var v = value.AsBoolean; return Unsafe.As<bool, T>(ref v); }
		if (typeof(T) == typeof(char)) { var v = value.AsChar; return Unsafe.As<char, T>(ref v); }
		if (typeof(T) == typeof(sbyte)) { var v = value.AsSByte; return Unsafe.As<sbyte, T>(ref v); }
		if (typeof(T) == typeof(byte)) { var v = value.AsByte; return Unsafe.As<byte, T>(ref v); }
		if (typeof(T) == typeof(short)) { var v = value.AsInt16; return Unsafe.As<short, T>(ref v); }
		if (typeof(T) == typeof(ushort)) { var v = value.AsUInt16; return Unsafe.As<ushort, T>(ref v); }
		if (typeof(T) == typeof(int)) { var v = value.AsInt32; return Unsafe.As<int, T>(ref v); }
		if (typeof(T) == typeof(uint)) { var v = value.AsUInt32; return Unsafe.As<uint, T>(ref v); }
		if (typeof(T) == typeof(long)) { var v = value.AsInt64; return Unsafe.As<long, T>(ref v); }
		if (typeof(T) == typeof(ulong)) { var v = value.AsUInt64; return Unsafe.As<ulong, T>(ref v); }
		if (typeof(T) == typeof(nint)) { var v = value.AsNInt; return Unsafe.As<nint, T>(ref v); }
		if (typeof(T) == typeof(nuint)) { var v = value.AsNUInt; return Unsafe.As<nuint, T>(ref v); }
		if (typeof(T) == typeof(float)) { var v = value.AsSingle; return Unsafe.As<float, T>(ref v); }
		if (typeof(T) == typeof(double)) { var v = value.AsDouble; return Unsafe.As<double, T>(ref v); }
		if (typeof(T) == typeof(Half)) { var v = value.AsHalf; return Unsafe.As<Half, T>(ref v); }
		return (T)value.ToObject()!;
	}

	/// <summary>
	/// <c>value is T</c>: false for null; otherwise whether the value's run-time type is
	/// <paramref name="type"/> or derives from or implements it. For <c>is T?</c> the caller passes
	/// <c>T</c>, which the binder already knows, so no tier asks reflection for it on every test.
	/// </summary>
	public static bool IsOfType(ReqqValue value, Type type)
	{
		if (value.IsNull)
			return false;
		return value.Tag is { } tag ? type.IsAssignableFrom(tag.ClrType) : type.IsInstanceOfType(value.obj);
	}

	// ── Reading values ──────────────────────────────────────────────────────────────

	// One per primitive type, reinterpreting the bits; the name says which.
	public bool AsBoolean => bits != 0;
	public char AsChar => (char)bits;
	public sbyte AsSByte => (sbyte)bits;
	public byte AsByte => (byte)bits;
	public short AsInt16 => (short)bits;
	public ushort AsUInt16 => (ushort)bits;
	public int AsInt32 => (int)bits;
	public uint AsUInt32 => (uint)bits;
	public long AsInt64 => (long)bits;
	public ulong AsUInt64 => bits;
	public nint AsNInt => (nint)(long)bits;
	public nuint AsNUInt => (nuint)bits;
	public float AsSingle => BitConverter.UInt32BitsToSingle((uint)bits);
	public double AsDouble => BitConverter.UInt64BitsToDouble(bits);
	public Half AsHalf => BitConverter.UInt16BitsToHalf((ushort)bits);
	public decimal AsDecimal => (decimal)obj!;

	/// <summary>The reference it holds: the value of a reference type; <see langword="null"/> for null.</summary>
	public object? AsReference
	{
		get
		{
			Debug.Assert(obj is not TypeTag, "An inline primitive read as a reference: box it with ToObject.");
			return obj;
		}
	}

	/// <summary>The value as an object: an inline primitive boxed, anything else as it is.</summary>
	public object? ToObject() => obj is TypeTag tag ? Box(tag) : obj;

	object Box(TypeTag tag)
	{
		if (ReferenceEquals(tag, TypeTag.Boolean)) return AsBoolean;
		if (ReferenceEquals(tag, TypeTag.Char)) return AsChar;
		if (ReferenceEquals(tag, TypeTag.SByte)) return AsSByte;
		if (ReferenceEquals(tag, TypeTag.Byte)) return AsByte;
		if (ReferenceEquals(tag, TypeTag.Int16)) return AsInt16;
		if (ReferenceEquals(tag, TypeTag.UInt16)) return AsUInt16;
		if (ReferenceEquals(tag, TypeTag.Int32)) return AsInt32;
		if (ReferenceEquals(tag, TypeTag.UInt32)) return AsUInt32;
		if (ReferenceEquals(tag, TypeTag.Int64)) return AsInt64;
		if (ReferenceEquals(tag, TypeTag.UInt64)) return AsUInt64;
		if (ReferenceEquals(tag, TypeTag.NInt)) return AsNInt;
		if (ReferenceEquals(tag, TypeTag.NUInt)) return AsNUInt;
		if (ReferenceEquals(tag, TypeTag.Single)) return AsSingle;
		if (ReferenceEquals(tag, TypeTag.Double)) return AsDouble;
		return AsHalf;
	}

	string DebuggerText => obj switch
	{
		null => "null",
		TypeTag tag => $"{ToObject()} ({tag})",
		string s => $"\"{s}\"",
		_ => $"{obj} ({obj.GetType().Name})",
	};

	/// <inheritdoc/>
	public override string ToString() => DebuggerText;
}
