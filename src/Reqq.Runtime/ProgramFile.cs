using System.Reflection;

namespace Reqq.Runtime;

/// <summary>
/// The file of a program built from a script, <c>main.dll</c>: what the script's <c>script.path</c> and <c>script.folder</c> are
/// there (language design §7), as its own file, and its modules', need not be on the machine the program runs on.
/// </summary>
public static class ProgramFile
{
	/// <summary>The full path of the program; null when it has no file.</summary>
	// A program published as a single file has no DLL: its .exe is its file.
	public static string? Path { get; } = Assembly.GetEntryAssembly()?.Location is { Length: > 0 } file ? file : Environment.ProcessPath;

	/// <summary>The folder it is in.</summary>
	public static string? Folder { get; } = System.IO.Path.GetDirectoryName(Path);
}
