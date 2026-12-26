using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NuGet.Commands;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Credentials;
using NuGet.Frameworks;
using NuGet.LibraryModel;
using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.ProjectModel;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;
using Reqq.Packages;

// Fetches what the request on standard input names, as 'dotnet restore' would for a project with these packages, and answers on standard
// output (FetchMessages.cs). Nothing of a package runs.
using var output = Console.OpenStandardOutput();
Console.SetOut(Console.Error);
var request = JsonSerializer.Deserialize(Console.OpenStandardInput(), FetchJson.Default.FetchRequest)!;
FetchAnswer answer;
try
{
	answer = await Fetching.Fetch(request);
}
catch (Exception e) when (e is NuGetConfigurationException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NuGetProtocolException or AggregateException)
{
	answer = new([], [new(null, Fetching.FirstLine((e as AggregateException)?.InnerException?.Message ?? e.Message))], []);
}

JsonSerializer.Serialize(output, answer, FetchJson.Default.FetchAnswer);

static partial class Fetching
{
	const string NuGetOrg = "https://api.nuget.org/v3/index.json";

	[GeneratedRegex(@"known (\w+) severity vulnerability, (\S+)")]
	private static partial Regex Vulnerability();

	public static async Task<FetchAnswer> Fetch(FetchRequest request)
	{
		var settings = Settings.LoadDefaultSettings(request.Folder);
		// Without the files of the script's folder and those above it, which can be a stranger's: these may name sources, and nothing else that lasts,
		// such as where packages are kept.
		var own = Settings.LoadDefaultSettings(root: null);
		var provider = new PackageSourceProvider(settings);
		var sources = SettingsUtility.GetEnabledSources(settings).ToList();
		if (sources.Count == 0)
			return Failed(null, "NuGet's configuration has no source of packages that is enabled");
		HashSet<string> familiar = new([NuGetOrg, .. SettingsUtility.GetEnabledSources(own).Select(source => source.Source), .. new PackageSourceProvider(own).LoadAuditSources().Select(source => source.Source), .. request.AllowedSources], StringComparer.OrdinalIgnoreCase);
		string[] unfamiliar = [.. sources.Concat(provider.LoadAuditSources().Where(source => source.IsEnabled)).Select(source => source.Source).Where(source => !familiar.Contains(source)).Distinct(StringComparer.OrdinalIgnoreCase)];
		if (unfamiliar.Length > 0)
			return new(unfamiliar, [], []);

		// Private feeds: what signs in to them for 'dotnet restore' does so here, but asks nothing.
		var log = new Messages();
		DefaultCredentialServiceUtility.SetupDefaultCredentialService(log, nonInteractive: true);

		const string name = "script";
		var framework = NuGetFramework.Parse(request.Framework);
		var kept = SettingsUtility.GetGlobalPackagesFolder(own);
		var fallback = SettingsUtility.GetFallbackPackageFolders(own);
		var graph = Path.Combine(request.Work, "runtime.json");
		File.WriteAllText(graph, RuntimeGraph(request.Runtime));
		var project = Path.Combine(request.Work, name + ".csproj");
		var spec = new PackageSpec([new TargetFrameworkInformation
		{
			FrameworkName = framework, TargetAlias = request.Framework, RuntimeIdentifierGraphPath = graph,
			Dependencies = [.. request.Packages.Select(p => new LibraryDependency { LibraryRange = new(p.Id, VersionRange.Parse($"[{p.Version}]"), LibraryDependencyTarget.Package) })],
		}])
		{
			Name = name, FilePath = project, RuntimeGraph = new([new NuGet.RuntimeModel.RuntimeDescription(request.Runtime)]),
			RestoreMetadata = new()
			{
				ProjectStyle = ProjectStyle.PackageReference, ProjectName = name, ProjectUniqueName = name, ProjectPath = project, OutputPath = request.Work,
				PackagesPath = kept, FallbackFolders = [.. fallback], ConfigFilePaths = settings.GetConfigFilePaths(), OriginalTargetFrameworks = [request.Framework], Sources = sources,
				TargetFrameworks = { new(framework) { TargetAlias = request.Framework } },
				RestoreAuditProperties = new() { EnableAudit = "true", AuditLevel = "low", AuditMode = "all" },
			},
		};
		var all = new DependencyGraphSpec();
		all.AddProject(spec);
		all.AddRestore(name);
		using var cache = new SourceCacheContext();
		var results = await RestoreRunner.RunAsync(new RestoreArgs
		{
			CacheContext = cache, Log = log, GlobalPackagesFolder = kept, CachingSourceProvider = new(provider),
			PreLoadedRequestProviders = [new DependencyGraphSpecRequestProvider(new RestoreCommandProvidersCache(), all)],
		});
		if (!results.All(result => result.Success))
		{
			FetchError[] errors = [.. log.All.Where(m => m.Level == LogLevel.Error).DistinctBy(m => (m.Code, m.LibraryId)).Select(Error)];
			return new([], errors.Length > 0 ? errors : [new(null, "NuGet failed and did not say why")], []);
		}

		var assets = new LockFileFormat().Read(Path.Combine(request.Work, LockFileFormat.AssetsFileName));
		var target = assets.Targets.First(t => t.RuntimeIdentifier == request.Runtime);
		List<FetchError> problems = [];
		List<FetchedFiles> packages = [];
		foreach (var library in target.Libraries)
		{
			var file = assets.GetLibrary(library.Name, library.Version)!;
			var folder = fallback.Prepend(kept).Select(root => Path.GetFullPath(file.Path!, root)).First(Directory.Exists);
			var metadata = Path.Combine(folder, PackagingCoreConstants.NupkgMetadataFileExtension);
			string[] files = [.. Real(library.RuntimeAssemblies).Select(path => Path.GetFullPath(path, folder))];
			var wanted = Array.Find(request.Packages, p => p.Id.Equals(library.Name, StringComparison.OrdinalIgnoreCase));
			// None for this system is no error: a package may need its native code on another one only.
			string[] natives = [.. Real(library.NativeLibraries).Select(path => Path.GetFullPath(path, folder))];
			if (wanted is not null && files.Length == 0 && natives.Length == 0 && library.Dependencies.Count == 0)
				problems.Add(new(wanted.Id, $"it has no library for .NET {framework.Version.Major}"));
			// NuGet takes the version a project asks for, and only warns (NU1605).
			foreach (var needed in library.Dependencies)
				if (Array.Find(request.Packages, p => p.Id.Equals(needed.Id, StringComparison.OrdinalIgnoreCase)) is { } asked && needed.VersionRange is { HasLowerBound: true } range && NuGetVersion.Parse(asked.Version) < range.MinVersion)
					problems.Add(new(asked.Id, $"{asked.Version} is too old for the package '{library.Name}' {library.Version}, which needs {range.MinVersion} or newer"));
			packages.Add(new(library.Name!, library.Version!.ToNormalizedString(), File.Exists(metadata) ? NupkgMetadataFileFormat.Read(metadata).Source ?? "" : "", file.Sha512 ?? "", files, natives,
				[.. library.Dependencies.Select(needed => needed.Id)],
				[.. log.All.Where(m => library.Name!.Equals(m.LibraryId, StringComparison.OrdinalIgnoreCase)).Select(m => Vulnerability().Match(m.Message)).Where(found => found.Success)
					.Select(found => $"{found.Groups[1].Value} severity, {found.Groups[2].Value.TrimEnd('.')}").Distinct()]));
		}

		return problems.Count > 0 ? new([], [.. problems], []) : new([], [], [.. packages]);
	}

