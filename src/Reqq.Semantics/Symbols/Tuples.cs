using System.Reflection;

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
	// ValueTuple of one element is not a tuple Reqq writes, but it is the rest of an eight-element one.
	public static bool IsTuple(Type type) => IsValueTuple(type, out var arity) && arity > 1;

	/// <summary>Whether <paramref name="type"/> is a <c>ValueTuple</c> of any arity whose rest, if it has one, is a tuple too, as C# nests them.</summary>
	static bool IsValueTuple(Type type, out int arity)
	{
		arity = 0;
		if (!type.IsConstructedGenericType)
			return false;
		var index = Array.IndexOf(definitions, type.GetGenericTypeDefinition());
		if (index < 0)
			return false;
		arity = index + 1;
		if (index < MaxDirect)
			return true;
		if (!IsValueTuple(type.GenericTypeArguments[MaxDirect], out var rest))
			return false;
		arity = MaxDirect + rest;
		return true;
	}

	/// <summary>
	/// How the run-time binder makes a tuple of type <paramref name="type"/> of its elements, each
	/// already of its element type: the constructors found once, for a call site's cached plan.
	/// </summary>
	public static Func<object?[], object> Factory(Type type)
	{
		var arguments = type.GenericTypeArguments;
		var constructor = ConstructorInvoker.Create(type.GetConstructor(arguments)!);
		if (arguments.Length <= MaxDirect)
			return elements => constructor.Invoke(elements.AsSpan());
		var rest = Factory(arguments[MaxDirect]);
		return elements =>
		{
			var direct = new object?[MaxDirect + 1];
			Array.Copy(elements, direct, MaxDirect);
			direct[MaxDirect] = rest(elements[MaxDirect..]);
			return constructor.Invoke(direct.AsSpan());
		};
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
