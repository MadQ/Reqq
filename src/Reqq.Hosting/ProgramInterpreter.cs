using System.ComponentModel;
using Reqq.Programs;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Hosting;

/// <summary>
/// Runs the code of the <c>interpret</c>s, and the lines typed at the pauses, of a script built into a program
/// (docs/design/compiler.md). The program's own code calls it; a host has no use for it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ProgramInterpreter
{
	/// <summary>How many pieces of code a program keeps compiled, as an engine does (<see cref="ReqqEngine.AllowInterpret"/>).</summary>
	const int Kept = 64;

	/// <summary>
	/// What runs the code, made the first time there is some, of what <see cref="ReqqEngine.Build"/> wrote into the program: <paramref name="data"/>
	/// and the <paramref name="types"/> it has by number. <paramref name="program"/> is a type of the program's own, by which its libraries are found.
	/// </summary>
	public static InterpretCode Create(byte[] data, Type[] types, Type program)
	{
		var interpret = new Lazy<InterpretCode>(() => Make(ProgramCode.Read(data, types, program)));
		return (code, abutment, isChecked, list, variables, context) => interpret.Value(code, abutment, isChecked, list, variables, context);
	}

	static InterpretCode Make(ProgramCode code)
	{
		// What the script finds beside itself is beside the program there, as 'script.folder' is.
		var folder = ProgramFile.Folder ?? Directory.GetCurrentDirectory();
		var scope = code.Types;
		foreach (var name in code.Environments)
			scope = scope.WithEnvironment(name, ShellEnvironment.Find(name)!);
		if (code.LoadsLibraries)
			scope = scope.WithLibraryLookup(Libraries(code, folder));
		// The host's own resolver is not here. Where it allowed the script everything, so may the code; else it stays in the folder.
		var modules = !code.LoadsModules ? null : scope.AllowsEverything ? ModuleResolvers.Files(folder, shares: true) : ModuleResolvers.FilesWithin(folder, folder);
		var sites = code.Sites.Select(site => site.From.Length == 0 ? site : site with { From = Path.Combine(folder, site.From) });
		return new CodeInterpreter(new ProgramCache(Kept) { IsBuilt = true }, scope, [.. sites], code.CanPause, isTypedLine: false, modules, Path.Combine(folder, "main"), "").Run;
	}

	/// <summary>
	/// Finds a library the code requires: the script's own by its file's name, as all are in the program's folder, wherever they were; then
	/// any file, where the script was allowed everything. Not when a type the host denied is missing here: a file could bring it back,
	/// itself or as a library it needs.
	/// </summary>
	static LibraryLookup Libraries(ProgramCode code, string folder)
	{
		var files = code.Types.AllowsEverything && !code.MissesDenied ? LibraryResolvers.Files(folder, shares: true) : null;
		return (name, requiredBy) =>
		{
			var file = ProgramCode.FileName(name);
			foreach (var (own, library) in code.Required)
				if (own.Equals(file, StringComparison.OrdinalIgnoreCase))
					return new LibraryAnswer(library);
			if (files is null)
				return new LibraryAnswer(null, "this program has only the libraries that its script requires itself");
			return files(name, requiredBy) is { } found ? new LibraryAnswer(found.Assembly, found.Refused) : null;
		};
	}
}