	static FetchAnswer Failed(string? id, string reason) => new([], [new(id, reason)], []);

	/// <summary>Without <c>_._</c>, by which a package says that it has nothing for this .NET as .NET has it all.</summary>
	static IEnumerable<string> Real(IEnumerable<LockFileItem> items) => items.Select(item => item.Path).Where(path => !path.EndsWith("_._", StringComparison.Ordinal));

	static FetchError Error(IRestoreLogMessage message) => new(message.LibraryId, message.Code switch
	{
		NuGetLogCode.NU1101 => "no source has a package of that name",
		NuGetLogCode.NU1102 => "no source has that version of it",
		NuGetLogCode.NU1301 => $"a source of packages does not answer ({FirstLine(message.Message)})",
		_ => FirstLine(message.Message),
	});

	public static string FirstLine(string message) => message.Split('\n')[0].Trim().TrimEnd('.', ':');

	/// <summary>
	/// Which systems' files are good for <paramref name="runtime"/> too: <c>win-x64</c> takes those for <c>win</c>. The .NET SDK has a list of all,
	/// which is not there without an SDK, and this is what it says of the systems .NET itself is made for.
	/// </summary>
	static string RuntimeGraph(string runtime)
	{
		var dash = runtime.LastIndexOf('-');
		var (system, processor) = dash < 0 ? (runtime, "") : (runtime[..dash], runtime[dash..]);
		// A .NET that was not built by Microsoft can name the version too, and a Linux distribution's own names the distribution: freebsd.14, ubuntu.24.04, alpine.3.22.
		var family = system.Split('.')[0];
		string[] broaderOnes = family switch
		{
			"win" => ["win"],
			"unix" => ["unix"],
			"osx" or "freebsd" or "openbsd" or "netbsd" or "illumos" or "solaris" or "haiku" => [family, "unix"],
			"alpine" => ["linux-musl", "linux", "unix"],
			_ => ["linux", "unix"],
		};
		string[] systems = [.. broaderOnes.Prepend(system).Distinct()];
		// Each imports the next broader system for the same processor, and itself for any.
		var json = new StringBuilder("""{"runtimes":{"base":{},"any":{"#import":["base"]}""");
		for (var i = 0; i < systems.Length; i++)
		{
			var broader = i + 1 < systems.Length ? systems[i + 1] : null;
			json.Append($$""","{{systems[i]}}":{"#import":["{{broader ?? "any"}}"]}""");
			if (processor.Length > 0)
				json.Append($$""","{{systems[i]}}{{processor}}":{"#import":["{{systems[i]}}"{{(broader is null ? "" : $",\"{broader}{processor}\"")}}]}""");
		}

		return json.Append("}}").ToString();
	}

	/// <summary>Keeps what NuGet says, some of it from threads of its own.</summary>
	sealed class Messages : LoggerBase
	{
		public ConcurrentQueue<IRestoreLogMessage> All { get; } = [];

		public override void Log(ILogMessage message)
		{
			if (message.Level >= LogLevel.Warning)
				All.Enqueue(message as IRestoreLogMessage ?? new RestoreLogMessage(message.Level, message.Code, message.Message));
		}

		public override Task LogAsync(ILogMessage message)
		{
			Log(message);
			return Task.CompletedTask;
		}
	}
}
