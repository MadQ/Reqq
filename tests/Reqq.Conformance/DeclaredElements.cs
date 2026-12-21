using System.Diagnostics.CodeAnalysis;

namespace Reqq.Conformance;

/// <summary>
/// Members whose types say more in C# than in .NET, for <c>cases/types/tuple-dotnet-elements.reqq</c>,
/// granted with <c>-- grant: Reqq.Conformance.Declared</c>. C# keeps <c>dynamic</c> in
/// <c>DynamicAttribute</c> and element names in <c>TupleElementNamesAttribute</c>, one entry per type
/// or element at any depth, and Reqq reads both (language design §4). No granted .NET type has a
/// <c>dynamic</c> member, so the case needs its own: one per kind of member, with the interesting
/// element behind other type arguments, where a reader that lost count would name the wrong one.
/// </summary>
public static class Declared
{
	/// <summary>A <c>dynamic</c> element of a named tuple, with <c>object</c> beside it, which stays one.</summary>
	public static (int Id, dynamic Data, object Plain) Row() => (1, "ahoy", "plain");

	/// <summary><c>dynamic</c> itself, as a property.</summary>
	public static dynamic Anything => "anything";

	/// <summary>A field of a list of <c>dynamic</c>.</summary>
	public static readonly List<dynamic> Things = ["one", 22];

	/// <summary>A <c>volatile</c> field: the modifier has a flag of its own before the type's in <c>DynamicAttribute</c>.</summary>
	public static volatile List<dynamic> Shared = ["shared"];
	/// <summary>Names two levels down, behind another type argument and an array.</summary>
	public static Dictionary<string, (int X, (int Low, int High) Range)[]> Deep { get; } = new() { ["a"] = [(1, (2, 3))] };

	/// <summary>A tuple of more than seven elements, whose last ones .NET keeps in a nested tuple.</summary>
	public static (int A, int B, int C, int D, int E, int F, int G, dynamic H, int I) Long() => (1, 2, 3, 4, 5, 6, 7, "eight", 9);

	/// <summary>A nullable tuple with names.</summary>
	public static (int X, int Y)? Maybe(bool there) => there ? (3, 4) : null;

	/// <summary>An <c>out</c> parameter of a named tuple type, also what a try-call gives.</summary>
	public static bool TryFind(string key, [NotNullWhen(true)] out (int Row, string Text) found)
	{
		found = (7, key);
		return key.Length > 0;
	}

	/// <summary>An <c>out</c> parameter that is <c>dynamic</c>.</summary>
	public static bool TryAny(out dynamic value)
	{
		value = "any";
		return true;
	}

	/// <summary>A <c>ref object</c>, which a <c>dynamic</c> variable goes to and comes back from.</summary>
	public static void Twice(ref object value) => value = $"{value}{value}";

	/// <summary>A delegate whose parameter names its elements, which a lambda reads.</summary>
	public static int Apply(Func<(int Wide, int High), int> area) => area((3, 5));

	/// <summary>A task of a named tuple, which <c>await</c> gives.</summary>
	public static Task<(int Code, dynamic Body)> Fetch() => Task.FromResult((200, (dynamic)"body"));

	/// <summary>A generic method that puts its type argument in a named tuple.</summary>
	public static IEnumerable<(int Index, T Item)> Numbered<T>(this IEnumerable<T> source)
	{
		var i = 0;
		foreach (var item in source)
			yield return (i++, item);
	}
}
