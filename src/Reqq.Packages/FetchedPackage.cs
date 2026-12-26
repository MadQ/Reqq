namespace Reqq.Packages;

/// <summary>A NuGet package that a script requires, once its files are on this computer.</summary>
public sealed class FetchedPackage
{
	/// <summary>The package's name, as its author writes it.</summary>
	public required string Id { get; init; }

	/// <summary>Its version.</summary>
	public required string Version { get; init; }

	/// <summary>The source it came from when it was fetched, a URL or a folder; empty when that is not known.</summary>
	public required string Source { get; init; }

	/// <summary>What is in it, and in all that it needs, as a hash: the same for the same packages, in the same versions, with the same content.</summary>
	public required string Fingerprint { get; init; }

	/// <summary>The other packages it needs, and those that these need, each with its version: <c>SQLitePCLRaw.core 2.1.11</c>.</summary>
	public required IReadOnlyList<string> Needs { get; init; }

	/// <summary>The known vulnerabilities of it and of what it needs, as of when it was fetched: which package, how severe, and where to read about it.</summary>
	public required IReadOnlyList<string> Vulnerabilities { get; init; }
}
