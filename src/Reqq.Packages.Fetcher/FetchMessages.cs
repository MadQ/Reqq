using System.Text.Json.Serialization;

namespace Reqq.Packages;

// What Reqq.Packages asks its fetcher, on standard input, and what that answers, on standard output: one JSON value each. Compiled into both.
// Reqq.Packages keeps an answer as it is too.

/// <summary>What to fetch.</summary>
/// <param name="Framework">For which .NET: <c>net11.0</c>.</param>
/// <param name="Runtime">For which system: <c>win-x64</c>.</param>
/// <param name="Folder">The script's folder, from which upward a <c>nuget.config</c> counts.</param>
/// <param name="Work">An empty folder for NuGet's own files, which the caller deletes.</param>
/// <param name="Packages">The packages, by name and exact version.</param>
/// <param name="AllowedSources">Sources that may be used though the user's own configuration has none of them.</param>
sealed record FetchRequest(string Framework, string Runtime, string Folder, string Work, PackageName[] Packages, string[] AllowedSources);

/// <summary>A package and its version.</summary>
sealed record PackageName(string Id, string Version);

/// <summary>The answer: one of the first two, or the packages.</summary>
/// <param name="Unfamiliar">Sources that only a <c>nuget.config</c> of the script's names, and are not allowed: nothing was fetched.</param>
/// <param name="Errors">Why the packages can't be had.</param>
/// <param name="Packages">The packages, those needed too.</param>
sealed record FetchAnswer(string[] Unfamiliar, FetchError[] Errors, FetchedFiles[] Packages);

/// <param name="Id">Which package; null for all of them.</param>
/// <param name="Reason">Why it can't be had, as the end of a sentence without its period.</param>
sealed record FetchError(string? Id, string Reason);

/// <summary>One package that is there.</summary>
/// <param name="Id">Its name.</param>
/// <param name="Version">Its version.</param>
/// <param name="Source">Where it came from, when it was fetched.</param>
/// <param name="Hash">The hash of what is in it, as NuGet makes it.</param>
/// <param name="Files">The full paths of its libraries for this .NET and system.</param>
/// <param name="Natives">The full paths of its native files for this system.</param>
/// <param name="Needs">The names of the packages it needs itself.</param>
/// <param name="Vulnerabilities">What is known to be wrong with it: <c>high severity, https://…</c></param>
sealed record FetchedFiles(string Id, string Version, string Source, string Hash, string[] Files, string[] Natives, string[] Needs, string[] Vulnerabilities);

[JsonSerializable(typeof(FetchRequest))]
[JsonSerializable(typeof(FetchAnswer))]
sealed partial class FetchJson : JsonSerializerContext;
