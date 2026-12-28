using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Themes.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace Reqq.Hosting.Tests;

/// <summary>
/// The grammar that colors <c>.reqq</c> files in editors (<c>editors/vscode/syntaxes/reqq.tmLanguage.json</c>) against the
/// parser (language design §13, <i>Editors</i>). A grammar is patterns over one line at a time, while Reqq's keywords are not
/// reserved and only the parser knows which words are keywords, so the grammar is wrong now and then. These tests say where.
/// </summary>
/// <remarks>
/// The grammar runs in TextMateSharp, a port of VS Code's own engine with the same regular expression library
/// (Oniguruma), so a pattern that VS Code would refuse or read otherwise shows here.
/// </remarks>
public class EditorGrammarTests
{
	/// <summary>
	/// Uses no sample or case has, compared like them: a clause after a label and after a comment, <c>ushr</c>,
	/// <c>jump anyway</c>, and a hole right after an escaped brace, each of which the grammar once missed. None of it has to run.
	/// </summary>
	const string Rare = """"
		again: say 1
		/* note */ say 1 ushr 2
		say $"{{{again}}} {{again}}" $@"{{{again}}}" $$"""{{{again}}} {again}"""
		jump anyway again
		"""";

	/// <summary>
	/// Every sample and every conformance case without a compile-time error, colored by the grammar and by
	/// <see cref="ReqqSession.Classify"/>, must agree on each word, number, string and comment, but for the differences listed in
	/// <c>grammar-differences.txt</c>. A new kind of difference fails: either the grammar can be taught, or the line is added to
	/// the list, where a review sees it. One that is gone fails too, so that the list stays true. The cases are the input as they
	/// use every part of the language, odd names included; one with an error is left out, as the parser colors it by guesswork.
	/// </summary>
	/// <remarks>
	/// A difference is a word with what the parser and the grammar take it for, without its place: a case more with a
	/// known one is no news. Texts other than words are named by their kind alone. Operators, names and punctuation count
	/// as one kind, plain, since most themes color them alike and the REPL does.
	/// </remarks>
	[Test]
	public async Task The_grammar_agrees_with_the_parser_but_for_the_listed_differences()
	{
		var grammar = LoadGrammar();
		var session = new ReqqSession(new ReqqEngine());
		var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
		var root = RepositoryRoot();
		var files = Directory.EnumerateFiles(Path.Combine(root, "samples"), "*.reqq", SearchOption.AllDirectories)
			.Concat(Directory.EnumerateFiles(Path.Combine(root, "tests", "Reqq.Conformance", "cases"), "*.reqq", SearchOption.AllDirectories));
		var compared = 0;
		foreach (var file in files.Prepend(nameof(Rare)))
		{
			var text = file == nameof(Rare) ? Rare : File.ReadAllText(file).Replace("\r\n", "\n");
			if (text.StartsWith("-- invalid:", StringComparison.Ordinal))
				continue;
			compared++;
			var parser = new ScriptTextKind?[text.Length];
			foreach (var span in session.Classify(text))
				Array.Fill(parser, Plain(span.Kind), span.Start, span.Length);
			var editor = ByGrammar(grammar, text);
			for (var i = 0; i < text.Length; i++)
			{
				if (char.IsWhiteSpace(text[i]) || parser[i] == editor[i])
					continue;
				var start = i;
				var (expected, actual) = (parser[i], editor[i]);
				if (IsWord(text[i]))
				{
					while (start > 0 && IsWord(text[start - 1]))
						start--;
					while (i + 1 < text.Length && IsWord(text[i + 1]))
						i++;
				}
				else
				{
					while (i + 1 < text.Length && !IsWord(text[i + 1]) && text[i + 1] != '\n' && parser[i + 1] == expected && editor[i + 1] == actual)
						i++;
				}

				var what = IsWord(text[start]) && expected is null or ScriptTextKind.Keyword or ScriptTextKind.Type ? text[start..(i + 1)] : "a piece";
				var line = text.AsSpan(0, start).Count('\n') + 1;
				found.TryAdd($"{what}: {Name(expected)}, colored as {Name(actual)}", $"{(file == nameof(Rare) ? file : Path.GetRelativePath(root, file))}({line}): {text.Split('\n')[line - 1].Trim()}");
			}
		}

		// Were the files not found, there would be no difference either.
		await Assert.That(compared).IsGreaterThan(300);
		var listed = File.ReadAllLines(Path.Combine(root, "tests", "Reqq.Hosting.Tests", "grammar-differences.txt")).Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet();
		string[] changes = [.. found.Where(f => !listed.Contains(f.Key)).Select(f => $"new: {f.Key}\n\t{f.Value}")
			.Concat(listed.Where(l => !found.ContainsKey(l)).Select(l => "gone: " + l))];
		// Not compared with an empty text, whose message shows the first few alone.
		if (changes.Length > 0)
			Assert.Fail(string.Join("\n", changes));
	}

