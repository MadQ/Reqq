using System.Reflection;
using System.Text.Json;
using Reqq.Hosting;

namespace Reqq.LanguageServer;

/// <summary>
/// The packages of a project (<c>.rqproj</c>), which a <c>requires package</c> in a script of its names again (docs/design/packages.md, <i>In a project</i>): NuGet chose the versions already, and the script's
/// must be those. A build and an editor find them the same way.
/// </summary>
public static class ProjectPackages
{
	/// <summary>What NuGet's list of a project's packages is called.</summary>
	public const string List = "project.assets.json";

	/// <summary>The packages in the <see cref="List"/> at <paramref name="path"/>, each as <c>Dapper/2.1.35</c>.</summary>
	/// <exception cref="JsonException">It is no such list.</exception>
	public static IReadOnlySet<string> Read(string path)
	{
		using var assets = JsonDocument.Parse(File.ReadAllBytes(path));
		if (assets.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("libraries", out var libraries) || libraries.ValueKind != JsonValueKind.Object)
			throw new JsonException("it is no list of packages");
		// "libraries": { "Dapper/2.1.35": … }
		return libraries.EnumerateObject().Select(library => library.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Finds <paramref name="packages"/> among the <paramref name="files"/> a project references, and among those NuGet <paramref name="resolved"/> for it (<see cref="Read"/>): one that only needs others has no
	/// library that would tell of it.
	/// </summary>
	public static ScriptPackages Find(IReadOnlyList<RequiredPackage> packages, IReadOnlyList<string> files, IReadOnlySet<string> resolved, Func<string, Assembly> load)
	{
		List<PackageFiles> found = [];
		List<PackageProblem> problems = [];
		foreach (var package in packages)
		{
			// As in every folder of packages: <name>/<version>/lib/net11.0/Name.dll
			string[] own = [.. files.Where(file => file.Replace('\\', '/').Contains($"/{package.Id}/{package.Version}/", StringComparison.OrdinalIgnoreCase))];
			if (own.Length > 0 || resolved.Contains($"{package.Id}/{package.Version}"))
				found.Add(new(package.Id, package.Version, own));
			else
				problems.Add(PackageProblem.NotFound(package.Id, $"a project has its own packages, and this one has no PackageReference to version {package.Version} of it"));
		}

		return problems.Count > 0 ? new(problems) : new(found, load);
	}
}
