using System.Reflection;

namespace Reqq.Semantics.Symbols;

/// <summary>
/// Finds the .NET library that <paramref name="name"/>, in a <c>requires library</c> of the file at <paramref name="requiredBy"/>,
/// names (.NET interop §1, <i>Libraries of a script's own</i>); null when there is none.
/// </summary>
public delegate LibraryAnswer? LibraryLookup(string name, string requiredBy);

/// <summary>What a <see cref="LibraryLookup"/> found.</summary>
/// <param name="Assembly">The library, loaded; null when it is refused.</param>
/// <param name="Refused">Why the library is not loaded (RQ0055), when the host refuses it.</param>
public readonly record struct LibraryAnswer(Assembly? Assembly, string? Refused = null);

/// <summary>One question a program asked its <see cref="LibraryLookup"/>, and the answer, which a cache can ask again to see whether it changed.</summary>
/// <param name="Name">The name in the <c>requires library</c>.</param>
/// <param name="RequiredBy">The path of the file it is in.</param>
/// <param name="Found">What the lookup found; null for nothing.</param>
public readonly record struct LibraryLoad(string Name, string RequiredBy, LibraryAnswer? Found);