	/// <summary>
	/// What the comparison above cannot see, as it takes names and operators for plain text: a procedure's name is a function to
	/// a theme where it is declared, and an escape in a string stands out from the text around it. Also that a hole in an
	/// interpolated string is code, whose <c>}</c> gives the string back, and that a nested comment ends with its own <c>*/</c>.
	/// The scope names are those themes look for, so a renamed scope would lose its color without another test failing.
	/// </summary>
	[Test]
	[Arguments("procedure greet(name)", "greet", "entity.name.function.reqq")]
	[Arguments("say \"a\\tb\"", "\\t", "constant.character.escape.reqq")]
	[Arguments("say $\"a{n}b\"", "n", "variable.other.reqq")]
	[Arguments("say $\"a{n}b\"", "b", "string.quoted.double.interpolated.reqq")]
	[Arguments("/* a /* b */ c */ say", "c", "comment.block.reqq")]
	[Arguments("/* a /* b */ c */ if", "if", "keyword.control.reqq")]
	public async Task A_piece_has_the_scope_themes_know(string line, string piece, string scope)
	{
		var at = line.LastIndexOf(piece, StringComparison.Ordinal);
		var token = LoadGrammar().TokenizeLine(line).Tokens.Last(t => t.StartIndex <= at);
		await Assert.That(token.Scopes[^1]).IsEqualTo(scope);
	}

