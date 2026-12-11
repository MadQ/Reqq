using System.Collections;
using System.Reflection;

namespace Reqq.Semantics.Binding;

/// <summary>
/// The collections <c>do over</c> takes, found as C#'s <c>foreach</c> finds them (C# spec §13.9.5):
/// the GetEnumerator pattern first, then <see cref="IEnumerable{T}"/>, then <see cref="IEnumerable"/>.
/// </summary>
static class Enumerators
{
	const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

	/// <summary>How to walk a <paramref name="type"/>, or why it cannot be walked (<paramref name="why"/>).</summary>
	public static EnumeratorInfo? Find(Type type, out string? why)
	{
		why = null;

		// The pattern. On an interface C#'s lookup also searches the base interfaces, where
		// IList<T> has two GetEnumerators, so it falls through to IEnumerable<T>: the same result.
		if (!type.IsInterface && Method(type, "GetEnumerator") is { } get && !get.ReturnType.IsByRef)
		{
			var e = get.ReturnType;
			if (Method(e, "MoveNext") is { } moveNext && moveNext.ReturnType == typeof(bool)
				&& Property(e, "Current")?.GetMethod is { IsPublic: true } current)
				return Checked(new EnumeratorInfo(get, moveNext, current, DisposalOf(e)), out why);
		}

		Type? element = null;
		foreach (var candidate in type.IsInterface ? [type, .. type.GetInterfaces()] : type.GetInterfaces())
		{
			if (!candidate.IsGenericType || candidate.GetGenericTypeDefinition() != typeof(IEnumerable<>))
				continue;
			if (element is not null)
			{
				why = $"it is IEnumerable<T> for more than one T ({element.Name} and {candidate.GenericTypeArguments[0].Name}), so which elements to take is ambiguous";
				return null;
			}

			element = candidate.GenericTypeArguments[0];
		}

		if (element is not null)
		{
			var enumerable = typeof(IEnumerable<>).MakeGenericType(element);
			var enumerator = typeof(IEnumerator<>).MakeGenericType(element);
			return Checked(new EnumeratorInfo(
				enumerable.GetMethod(nameof(IEnumerable.GetEnumerator))!,
				typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext))!,
				enumerator.GetProperty(nameof(IEnumerator.Current))!.GetMethod!,
				EnumeratorDisposal.Always), out why);
		}

		if (typeof(IEnumerable).IsAssignableFrom(type))
			return new EnumeratorInfo(
				typeof(IEnumerable).GetMethod(nameof(IEnumerable.GetEnumerator))!,
				typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext))!,
				typeof(IEnumerator).GetProperty(nameof(IEnumerator.Current))!.GetMethod!,
				EnumeratorDisposal.WhenDisposable);

		why = "it has no GetEnumerator() and is not IEnumerable";
		return null;
	}

	/// <summary><paramref name="info"/>, unless its enumerator or element is a type Reqq cannot hold (a ref struct, such as a span's enumerator).</summary>
	static EnumeratorInfo? Checked(EnumeratorInfo info, out string? why)
	{
		why = info.Type.IsByRefLike || info.Current.ReturnType.IsByRef || info.Current.ReturnType.IsByRefLike
			? "its enumerator or elements are ref structs, which a variable cannot hold"
			: null;
		return why is null ? info : null;
	}

	/// <summary>C#'s rule: an <see cref="IDisposable"/> enumerator is disposed; a sealed or struct one that is not, never; any other, when it turns out to be.</summary>
	static EnumeratorDisposal DisposalOf(Type enumerator) =>
		typeof(IDisposable).IsAssignableFrom(enumerator) ? EnumeratorDisposal.Always
		: enumerator.IsSealed || enumerator.IsValueType ? EnumeratorDisposal.None
		: EnumeratorDisposal.WhenDisposable;

	/// <summary>A public, parameterless instance method; on an interface, of it or one of its bases.</summary>
	static MethodInfo? Method(Type type, string name)
	{
		var method = type.GetMethod(name, PublicInstance, Type.EmptyTypes);
		if (method is not null || !type.IsInterface)
			return method;
		foreach (var face in type.GetInterfaces())
			if (face.GetMethod(name, PublicInstance, Type.EmptyTypes) is { } inherited)
				return inherited;
		return null;
	}

	/// <summary>A public instance property without parameters; on an interface, of it first, then of its bases.</summary>
	static PropertyInfo? Property(Type type, string name)
	{
		var property = type.GetProperty(name, PublicInstance, null, null, Type.EmptyTypes, null);
		if (property is not null || !type.IsInterface)
			return property;
		foreach (var face in type.GetInterfaces())
			if (face.GetProperty(name, PublicInstance, null, null, Type.EmptyTypes, null) is { } inherited)
				return inherited;
		return null;
	}
}
