using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reqq.Hosting;

namespace Reqq.Packages;

/// <summary>
/// Gets the NuGet packages that scripts require, for <see cref="ReqqEngine.Packages"/>: <c>engine.Packages = new PackageFetcher().Resolve</c>.
/// </summary>
/// <remarks>
/// <para>
/// It fetches them as <c>dotnet restore</c> does, with NuGet's own code and the user's NuGet configuration, into the folder where .NET programs share
/// their packages, and needs no .NET SDK. Fetching runs nothing of a package.
/// </para>
/// <para>
/// A package's code is not in the sandbox: a script that may load one of its choice can do whatever the process can. Use it for scripts you
/// trust, or decide with <see cref="Refuse"/> and <see cref="RefuseToFetch"/>.
/// </para>
/// </remarks>
public sealed class PackageFetcher
{
	readonly string? kept;
	readonly string folder;
	readonly Dictionary<string, (FetchAnswer Found, ScriptPackages Packages)> known = [];

	// An engine's runs may overlap. What is asked for twice at once is fetched once.
	readonly Lock gate = new();

	/// <summary>Makes a fetcher for the scripts of a folder.</summary>
	/// <param name="folder">The folder from which upward a <c>nuget.config</c> counts, beside the user's own. Null, the default, for the current one.</param>
	/// <param name="kept">
	/// A folder where it keeps what it found, so that it needs NuGet only once for the same packages. It is made when it is not there. Null, the default, for none:
	/// then each new fetcher asks NuGet again, which fetches nothing twice.
	/// </param>
	public PackageFetcher(string? folder = null, string? kept = null)
	{
		this.folder = Path.GetFullPath(folder ?? Directory.GetCurrentDirectory());
		this.kept = kept is null ? null : Path.GetFullPath(kept);
	}

	/// <summary>Why a script may not load a package that was fetched, as the end of a sentence without its period; null when it may. Null, the default, refuses none.</summary>
	public Func<FetchedPackage, string?>? Refuse { get; init; }

	/// <summary>Why a package may not even be fetched, in the same way. It is asked only when something has to be fetched. Null, the default, refuses none.</summary>
	public Func<RequiredPackage, string?>? RefuseToFetch { get; init; }

	/// <summary>
	/// Whether packages may come from these sources, which are not the user's own: only a <c>nuget.config</c> of the scripts' folder, or above it, names them. What comes
	/// from them stays in the folder that the user's other programs take their packages from. Null, the default, allows none.
	/// </summary>
	public Func<IReadOnlyList<string>, bool>? AllowSources { get; init; }

	/// <summary>Called before something is fetched, which can take a while.</summary>
	public Action<IReadOnlyList<RequiredPackage>>? Fetching { get; init; }

	/// <summary>Stops a fetch, which then throws an <see cref="OperationCanceledException"/>.</summary>
	public CancellationToken Cancellation { get; set; }

	/// <summary>Finds <paramref name="packages"/>, and fetches what is not there: a <see cref="PackageResolver"/>.</summary>
	/// <param name="packages">The packages a script requires.</param>
	/// <exception cref="OperationCanceledException"><see cref="Cancellation"/> stopped it.</exception>
	public ScriptPackages Resolve(IReadOnlyList<RequiredPackage> packages)
	{
		ArgumentNullException.ThrowIfNull(packages);
		lock (gate)
		{
			var key = Key(packages);
			if (!known.TryGetValue(key, out var result))
			{
				var found = Read(key);
				if (found is null)
				{
					if (Problems(packages, RefuseToFetch) is { } unwanted)
						return unwanted;
					Fetching?.Invoke(packages);
					found = Fetch(packages, []);
					if (found.Unfamiliar is { Length: > 0 } sources)
					{
						if (AllowSources?.Invoke(sources) != true)
							return new(packages.Select(package => PackageProblem.Refuse(package.Id, $"packages may come from {string.Join(" and ", sources)}, which only a nuget.config beside the script or above it names, and it was not allowed")));
						found = Fetch(packages, sources);
					}

					if (found.Errors.Length > 0)
						return new(found.Errors.Select(error => PackageProblem.NotFound(packages.FirstOrDefault(p => p.Id.Equals(error.Id, StringComparison.OrdinalIgnoreCase))?.Id ?? packages[0].Id,
							error.Id is null || packages.Any(p => p.Id.Equals(error.Id, StringComparison.OrdinalIgnoreCase)) ? error.Reason : $"it needs the package '{error.Id}': {error.Reason}")));
					Keep(key, found);
				}

				known[key] = result = (found, FilesOf(packages, found));
			}

			return Problems(packages, Refuse is null ? null : package => Refuse(Describe(package, result.Found))) ?? result.Packages;
		}
	}

