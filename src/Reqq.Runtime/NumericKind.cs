namespace Reqq.Runtime;

/// <summary>
/// The numeric types C# has predefined operators for, plus <c>char</c> and the small integers
/// that promote to them. Ordered so <c>&lt;= Int64</c> style tests are not needed: use the helpers.
/// </summary>
/// <remarks>
/// It lives in the runtime, not the binder, because both need it: the binder to resolve operators
/// on static types, the runtime to apply them to values and to resolve them on <c>dynamic</c> ones.
/// </remarks>
public enum NumericKind : byte
{
	/// <summary>Not a predefined numeric type.</summary>
	None,
	SByte, Byte, Int16, UInt16, Char, Int32, UInt32, NInt, NUInt, Int64, UInt64, Single, Double, Decimal,
}

/// <summary>C#'s rules on numeric types that the binder (static types) and the run time (<c>dynamic</c> values) share.</summary>
public static class NumericKinds
{
	// C#'s implicit numeric conversions (spec §10.2.3), one bit per target NumericKind.
	static readonly ushort[] implicitNumeric = Table();

	static ushort[] Table()
	{
		var t = new ushort[16];
		void Add(NumericKind from, params NumericKind[] to)
		{
			foreach (var k in to)
				t[(int)from] |= (ushort)(1 << (int)k);
		}

		const NumericKind sh = NumericKind.Int16, us = NumericKind.UInt16, i = NumericKind.Int32, ui = NumericKind.UInt32,
			l = NumericKind.Int64, ul = NumericKind.UInt64, f = NumericKind.Single, d = NumericKind.Double, m = NumericKind.Decimal,
			ni = NumericKind.NInt, nu = NumericKind.NUInt;
		Add(NumericKind.SByte, sh, i, l, f, d, m, ni);
		Add(NumericKind.Byte, sh, us, i, ui, l, ul, f, d, m, ni, nu);
		Add(sh, i, l, f, d, m, ni);
		Add(us, i, ui, l, ul, f, d, m, ni, nu);
		Add(NumericKind.Char, us, i, ui, l, ul, f, d, m, ni, nu);
		Add(i, l, f, d, m, ni);
		Add(ui, l, ul, f, d, m, nu);
		Add(ni, l, f, d, m);
		Add(nu, ul, f, d, m);
		Add(l, f, d, m);
		Add(ul, f, d, m);
		Add(f, d);
		return t;
	}

	/// <summary>The operand types of C#'s predefined arithmetic and comparison operators.</summary>
	public static ReadOnlySpan<NumericKind> Arithmetic =>
	[
		NumericKind.Int32, NumericKind.UInt32, NumericKind.NInt, NumericKind.NUInt, NumericKind.Int64, NumericKind.UInt64,
		NumericKind.Single, NumericKind.Double, NumericKind.Decimal,
	];

	/// <summary>The operand types of C#'s predefined bitwise and shift operators, and of <c>~</c>.</summary>
	public static ReadOnlySpan<NumericKind> Integral =>
	[
		NumericKind.Int32, NumericKind.UInt32, NumericKind.NInt, NumericKind.NUInt, NumericKind.Int64, NumericKind.UInt64,
	];

	/// <summary>The operand types of C#'s predefined unary <c>-</c>.</summary>
	public static ReadOnlySpan<NumericKind> Negatable =>
	[
		NumericKind.Int32, NumericKind.NInt, NumericKind.Int64, NumericKind.Single, NumericKind.Double, NumericKind.Decimal,
	];

	/// <summary>Whether C# converts <paramref name="from"/> to <paramref name="to"/> implicitly.</summary>
	public static bool IsImplicit(NumericKind from, NumericKind to) =>
		from != NumericKind.None && to != NumericKind.None && (implicitNumeric[(int)from] & (1 << (int)to)) != 0;

