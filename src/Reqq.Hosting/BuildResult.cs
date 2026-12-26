using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Reqq.Programs;
using Reqq.Runtime;

namespace Reqq.Hosting;

/// <summary>What <see cref="ReqqEngine.Build"/> made of a script: a program, or the errors why not.</summary>
public sealed class BuildResult
{
	readonly string name;
	readonly (byte[] Program, byte[] Symbols)? built;

	/// <summary>The files of the script's libraries, by the path each gets in the program's folder.</summary>
	readonly IReadOnlyDictionary<string, string> libraries;

	internal BuildResult(IReadOnlyList<ScriptDiagnostic> diagnostics, string name, (byte[] Program, byte[] Symbols)? built, IReadOnlyDictionary<string, string>? libraries)
	{
		Diagnostics = diagnostics;
		this.name = name;
		this.built = built;
		this.libraries = libraries ?? new Dictionary<string, string>();
	}

	/// <summary>Every diagnostic the compiler reported, each with its place.</summary>
	public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; }

	/// <summary>Whether there is a program: <see langword="false"/> when the script has errors.</summary>
	public bool Built => built is not null;

	/// <summary>
	/// Writes the program's files to <paramref name="folder"/>, over those of an earlier build: the program, its
	/// <c>.pdb</c>, by which a debugger finds the script's lines and variables, and its <c>.runtimeconfig.json</c>, the libraries of Reqq's that it needs (two; four when it does something with a <c>dynamic</c>
	/// value; and seven, all that runs a script, when it has an <c>interpret</c> or a <c>trace ?</c>), and the script's own libraries, with what they need beside them. <c>dotnet main.dll</c> then runs it.
	/// </summary>
	/// <param name="folder">The folder, which is made if it is missing.</param>
	/// <returns>The full path of the program.</returns>
	/// <exception cref="ArgumentException"><paramref name="folder"/> is null or empty, or no path.</exception>
	/// <exception cref="InvalidOperationException">There is no program (<see cref="Built"/>), or Reqq's own libraries have no files to copy, as in a host published as a single file.</exception>
	/// <exception cref="IOException">A file can't be read or written.</exception>
	/// <exception cref="UnauthorizedAccessException">A file may not be read or written.</exception>
	public string WriteTo(string folder)
	{
		ArgumentException.ThrowIfNullOrEmpty(folder);
		if (built is not { } files)
			throw new InvalidOperationException("The script has errors, so there is no program to write.");
		folder = Path.GetFullPath(folder);
		Directory.CreateDirectory(folder);
		foreach (var own in ProgramLibraries.Own)
		{
			if (own.Location is not { Length: > 0 } file)
				throw new InvalidOperationException($"{own.GetName().Name} has no file of its own here, which a built program needs a copy of.");
			Copy(file, Path.GetFileName(file));
		}

		foreach (var (to, from) in libraries)
			Copy(from, to);
		File.WriteAllText(Path.Combine(folder, name + ".runtimeconfig.json"), RuntimeConfig());
		var program = Path.Combine(folder, name + ".dll");
		File.WriteAllBytes(Path.Combine(folder, name + ".pdb"), files.Symbols);
		File.WriteAllBytes(program, files.Program);
		return program;

		void Copy(string from, string to)
		{
			to = Path.Combine(folder, to);
			// A library that is in the program's folder already is the one to run with.
			if (Path.GetFullPath(from).Equals(to, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
				return;
			Directory.CreateDirectory(Path.GetDirectoryName(to)!);
			File.Copy(from, to, overwrite: true);
		}
	}

	/// <summary>
	/// Which .NET the program runs on: this process's, as the script was compiled against its types. Any patch of it does, but
	/// for a preview, whose own version it is, as an earlier one may lack something.
	/// </summary>
	static string RuntimeConfig()
	{
		var version = RuntimeInformation.FrameworkDescription.Split(' ')[^1].Split('+')[0];
		var framework = Environment.Version.ToString(2);
		return $$"""
			{
			  "runtimeOptions": {
			    "tfm": "net{{framework}}",
			    "framework": {
			      "name": "Microsoft.NETCore.App",
			      "version": "{{(version.Contains('-') ? version : framework + ".0")}}"
			    }
			  }
			}

			""";
	}
}

/// <summary>The files a built program needs for its script's libraries.</summary>
static class ProgramLibraries
{
	/// <summary>What every program needs of Reqq's.</summary>
	public static readonly System.Reflection.Assembly[] Own = [typeof(ReqqValue).Assembly, typeof(BuiltScript).Assembly];

	/// <summary>
	/// The files for a program called <paramref name="name"/> with <paramref name="libraries"/>, and with those that
	/// <paramref name="image"/>, its bytes, refers to besides, as a host can grant a type of any it has loaded: each library, by its own name, by which .NET
	/// looks for it, and what is beside it that it needs: other libraries, native ones, and its translated texts. By the path in the
	/// program's folder. Those called one of <paramref name="referenced"/> are among <paramref name="libraries"/>, and a copy beside another is not used.
	/// <paramref name="clash"/> says why they can't be together, or is null.
	/// </summary>
	public static Dictionary<string, string> Find(string name, byte[]? image, IEnumerable<string> libraries, IReadOnlySet<string> referenced, out string? clash)
	{
		var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		clash = null;
		var open = new Queue<string>(libraries);
		// The newest release seen of each version: it only gets newer, so the search starts again a limited number of times.
		var newest = new Dictionary<(string Library, Version Version), string>();
		var referredAdded = false;
		while (open.TryDequeue(out var file) || AddReferred() && open.TryDequeue(out file))
		{
			if (file.Length == 0)
			{
				clash = "one of its libraries was not loaded from a file, so there is nothing to copy";
				continue;
			}

			using var pe = new PEReader(File.OpenRead(file));
			var metadata = pe.GetMetadataReader();
			var library = metadata.GetString(metadata.GetAssemblyDefinition().Name);
			var version = metadata.GetAssemblyDefinition().Version;
			var target = library + ".dll";
			if (newest.TryGetValue((library, version), out var newer) && newer != file)
			{
				open.Enqueue(newer);
				continue;
			}

			if (files.TryGetValue(target, out var other))
			{
				// Two libraries in folders of their own may each have a copy of a third beside them.
				// Releases of one often have one version for .NET, and differ in the file's: then the newest, which does what the older do.
				// The search starts again with it, as what the older one needs must not stay.
				if (VersionOf(other) == version && FileVersion(metadata) > FileVersionOf(other))
				{
					newest[(library, version)] = file;
					files.Clear();
					clash = null;
					open = new(libraries);
					referredAdded = false;
					continue;
				}

				if (VersionOf(other) != version)
					clash = $"it needs two versions of the library '{library}', '{other}' and '{file}'";
				continue;
			}

			if (library.Equals(name, StringComparison.OrdinalIgnoreCase))
				clash = $"the program and its library '{file}' would have one name, '{library}'";
			files[target] = file;

			var folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
			foreach (var handle in metadata.AssemblyReferences)
			{
				var needed = metadata.GetString(metadata.GetAssemblyReference(handle).Name);
				var beside = Path.Combine(folder, needed + ".dll");
				if (File.Exists(beside) && !IsThere(needed) && !referenced.Contains(needed))
					open.Enqueue(beside);
			}

			for (var row = 1; row <= metadata.GetTableRowCount(TableIndex.ModuleRef); row++)
			{
				var native = metadata.GetString(metadata.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name);
				// A name, not a path: as .NET looks for it, on each system.
				if (native.Length > 0 && native == Path.GetFileName(native))
					foreach (var spelling in (string[])[native, native + ".dll", native + ".so", $"lib{native}.so", native + ".dylib", $"lib{native}.dylib"])
						if (File.Exists(Path.Combine(folder, spelling)))
							files[spelling] = Path.Combine(folder, spelling);
			}

			foreach (var culture in Directory.EnumerateDirectories(folder))
				if (Path.Combine(culture, library + ".resources.dll") is var texts && File.Exists(texts))
					files[Path.Combine(Path.GetFileName(culture), library + ".resources.dll")] = texts;
		}

		// 'main.dll' may not be called 'Reqq.Runtime.dll' either.
		if (Own.Any(own => own.GetName().Name!.Equals(name, StringComparison.OrdinalIgnoreCase)))
			clash = $"'{name}' is the name of a library that every program needs";
		return files;

		// Once the script's own libraries are there: what else its code refers to, from where this process has it. False when that was done.
		bool AddReferred()
		{
			if (image is null || referredAdded)
				return false;
			referredAdded = true;
			using var pe = new PEReader(new MemoryStream(image));
			var metadata = pe.GetMetadataReader();
			foreach (var handle in metadata.AssemblyReferences)
			{
				var referred = metadata.GetString(metadata.GetAssemblyReference(handle).Name);
				var version = metadata.GetAssemblyReference(handle).Version;
				// Another version of it, that a library has beside it, is not the one the script was bound to: it is told above, as a clash.
				if (!IsThere(referred) && !(files.TryGetValue(referred + ".dll", out var file) && VersionOf(file) == version))
					open.Enqueue(AppDomain.CurrentDomain.GetAssemblies()
						.FirstOrDefault(loaded => !loaded.IsDynamic && loaded.GetName() is var own && own.Name == referred && own.Version == version && loaded.Location.Length > 0)?.Location ?? "");
			}

			return open.Count > 0;
		}
	}

	static Version? VersionOf(string file) => System.Reflection.AssemblyName.GetAssemblyName(file).Version;

	static Version FileVersionOf(string file)
	{
		using var pe = new PEReader(File.OpenRead(file));
		return FileVersion(pe.GetMetadataReader());
	}

	/// <summary>The version in a library's <c>AssemblyFileVersion</c>, from its metadata, as it is the same on every system there; 0.0 for none.</summary>
	static Version FileVersion(MetadataReader metadata)
	{
		foreach (var handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
		{
			var attribute = metadata.GetCustomAttribute(handle);
			if (attribute.Constructor.Kind != HandleKind.MemberReference
				|| metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is not { Kind: HandleKind.TypeReference } type
				|| !metadata.StringComparer.Equals(metadata.GetTypeReference((TypeReferenceHandle)type).Name, nameof(System.Reflection.AssemblyFileVersionAttribute)))
				continue;
			var value = metadata.GetBlobReader(attribute.Value);
			value.ReadUInt16(); // every attribute's value starts with a 1
			// It is any text: '1.10.0-beta' too.
			if (Version.TryParse(value.ReadSerializedString()?.Split('-', '+', ' ')[0], out var version))
				return version;
		}

		return new Version();
	}

	/// <summary>Whether every program has the library <paramref name="name"/> anyway: one of .NET's, or of Reqq's two.</summary>
	static bool IsThere(string name) =>
		Own.Any(own => own.GetName().Name == name) || File.Exists(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), name + ".dll"));
}