	/// <summary>
	/// A keyword keeps its shade when the language server's colors replace the grammar's, as they do a moment after a script is
	/// opened: the extension gives each kind of keyword the server tells apart (its modifiers, as <c>ServerTests</c> has them) the
	/// scope the grammar gives the same word. With another one the word would change color before the reader's eyes.
	/// </summary>
	[Test]
	[Arguments("say 1", "say", "keyword")]
	[Arguments("x = a and b", "and", "keyword.wordOperator")]
	[Arguments("procedure f()", "procedure", "keyword.declarator")]
	[Arguments("f = lam x to x", "lam", "keyword.declarator")]
	[Arguments("x as int", "as", "keyword.typeWord")]
	[Arguments("x = true", "true", "keyword.literal")]
	public async Task A_keyword_has_the_grammars_shade_from_the_server_too(string line, string word, string selector)
	{
		using var package = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "editors", "vscode", "package.json")));
		var scope = package.RootElement.GetProperty("contributes").GetProperty("semanticTokenScopes")[0].GetProperty("scopes").GetProperty(selector)[0].GetString()!;
		var at = line.IndexOf(word, StringComparison.Ordinal);
		await Assert.That(LoadGrammar().TokenizeLine(line).Tokens.Last(t => t.StartIndex <= at).Scopes[^1]).IsEqualTo(scope);
	}

	/// <summary>
	/// The editor indents the line after one that opens a block, and no other: a block closed on its own line needs none, and
	/// <c>do</c> or <c>end</c> in a comment or a string opens and closes nothing. The lines are those where a
	/// simpler pattern went wrong. The pattern is JavaScript's to VS Code; what it uses means the same to .NET.
	/// </summary>
	[Test]
	[Arguments("do i = 1 to 3 -- until the end", true)]
	[Arguments("if x then do", true)]
	[Arguments("outer: select", true)]
	[Arguments("try // read it", true)]
	[Arguments("select /* kind */", true)]
	[Arguments("async procedure f(n as int) as int", true)]
	[Arguments("change pattern -- when it is empty", true)]
	[Arguments("else change xs[0]", true)]
	[Arguments("change pattern when \"\" to \"*.cs\"", false)]
	[Arguments("change = 3", false)]
	[Arguments("x = select n -- by its value", true)]
	[Arguments("return select", true)]
	[Arguments("select name.Length", true)]
	[Arguments("x = select n when 1 to 2; end", false)]
	[Arguments("select = 3", false)]
	[Arguments("address db \"select name\"", false)]
	[Arguments("say x -- select one", false)]
	[Arguments("say \"change x\"", false)]
	[Arguments("say \"what\" || pick(lam x do", true)]
	[Arguments("procedure f(n as int) as int; return n; end", false)]
	[Arguments("do i = 1 to 3; say i; end", false)]
	[Arguments("-- what to do", false)]
	[Arguments("say \"what to do next\"", false)]
	[Arguments("say 1 // now do it", false)]
	[Arguments("do = 3", false)]
	[Arguments("say x.do", false)]
	public async Task A_line_that_opens_a_block_indents_the_next(string line, bool indents)
	{
		using var configuration = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "editors", "vscode", "language-configuration.json")));
		var pattern = configuration.RootElement.GetProperty("indentationRules").GetProperty("increaseIndentPattern").GetString()!;
		await Assert.That(Regex.IsMatch(line, pattern)).IsEqualTo(indents);
	}

	static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

	static string Name(ScriptTextKind? kind) => kind?.ToString().ToLowerInvariant() ?? "plain";

	static ScriptTextKind? Plain(ScriptTextKind kind) => kind is ScriptTextKind.Name or ScriptTextKind.Operator ? null : kind;

	/// <summary>What the grammar takes each character of <paramref name="text"/> for, by the innermost scope that says.</summary>
	static ScriptTextKind?[] ByGrammar(IGrammar grammar, string text)
	{
		var kinds = new ScriptTextKind?[text.Length];
		IStateStack? state = null;
		var start = 0;
		foreach (var line in text.Split('\n'))
		{
			// No time limit that a busy machine could reach: a line cut short would look like a difference.
			var result = grammar.TokenizeLine(line, state!, TimeSpan.FromMinutes(1));
			state = result.RuleStack;
			foreach (var token in result.Tokens)
			{
				var end = Math.Min(token.EndIndex, line.Length);
				if (token.StartIndex < end)
					Array.Fill(kinds, token.Scopes.AsEnumerable().Reverse().Select(Kind).FirstOrDefault(k => k.Known).Kind, start + token.StartIndex, end - token.StartIndex);
			}

			start += line.Length + 1;
		}

		return kinds;
	}

	static (bool Known, ScriptTextKind? Kind) Kind(string scope) => scope switch
	{
		_ when scope.StartsWith("comment.", StringComparison.Ordinal) => (true, ScriptTextKind.Comment),
		_ when scope.StartsWith("string.", StringComparison.Ordinal) || scope.StartsWith("constant.character.", StringComparison.Ordinal) => (true, ScriptTextKind.String),
		_ when scope.StartsWith("constant.numeric.", StringComparison.Ordinal) => (true, ScriptTextKind.Number),
		_ when scope.StartsWith("entity.name.type.", StringComparison.Ordinal) => (true, ScriptTextKind.Type),
		"keyword.control.directive.reqq" => (true, ScriptTextKind.Directive),
		_ when scope.StartsWith("keyword.", StringComparison.Ordinal) || scope.StartsWith("storage.", StringComparison.Ordinal) || scope.StartsWith("constant.language.", StringComparison.Ordinal) => (true, ScriptTextKind.Keyword),
		// A hole in a string, its braces included, a name and a procedure's name are plain.
		_ when scope.StartsWith("meta.interpolation.", StringComparison.Ordinal) || scope.StartsWith("variable.", StringComparison.Ordinal)
			|| scope.StartsWith("entity.name.function.", StringComparison.Ordinal) => (true, null),
		_ => (false, null),
	};

	static IGrammar LoadGrammar() => new Registry(new GrammarFile()).LoadGrammar("source.reqq");

	internal static string RepositoryRoot()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
			if (File.Exists(Path.Combine(dir.FullName, "Reqq.slnx")))
				return dir.FullName;
		throw new InvalidOperationException("Reqq.slnx not found above " + AppContext.BaseDirectory);
	}

	/// <summary>
	/// Gives the engine the one grammar, from the repository. It asks for a theme as well, which only colors: an empty one
	/// does, since the tests read the scopes.
	/// </summary>
	sealed class GrammarFile : IRegistryOptions
	{
		public IRawGrammar GetGrammar(string scopeName)
		{
			using var reader = new StreamReader(Path.Combine(RepositoryRoot(), "editors", "vscode", "syntaxes", "reqq.tmLanguage.json"));
			return GrammarReader.ReadGrammarSync(reader);
		}

		public IRawTheme GetDefaultTheme()
		{
			using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes("""{ "name": "none", "tokenColors": [] }""")));
			return ThemeReader.ReadThemeSync(reader);
		}

		public IRawTheme GetTheme(string scopeName) => GetDefaultTheme();

		public ICollection<string> GetInjections(string scopeName) => [];
	}
}
