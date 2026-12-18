using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Parsing;

/// <summary>A module a <see cref="ModuleLookup"/> found: the path its places name, and its text.</summary>
/// <param name="Path">Where the module is: its diagnostics and run-time errors name it, and a module is loaded once per path.</param>
/// <param name="Text">The module's source.</param>
public readonly record struct ModuleText(string Path, string Text);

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
	/// for is RQ0047; with no lookup, every one is RQ0046. A script without one is parsed as it is.
	/// </summary>
	/// <remarks>
	/// Each file is lexed on its own and ends with its own end of file, so a string, a comment or a block one leaves open
	/// ends with it, as at the end of any text, rather than taking the next file into it. An exception from
	/// <paramref name="lookup"/> is not caught. The lookup is also asked for the script's own path as required by itself, so
	/// the script is known by the path the lookup gives it (only that path is used); that question is not one of the
	/// <paramref name="loads"/>, as the script's text is the program's own.
	/// </remarks>
	/// <param name="loads">Every question asked of <paramref name="lookup"/>, in order, and its answer.</param>
	public static ParseResult Parse(SourceText script, bool abutment, bool isChecked, ModuleLookup? lookup, out ModuleLoad[] loads)
	{
		ArgumentNullException.ThrowIfNull(script);
		var lex = Lexer.Lex(script);
		loads = [];
		if (NextRequires(lex, -1) < 0)
			return Parser.ParseScript(lex, abutment, isChecked);

		List<(string Path, LexResult Lex)> files = [(script.Path, lex)];
		HashSet<string> paths = new(StringComparer.Ordinal) { script.Path };
		// The script by the path the lookup gives it, asked as the script required by itself: a module that requires the
		// script back, by another text for the same file, is then the script, and loads nothing more. Only the path is used.
		if (lookup is not null && script.Path.Length > 0 && lookup(script.Path, script.Path) is { } self)
			paths.Add(self.Path);
		List<(int File, Diagnostic Diagnostic)> problems = [];
		List<ModuleLoad> asked = [];
		for (var f = 0; f < files.Count; f++)
		{
			var (path, fileLex) = files[f];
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
				else if (paths.Add(module.Path))
					files.Add((module.Path, Lexer.Lex(SourceText.From(module.Text, module.Path))));
			}
		}

		loads = [.. asked];

		// One text: the files in the order they were found, with a line break between two, where each but the last ends.
		var length = files.Count - 1;
		foreach (var (_, fileLex) in files)
			length += fileLex.Source.Length;
		var bytes = new byte[length];
		var starts = new int[files.Count];
		var parts = new (int Start, string Path)[files.Count - 1];
		for (var f = 0; f < files.Count; f++)
		{
			var text = files[f].Lex.Source.Utf8.Span;
			text.CopyTo(bytes.AsSpan(starts[f]));
			if (f + 1 < files.Count)
			{
				bytes[starts[f] + text.Length] = (byte)'\n';
				starts[f + 1] = starts[f] + text.Length + 1;
				parts[f] = (starts[f + 1], files[f + 1].Path);
			}
		}

		var source = SourceText.FromParts(script.Path, bytes, parts);
		return Parser.ParseModules(Combine(source, files, starts), abutment, isChecked, starts[1..],
			problems.Select(p => p.Diagnostic with { Span = new(p.Diagnostic.Span.Start + starts[p.File], p.Diagnostic.Span.Length) }));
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
