using System.Collections.Immutable;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Parsing;

/// <summary>A module a <see cref="ModuleLookup"/> found: the path its places name, and its text.</summary>
/// <param name="Path">Where the module is: its diagnostics and run-time errors name it, and a module is loaded once per path.</param>
/// <param name="Text">The module's source.</param>
/// <param name="Refused">Why the module is not loaded (RQ0051), when the host refuses it; the path and the text then mean nothing.</param>
public readonly record struct ModuleText(string Path, string Text, string? Refused = null);

/// <summary>
/// Finds the module that <paramref name="name"/>, in a <c>requires</c> of the file at <paramref name="requiredBy"/>, names;
/// null when there is none.
/// </summary>
public delegate ModuleText? ModuleLookup(string name, string requiredBy);

/// <summary>One question a program asked its <see cref="ModuleLookup"/>, and the answer, which a cache can ask again to see whether it changed.</summary>
/// <param name="Name">The name in the <c>requires</c>.</param>
/// <param name="RequiredBy">The path of the file it is in.</param>
/// <param name="Found">What the lookup found; null for nothing.</param>
public readonly record struct ModuleLoad(string Name, string RequiredBy, ModuleText? Found);

/// <summary>Loads the modules a script requires (language design §7, <i>Modules</i>) and parses them with it, as one program.</summary>
public static class Modules
{
	/// <summary>
	/// Parses <paramref name="script"/> as <see cref="Parser.Parse(SourceText, bool, bool)"/> does, with the modules its
	/// <c>requires</c> name, and theirs, after it: one text in which each module is a part of its own
	/// (<see cref="SourceText.GetPlace"/>), each loaded once. A <c>requires</c> that <paramref name="lookup"/> finds nothing
	/// for is RQ0047, one it refuses RQ0051; with no lookup, every one is RQ0046. A script without one is parsed as it is.
	/// </summary>
	/// <remarks>
	/// Each file is lexed on its own and ends with its own end of file, so a string, a comment or a block one leaves open
	/// ends with it, as at the end of any text, rather than taking the next file into it. An exception from
	/// <paramref name="lookup"/> is not caught. The lookup is also asked for the script's own path as required by itself, so
	/// the script is known by the path the lookup gives it (only that path is used); that question is not one of the
	/// <paramref name="loads"/>, as the script's text is the program's own.
	/// </remarks>
	/// <param name="loads">Every question asked of <paramref name="lookup"/>, in order, and its answer.</param>
	public static ParseResult Parse(SourceText script, bool abutment, bool isChecked, ModuleLookup? lookup, out ModuleLoad[] loads) =>
		Load(script, new(abutment, isChecked), lookup, script.Path, [], out loads);

	/// <summary>
	/// Parses the REPL entry <paramref name="entry"/> as <see cref="Parser.ParseEntry"/> does, with the modules its
	/// <c>requires</c> name and the modules <paramref name="kept"/> asks for again (language design §7, <i>Modules</i>, and
	/// §13), loaded as <see cref="Parse"/> loads a script's. A kept module the lookup no longer finds is left out, with no
	/// diagnostic: nothing in the entry names it. The entry's own <c>requires</c> count from <paramref name="entry"/>'s
	/// path, empty for an entry typed at the REPL, or from <paramref name="folder"/>. Each module starts in Reqq's default modes, whatever the session's are,
	/// so what a module means does not change with them.
	/// </summary>
	/// <param name="kept">The <c>requires</c> of earlier entries, by the name and the path they were asked from.</param>
	/// <param name="loads">Every question asked of <paramref name="lookup"/>, the kept ones first, and its answer.</param>
	/// <param name="warnings">The warnings that are off from each start on, as <see cref="Parser.ParseEntry"/> takes them; each module starts with the default.</param>
	/// <param name="folder">Where the entry's own <c>requires</c> are asked from when it has no path; empty for nowhere. It is not the entry's file, which it still has none of.</param>
	public static ParseResult ParseEntry(SourceText entry, bool abutment, IReadOnlyList<(int Start, bool Abutment, bool Checked)>? modes, bool echo,
		bool isChecked, ModuleLookup? lookup, IReadOnlyList<(string Name, string RequiredBy)> kept, out ModuleLoad[] loads, string folder = "",
		IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? warnings = null) =>
		Load(entry, new(abutment, isChecked, echo, modes, (true, true), Folder: folder, Warnings: warnings), lookup, entry.Path, kept, out loads);

	/// <summary>
	/// Parses the code of an <c>interpret</c> (language design §9) with the modules its <c>requires</c> name, which count
	/// from <paramref name="from"/>: the file the <c>interpret</c> is in. Each module starts in Reqq's default modes, not
	/// in the modes the code was given.
	/// </summary>
	/// <param name="loads">Every question asked of <paramref name="lookup"/>, in order, and its answer.</param>
	/// <param name="fromName">
	/// <paramref name="from"/>'s name as a trace shows a module's (<see cref="ParseResult.ModuleName"/>), empty for the script:
	/// the code's modules are named from it, so from the script's folder too.
	/// </param>
	public static ParseResult ParseCode(SourceText code, bool abutment, bool isChecked, string from, ModuleLookup? lookup, out ModuleLoad[] loads, string fromName = "") =>
		Load(code, new(abutment, isChecked, ModuleStart: (true, true), FromName: fromName), lookup, from, [], out loads);

