using System.Reflection;
using System.Runtime.CompilerServices;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>
/// C#'s awaitable pattern on one type (.NET interop §2, <i>Awaiting</i>): a public instance
/// <c>GetAwaiter()</c>, whose result implements <see cref="INotifyCompletion"/> and has a
/// <see langword="bool"/> <c>IsCompleted</c> and a <c>GetResult()</c>.
/// </summary>
/// <param name="GetAwaiter">The awaitable's <c>GetAwaiter()</c>.</param>
/// <param name="IsCompleted">The awaiter's <c>IsCompleted</c>.</param>
/// <param name="GetResult">The awaiter's <c>GetResult()</c>, whose result is the <c>await</c>'s.</param>
sealed record Awaitable(MethodInfo GetAwaiter, PropertyInfo IsCompleted, MethodInfo GetResult)
{
	const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

	/// <summary>The awaiter's type.</summary>
	public Type Awaiter => GetAwaiter.ReturnType;

	/// <summary>
	/// The pattern on <paramref name="type"/>, found the way C# finds it, without extension methods;
	/// <see langword="null"/> when a part is missing, which <paramref name="why"/> then names. No grant
	/// is needed: awaiting is the language's, as <c>do over</c>'s enumerator is.
	/// </summary>
	public static Awaitable? Find(Type type, out string why)
	{
		why = "";
		// With the parameter types given, a GetAwaiter that hides another (Task of T's hides Task's) is the one found.
		if (type.GetMethod("GetAwaiter", PublicInstance, Type.EmptyTypes) is not { ContainsGenericParameters: false } getAwaiter)
		{
			why = "it has no GetAwaiter()";
			return null;
		}

		var awaiter = getAwaiter.ReturnType;
		if (awaiter == typeof(void) || awaiter.IsByRef || awaiter.IsPointer || awaiter.IsByRefLike)
		{
			why = "its GetAwaiter() gives no awaiter a script can hold";
			return null;
		}

		var name = TypeSymbol.From(awaiter).Name;
		if (!typeof(INotifyCompletion).IsAssignableFrom(awaiter))
			why = $"its awaiter, '{name}', does not implement INotifyCompletion";
		else if (awaiter.GetProperty("IsCompleted", PublicInstance, null, typeof(bool), Type.EmptyTypes, null) is not { GetMethod.IsPublic: true } isCompleted)
			why = $"its awaiter, '{name}', has no bool IsCompleted";
		else if (awaiter.GetMethod("GetResult", PublicInstance, Type.EmptyTypes) is not { ContainsGenericParameters: false } getResult)
			why = $"its awaiter, '{name}', has no GetResult()";
		else if (getResult.ReturnType.IsByRef || getResult.ReturnType.IsByRefLike || getResult.ReturnType.IsPointer)
			why = $"the GetResult() of its awaiter, '{name}', gives a value a script cannot hold";
		else
			return new(getAwaiter, isCompleted, getResult);
		return null;
	}
}
