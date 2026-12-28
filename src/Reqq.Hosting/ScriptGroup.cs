using System.Text;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>
/// A script an editor asks about, and the others that may name what it and its modules declare, to find a name in all of them
/// (language design §13, <i>Editors</i>).
/// </summary>
/// <remarks>
/// A module means nothing by itself: what it may name depends on the script that loads it. So each script is compiled with its modules, as for a run,
/// and what they find is put together. A module is one of the scripts too, since its <c>main</c> is bound only there.
/// </remarks>
/// <param name="modules">The engine's modules.</param>
/// <param name="scopeWith">Gives the engine's types, and those of a script's own libraries.</param>
/// <param name="grantUses">Whether a <c>use</c> counts as a grant.</param>
/// <param name="source">The script asked about.</param>
/// <param name="path">Its path, which may be empty.</param>
/// <param name="references">Its libraries.</param>
/// <param name="others">The others, which are only asked for when they matter; null when nobody knows them.</param>
sealed class ScriptGroup(ModuleResolver? modules, Func<IEnumerable<ScriptLibrary>?, TypeScope> scopeWith, bool grantUses, string source, string path,
	IEnumerable<ScriptLibrary>? references, IEnumerable<ScriptFile>? others)
{
	/// <summary>The other scripts that require modules, but not the file that declares the name, once <see cref="ProgramsThatName"/> has looked.</summary>
	readonly List<GroupedProgram> requiring = [];

	/// <summary>The texts by their files: that of the script, and once <see cref="ProgramsThatName"/> has looked, the others.</summary>
	public Dictionary<string, string> Texts { get; } = new(ModuleResolvers.Paths) { [FileOf(path, modules)] = source };

	/// <summary>How the other scripts spell the paths of <see cref="Texts"/>: the engine's modules may give a file the path that a <c>requires</c> has.</summary>
	readonly Dictionary<string, string> spelled = new(ModuleResolvers.Paths);

	public bool KnowsOthers => others is not null;

	/// <summary>The script asked about, not bound yet.</summary>
	public GroupedProgram Asked => Parse(path, references, Texts);

	/// <summary>What the script at <paramref name="path"/> is known by where a module requires it.</summary>
	static string FileOf(string path, ModuleResolver? modules) => path.Length > 0 && modules?.Invoke(path, path) is { Refused: null } self ? self.Path : path;

	GroupedProgram Parse(string path, IEnumerable<ScriptLibrary>? references, IReadOnlyDictionary<string, string> texts)
	{
		// First, as a host may go by it (ScriptFile.References).
		var scope = scopeWith(references);
		var file = FileOf(path, modules);
		ModuleResolver? resolver = modules is null ? null : (name, requiredBy) =>
			modules(name, requiredBy) is not { } module ? null
			: module.Refused is null && texts.TryGetValue(module.Path, out var text) ? new(module.Path, text) : module;
		var tree = ProgramCache.Parse(texts[file], path, resolver, out var loads);
		return new(path, file, references, scope, tree, [.. loads.Select(load => load.Found).OfType<ModuleText>().Where(found => found.Refused is null).Select(found => found.Path).Distinct()]);
	}

	/// <summary>The script of <paramref name="program"/> and its modules as <paramref name="texts"/> has them.</summary>
	public GroupedProgram Again(GroupedProgram program, IReadOnlyDictionary<string, string> texts) => Parse(program.Path, program.References, texts);

	/// <summary>Finds out what the words of <paramref name="program"/> mean. To be called before another script is parsed (<see cref="ScriptFile.References"/>).</summary>
	public GroupedProgram Bind(GroupedProgram program)
	{
		program.View = new();
		program.Bound = Binder.BindInterpreted(program.Tree, program.Scope, given: null, grantUses: grantUses, word: program.View);
		return program;
	}

	/// <summary>
	/// The programs in which something names <paramref name="declared"/>, a place in <paramref name="asked"/>, each bound: that one first, then those of the
	/// other scripts that load the file it is in, and of that file itself.
	/// </summary>
	public List<GroupedProgram> ProgramsThatName(GroupedProgram asked, TextSpan declared)
	{
		List<GroupedProgram> found = [asked];
		var (declaring, start) = asked.InFile(declared.Start);
		List<ScriptFile> files = [];
		foreach (var other in others ?? [])
			if (FileOf(other.Path, modules) is var file && Texts.TryAdd(file, other.Source))
			{
				spelled[file] = other.Path;
				files.Add(other);
			}

		foreach (var other in files)
		{
			// Most scripts load nothing, and need not even be parsed to know it.
			if (!other.Source.Contains("requires", StringComparison.Ordinal) && !ModuleResolvers.Paths.Equals(FileOf(other.Path, modules), declaring))
				continue;
			var program = Parse(other.Path, other.References, Texts);
			if (program.Tree.IsTooDeep)
				continue;
			if (program.Find(declaring, start) is null)
				requiring.Add(program);
			else
				found.Add(Bind(program));
		}

		return found;
	}

	/// <summary>
	/// The places of several programs, each once, file by file in the order these come, and in the order of its text in each: programs that load one module all find its
	/// places. Each file's path is spelled in one way, also where a <c>requires</c> has other capitals than the file: as the other scripts have it, or else as it was found first.
	/// </summary>
	public GroupedPlace[] Together(IEnumerable<GroupedPlace> places) =>
		[.. places.GroupBy(place => place.File, ModuleResolvers.Paths).SelectMany(file =>
		{
			return file.GroupBy(place => place.Start).OrderBy(same => same.Key)
				.Select(same => same.First() with { Range = Shown(same.First().Range, file.Key), NamesElement = same.Any(place => place.NamesElement) });
		})];

	/// <summary>A <paramref name="place"/> in <paramref name="file"/>, with the path that <see cref="Together"/> gives it.</summary>
	public ScriptRange Shown(ScriptRange place, string file) => place.In(ModuleResolvers.Paths.Equals(file, FileOf(path, modules)) ? path : spelled.GetValueOrDefault(file, file));

	/// <summary>Of the other scripts, those that <see cref="ProgramsThatName"/> didn't find, but that load one of <paramref name="files"/>. Bound, each when it is asked for.</summary>
	public IEnumerable<GroupedProgram> OthersThatLoad(IReadOnlySet<string> files) =>
		requiring.Where(program => program.Modules.Any(files.Contains)).Select(program => Bind(Again(program, Texts)));
}