	/// <summary>
	/// How the first file of a program is parsed, the modes its modules start in (null for the first file's), and the first
	/// file's name as a trace shows a module's, which its modules' names start from: empty but for an <c>interpret</c>'s code
	/// in a module. Its <c>requires</c> count from the folder when it has no path.
	/// </summary>
	readonly record struct Options(bool Abutment, bool IsChecked, bool Echo = false, IReadOnlyList<(int Start, bool Abutment, bool Checked)>? Modes = null,
		(bool Abutment, bool Checked)? ModuleStart = null, string FromName = "", string Folder = "",
		IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? Warnings = null);

	/// <summary>Loads and parses as <see cref="Parse"/>, <see cref="ParseEntry"/> and <see cref="ParseCode"/> say; the first file's <c>requires</c> count from <paramref name="from"/>.</summary>
	static ParseResult Load(SourceText script, Options options, ModuleLookup? lookup, string from, IReadOnlyList<(string Name, string RequiredBy)> kept, out ModuleLoad[] loads)
	{
		ArgumentNullException.ThrowIfNull(script);
		ArgumentNullException.ThrowIfNull(from);
		var lex = Lexer.Lex(script);
		loads = [];
		var requires = NextRequires(lex, -1) >= 0 || kept.Count > 0 && lookup is not null;
		// The script by the path the lookup gives it, asked as the script required by itself: a module that requires the
		// script back, by another text for the same file, is then the script, and loads nothing more. It is what 'script.path'
		// reads too, so a script with that word in it asks. Only the path is used.
		var self = lookup is not null && from.Length > 0 && (requires || script.Utf8.Span.IndexOf("script"u8) >= 0) && lookup(from, from) is { Refused: null } itself ? itself.Path : null;
		if (!requires)
		{
			var alone = Parser.Parse(lex, options.Abutment, options.Echo, options.Modes, options.IsChecked, options.Warnings);
			alone.scriptFile = self ?? from;
			return alone;
		}

		List<(string Path, LexResult Lex)> files = [(script.Path, lex)];
		// Each file's name as a trace shows it (ModuleName), by its index in files and by its path; the first file's is empty,
		// but for an interpret's code in a module, whose requires count from the module's folder (Options.FromName).
		List<string> names = [options.FromName];
		Dictionary<string, string> named = new(StringComparer.Ordinal) { [from] = options.FromName };
		HashSet<string> paths = new(StringComparer.Ordinal) { script.Path };
		// An interpret's code is not the file it is in, which its requires may name.
		if (self is not null && script.Path.Length > 0)
			paths.Add(self);
		List<(int File, Diagnostic Diagnostic)> problems = [];
		List<ModuleLoad> asked = [];
		// An earlier entry's modules first, asked again so an edited one is read again; one that is gone is left out.
		if (lookup is not null)
			foreach (var (name, requiredBy) in kept)
			{
				var found = lookup(name, requiredBy);
				asked.Add(new(name, requiredBy, found));
				if (found is { Refused: null } module && paths.Add(module.Path))
				{
					files.Add((module.Path, Lexer.Lex(SourceText.From(module.Text, module.Path))));
					names.Add(named[module.Path] = ModuleName(named.GetValueOrDefault(requiredBy, ""), name));
				}
			}

		var scriptRequired = false;
		for (var f = 0; f < files.Count; f++)
		{
			var (path, fileLex) = files[f];
			if (f == 0)
				path = from.Length > 0 ? from : options.Folder;
			for (var at = NextRequires(fileLex, -1); at >= 0; at = NextRequires(fileLex, at))
			{
				var nameToken = fileLex[at + 1];
				if (lookup is null)
				{
					problems.Add((f, new(DiagnosticCode.NoModuleResolver, nameToken.Span)));
					continue;
				}

				var name = Literals.DecodeString(fileLex, nameToken);
				var found = lookup(name, path);
				asked.Add(new(name, path, found));
				if (found is not { } module)
					problems.Add((f, new(DiagnosticCode.ModuleNotFound, nameToken.Span, name)));
				else if (module.Refused is { } why)
					problems.Add((f, new(DiagnosticCode.ModuleRefused, nameToken.Span, name, why)));
				else if (paths.Add(module.Path))
				{
					files.Add((module.Path, Lexer.Lex(SourceText.From(module.Text, module.Path))));
					names.Add(named[module.Path] = ModuleName(names[f], name));
				}
				else if (f > 0 && script.Path.Length > 0 && (module.Path == script.Path || module.Path == self))
					scriptRequired = true;
			}
		}

		loads = [.. asked];

		// One text: the files in the order they were found, with a line break between two, where each but the last ends. The
		// first file's own parts (a REPL entry's kept procedures and constants) stay, before the modules.
		var length = files.Count - 1;
		foreach (var (_, fileLex) in files)
			length += fileLex.Source.Length;
		var bytes = new byte[length];
		var starts = new int[files.Count];
		var own = script.Parts;
		var parts = new (int Start, string Path)[own.Length + files.Count - 1];
		own.CopyTo(parts);
		for (var f = 0; f < files.Count; f++)
		{
			var text = files[f].Lex.Source.Utf8.Span;
			text.CopyTo(bytes.AsSpan(starts[f]));
			if (f + 1 < files.Count)
			{
				bytes[starts[f] + text.Length] = (byte)'\n';
				starts[f + 1] = starts[f] + text.Length + 1;
				parts[own.Length + f] = (starts[f + 1], files[f + 1].Path);
			}
		}

		var source = SourceText.FromParts(script.Path, bytes, parts);
		var result = Parser.ParseModules(Combine(source, files, starts), options.Abutment, options.IsChecked, starts[1..],
			problems.Select(p => p.Diagnostic with { Span = new(p.Diagnostic.Span.Start + starts[p.File], p.Diagnostic.Span.Length) }),
			options.Echo, options.Modes, options.ModuleStart, options.Warnings);
		result.moduleNames = [.. names.Skip(1)];
		result.scriptFile = self ?? from;
		result.IsScriptRequired = scriptRequired;
		return result;
	}

