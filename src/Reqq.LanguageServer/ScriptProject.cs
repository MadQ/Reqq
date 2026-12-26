namespace Reqq.LanguageServer;

/// <summary>
/// The project (<c>.rqproj</c>) a script is in, and the libraries its scripts have by it: those a build of it listed (docs/design/visual-studio.md,
/// <i>How an editor knows a project</i>). The project itself is not read, as only MSBuild understands it, and MSBuild runs what a project says.
/// </summary>
sealed class ScriptProject
{
	readonly FileStamps list = new();

	ScriptProject(string file)
	{
		File = file;
		var path = ListOf(file);
		list.Note(path);
		var packages = Path.Combine(Path.GetDirectoryName(path)!, ProjectPackages.List);
		list.Note(packages);
		try
		{
			Packages = ProjectPackages.Read(packages);
		}
		catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Text.Json.JsonException)
		{
			// Not restored yet, or half written, and then it changes once more.
		}
		catch (IOException)
		{
			list.Retry(packages);
		}

		try
		{
			var folder = Path.GetDirectoryName(file)!;
			Libraries = [.. System.IO.File.ReadLines(path)
				.Where(line => !string.IsNullOrWhiteSpace(line))
				.Select(line => Path.GetFullPath(line, folder))
				.Where(library => !IsOnAnotherShare(library, folder))];
		}
		catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			// Not built yet, or no list at all.
		}
		catch (IOException)
		{
			list.Retry(path);
		}
	}

	/// <summary>The full path of the <c>.rqproj</c>.</summary>
	public string File { get; }

	/// <summary>The full paths of the libraries, some of which may not be built yet; null when no build has listed them.</summary>
	public IReadOnlyList<string>? Libraries { get; }

	/// <summary>The packages NuGet has for it (<see cref="ProjectPackages.Read"/>); none before the first restore.</summary>
	public IReadOnlySet<string> Packages { get; } = new HashSet<string>();

	/// <summary>Where a build of <paramref name="file"/> lists its libraries: <c>Reqq.targets</c> writes it there, whatever is built, a program to debug or one to publish.</summary>
	static string ListOf(string file) => Path.Combine(Path.GetDirectoryName(file)!, "obj", Path.GetFileName(file) + ".references.txt");

	/// <summary>
	/// The project of the script at <paramref name="script"/>, a full path: the one in its folder, or in the nearest folder above that has one; null for none. It is <paramref name="known"/>,
	/// the script's project so far, when nothing has changed.
	/// </summary>
	/// <remarks>Of two in one folder it is the first by name that was built.</remarks>
	public static ScriptProject? Of(string script, ScriptProject? known)
	{
		if (!Path.IsPathFullyQualified(script))
			return null;
		for (var folder = Path.GetDirectoryName(script); folder is not null; folder = Path.GetDirectoryName(folder))
		{
			string[] files;
			try
			{
				files = Directory.GetFiles(folder, "*.rqproj");
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
			{
				continue; // a script that was never saved, in a folder that is not there or can't be, or one that may not be listed
			}

			if (files.Length == 0)
				continue;
			Array.Sort(files, FileUris.Paths);
			var file = files.FirstOrDefault(file => System.IO.File.Exists(ListOf(file))) ?? files[0];
			return known?.File == file && !known.list.HaveChanged([]) ? known : new(file);
		}

		return null;
	}

	/// <summary>
	/// Whether <paramref name="library"/> is on a network share that <paramref name="folder"/> is not on. It is then not looked at: that tells another computer who the user
	/// is, and the list may have come with a project from anywhere. As <see cref="Hosting.ModuleResolvers.Files"/> does it.
	/// </summary>
	static bool IsOnAnotherShare(string library, string folder) => OperatingSystem.IsWindows()
		&& library is not [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', '\\', ..] && !FileUris.Paths.Equals(Path.GetPathRoot(library), Path.GetPathRoot(folder));
}
