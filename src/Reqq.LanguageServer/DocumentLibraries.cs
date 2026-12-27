using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Reqq.Hosting;

namespace Reqq.LanguageServer;

/// <summary>
/// The .NET libraries one document requires, loaded to be looked at: a script is checked against their types, and none of their
/// code runs.
/// </summary>
/// <remarks>
/// <para>
/// Each is read into memory, and its code taken out there (<see cref="WithoutCode"/>). So nobody has to be asked whether it may be loaded, the
/// file is not locked and can be built again while the editor is open, and a file that changed is loaded again.
/// </para>
/// <para>
/// A load context holds one library of a name, so each document has a context of its own: another document may use another version. An
/// abandoned one is unloaded, once nothing remembers a type of it.
/// </para>
/// <para>
/// <c>reqq --build</c> looks at a script's libraries through one too, as building runs nothing of theirs.
/// </para>
/// </remarks>
public sealed class DocumentLibraries
{
	AssemblyLoadContext? context;

	/// <summary>
	/// The files, by their full paths, that a program references, each called as its library is. Where a library needs one of these, it gets that one
	/// and not a copy beside itself, which can be of another version. Other files than before make it forget every library.
	/// </summary>
	public IReadOnlyList<string> References
	{
		get;
		set
		{
			if (field.SequenceEqual(value, FileUris.Paths))
				return;
			Forget();
			field = value;
			referenced = value.DistinctBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase).ToDictionary(file => Path.GetFileNameWithoutExtension(file)!, StringComparer.OrdinalIgnoreCase);
		}
	} = [];

	Dictionary<string, string> referenced = [];

	/// <summary>The libraries loaded into <see cref="context"/>, those that the script's own need among them, by their full paths.</summary>
	readonly Dictionary<string, Assembly> loaded = new(FileUris.Paths);

	/// <summary>What each file looked for was then, those that were not there too.</summary>
	readonly FileStamps files = new();

	/// <summary>What <see cref="Load"/> was asked for since the last <see cref="Forget"/>, and since the last <see cref="Refresh"/>, each path once and in order.</summary>
	readonly List<string> ever = [], now = [];

	/// <summary>
	/// Whether a library loaded for an earlier text of the document may be in the way of one this text requires, or needs: another version of
	/// it, say, whose path was changed in the script. After a <see cref="Forget"/> the answer is for the text as it is.
	/// </summary>
	/// <remarks>Which of two of a name is loaded depends on what was asked for and in which order, and on what could be read, which <see cref="files"/> knows.</remarks>
	public bool IsInTheWay => !ever.SequenceEqual(now, FileUris.Paths);

	/// <summary>Forgets every library when a file of one has changed, one that could not be loaded too; whether it did. To be called before the document is looked at.</summary>
	public bool Refresh()
	{
		now.Clear();
		if (!HaveChanged([]))
			return false;
		Forget();
		return true;
	}

	/// <summary>Whether the file of a library is another now, or there. See <see cref="FileStamps.HaveChanged"/>.</summary>
	internal bool HaveChanged(Dictionary<string, (DateTime, long)> now) => files.HaveChanged(now);

	/// <summary>The libraries of <see cref="References"/>, but for those that are not there, or are none: what is wrong with one, a build says.</summary>
	internal IReadOnlyList<ScriptLibrary> LoadReferences()
	{
		List<ScriptLibrary> libraries = [];
		foreach (var path in References)
			try
			{
				files.Note(path);
				if (File.Exists(path))
					libraries.Add(new(Load(path)) { File = path });
			}
			catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
			{
				// As if it were not there.
			}

		return libraries;
	}

	public void Forget()
	{
		context?.Unload();
		context = null;
		loaded.Clear();
		files.Clear();
		ever.Clear();
		now.Clear();
	}

	/// <summary>The library at the full path <paramref name="path"/>, with those it needs that are beside it.</summary>
	/// <exception cref="BadImageFormatException">It is no library of .NET code alone.</exception>
	/// <exception cref="FileLoadException">Another of its name is loaded.</exception>
	public Assembly Load(string path)
	{
		foreach (var asked in (List<string>[])[ever, now])
			if (!asked.Contains(path, FileUris.Paths))
				asked.Add(path);
		if (loaded.TryGetValue(path, out var known))
			return known;
		var library = Read(path);

		// Now, though .NET would load them when a type of theirs is met: an error about one must not depend on what was looked at before.
		foreach (var needed in library.GetReferencedAssemblies())
			if (!referenced.ContainsKey(needed.Name!) && File.Exists(Beside(path, needed)))
				try
				{
					context!.LoadFromAssemblyName(needed);
				}
				catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
				{
					// Then its types are unknown.
				}
		return library;
	}

	/// <summary>The same <paramref name="packages"/>, with their libraries loaded here, where no others are to be: a script's packages are apart from its other libraries.</summary>
	public ScriptPackages Load(ScriptPackages packages)
	{
		string[] all = [.. packages.Packages.SelectMany(package => package.Libraries)];
		References = all;
		// All of them now, as an error about one must not depend on what was looked at before.
		foreach (var file in all)
			try
			{
				Load(file);
			}
			catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
			{
				// It is an error once the script needs it.
			}

		return new(packages.Packages, Load);
	}

	Assembly Read(string path)
	{
		if (context is null)
		{
			context = new("Reqq document", isCollectible: true);
			// Asked for what neither .NET nor reqq has, in that order, as for a library loaded from its file.
			context.Resolving += (_, needed) => Needed(needed);
		}

		files.Note(path);
		try
		{
			return loaded[path] = context.LoadFromStream(new MemoryStream(WithoutCode(File.ReadAllBytes(path))));
		}
		catch (IOException e) when (e is not (FileLoadException or FileNotFoundException or DirectoryNotFoundException))
		{
			// Somebody has it open. What else can go wrong stays so until a file changes: it is no .NET code, or another of its name is loaded.
			files.Retry(path);
			throw;
		}
	}

	/// <summary>The library in <paramref name="image"/> with its types as they were and nothing in its methods, which it changes in place.</summary>
	/// <remarks>
	/// Not to call the library's code is not enough: .NET runs some by itself, the module initializer when a value of an enum of the library's is
	/// made, say, and what else it does in another version nobody knows. Without code there is none to run.
	/// </remarks>
	/// <exception cref="BadImageFormatException">It is no library of .NET code alone: native code, which would run as it loads, cannot be taken out.</exception>
	static byte[] WithoutCode(byte[] image)
	{
		using var pe = new PEReader(new MemoryStream(image));
		if (!pe.HasMetadata || pe.PEHeaders.CorHeader is not { } header)
			throw new BadImageFormatException();
		// Compiled ahead of time (ReadyToRun), it has native code beside the .NET code: then it is made a library without.
		const CorFlags aheadOfTime = CorFlags.ILLibrary;
		if ((header.Flags & (CorFlags.ILOnly | aheadOfTime)) == 0)
			throw new BadImageFormatException();
		if ((header.Flags & aheadOfTime) != 0)
		{
			var cor = image.AsSpan(pe.PEHeaders.CorHeaderStartOffset);
			// ECMA-335 II.25.3.3: the flags are at 16, and where the native code is at 64.
			BinaryPrimitives.WriteInt32LittleEndian(cor[16..], (int)(header.Flags & ~aheadOfTime | CorFlags.ILOnly));
			cor.Slice(64, 8).Clear();
			// Native code is for one processor and one system, which the file names: Linux's is not even a processor's number as it stands. .NET code
			// alone is for any, which a 32-bit file says as I386, and a 64-bit one can only say with the number of the processor it is loaded on.
			BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(pe.PEHeaders.CoffHeaderStartOffset), (ushort)(
				pe.PEHeaders.PEHeader!.Magic != PEMagic.PE32Plus ? Machine.I386 :
				RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? Machine.Arm64 : Machine.Amd64));
			// .NET refuses a library without native code that has what only such code needs: its entry point, at 16 of the PE header, and
			// the directories (imports, exceptions, relocations, …), of which only the resources, the debug data and .NET's own stay.
			var optional = image.AsSpan(pe.PEHeaders.PEHeaderStartOffset);
			optional.Slice(16, 4).Clear();
			var directories = optional[(pe.PEHeaders.PEHeader.Magic == PEMagic.PE32Plus ? 112 : 96)..];
			for (var i = 0; i < pe.PEHeaders.PEHeader.NumberOfRvaAndSizes; i++)
				if (i is not (2 or 6 or 14))
					directories.Slice(i * 8, 8).Clear();
		}

		var metadata = pe.GetMetadataReader();
		foreach (var handle in metadata.MethodDefinitions)
		{
			var address = metadata.GetMethodDefinition(handle).RelativeVirtualAddress;
			if (address == 0)
				continue; // abstract, say
			var section = pe.PEHeaders.GetContainingSectionIndex(address);
			if (section < 0)
				throw new BadImageFormatException();
			var body = pe.PEHeaders.SectionHeaders[section];
			var at = address - body.VirtualAddress + body.PointerToRawData;
			if (at + 2 > image.Length)
				throw new BadImageFormatException();
			// ECMA-335 II.25.4.2: a tiny body, of one byte, and 'ret'.
			image[at] = 0x06;
			image[at + 1] = 0x2A;
		}

		return image;
	}

	/// <summary>The library called <paramref name="name"/> that one of the others needs, from beside one of them.</summary>
	Assembly? Needed(AssemblyName name)
	{
		// Translated texts, which only code asks for.
		if (!string.IsNullOrEmpty(name.CultureName))
			return null;
		var places = referenced.TryGetValue(name.Name!, out var reference) ? [reference]
			: loaded.Keys.Select(path => Beside(path, name)).Distinct(FileUris.Paths).ToArray(); // Read adds to them
		foreach (var path in places)
		{
			if (loaded.TryGetValue(path, out var known))
				return known;
			// Missing, it may come: .NET does not ask twice, so the others have to be loaded again then.
			files.Note(path);
			try
			{
				if (File.Exists(path))
					return Read(path);
			}
			catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
			{
				// As if it were not there.
			}
		}

		return null;
	}

	static string Beside(string path, AssemblyName name) => Path.Combine(Path.GetDirectoryName(path)!, $"{name.Name}.dll");
}
