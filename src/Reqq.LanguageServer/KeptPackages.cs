using Reqq.Hosting;

namespace Reqq.LanguageServer;

/// <summary>What is known of the packages that runs of scripts have fetched, so that an editor can show their types without fetching anything.</summary>
/// <param name="Folder">The folder where it is kept, which need not be there yet: once a file comes into it, scripts whose packages were missing are checked again.</param>
/// <param name="Find">Finds the packages of the script at a path, or null when they were not fetched. The path is <c>""</c> for a document that is no file.</param>
public sealed record KeptPackages(string Folder, Func<string, IReadOnlyList<RequiredPackage>, ScriptPackages?> Find);