/// <summary>One script of a <see cref="ScriptGroup"/> with its modules, which are one text (<see cref="Modules"/>).</summary>
/// <param name="path">The script's path, as it was given.</param>
/// <param name="file">The file it is, as a module that requires it knows it.</param>
/// <param name="references">Its libraries.</param>
/// <param name="scope">The types it may use.</param>
/// <param name="tree">Both, parsed.</param>
/// <param name="modules">The files of the modules.</param>
sealed class GroupedProgram(string path, string file, IEnumerable<ScriptLibrary>? references, TypeScope scope, ParseResult tree, string[] modules)
{
	public string Path => path;
	public IEnumerable<ScriptLibrary>? References => references;
	public TypeScope Scope => scope;
	public ParseResult Tree => tree;
	public string[] Modules => modules;

	/// <summary>What its words mean, and its errors, once it is bound (<see cref="ScriptGroup.Bind"/>).</summary>
	public NameView View { get; set; } = null!;
	public BoundProgram Bound { get; set; } = null!;

	/// <summary>The file that <paramref name="at"/>, a place in the whole text, is in, and where in that; all in bytes.</summary>
	public (string File, int Start) InFile(int at)
	{
		if (!tree.InModule(at))
			return (file, at);
		var module = tree.Source.GetPlace(at).Path;
		return (module, at - tree.Source.StartOf(module));
	}

	/// <summary>Where <paramref name="start"/> in <paramref name="within"/>, a file, is in the whole text; null when that file is not part of it.</summary>
	public int? Find(string within, int start) =>
		ModuleResolvers.Paths.Equals(within, file) ? start
		: modules.FirstOrDefault(module => ModuleResolvers.Paths.Equals(module, within)) is { } module && tree.Source.StartOf(module) is >= 0 and var from ? from + start
		: null;

	/// <summary>Every place that names what is declared at <paramref name="start"/> in <paramref name="declaring"/>, a file.</summary>
	public IEnumerable<GroupedPlace> PlacesOf(string declaring, int start) => Find(declaring, start) is { } at ? Places(View.SameAs(at)) : [];

	public IEnumerable<GroupedPlace> Places(IEnumerable<WordMeaning> words) => words.Select(word =>
	{
		var (within, start) = InFile(word.Place.Start);
		return new GroupedPlace(within, start, word.Place.Length, ScriptRange.Of(tree.Source, word.Place), View.NamesElement(word.Place.Start));
	});
}

/// <summary>A place in one of the files of a <see cref="ScriptGroup"/>, in bytes from the start of that file.</summary>
/// <param name="File">The file.</param>
/// <param name="Start">Where it starts.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Range">The same as an editor counts.</param>
/// <param name="NamesElement">As <see cref="NameView.NamesElement"/>.</param>
sealed record GroupedPlace(string File, int Start, int Length, ScriptRange Range, bool NamesElement);