	/// <summary>
	/// Finds <paramref name="packages"/> as an earlier <see cref="Resolve"/> did, of another fetcher too, in the folder where they keep that: null when nothing is there. It fetches and asks nothing, <see cref="Refuse"/> neither: for one
	/// that looks at a script and does not run it, as an editor does.
	/// </summary>
	/// <param name="packages">The packages a script requires.</param>
	public ScriptPackages? Find(IReadOnlyList<RequiredPackage> packages)
	{
		ArgumentNullException.ThrowIfNull(packages);
		return Read(Key(packages)) is { } found ? FilesOf(packages, found) : null;
	}

	static ScriptPackages FilesOf(IReadOnlyList<RequiredPackage> packages, FetchAnswer found) =>
		new(found.Packages.Select(p => new PackageFiles(p.Id, p.Version, packages.Any(own => own.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase)) ? LibrariesOf(p, found) : p.Files, p.Natives)));

	static ScriptPackages? Problems(IReadOnlyList<RequiredPackage> packages, Func<RequiredPackage, string?>? refuse)
	{
		if (refuse is null)
			return null;
		List<PackageProblem> problems = [];
		foreach (var package in packages)
			if (refuse(package) is { } reason)
				problems.Add(PackageProblem.Refuse(package.Id, reason));
		return problems.Count > 0 ? new(problems) : null;
	}

	/// <summary>
	/// The libraries a script gets with <paramref name="package"/>, which it requires. One that has none is only a name for those it needs, as <c>Microsoft.Data.Sqlite</c> is for
	/// <c>Microsoft.Data.Sqlite.Core</c>: then theirs.
	/// </summary>
	static IEnumerable<string> LibrariesOf(FetchedFiles package, FetchAnswer found)
	{
		List<FetchedFiles> open = [package];
		for (var i = 0; i < open.Count; i++)
			if (open[i].Files.Length == 0)
				open.AddRange(found.Packages.Where(p => open[i].Needs.Contains(p.Id, StringComparer.OrdinalIgnoreCase) && !open.Contains(p)).ToArray()); // it looks into the list it adds to
		return open.SelectMany(p => p.Files);
	}

	static FetchedPackage Describe(RequiredPackage package, FetchAnswer found)
	{
		var byId = found.Packages.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
		List<FetchedFiles> all = [byId[package.Id]];
		for (var i = 0; i < all.Count; i++)
			foreach (var needed in all[i].Needs)
				// None for one that .NET has itself, which NuGet leaves out.
				if (byId.TryGetValue(needed, out var other) && !all.Contains(other))
					all.Add(other);
		var content = string.Join('\n', all.Select(p => $"{p.Id}@{p.Version}:{p.Hash}".ToLowerInvariant()).Order(StringComparer.Ordinal));
		return new()
		{
			Id = all[0].Id, Version = all[0].Version, Source = all[0].Source, Fingerprint = Hash(content),
			Needs = [.. all.Skip(1).Select(p => $"{p.Id} {p.Version}")],
			Vulnerabilities = [.. all.SelectMany(p => p.Vulnerabilities.Select(known => $"{p.Id} {p.Version}: {known}"))],
		};
	}

	static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

	static string Framework => $"net{Environment.Version.Major}.{Environment.Version.Minor}";

	/// <summary>What an answer depends on: the packages, this .NET, and the configuration that the scripts' folder has.</summary>
	string Key(IReadOnlyList<RequiredPackage> packages)
	{
		// The number is of what a kept answer has: another version of this library must not read one that lacks something.
		var key = new StringBuilder($"2 {Framework} {RuntimeInformation.RuntimeIdentifier}\n");
		foreach (var package in packages.Select(p => $"{p.Id}@{p.Version}".ToLowerInvariant()).Order(StringComparer.Ordinal))
			key.Append(package).Append('\n');
		for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
			foreach (var name in (ReadOnlySpan<string>)(OperatingSystem.IsWindows() ? ["nuget.config"] : ["nuget.config", "NuGet.config", "NuGet.Config"]))
				if (new FileInfo(Path.Combine(at, name)) is { Exists: true } file)
					key.Append($"{file.FullName} {file.LastWriteTimeUtc.Ticks} {file.Length}\n");
		return Hash(key.ToString());
	}

	/// <summary>What was found before; null for nothing, or when a file of it is gone.</summary>
	FetchAnswer? Read(string key)
	{
		if (kept is null)
			return null;
		try
		{
			using var file = File.OpenRead(Path.Combine(kept, key + ".json"));
			return JsonSerializer.Deserialize(file, FetchJson.Default.FetchAnswer) is { Packages.Length: > 0 } answer && answer.Packages.All(p => p.Files.Concat(p.Natives).All(File.Exists)) ? answer : null;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	void Keep(string key, FetchAnswer answer)
	{
		if (kept is null)
			return;
		try
		{
			Directory.CreateDirectory(kept);
			// Whole or not at all, for another process that reads it now.
			var written = Path.Combine(kept, Path.GetRandomFileName());
			File.WriteAllBytes(written, JsonSerializer.SerializeToUtf8Bytes(answer, FetchJson.Default.FetchAnswer));
			File.Move(written, Path.Combine(kept, key + ".json"), overwrite: true);
			// Of scripts that are gone, or have other packages now. One that is still wanted costs one more question to NuGet.
			foreach (var old in new DirectoryInfo(kept).EnumerateFiles().Where(file => file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-180)))
				old.Delete();
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Then NuGet is asked again the next time.
		}
	}

	FetchAnswer Fetch(IReadOnlyList<RequiredPackage> packages, string[] allowed)
	{
		Cancellation.ThrowIfCancellationRequested();
		// Beside this library. A program in one file has no such folder.
		var place = Path.Combine(Path.GetDirectoryName(typeof(PackageFetcher).Assembly.Location) is { Length: > 0 } beside ? beside : AppContext.BaseDirectory, "nuget");
		var fetcher = Path.Combine(place, "reqq-fetch.dll");
		if (!File.Exists(fetcher))
			return Failed($"what fetches packages is missing: '{fetcher}'");
		// <dotnet>/shared/Microsoft.NETCore.App/<version>/
		var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
		if (!File.Exists(dotnet))
			return Failed("fetching packages needs an installed .NET, and this program brings its own");

		var work = Directory.CreateTempSubdirectory("reqq-").FullName;
		try
		{
			using var process = new Process
			{
				StartInfo = new(dotnet, ["exec", fetcher])
				{
					RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
					// NuGet reads a nuget.config of the current folder too, for a proxy: not the script's.
					CreateNoWindow = true, WorkingDirectory = place,
				},
			};
			process.Start();
			using var stop = Cancellation.Register(static state =>
			{
				try
				{
					((Process)state!).Kill(entireProcessTree: true);
				}
				catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException)
				{
					// It ended by itself.
				}
			}, process);
			var errors = process.StandardError.ReadToEndAsync();
			string text;
			try
			{
				using (process.StandardInput)
					process.StandardInput.Write(JsonSerializer.Serialize(new FetchRequest(Framework, RuntimeInformation.RuntimeIdentifier, folder, work, [.. packages.Select(p => new PackageName(p.Id, p.Version))], allowed), FetchJson.Default.FetchRequest));
				text = process.StandardOutput.ReadToEnd();
			}
			catch (IOException)
			{
				text = ""; // It ended before it had read the question.
			}

			process.WaitForExit();
			if (text.Length > 0 && process.ExitCode == 0)
				return JsonSerializer.Deserialize(text, FetchJson.Default.FetchAnswer)!;
			// Outside Windows a Ctrl+C ends it too, and maybe before this process is told of it.
			Cancellation.WaitHandle.WaitOne(500);
			Cancellation.ThrowIfCancellationRequested();
			return Failed($"what fetches packages failed ({errors.Result.Split('\n')[0].Trim().TrimEnd('.')})");
		}
		catch (Win32Exception e)
		{
			return Failed($"'{dotnet}' can't be started ({e.Message.TrimEnd('.')})");
		}
		finally
		{
			try
			{
				Directory.Delete(work, recursive: true);
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				// It is among the temporary files.
			}
		}

		static FetchAnswer Failed(string reason) => new([], [new(null, reason)], []);
	}
}
