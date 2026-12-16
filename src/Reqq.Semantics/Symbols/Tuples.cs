namespace Reqq.Semantics.Symbols;

/// <summary>
/// Tuple types as Reqq writes them, <c>(int, string)</c> (language design §4): .NET's
/// <see cref="ValueTuple"/>, whose eighth type argument holds the elements past the seventh as
/// another tuple, as C# does.
/// </summary>
static class Tuples
{
	/// <summary>The most elements one <c>ValueTuple</c> holds itself; the eighth type argument is the rest.</summary>
	public const int MaxDirect = 7;

	static readonly Type[] definitions =
	[
		typeof(ValueTuple<>), typeof(ValueTuple<,>), typeof(ValueTuple<,,>), typeof(ValueTuple<,,,>),
		typeof(ValueTuple<,,,,>), typeof(ValueTuple<,,,,,>), typeof(ValueTuple<,,,,,,>), typeof(ValueTuple<,,,,,,,>),
	];

	/// <summary>The tuple type of <paramref name="elements"/>, two or more of them.</summary>
	public static Type Make(ReadOnlySpan<Type> elements) =>
		elements.Length <= MaxDirect
			? definitions[elements.Length - 1].MakeGenericType(elements.ToArray())
			: definitions[MaxDirect].MakeGenericType([.. elements[..MaxDirect], Make(elements[MaxDirect..])]);

	/// <summary>Whether <paramref name="type"/> is a tuple type of two or more elements.</summary>
	public static bool IsTuple(Type type)
	{
		if (!type.IsConstructedGenericType)
			return false;
		var index = Array.IndexOf(definitions, type.GetGenericTypeDefinition());
		// ValueTuple of one element is not a tuple Reqq writes, and an eighth argument that is not a tuple is not C#'s.
		return index > 0 && (index < MaxDirect || IsTuple(type.GenericTypeArguments[MaxDirect]));
	}

	/// <summary>The element types of the tuple type <paramref name="type"/>, the rest's included.</summary>
	public static List<Type> ElementTypes(Type type)
	{
		var elements = new List<Type>();
		while (true)
		{
			var arguments = type.GenericTypeArguments;
			if (arguments.Length <= MaxDirect)
			{
				elements.AddRange(arguments);
				return elements;
			}

			elements.AddRange(arguments[..MaxDirect]);
			type = arguments[MaxDirect];
		}
	}
}