	/// <summary>Whether it is an integer type (<c>char</c> included).</summary>
	public static bool IsIntegral(this NumericKind kind) => kind is >= NumericKind.SByte and <= NumericKind.UInt64;

	/// <summary>
	/// C#'s better conversion target: the type that converts to the other and not back, or the
	/// signed one of a signed and an unsigned integer type (which is why <c>char + char</c> and
	/// <c>byte + byte</c> are <c>int</c> additions, not ambiguous between <c>int</c> and <c>uint</c>).
	/// </summary>
	public static bool IsBetterTarget(NumericKind t1, NumericKind t2)
	{
		if (IsImplicit(t1, t2) && !IsImplicit(t2, t1))
			return true;
		return t1 switch
		{
			NumericKind.SByte => t2 is NumericKind.Byte or NumericKind.UInt16 or NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt,
			NumericKind.Int16 => t2 is NumericKind.UInt16 or NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt,
			NumericKind.Int32 => t2 is NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt,
			NumericKind.NInt => t2 is NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt,
			NumericKind.Int64 => t2 is NumericKind.UInt64,
			_ => false,
		};
	}

	/// <summary>
	/// The operand type C#'s overload resolution picks among <paramref name="candidates"/> for
	/// operands of the run-time types <paramref name="left"/> and <paramref name="right"/> (pass the
	/// same type twice for a unary operator), or <see cref="NumericKind.None"/> when no candidate
	/// applies or none is best: binary numeric promotion, as C#'s run-time binder does it for
	/// <c>dynamic</c>. There are no constants at run time, so constant conversions play no part.
	/// </summary>
	public static NumericKind Promote(NumericKind left, NumericKind right, ReadOnlySpan<NumericKind> candidates)
	{
		Span<NumericKind> applicable = stackalloc NumericKind[candidates.Length];
		var count = 0;
		foreach (var c in candidates)
			if ((left == c || IsImplicit(left, c)) && (right == c || IsImplicit(right, c)))
				applicable[count++] = c;

		foreach (var c in applicable[..count])
		{
			var best = true;
			foreach (var d in applicable[..count])
			{
				if (c != d && !Beats(c, d, left, right))
				{
					best = false;
					break;
				}
			}

			if (best)
				return c;
		}

		return NumericKind.None;

		// C#'s better function member: no operand converts worse to c than to d, and one converts better.
		static bool Beats(NumericKind c, NumericKind d, NumericKind left, NumericKind right) =>
			!IsBetterConversion(left, d, c) && !IsBetterConversion(right, d, c)
			&& (IsBetterConversion(left, c, d) || IsBetterConversion(right, c, d));

		static bool IsBetterConversion(NumericKind source, NumericKind t1, NumericKind t2) =>
			t1 != t2 && (source == t1 || (source != t2 && IsBetterTarget(t1, t2)));
	}

	/// <summary>The numeric kind of a .NET type: <see cref="NumericKind.None"/> for anything but the predefined numeric types (an enum included).</summary>
	public static NumericKind Of(Type type) => Type.GetTypeCode(type) switch
	{
		_ when type == typeof(nint) => NumericKind.NInt,
		_ when type == typeof(nuint) => NumericKind.NUInt,
		_ when type.IsEnum => NumericKind.None,
		TypeCode.SByte => NumericKind.SByte,
		TypeCode.Byte => NumericKind.Byte,
		TypeCode.Int16 => NumericKind.Int16,
		TypeCode.UInt16 => NumericKind.UInt16,
		TypeCode.Char => NumericKind.Char,
		TypeCode.Int32 => NumericKind.Int32,
		TypeCode.UInt32 => NumericKind.UInt32,
		TypeCode.Int64 => NumericKind.Int64,
		TypeCode.UInt64 => NumericKind.UInt64,
		TypeCode.Single => NumericKind.Single,
		TypeCode.Double => NumericKind.Double,
		TypeCode.Decimal => NumericKind.Decimal,
		_ => NumericKind.None,
	};
}
