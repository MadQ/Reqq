using System.Runtime.CompilerServices;

namespace Reqq.Runtime;

/// <summary>
/// Values as text, the way concatenation, interpolation and <c>say</c> write them: in the culture
/// given (numeric model §6), with null as <c>""</c> (absence reads as empty, language design §5).
/// </summary>
public static class ReqqText
{
	/// <summary>The text of <paramref name="value"/>.</summary>
	public static string Format(ReqqValue value, IFormatProvider? provider)
	{
		if (value.Tag is { } tag)
		{
			if (ReferenceEquals(tag, TypeTag.Boolean)) return value.AsBoolean ? bool.TrueString : bool.FalseString;
			if (ReferenceEquals(tag, TypeTag.Char)) return value.AsChar.ToString();
			if (ReferenceEquals(tag, TypeTag.Int32)) return value.AsInt32.ToString(provider);
			if (ReferenceEquals(tag, TypeTag.Double)) return value.AsDouble.ToString(provider);
			if (ReferenceEquals(tag, TypeTag.Int64)) return value.AsInt64.ToString(provider);
			return ((IFormattable)value.ToObject()!).ToString(null, provider);
		}

		return value.ToObject() switch
		{
			null => "",
			string s => s,
			IFormattable f => f.ToString(null, provider),
			var other => other.ToString() ?? "",
		};
	}

	/// <summary>Appends <paramref name="value"/> to an interpolated string, with the hole's alignment and format (<c>{x,10:N2}</c>).</summary>
	public static void AppendFormatted(ref DefaultInterpolatedStringHandler handler, ReqqValue value, int alignment, string? format)
	{
		// The common types without boxing; the handler formats them as C#'s $"…" would.
		var tag = value.Tag;
		if (ReferenceEquals(tag, TypeTag.Int32))
			handler.AppendFormatted(value.AsInt32, alignment, format);
		else if (ReferenceEquals(tag, TypeTag.Double))
			handler.AppendFormatted(value.AsDouble, alignment, format);
		else if (ReferenceEquals(tag, TypeTag.Int64))
			handler.AppendFormatted(value.AsInt64, alignment, format);
		else
			handler.AppendFormatted(value.ToObject(), alignment, format);
	}

	/// <summary>A type's name as Reqq writes it, for messages: <c>int</c>, <c>string</c>, <c>byte[]</c>, <c>int?</c>.</summary>
	public static string TypeName(Type? type)
	{
		if (type is null)
			return "null";
		if (Nullable.GetUnderlyingType(type) is { } underlying)
			return TypeName(underlying) + "?";
		if (type.IsArray)
			return TypeName(type.GetElementType()) + "[]";
		if (type == typeof(nint))
			return "nint";
		if (type == typeof(nuint))
			return "nuint";
		// Before the type codes, which give an enum its underlying type's: DayOfWeek, not int.
		if (type.IsEnum)
			return type.Name;
		if (type.IsConstructedGenericType && type.Name.IndexOf('`') is var tick and > 0)
		{
			// As Reqq writes it, and as the binder's TypeSymbol names it: Action of string, Func of (int, string).
			var arguments = type.GenericTypeArguments;
			return arguments.Length == 1
				? $"{type.Name[..tick]} of {TypeName(arguments[0])}"
				: $"{type.Name[..tick]} of ({string.Join(", ", arguments.Select(TypeName))})";
		}
		return Type.GetTypeCode(type) switch
		{
			TypeCode.Boolean => "bool",
			TypeCode.Byte => "byte",
			TypeCode.SByte => "sbyte",
			TypeCode.Int16 => "short",
			TypeCode.UInt16 => "ushort",
			TypeCode.Int32 => "int",
			TypeCode.UInt32 => "uint",
			TypeCode.Int64 => "long",
			TypeCode.UInt64 => "ulong",
			TypeCode.Char => "char",
			TypeCode.Single => "float",
			TypeCode.Double => "double",
			TypeCode.Decimal => "decimal",
			TypeCode.String => "string",
			_ when type == typeof(object) => "object",
			_ => type.Name,
		};
	}
}