	/// <summary>
	/// The name a trace gives the module that <paramref name="name"/>, in a <c>requires</c> of the file named
	/// <paramref name="requiredBy"/>, loads (language design §7, Modules): its path from the script's folder, made of the
	/// <c>requires</c> themselves, so it needs neither the lookup's root nor the current folder. A <c>requires</c> counts from
	/// the folder of the file it is in, as <c>ModuleResolvers.Files</c> finds modules: the script's <c>"lib/numbers.reqq"</c>
	/// is <c>lib/numbers.reqq</c>, and its <c>"text.reqq"</c> is <c>lib/text.reqq</c>. <c>/</c> separates folders on every
	/// system, and <c>.</c> and <c>..</c> are folded where they can be; a rooted name is kept as it is written.
	/// </summary>
	static string ModuleName(string requiredBy, string name)
	{
		name = name.Replace('\\', '/');
		if (Path.IsPathRooted(name))
			return name;

		var path = requiredBy[..(requiredBy.LastIndexOf('/') + 1)] + name;
		List<string> folded = [];
		foreach (var segment in path.Split('/'))
		{
			if (segment is "." || segment.Length == 0 && folded.Count > 0)
				continue;
			if (segment == ".." && folded.Count > 0 && folded[^1] is not ".." and not "")
				folded.RemoveAt(folded.Count - 1);
			else
				folded.Add(segment);
		}

		return string.Join('/', folded);
	}

	/// <summary>The tokens of every file, moved to where it starts in <paramref name="source"/>; each keeps its end of file.</summary>
	static LexResult Combine(SourceText source, List<(string Path, LexResult Lex)> files, int[] starts)
	{
		var count = 0;
		foreach (var (_, lex) in files)
			count += lex.Count;

		var tokens = new Token[count];
		List<Diagnostic> diagnostics = [];
		List<TextSpan> docComments = [];
		var incomplete = false;
		var k = 0;
		for (var f = 0; f < files.Count; f++)
		{
			var (lex, shift) = (files[f].Lex, starts[f]);
			foreach (ref readonly var token in lex.Tokens)
				tokens[k++] = token with { Start = token.Start + shift };
			foreach (var diagnostic in lex.Diagnostics)
				diagnostics.Add(diagnostic with { Span = new(diagnostic.Span.Start + shift, diagnostic.Span.Length) });
			foreach (var comment in lex.DocComments)
				docComments.Add(new(comment.Start + shift, comment.Length));
			incomplete |= lex.IsIncomplete;
		}

		return new LexResult(source, tokens, count, diagnostics, docComments, incomplete);
	}

	/// <summary>
	/// The next <c>requires "…"</c> that starts a clause after the token at <paramref name="after"/>, by the index of its
	/// keyword, as the parser reads one; -1 for none. One that is not at the top of its file is loaded too: the parser
	/// reports it (RQ0045).
	/// </summary>
	static int NextRequires(LexResult lex, int after)
	{
		var tokens = lex.Tokens;
		for (var i = after + 1; i < tokens.Length - 1; i++)
			if (tokens[i] is { Kind: TokenKind.Identifier, Keyword: Keyword.Requires } && tokens[i + 1].Kind == TokenKind.String
				&& (i == 0 || tokens[i - 1].Kind is TokenKind.EndOfClause or TokenKind.Directive))
				return i;
		return -1;
	}
}
