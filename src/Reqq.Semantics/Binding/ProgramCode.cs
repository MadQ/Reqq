using System.Collections.Immutable;
using System.Reflection;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>
/// What a script built into a program knows of the code that its <c>interpret</c>s, and the lines typed at a pause, may run
/// (docs/design/compiler.md, <i>interpret and trace ?</i>): written down as it is built, and read by the program the first time it
/// runs such code, which is then bound with what the script was bound with.
/// </summary>
/// <remarks>
/// As for <see cref="ProgramSites"/>, the .NET types of the variables are apart from the data. The types the code may use are in it by
/// name, all of them, as only the code says which it needs: one whose library is not beside the program is not there for it.
/// </remarks>
/// <param name="Types">The types the code may use, with the script's libraries, but with no environment and nothing that loads another library.</param>
/// <param name="Sites">What each <c>interpret</c> and each pause gives its code. <see cref="InterpretSite.From"/> is relative to the script's folder, with <c>/</c>.</param>
/// <param name="CanPause">Whether a run can pause (<see cref="BoundProgram.CanPause"/>).</param>
/// <param name="Environments">The <c>address</c> environments that the code has.</param>
/// <param name="LoadsModules">Whether the code may require modules.</param>
/// <param name="LoadsLibraries">Whether the code may require libraries.</param>
/// <param name="Required">The libraries the script required itself, by the names of the files it wrote.</param>
/// <param name="MissesDenied">Whether the host denied a type whose library is not beside the program. <paramref name="Types"/> can't deny it, so nothing may load that library.</param>
public sealed record ProgramCode(TypeScope Types, ImmutableArray<InterpretSite> Sites, bool CanPause, IReadOnlyList<string> Environments, bool LoadsModules, bool LoadsLibraries, IReadOnlyList<(string File, Assembly Library)> Required, bool MissesDenied)
{
	/// <summary>Tells apart variables whose types differ in a tuple's names or a nested <c>dynamic</c> only, which the types' own equality does not and code can see.</summary>
	static readonly IEqualityComparer<GivenVariable> Exactly = EqualityComparer<GivenVariable>.Create((a, b) => a == b && TypeSymbol.Exactly.Equals(a.Type, b.Type), variable => variable.GetHashCode());

	/// <summary>Writes down what the code of <paramref name="program"/> gets, with <paramref name="environments"/> and, with <paramref name="loadsModules"/>, modules.</summary>
	public static ProgramSites.Written Write(BoundProgram program, IReadOnlyList<string> environments, bool loadsModules)
	{
		var writer = new SiteWriter();
		var scope = program.Types;
		writer.WholeScope(scope);
		writer.Flag(program.CanPause);
		writer.List(environments, writer.Text);
		writer.Flag(loadsModules);
		writer.Flag(scope.LibraryLookup is not null);
		writer.List<LibraryLoad>([.. program.LibraryLoads.Where(load => load.Found?.Assembly is not null)], load =>
		{
			writer.Text(FileName(load.Name));
			writer.Text(load.Found!.Value.Assembly!.FullName);
		});

		// A script that can pause has a site for each clause, each with every variable in reach: a file or a variable is written once.
		var script = program.Syntax.Source.Path;
		var files = program.InterpretSites.Select(site => (site.From, site.FromName)).Distinct().ToList();
		var variables = program.InterpretSites.SelectMany(site => site.Given?.Variables ?? []).Distinct(Exactly).ToList();
		var numbers = variables.Select((variable, i) => (variable, i)).ToDictionary(v => v.variable, v => v.i, Exactly);
		writer.List(files, file =>
		{
			writer.Text(Relative(file.From, script));
			writer.Text(file.FromName);
		});
		writer.List(variables, variable =>
		{
			writer.Text(variable.Name);
			writer.Type(variable.Type);
			writer.Flag(variable.Writable);
			writer.Flag(variable.IsDeclaredReadOnly);
			writer.Flag(variable.MayChangeType);
		});
		writer.List(program.InterpretSites, site =>
		{
			writer.Number(files.IndexOf((site.From, site.FromName)));
			writer.Flag(site.IsPause);
			writer.List<GivenVariable>(site.Given?.Variables, variable => writer.Number(numbers[variable]));
		});
		return new(writer.Data, writer.Types, writer.Methods);
	}

	/// <summary>Reads what <see cref="Write"/> wrote, in the program that has the type <paramref name="program"/>, by which its libraries are found.</summary>
	public static ProgramCode Read(byte[] data, Type[] types, Type program)
	{
		var reader = new SiteReader(data, types, [], program);
		var scope = reader.WholeScope(out var missesDenied);
		var canPause = reader.Flag();
		var environments = reader.List(() => reader.Text()!)!;
		var loadsModules = reader.Flag();
		var loadsLibraries = reader.Flag();
		var required = reader.List(() => (File: reader.Text()!, Library: reader.FindAssembly(reader.Text()!)))!;
		var files = reader.List(() => (From: reader.Text()!, Name: reader.Text()!))!;
		var variables = reader.List(() => new GivenVariable(reader.Text()!, reader.Type(), reader.Flag(), reader.Flag(), reader.Flag()))!;
		var sites = reader.List(() =>
		{
			var (from, name) = files[reader.Number()];
			var isPause = reader.Flag();
			var given = reader.List(() => variables[reader.Number()]);
			return new InterpretSite(given is null ? null : new GivenVariables([.. given]), from, isPause, name);
		})!;
		return new(scope, [.. sites], canPause, environments, loadsModules, loadsLibraries, [.. required.Where(r => r.Library is not null).Select(r => (r.File, r.Library!))], missesDenied);
	}

	/// <summary>The file's name in <paramref name="path"/>, as a script writes one: with either separator, on every system.</summary>
	public static string FileName(string path) => path[(path.AsSpan().LastIndexOfAny('/', '\\') + 1)..];

	/// <summary>
	/// <paramref name="file"/> as seen from the folder of <paramref name="script"/>, which the program's folder stands for: a module in a
	/// folder below it stays in that folder, and any other counts as beside the script. No path of the machine it was built on is left.
	/// </summary>
	static string Relative(string file, string script)
	{
		if (file.Length == 0)
			return "";
		var folder = script.Length == 0 ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(Path.GetFullPath(script)) ?? Path.GetPathRoot(Path.GetFullPath(script))!;
		var relative = Path.GetRelativePath(folder, Path.GetFullPath(file)).Replace(Path.DirectorySeparatorChar, '/');
		return Path.IsPathRooted(relative) || relative.StartsWith("../", StringComparison.Ordinal) ? FileName(relative) : relative;
	}
}
