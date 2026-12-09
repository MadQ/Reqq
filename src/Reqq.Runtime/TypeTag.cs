namespace Reqq.Runtime;

/// <summary>
/// The type of a primitive stored inline in a <see cref="ReqqValue"/>. There is one tag per type,
/// so a type test is a reference comparison against the singleton (numeric model §7).
/// </summary>
public sealed class TypeTag
{
	TypeTag(Type clrType)
	{
		ClrType = clrType;
		Numeric = NumericKinds.Of(clrType);
	}

	/// <summary>The .NET type of the values it tags.</summary>
	public Type ClrType { get; }

	/// <summary>Its numeric kind; <see cref="NumericKind.None"/> for <c>bool</c> and <c>Half</c>.</summary>
	public NumericKind Numeric { get; }

	// One per inline type; the names say which.
	public static readonly TypeTag Boolean = new(typeof(bool));
	public static readonly TypeTag Char = new(typeof(char));
	public static readonly TypeTag SByte = new(typeof(sbyte));
	public static readonly TypeTag Byte = new(typeof(byte));
	public static readonly TypeTag Int16 = new(typeof(short));
	public static readonly TypeTag UInt16 = new(typeof(ushort));
	public static readonly TypeTag Int32 = new(typeof(int));
	public static readonly TypeTag UInt32 = new(typeof(uint));
	public static readonly TypeTag Int64 = new(typeof(long));
	public static readonly TypeTag UInt64 = new(typeof(ulong));
	public static readonly TypeTag NInt = new(typeof(nint));
	public static readonly TypeTag NUInt = new(typeof(nuint));
	public static readonly TypeTag Single = new(typeof(float));
	public static readonly TypeTag Double = new(typeof(double));
	public static readonly TypeTag Half = new(typeof(Half));

	/// <inheritdoc/>
	public override string ToString() => ClrType.Name;
}
