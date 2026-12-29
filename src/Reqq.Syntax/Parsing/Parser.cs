using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Parsing;

/// <summary>
/// Turns tokens into a syntax tree: hand-written recursive descent for clauses, and precedence
/// climbing for expressions. The grammar is described in <c>docs/language/</c>, from <c>clauses.md</c> on.
/// </summary>
/// <remarks>
/// <para>
/// The parser never throws and always returns a tree. A problem gives a diagnostic and, where a
/// token is missing, a <see cref="NodeFlags.Missing"/> node; tokens that cannot be used are kept
/// as <see cref="NodeKind.Skipped"/> leaves, so the tree still covers every token. Only the first
/// problem in a clause is reported, since later ones are usually caused by it.
/// </para>
/// <para>
/// Keywords are not reserved. At the start of a clause the second token decides first: a name
/// followed by <c>=</c> is an assignment and one followed by <c>as</c> a declaration, whatever the
/// name. Inside a clause, the keywords that separate its parts (<c>then</c>, <c>to</c>,
/// <c>over</c>, …) end an expression, because they never continue one.
/// </para>
/// </remarks>
public static class Parser
{
	/// <summary>Lexes and parses <paramref name="text"/>.</summary>
	public static ParseResult Parse(SourceText text) => Parse(Lexer.Lex(text));

	/// <summary>
	/// How deep a tree's nodes may nest below its root; more is RQ0034. What comes after the parser, the binder first, recurses over the
	/// tree with far more stack for a level than the parser takes, and an overflow of the stack ends the host's process. A fixed limit, so that a
	/// script compiles on every machine or on none: a script thread's 16 MB took every kind tried to 1,400 levels and more, in a debug build.
	/// </summary>
	public const int MaxNesting = 1000;

	/// <summary>What a <c>use</c> needs, for <see cref="DiagnosticCode.Expected"/>: the parser reports it, or the binder where a lone name is no library's namespace.</summary>
	public const string UseNeeds = "a qualified name, of a type or a namespace: 'use System.IO.File' or 'use System.IO'";

	/// <summary>
	/// Lexes and parses <paramref name="text"/>, with blank concatenation on or off as
	/// <paramref name="abutment"/> says, and arithmetic checked or not as <paramref name="isChecked"/>
	/// says, unless the text has its own <c>#abutment</c> or <c>#checked</c>: the code of an
	/// <c>interpret</c> takes its script's (language design §3).
	/// </summary>
	public static ParseResult Parse(SourceText text, bool abutment, bool isChecked = true) => Parse(Lexer.Lex(text), abutment, entry: false, null, isChecked);

	/// <summary>
	/// Lexes and parses <paramref name="text"/> as a REPL entry (language design §13): as a script, except
	/// that an expression or a call as a clause at its top level is an <see cref="NodeKind.Echo"/>, whose
	/// value the REPL says.
	/// </summary>
	/// <remarks>
	/// <paramref name="modes"/>, in the order of their starts, turns blank concatenation and checked
	/// arithmetic on or off from the clause at or after each start to the next: a REPL appends the
	/// procedures of earlier entries to an entry's text, each in the modes of the entry that defined it
	/// (<see cref="ParseResult.AbutmentAt"/>, <see cref="ParseResult.CheckedAt"/>). <paramref name="isChecked"/>
	/// is the entry's own until a <c>#checked</c> says otherwise. With <paramref name="echo"/> false an
	/// expression alone is an error, as in a script: a REPL's <c>#load</c> runs a script so. <paramref name="warnings"/>, in the order
	/// of their starts, are the warnings that are off from each start on, until a <c>#warn</c> says otherwise: the session's for the entry, and
	/// for each procedure those it was defined under (<see cref="ParseResult.WarningsOffAt"/>).
	/// </remarks>
	public static ParseResult ParseEntry(SourceText text, bool abutment, IReadOnlyList<(int Start, bool Abutment, bool Checked)>? modes = null, bool echo = true, bool isChecked = true,
		IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? warnings = null) =>
		Parse(Lexer.Lex(text), abutment, entry: echo, modes, isChecked, warnings);

	/// <summary>Parses the tokens of <paramref name="lex"/>, with blank concatenation on unless <paramref name="abutment"/> or an <c>#abutment</c> says otherwise; as a REPL entry when <paramref name="entry"/> is set.</summary>
	public static ParseResult Parse(LexResult lex, bool abutment = true, bool entry = false) => Parse(lex, abutment, entry, null, isChecked: true);

	/// <summary>Parses the tokens of <paramref name="lex"/>, as a REPL entry with <paramref name="modes"/> when <paramref name="entry"/> is set (see <see cref="ParseEntry"/>).</summary>
	internal static ParseResult Parse(LexResult lex, bool abutment, bool entry, IReadOnlyList<(int Start, bool Abutment, bool Checked)>? modes, bool isChecked,
		IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? warnings = null)
	{
		var parser = new State(lex, abutment, entry, modes is { Count: > 0 } ? [.. modes] : null, isChecked, warnings: warnings);
		parser.ParseCompilationUnit();
		return parser.Finish();
	}

	/// <summary>
	/// Parses a script and the modules it requires as one program (<see cref="Modules"/>): <paramref name="lex"/> has the
	/// tokens of each file, each file's ending with its own <see cref="TokenKind.EndOfFile"/>, and the files after the first
	/// start at <paramref name="moduleStarts"/>. A block a file leaves open ends with it, as at the end of any text; each
	/// module starts in <paramref name="moduleStart"/>'s modes, the script's start modes when it is null, and has its own
	/// directives. <paramref name="loading"/> are the problems found loading the modules, reported with the parser's own.
	/// The first file is a REPL entry when <paramref name="entry"/> is set, with <paramref name="modes"/> as
	/// <see cref="ParseEntry"/> takes them; a module never echoes.
	/// </summary>
	internal static ParseResult ParseModules(LexResult lex, bool abutment, bool isChecked, int[] moduleStarts, IEnumerable<Diagnostic> loading,
		bool entry = false, IReadOnlyList<(int Start, bool Abutment, bool Checked)>? modes = null, (bool Abutment, bool Checked)? moduleStart = null,
		IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? warnings = null)
	{
		var parser = new State(lex, abutment, entry, modes is { Count: > 0 } ? [.. modes] : null, isChecked, moduleStarts, loading, moduleStart, warnings);
		parser.ParseCompilationUnit();
		return parser.Finish();
	}

	/// <summary>
	/// The set of the one keyword <paramref name="keyword"/>. A set is a ulong, and there are more than 64 keywords: one
	/// that could not be in a set is a mistake in the parser, which a shift (counted modulo 64) would turn into another
	/// keyword's bit without a word, so it throws. Sets hold block ends and select's words, which are all below 64
	/// (RecoveryAndInvariantTests). The highest, <see cref="Keyword.When"/>, is 62: a second keyword
	/// added before it in <see cref="Keyword"/> needs wider sets, or its member placed after <c>Xor</c>.
	/// </summary>
	static ulong Bit(Keyword keyword) =>
		(int)keyword < 64 ? 1UL << (int)keyword : throw new InvalidOperationException($"The keyword '{keyword}' is past the 64 a keyword set holds.");

	/// <summary>Whether <paramref name="keyword"/> is in <paramref name="keywords"/>: a token's keyword may be any, and one past 64 is in no set.</summary>
	static bool In(ulong keywords, Keyword keyword) => (int)keyword < 64 && (keywords & 1UL << (int)keyword) != 0;

	const ulong blockEnds = 1UL << (int)Keyword.End | 1UL << (int)Keyword.Catch | 1UL << (int)Keyword.Finally;

	static bool Is(in Token token, Keyword keyword) =>
		token.Keyword == keyword && token.Kind == TokenKind.Identifier && (token.Flags & TokenFlags.KeywordCaseMismatch) == 0;

	/// <summary>Like <see cref="Is"/>, but also true for the keyword in another case, where the caller reports RQ0021 and goes on.</summary>
	static bool IsLoose(in Token token, Keyword keyword) =>
		token.Keyword == keyword && token.Kind == TokenKind.Identifier;

	static bool IsAssignment(TokenKind kind) => kind is TokenKind.Equals or TokenKind.PlusEquals or TokenKind.MinusEquals
		or TokenKind.StarEquals or TokenKind.SlashEquals or TokenKind.PercentEquals or TokenKind.StarStarEquals or TokenKind.BarBarEquals;

	/// <summary>Whether a name followed by <paramref name="next"/> is being defined rather than used as a keyword: <c>end = 1</c>, <c>end:</c>, <c>end as int</c>.</summary>
	static bool StartsDefinition(in Token next) =>
		IsAssignment(next.Kind) || next.Kind == TokenKind.Colon || Is(next, Keyword.As);

	static bool IsInstruction(Keyword keyword) => keyword is Keyword.Say or Keyword.Warn or Keyword.Do or Keyword.Try or Keyword.If or Keyword.Select
		or Keyword.Leave or Keyword.Iterate or Keyword.Jump or Keyword.Return or Keyword.Exit or Keyword.Nop or Keyword.Call
		or Keyword.Procedure or Keyword.Raise or Keyword.Address or Keyword.Interpret or Keyword.Trace
		or Keyword.Parse or Keyword.Arg or Keyword.Pull
		// Not instructions, but a clause that starts with one is misplaced, which deserves its own message.
		or Keyword.End or Keyword.Then or Keyword.Else or Keyword.When or Keyword.Default or Keyword.Catch or Keyword.Finally;

	/// <summary>Keywords that never start a term of a blank concatenation, so an expression ends before them: <c>if x then</c>, <c>do i = 1 to n</c>.</summary>
	static bool EndsExpression(Keyword keyword) => keyword is Keyword.And or Keyword.Or or Keyword.Xor or Keyword.Not
		or Keyword.Shl or Keyword.Shr or Keyword.Ushr or Keyword.Is or Keyword.Of or Keyword.Default
		or Keyword.As or Keyword.Then or Keyword.Else or Keyword.To or Keyword.By or Keyword.Over or Keyword.While
		or Keyword.Until or Keyword.When or Keyword.Expose or Keyword.Using or Keyword.Catch or Keyword.Finally
		or Keyword.Anyway or Keyword.Lam or Keyword.End;

	static bool StartsConcatenationTerm(in Token token) => token.Kind switch
	{
		TokenKind.Number or TokenKind.String or TokenKind.Utf8String or TokenKind.HexString or TokenKind.BinaryString
			or TokenKind.Char or TokenKind.InterpolatedStringStart or TokenKind.OpenParen or TokenKind.OpenBracket => true,
		TokenKind.Identifier => (token.Flags & TokenFlags.KeywordCaseMismatch) != 0 || !EndsExpression(token.Keyword),
		_ => false,
	};

	/// <summary>
	/// Whether <c>await</c> in <paramref name="token"/> is the operator: only when <paramref name="next"/>, on the
	/// same line, can start its operand. Otherwise it is a name (<c>await = 3</c>, <c>say await</c>), so the
	/// keyword stays unreserved. <c>-</c> and <c>+</c> do not count: awaiting a negated number means nothing.
	/// A dot with a blank before it does (<c>await .task</c>, a terse lambda's item), unless it starts a line, which goes on with the name.
	/// </summary>
	static bool IsAwait(in Token token, in Token next, bool lineBreakEnds) =>
		Is(token, Keyword.Await)
		&& (StartsConcatenationTerm(next) || next.Kind == TokenKind.Dot && (next.Flags & (TokenFlags.PrecededByBlank | TokenFlags.FirstOnLine)) == TokenFlags.PrecededByBlank)
		&& !(lineBreakEnds && (next.Flags & TokenFlags.FirstOnLine) != 0);

	static bool IsStringStart(TokenKind kind) => kind is TokenKind.String or TokenKind.Utf8String or TokenKind.HexString
		or TokenKind.BinaryString or TokenKind.InterpolatedStringStart;

	/// <summary>The binding power of <c>is</c> and of the comparisons.</summary>
	const int isPrecedence = 5;
	/// <summary>
	/// The binding power of a binary operator, higher binding tighter; 0 when the token is not one.
	/// The levels are those of the numeric model, § 5. Concatenation (6) has no token when it is a
	/// blank or abuttal; <see cref="State.ParseBinaryRest"/> handles that.
	/// </summary>
	static int BinaryPrecedence(in Token token)
	{
		switch (token.Kind)
		{
			case TokenKind.StarStar:
				return 10;
			case TokenKind.Star or TokenKind.Slash or TokenKind.Percent:
				return 9;
			case TokenKind.Plus or TokenKind.Minus:
				return 8;
			case TokenKind.BarBar:
				return 6;
			case TokenKind.Equals or TokenKind.LessGreater or TokenKind.Less or TokenKind.Greater
				or TokenKind.LessEquals or TokenKind.GreaterEquals or TokenKind.EqualsEquals:
				return 5;
			case TokenKind.Identifier when (token.Flags & TokenFlags.KeywordCaseMismatch) == 0:
				return token.Keyword switch
				{
					Keyword.Shl or Keyword.Shr or Keyword.Ushr => 7,
					Keyword.Is => isPrecedence,
					Keyword.And => 4,
					Keyword.Xor => 3,
					Keyword.Or => 2,
					Keyword.Default => 1,
					_ => 0,
				};
			default:
				return 0;
		}
	}

	const int concatenationPrecedence = 6;
	const int powerPrecedence = 10;

	static bool IsCallable(NodeKind kind) => kind is NodeKind.Name or NodeKind.MemberAccess or NodeKind.Call or NodeKind.Index or NodeKind.Generic;

	static bool IsTypeName(NodeKind kind) => kind is NodeKind.Name or NodeKind.MemberAccess or NodeKind.Nullable;

	/// <summary>How much of <paramref name="line"/>, a directive's whole line, is the directive: all before a comment and the blanks in front of that.</summary>
	internal static int DirectiveLength(ReadOnlySpan<byte> line)
	{
		for (var i = 0; i + 1 < line.Length; i++)
			if (line[i] == '-' && line[i + 1] == '-' || line[i] == '/' && line[i + 1] is ((byte)'/' or (byte)'*'))
				return line[..i].TrimEnd(" \t"u8).Length;
		return line.TrimEnd(" \t\r"u8).Length;
	}

	ref struct State
	{
		readonly LexResult lex;
		readonly ReadOnlySpan<Token> tokens;
		readonly ReadOnlySpan<byte> text;
		readonly List<Diagnostic> diagnostics = [];
		Node[] nodes;
		int count;

		/// <summary>The token no blank concatenation takes in, as a condition without its <c>then</c> ends before it (<see cref="ParseConditionThen"/>); -1 for none.</summary>
		int conditionEnd = -1;

		/// <summary>The instruction that each condition without its <c>then</c> ends before, by the condition's first token; null for none yet.</summary>
		Dictionary<int, int>? conditionEnds;

		/// <summary>The last string that touched the one before it (RQ0049), so a chain of them is reported once; -1 for none.</summary>
		int touching = -1;
		int pos;

		/// <summary>Whether the current clause already has a parser diagnostic; later ones are suppressed.</summary>
		bool reported;
		bool incomplete;
		bool abutment = true;
		bool sawClause;

		/// <summary>Whether a clause other than a <c>use</c> has been parsed: a <c>use</c> after one is RQ0040.</summary>
		bool sawInstruction;

		/// <summary>Whether the parser ran out of stack and skipped the rest of the text (see <see cref="TooDeep"/>).</summary>
		bool tooDeep;

		/// <summary>How many <c>do address</c> blocks the parser is in: inside one, a clause that starts with a string is a command.</summary>
		int addressDepth;

		/// <summary>How many brackets and interpolation holes are open.</summary>
		int bracketDepth;

		/// <summary>
		/// The bracket depth at which a token that starts a line also starts a clause, or -1. Set in
		/// the body of a block lambda inside brackets (<c>xs.ForEach(lam x do … end)</c>), where the
		/// lexer, which keeps a clause open while a bracket is, gives no clause ends.
		/// </summary>
		int lineBreakDepth = -1;

		/// <summary>The name token of a label just parsed, for the <c>do</c> or <c>select</c> it names; -1 when none.</summary>
		int pendingLabel = -1;

		/// <summary>
		/// The bracket depth at which <c>with</c> ends an expression, or -1: set for the expression of
		/// <c>parse value … with</c> and for a command, which <c>with input</c> may follow. Inside brackets it
		/// is a name again.
		/// </summary>
		int withDepth = -1;

		/// <summary>Whether the text is a REPL entry, whose top-level expressions are <see cref="NodeKind.Echo"/>s; not in the modules after it.</summary>
		bool entry;

		/// <summary>How many lists of clauses the parser is in: 1 at the top level.</summary>
		int nesting;

		/// <summary>
		/// Whether the clauses being parsed are a <c>try</c>'s own: its block, its <c>catch</c> bodies or its
		/// <c>finally</c>, where a <c>catch</c> clause may start. There a clause that starts with <c>catch</c>
		/// is always the keyword, so <c>catch as FormatException</c> is a <c>catch</c> with a type and no
		/// name, not a variable named <c>catch</c> (language design §7, Errors). A block nested in one
		/// turns it off: <c>catch</c> is a name again where no <c>catch</c> clause can start.
		/// </summary>
		bool tryBlock;

		/// <summary>How many procedure and block lambda bodies the parser is in: an entry echoes only outside them.</summary>
		int bodies;

		/// <summary>Where blank concatenation and checked arithmetic turn on or off in an entry (see <see cref="ParseEntry"/>); null for nowhere.</summary>
		readonly (int Start, bool Abutment, bool Checked)[]? modes;

		/// <summary>The next of <see cref="modes"/> to take.</summary>
		int nextMode;

		/// <summary>The file's mode, as it was before the first of <see cref="modes"/>.</summary>
		bool fileAbutment;

		/// <summary>Whether arithmetic is checked: the caller's, until <c>#checked</c> says otherwise. The parser only records it, for the binder.</summary>
		bool isChecked;

		/// <summary>The file's <see cref="isChecked"/>, as it was before the first of <see cref="modes"/>.</summary>
		bool fileChecked;

		/// <summary>The warnings that are off from each place on, in order (<see cref="WarningSettings"/>): the caller's, each module's, which starts with the default, and each <c>#warn</c>'s; null for the default throughout.</summary>
		List<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? warnings;

		/// <summary>The name a <c>#culture</c> gives, <c>""</c> for none, and where it is; null without one. The binder looks the name up.</summary>
		string? cultureName;
		TextSpan cultureSpan;

		/// <summary>Where each module of the program starts (<see cref="ParseModules"/>); null for a text that is one file.</summary>
		readonly int[]? moduleStarts;

		/// <summary>The modes each module starts in: the script's, as the caller gave them, unless the caller gave others for modules.</summary>
		readonly bool startAbutment, startChecked;

		/// <summary>Each module's start and modes, once the parser has reached it; null before the first.</summary>
		List<(int Start, bool Abutment, bool Checked)>? moduleModes;

		public State(LexResult lex, bool abutment, bool entry, (int Start, bool Abutment, bool Checked)[]? modes, bool isChecked, int[]? moduleStarts = null, IEnumerable<Diagnostic>? loading = null,
			(bool Abutment, bool Checked)? moduleStart = null, IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? warnings = null)
		{
			this.lex = lex;
			this.abutment = abutment;
			this.isChecked = isChecked;
			(startAbutment, startChecked) = moduleStart ?? (abutment, isChecked);
			this.entry = entry;
			this.modes = modes;
			this.moduleStarts = moduleStarts;
			if (loading is not null)
				diagnostics.AddRange(loading);
			if (warnings is { Count: > 0 })
			{
				this.warnings = [.. warnings];
				AddModuleWarnings();
			}

			tokens = lex.Tokens;
			text = lex.Source.Utf8.Span;
			// A node per token, more or less, plus the implicit ones.
			nodes = new Node[lex.Count + lex.Count / 2 + 4];
		}

		readonly ref readonly Token Current => ref tokens[pos];

		readonly ref readonly Token Peek(int offset) => ref tokens[Math.Min(pos + offset, tokens.Length - 1)];

		/// <summary>Where a missing token is reported: the current token, or the empty span before a clause end.</summary>
		readonly TextSpan Here => Current.Kind is TokenKind.EndOfClause or TokenKind.EndOfFile ? new(Current.Start, 0) : Current.Span;

		readonly bool At(Keyword keyword) => Is(Current, keyword);

		readonly bool AtLoose(Keyword keyword) => IsLoose(Current, keyword);

		/// <summary>Whether the current token is the <c>await</c> operator (see <see cref="IsAwait"/>).</summary>
		readonly bool AtAwait() => IsAwait(Current, Peek(1), bracketDepth == lineBreakDepth);

		/// <summary>
		/// Whether a line break ends the clause here (see <see cref="lineBreakDepth"/>). Not before a <c>.</c>, which goes on with
		/// the line before, as the lexer has it outside brackets.
		/// </summary>
		readonly bool AtLineBreak() => bracketDepth == lineBreakDepth && (Current.Flags & TokenFlags.FirstOnLine) != 0 && !AtChainedLine();

		/// <summary>Whether the current token is a <c>.</c> that starts a line, and so goes on with the one before; the <c>..</c> of a spread does not.</summary>
		readonly bool AtChainedLine() =>
			Current.Kind == TokenKind.Dot && (Current.Flags & TokenFlags.FirstOnLine) != 0
			&& (Peek(1).Kind != TokenKind.Dot || (Peek(1).Flags & TokenFlags.PrecededByBlank) != 0);

		/// <summary>Whether the current clause is over: a clause end, the end of the text, or an <c>else</c> that belongs to an <c>if</c>.</summary>
		readonly bool AtClauseEnd() =>
			Current.Kind is TokenKind.EndOfClause or TokenKind.EndOfFile || Is(Current, Keyword.Else) || AtLineBreak();

		readonly bool IsTerminator(ulong keywords) => IsTerminatorAt(pos, keywords);

		/// <summary>
		/// Whether the token at <paramref name="index"/> is one of <paramref name="keywords"/> used as a keyword, not as a
		/// name being defined; <c>catch</c> in a <c>try</c>'s own clauses is always the keyword (see <see cref="tryBlock"/>).
		/// </summary>
		readonly bool IsTerminatorAt(int index, ulong keywords) =>
			tokens[index].Kind == TokenKind.Identifier && tokens[index].Keyword != Keyword.None
			&& In(keywords, tokens[index].Keyword)
			&& (!StartsDefinition(tokens[Math.Min(index + 1, tokens.Length - 1)]) || tryBlock && tokens[index].Keyword == Keyword.Catch);

		public ParseResult Finish()
		{
			if (!tooDeep && count > MaxNesting && FindTooDeep() is { } deep)
			{
				tooDeep = true;
				diagnostics.Add(new Diagnostic(DiagnosticCode.NestedTooDeeply, tokens[deep.Token].Span));
			}

			// All at the end, and not where each is found, so that this is the one place that asks.
			for (var i = diagnostics.Count - 1; i >= 0; i--)
				if (!WarningSettings.Reports(warnings, diagnostics[i]))
					diagnostics.RemoveAt(i);

			var result = Make();
			result.IsTooDeep = tooDeep;
			result.warnings = warnings;
			return result;
		}

		/// <summary>
		/// A node more than <see cref="MaxNesting"/> levels below the root, or null. The nodes are in postorder, so from the end each comes after
		/// all those it is in: the ones whose subtree has not started yet.
		/// </summary>
		readonly Node? FindTooDeep()
		{
			Span<int> starts = stackalloc int[MaxNesting];
			var depth = 0;
			for (var i = count - 1; i >= 0; i--)
			{
				// A leaf, which most nodes are, nests nothing: skipping them halves what this pass costs.
				var size = nodes[i].SubtreeSize;
				if (size == 1)
					continue;
				while (depth > 0 && starts[depth - 1] > i)
					depth--;
				if (depth == starts.Length)
					return nodes[i];
				starts[depth++] = i - size + 1;
			}

			return null;
		}

		readonly ParseResult Make()
		{
			IReadOnlyList<Diagnostic> all = lex.Diagnostics;
			if (diagnostics.Count > 0)
			{
				// The parser's list is in source order except for an unclosed block, reported at its
				// opener once the end of the text is reached. An insertion sort fixes that and, unlike
				// List.Sort, keeps diagnostics at the same position in the order they were found.
				for (var k = 1; k < diagnostics.Count; k++)
				{
					var d = diagnostics[k];
					var m = k - 1;
					for (; m >= 0 && diagnostics[m].Span.Start > d.Span.Start; m--)
						diagnostics[m + 1] = diagnostics[m];
					diagnostics[m + 1] = d;
				}

				var merged = new List<Diagnostic>(all.Count + diagnostics.Count);
				int i = 0, j = 0;
				while (i < all.Count || j < diagnostics.Count)
				{
					if (j == diagnostics.Count || (i < all.Count && all[i].Span.Start <= diagnostics[j].Span.Start))
						merged.Add(all[i++]);
					else
						merged.Add(diagnostics[j++]);
				}

				all = merged;
			}

			if (moduleModes is not null)
			{
				moduleModes[^1] = (moduleModes[^1].Start, abutment, isChecked);
				// An entry's parts first: they are all before the first module.
				return new ParseResult(lex, nodes, count, all, incomplete || lex.IsIncomplete, fileAbutment, fileChecked, cultureName, cultureSpan,
					nextMode == 0 ? [.. moduleModes] : [.. modes.AsSpan(0, nextMode), .. moduleModes], moduleStarts);
			}

			return nextMode == 0
				? new ParseResult(lex, nodes, count, all, incomplete || lex.IsIncomplete, abutment, isChecked, cultureName, cultureSpan, null, moduleStarts)
				: new ParseResult(lex, nodes, count, all, incomplete || lex.IsIncomplete, fileAbutment, fileChecked, cultureName, cultureSpan, modes.AsSpan(0, nextMode).ToArray());
		}

		// ── Building the tree ───────────────────────────────────────────────────────

		void Add(Node node)
		{
			if (count == nodes.Length)
				Array.Resize(ref nodes, nodes.Length * 2);
			nodes[count++] = node;
		}

		/// <summary>Adds a leaf that owns the current token, and moves past it.</summary>
		void Leaf(NodeKind kind)
		{
			Add(new Node(pos, 1, kind));
			pos++;
		}

		void MissingLeaf(NodeKind kind) => Add(new Node(pos, 1, kind, NodeFlags.Missing));

		/// <summary>Adds a node that owns <paramref name="token"/> and has the nodes from <paramref name="start"/> on as its children.</summary>
		void Close(NodeKind kind, int start, int token) => Add(new Node(token, count - start + 1, kind));

		/// <summary>Adds an implicit node over the nodes from <paramref name="start"/> on, whose first token is <paramref name="startToken"/>.</summary>
		void CloseImplicit(NodeKind kind, int start, int startToken) =>
			Add(new Node(startToken, count - start + 1, kind, NodeFlags.Implicit));

		/// <summary>Moves past a keyword the caller's node will own, reporting it if it is in the wrong case.</summary>
		int TakeKeyword()
		{
			CheckKeywordCase();
			return pos++;
		}

		/// <summary>Adds a <see cref="NodeKind.Token"/> leaf for a keyword, reporting it if it is in the wrong case.</summary>
		void KeywordLeaf()
		{
			CheckKeywordCase();
			Leaf(NodeKind.Token);
		}

		void CheckKeywordCase()
		{
			if ((Current.Flags & TokenFlags.KeywordCaseMismatch) != 0)
				Report(DiagnosticCode.KeywordCase, Current.Span, Keywords.GetText(Current.Keyword));
		}

		void Expect(TokenKind kind, string what)
		{
			if (Current.Kind == kind)
				Leaf(NodeKind.Token);
			else
			{
				Report(DiagnosticCode.Expected, Here, what);
				MissingLeaf(NodeKind.Token);
			}
		}

		void ExpectKeyword(Keyword keyword)
		{
			if (AtLoose(keyword))
				KeywordLeaf();
			else
			{
				Report(DiagnosticCode.Expected, Here, $"'{Keywords.GetText(keyword)}'");
				MissingLeaf(NodeKind.Token);
			}
		}

		void ExpectName()
		{
			if (Current.Kind == TokenKind.Identifier)
				Leaf(NodeKind.Name);
			else
			{
				Report(DiagnosticCode.Expected, Here, "a name");
				MissingLeaf(NodeKind.Name);
			}
		}

		// ── Diagnostics ─────────────────────────────────────────────────────────────

		void Report(DiagnosticCode code, TextSpan span, string? argument = null, string? argument2 = null)
		{
			// After TooDeep, what is missing is missing only because the rest was skipped.
			if (reported || tooDeep)
				return;
			reported = true;
			diagnostics.Add(new Diagnostic(code, span, argument, argument2));
		}

		readonly string Describe(in Token token)
		{
			if (token.Kind == TokenKind.EndOfFile)
				return "end of file";
			var s = lex.GetString(token);
			return s.Length <= 24 ? $"'{s}'" : $"'{s[..20]}…'";
		}

		/// <summary>Whether a token from <paramref name="first"/> up to the current one has a lexer diagnostic, which already explains what follows.</summary>
		readonly bool HasLexErrorSince(int first)
		{
			for (var i = first; i < pos; i++)
				if (tokens[i].Kind == TokenKind.Bad || (tokens[i].Flags & TokenFlags.HasError) != 0)
					return true;
			return false;
		}

		/// <summary>
		/// RQ0052 when the name at <paramref name="token"/>, which the script gives something of its own, is one an expression always
		/// reads as something else: <c>true = 3</c> would be lost, as <c>say true</c> still writes <c>True</c>. Every other keyword is
		/// a name where a value starts, so it can be read back.
		/// </summary>
		void CheckName(int token)
		{
			ref readonly var name = ref tokens[token];
			if (!Is(name, name.Keyword))
				return;
			var reads = name.Keyword switch
			{
				Keyword.True or Keyword.False or Keyword.Null => "that value",
				Keyword.Not => "the operator 'not'",
				Keyword.Lam => "the start of a lambda",
				_ => null,
			};
			if (reads is not null)
				Report(DiagnosticCode.NameNeverRead, name.Span, Keywords.GetText(name.Keyword), reads);
		}

		/// <summary>
		/// After an operator: moves past the end of its line, as the clause goes on with the next one (language design §3, <i>Clauses
		/// and lines</i>). A <c>;</c> ends the clause all the same, and so does a next line that starts with an instruction: the
		/// operand is then missing (RQ0019), rather than a variable named <c>say</c>. So does one that reads as an assignment, <c>y = 3</c>, or
		/// <c>x = 1 +</c> above it would quietly be a comparison; but not after <c>and</c>, <c>or</c> and <c>xor</c>, which join comparisons. At the end of the text more is to come, as
		/// after an open bracket, so a REPL asks for it.
		/// </summary>
		void GoOnAfterOperator()
		{
			if (Current.Kind != TokenKind.EndOfClause || Current.End > Current.Start && text[Current.Start] == ';')
				return;
			ref readonly var next = ref Peek(1);
			if (next.Kind == TokenKind.EndOfFile)
				incomplete = true;
			else if (next.Kind == TokenKind.Identifier && Peek(2).Kind == TokenKind.Equals
				? Is(tokens[pos - 1], Keyword.And) || Is(tokens[pos - 1], Keyword.Or) || Is(tokens[pos - 1], Keyword.Xor)
				: !Is(next, next.Keyword) || !IsInstruction(next.Keyword) || StartsDefinition(Peek(2)))
				pos++;
		}

		/// <summary>What a clause that is not one, from <paramref name="first"/> on, may have meant to call: the name or the member <c>log "done"</c> starts with; null when it starts with neither, or goes on with an operator.</summary>
		readonly string? MeantToCall(int first)
		{
			if (nodes[count - 1].Kind is not (NodeKind.Name or NodeKind.MemberAccess or NodeKind.BlankConcatenation) || tokens[first].Kind != TokenKind.Identifier)
				return null;
			var last = first;
			while (tokens[last + 1].Kind == TokenKind.Dot && tokens[last + 2].Kind == TokenKind.Identifier)
				last += 2;
			if (last + 1 < pos && (tokens[last + 1].Flags & TokenFlags.PrecededByBlank) == 0)
				return null;
			return Encoding.UTF8.GetString(text[tokens[first].Start..tokens[last].End]);
		}

		void ExpectEndOfClause()
		{
			if (AtClauseEnd())
				return;
			// A token the lexer could not make sense of was reported already.
			if (AtOtherwise())
				Report(DiagnosticCode.Expected, Current.Span, otherwiseHint);
			else if (Current.Kind != TokenKind.Bad)
				Report(DiagnosticCode.UnexpectedToken, Current.Span, Describe(Current), Current.Keyword != Keyword.None ? lex.GetString(Current) : null);
			SkipRest();
		}

		void SkipRest()
		{
			while (!AtClauseEnd())
				Leaf(NodeKind.Skipped);
		}

		/// <summary>
		/// Whether the stack is too short to go one level deeper. Recursive descent recurses once per
		/// nesting level, and a stack overflow cannot be caught, so for a host it would end the
		/// process; checked where the recursion goes through (clauses, unary operands, types).
		/// </summary>
		bool TooDeep()
		{
			if (RuntimeHelpers.TryEnsureSufficientExecutionStack())
				return false;

			// Give up on the rest of the text, without recursion: every caller then meets the end of
			// the text and unwinds.
			if (!tooDeep)
				diagnostics.Add(new Diagnostic(DiagnosticCode.NestedTooDeeply, Here));
			tooDeep = true;
			while (Current.Kind != TokenKind.EndOfFile)
			{
				if (Current.Kind == TokenKind.EndOfClause)
					pos++;
				else
					Leaf(NodeKind.Skipped);
			}

			return true;
		}

		void SkipClauseEnds()
		{
			while (Current.Kind == TokenKind.EndOfClause)
				pos++;
		}

		/// <summary>Moves past clause ends when <paramref name="keyword"/> comes after them, so it may start the next line: <c>if x</c>, newline, <c>then …</c>.</summary>
		void SkipClauseEndsBefore(Keyword keyword)
		{
			var i = pos;
			while (tokens[i].Kind == TokenKind.EndOfClause)
				i++;
			if (IsLoose(tokens[i], keyword))
				pos = i;
		}

		// ── Clauses ─────────────────────────────────────────────────────────────────

		public void ParseCompilationUnit()
		{
			ParseStatements(0);
			Close(NodeKind.CompilationUnit, 0, pos);
		}

		/// <summary>
		/// Parses clauses until the end of the text or a keyword in <paramref name="terminators"/>, which is
		/// left for the caller. <paramref name="tryBlock"/>: the clauses are a <c>try</c>'s own (see <see cref="tryBlock"/>).
		/// </summary>
		void ParseStatements(ulong terminators, bool tryBlock = false)
		{
			var outerTry = this.tryBlock;
			this.tryBlock = tryBlock;
			nesting++;
			while (true)
			{
				SkipClauseEnds();
				// The end of a file with a module after it (ParseModules): the module's clauses follow, at the top level.
				if (Current.Kind == TokenKind.EndOfFile && nesting == 1 && pos < tokens.Length - 1)
				{
					pos++;
					EnterModule();
					continue;
				}

				if (Current.Kind == TokenKind.EndOfFile || IsTerminator(terminators))
					break;

				if (nesting == 1 && modes is not null)
					while (nextMode < modes.Length && Current.Start >= modes[nextMode].Start)
					{
						if (nextMode == 0)
							(fileAbutment, fileChecked) = (abutment, isChecked);
						(_, abutment, isChecked) = modes[nextMode++];
					}

				var before = pos;
				ParseStatement();
				if (pos == before)
					Leaf(NodeKind.Skipped);
			}
			nesting--;
			this.tryBlock = outerTry;
		}

		/// <summary>Starts the next module: the modes the script started in, until its own directives, and its own top.</summary>
		void EnterModule()
		{
			if (moduleModes is null)
			{
				// An entry's file modes were kept when its first part's were taken.
				if (nextMode == 0)
					(fileAbutment, fileChecked) = (abutment, isChecked);
				// Every part of an entry starts before its modules: none is left to turn a mode inside one.
				if (modes is not null)
					nextMode = modes.Length;
				moduleModes = [];
				entry = false;
			}
			else
				moduleModes[^1] = (moduleModes[^1].Start, abutment, isChecked);

			moduleModes.Add((moduleStarts![moduleModes.Count], startAbutment, startChecked));
			(abutment, isChecked) = (startAbutment, startChecked);
			sawClause = sawInstruction = false;
		}

		void ParseStatement()
		{
			if (TooDeep())
				return;
			reported = false;
			ref readonly var first = ref Current;
			// Before the label is taken: a '#warn' between a label and its loop leaves the loop its name.
			if (first.Kind == TokenKind.Directive)
			{
				ParseDirective();
				ExpectEndOfClause();
				return;
			}

			var label = pendingLabel;
			pendingLabel = -1;

			sawClause = true;
			if (first.Kind == TokenKind.Identifier)
			{
				ref readonly var next = ref Peek(1);

				// 'use' is a keyword only before a type's name: 'use = 1', 'use as int' and 'use(x)' are a variable's.
				// 'USE A.B' too, reported (RQ0021) as any instruction keyword in another case is.
				if (IsLoose(first, Keyword.Use) && next.Kind == TokenKind.Identifier && !Is(next, Keyword.As))
				{
					ParseUse();
					ExpectEndOfClause();
					return;
				}

				// 'requires' is a keyword only before a string, or 'library' or 'package' and one: 'requires = 1' and 'requires(x)' are a variable's.
				if (IsLoose(first, Keyword.Requires) && (next.Kind == TokenKind.String || (IsWord(next, "library"u8) || IsWord(next, "package"u8)) && Peek(2).Kind == TokenKind.String))
				{
					ParseRequires();
					ExpectEndOfClause();
					return;
				}

				sawInstruction = true;
				if (next.Kind == TokenKind.Colon)
				{
					// A label ends nothing: the clause it names may follow on the same line.
					ParseLabel();
					return;
				}

				if (Is(next, Keyword.As))
					ParseDeclaration(allowValue: true);
				else if (IsAssignment(next.Kind))
					ParseNameAssignment();
				// 'constant' is a keyword only before a name and its '=' or 'as': 'constant = 1' and 'say constant x' are a variable's.
				else if (IsLoose(first, Keyword.Constant) && next.Kind == TokenKind.Identifier && (Peek(2).Kind == TokenKind.Equals || Is(Peek(2), Keyword.As)))
					ParseConstant(NodeKind.Constant);
				// 'readonly' too: 'readonly = 1' and 'say readonly x' are a variable's.
				else if (IsLoose(first, Keyword.Readonly) && next.Kind == TokenKind.Identifier && (Peek(2).Kind == TokenKind.Equals || Is(Peek(2), Keyword.As)))
					ParseConstant(NodeKind.ReadOnly);
				// 'change' only before a name on its line: 'change = 1', 'change(x)', 'change.Name' and 'change is 1' are a variable's.
				else if (IsLoose(first, Keyword.Change) && next.Kind == TokenKind.Identifier && StartsConcatenationTerm(next) && (next.Flags & TokenFlags.FirstOnLine) == 0)
					ParseChange();
				// 'async' is a keyword only before 'procedure': 'async = 1' and 'say async' are a variable's.
				else if (IsLoose(first, Keyword.Async) && IsLoose(next, Keyword.Procedure))
					ParseProcedure(async: true);
				else if (InstructionKeyword() is var keyword and not Keyword.None)
					ParseInstruction(keyword, label);
				else
					ParseExpressionClause();
			}
			else
			{
				sawInstruction = true;
				ParseExpressionClause();
			}

			ExpectEndOfClause();
		}

		/// <summary>
		/// <c>use System.IO.File, …</c> (.NET interop §1): the types the script needs, each by its
		/// qualified name, a generic one with placeholders for its type parameters. Only at the top of
		/// the script, before its first instruction (RQ0040); a block or a procedure comes after one.
		/// </summary>
		void ParseUse()
		{
			var start = count;
			if (sawInstruction)
				Report(DiagnosticCode.UseTooLate, Current.Span);
			var keyword = TakeKeyword();
			ParseUseType();
			while (Current.Kind == TokenKind.Comma)
			{
				Leaf(NodeKind.Token);
				ParseUseType();
			}

			Close(NodeKind.Use, start, keyword);
		}

		/// <summary>
		/// <c>requires "path"</c> (language design §7, <i>Modules</i>): a module the program loads, which
		/// <see cref="Modules"/> found before the parse; <c>requires library "path"</c>, a .NET library, or <c>requires package "id" "version"</c>,
		/// a NuGet package, which the binder asks for. Only at the top of its file, before the first instruction (RQ0045).
		/// </summary>
		void ParseRequires()
		{
			var start = count;
			if (sawInstruction)
				Report(DiagnosticCode.RequiresTooLate, Current.Span);
			var keyword = TakeKeyword();
			var kind = IsWord(Current, "library"u8) ? NodeKind.RequiresLibrary : IsWord(Current, "package"u8) ? NodeKind.RequiresPackage : NodeKind.Requires;
			if (kind != NodeKind.Requires)
				Leaf(NodeKind.Token);
			Leaf(NodeKind.Literal);
			if (kind == NodeKind.RequiresPackage)
			{
				if (Current.Kind == TokenKind.String)
					Leaf(NodeKind.Literal);
				else
				{
					Report(DiagnosticCode.Expected, Here, "the package's version, as a string: requires package \"Dapper\" \"2.1.35\"");
					MissingLeaf(NodeKind.Literal);
				}
			}

			Close(kind, start, keyword);
		}

		/// <summary>Whether <paramref name="token"/> is <paramref name="word"/>, <c>library</c> or <c>package</c>, which is a keyword nowhere but after <c>requires</c>.</summary>
		readonly bool IsWord(in Token token, ReadOnlySpan<byte> word) =>
			token.Kind == TokenKind.Identifier && text.Slice(token.Start, token.Length).SequenceEqual(word);

		void ParseUseType()
		{
			// A lone name is one too: of a library's namespace, 'use Dapper'. Whether there is such a library is the binder's to say.
			if (Current.Kind != TokenKind.Identifier)
				Report(DiagnosticCode.Expected, Here, UseNeeds);
			ParseType();
			// 'A.B? of T' is the binder's to report, where the Generic's name can be seen.
			if (nodes[count - 1].Kind == NodeKind.Nullable)
				Report(DiagnosticCode.Expected, tokens[nodes[count - 1].Token].Span, "a type without '?': a 'use' names the type itself");
		}

		/// <summary>
		/// The instruction the current token starts, or <see cref="Keyword.None"/>. A keyword in the
		/// wrong case still counts, with a diagnostic, unless a call or a member access shows it is
		/// a name: <c>Exit(1)</c> may be a .NET method.
		/// </summary>
		Keyword InstructionKeyword()
		{
			ref readonly var token = ref Current;
			var keyword = token.Keyword;
			if (keyword == Keyword.None || !IsInstruction(keyword))
				return Keyword.None;
			if ((token.Flags & TokenFlags.KeywordCaseMismatch) == 0)
				return keyword;

			ref readonly var next = ref Peek(1);
			if ((next.Kind == TokenKind.OpenParen && (next.Flags & TokenFlags.PrecededByBlank) == 0) || next.Kind == TokenKind.Dot)
				return Keyword.None;
			Report(DiagnosticCode.KeywordCase, token.Span, Keywords.GetText(keyword));
			return keyword;
		}

		void ParseInstruction(Keyword keyword, int label)
		{
			switch (keyword)
			{
				case Keyword.Say:
					ParseSimple(NodeKind.Say, withExpression: true);
					break;
				case Keyword.Warn:
					ParseSimple(NodeKind.Warn, withExpression: true);
					break;
				case Keyword.Nop:
					ParseSimple(NodeKind.Nop, withExpression: false);
					break;
				case Keyword.Return:
					ParseSimple(NodeKind.Return, withExpression: true);
					break;
				case Keyword.Exit:
					ParseSimple(NodeKind.Exit, withExpression: true);
					break;
				case Keyword.Raise:
					ParseSimple(NodeKind.Raise, withExpression: true);
					break;
				case Keyword.Trace:
					ParseTrace();
					break;
				case Keyword.Leave:
					ParseLeave(NodeKind.Leave);
					break;
				case Keyword.Iterate:
					ParseLeave(NodeKind.Iterate);
					break;
				case Keyword.Jump:
					ParseJump();
					break;
				case Keyword.If:
					ParseIf();
					break;
				case Keyword.Do:
					ParseDo(label);
					break;
				case Keyword.Try:
					ParseTry(label);
					break;
				case Keyword.Select:
					ParseSelect(label);
					break;
				case Keyword.Call:
					ParseCallInstruction();
					break;
				case Keyword.Procedure:
					ParseProcedure();
					break;
				case Keyword.Address:
					ParseAddress();
					break;
				case Keyword.Interpret:
					ParseInterpret();
					break;
				case Keyword.Parse:
					ParseParse();
					break;
				case Keyword.Arg or Keyword.Pull:
					// Rexx's short forms are dropped (language design §7, Parsing text), but the words stay
					// names: 'arg(1)' and 'pull.Count' may call a procedure or read a variable.
					if (Peek(1).Kind is TokenKind.Dot or TokenKind.OpenParen or TokenKind.OpenBracket && (Peek(1).Flags & TokenFlags.PrecededByBlank) == 0)
					{
						ParseExpressionClause();
						break;
					}

					Report(DiagnosticCode.ShortParseForm, Current.Span, Keywords.GetText(keyword));
					Leaf(NodeKind.Skipped);
					SkipRest();
					break;
				default:
					Report(DiagnosticCode.MisplacedKeyword, Current.Span, Keywords.GetText(keyword));
					Leaf(NodeKind.Skipped);
					SkipRest();
					break;
			}
		}

		void ParseSimple(NodeKind kind, bool withExpression)
		{
			var start = count;
			var keyword = pos++;
			if (withExpression && !AtClauseEnd())
				ParseExpression();
			Close(kind, start, keyword);
		}

		/// <summary>
		/// <c>trace [setting]</c>, <c>trace value expression</c> or <c>trace ?setting</c> (language design §7,
		/// <i>Tracing</i>). The setting is a word, which the binder checks against the settings it knows, so
		/// the parser need not; <c>value</c> starts an expression, as in <c>parse value</c>. The <c>?</c> is
		/// Rexx's interactive tracing, a token leaf before the setting, or alone.
		/// </summary>
		void ParseTrace()
		{
			var start = count;
			var keyword = pos++;
			if (AtLoose(Keyword.Value))
			{
				KeywordLeaf();
				ParseExpression();
			}
			else if (!AtClauseEnd())
			{
				// A lone '?' is Rexx's interactive toggle, whole as it is: the binder makes it one.
				var question = Current.Kind == TokenKind.Question;
				if (question)
					Leaf(NodeKind.Token);
				if (Current.Kind == TokenKind.Identifier && !AtClauseEnd())
					Leaf(NodeKind.Name);
				else if (!question || !AtClauseEnd())
				{
					Report(DiagnosticCode.Expected, Here, "a trace setting: off, labels, all or results");
					MissingLeaf(NodeKind.Name);
					SkipRest();
				}
			}

			Close(NodeKind.Trace, start, keyword);
		}

		void ParseLeave(NodeKind kind)
		{
			var start = count;
			var keyword = pos++;
			if (Current.Kind == TokenKind.Identifier && !AtClauseEnd())
				Leaf(NodeKind.Name);
			Close(kind, start, keyword);
		}

		void ParseJump()
		{
			var start = count;
			var keyword = pos++;
			if (At(Keyword.Anyway) && Peek(1).Kind == TokenKind.Identifier)
				Leaf(NodeKind.Token);
			else // Off by default (WarningSettings).
				diagnostics.Add(new Diagnostic(DiagnosticCode.JumpConsideredHarmful, tokens[keyword].Span));
			ExpectName();
			Close(NodeKind.Jump, start, keyword);
		}

		void ParseLabel()
		{
			var start = count;
			var name = pos;
			Leaf(NodeKind.Name);
			var colon = pos++;
			Close(NodeKind.Label, start, colon);
			pendingLabel = name;
		}

		void ParseDeclaration(bool allowValue)
		{
			var start = count;
			var name = pos++;
			CheckName(name);
			KeywordLeaf();
			var type = count;
			ParseType();
			// A dictionary with a default for missing keys (language design §4, Stems), which starts empty with it.
			if (allowValue && At(Keyword.Default))
			{
				var keyword = pos++;
				ParseUnary();
				Close(NodeKind.DefaultValue, type, keyword);
			}

			if (allowValue && Current.Kind == TokenKind.Equals)
			{
				Leaf(NodeKind.Token);
				ParseExpression();
			}

			Close(NodeKind.Declaration, start, name);
		}

		/// <summary>
		/// <c>constant Name [as Type] = value</c> (language design §4, <i>Constants</i>): a name for a value the
		/// binder folds. The value is required (RQ0042); whether it is constant is the binder's to say (RQ0191).
		/// <c>readonly Name [as Type] = value</c> (<i>Read-only variables</i>), <paramref name="kind"/> <see cref="NodeKind.ReadOnly"/>,
		/// has the same shape: a variable only its declaration sets, whose value is required for the same reason.
		/// </summary>
		void ParseConstant(NodeKind kind)
		{
			var word = kind == NodeKind.Constant ? "constant " : "readonly ";
			var start = count;
			KeywordLeaf();
			var name = pos++;
			CheckName(name);
			if (AtLoose(Keyword.As))
			{
				KeywordLeaf();
				ParseType();
			}

			if (Current.Kind == TokenKind.Equals)
			{
				Leaf(NodeKind.Token);
				ParseExpression();
			}
			else
			{
				var span = tokens[name].Span;
				Report(DiagnosticCode.ConstantWithoutValue, Here, word + Encoding.UTF8.GetString(text.Slice(span.Start, span.Length)));
			}

			Close(kind, start, name);
		}

		void ParseNameAssignment()
		{
			var start = count;
			CheckName(pos);
			Leaf(NodeKind.Name);
			var op = pos++;
			ParseExpression();
			Close(NodeKind.Assignment, start, op);
		}

		/// <summary>
		/// A clause that starts with an expression: an assignment to a member or an indexer, a call,
		/// a command inside <c>do address</c>, or an error.
		/// </summary>
		void ParseExpressionClause()
		{
			var start = count;
			var startToken = pos;
			var firstKind = Current.Kind;
			if (firstKind is TokenKind.Minus or TokenKind.Plus || At(Keyword.Not) || AtAwait())
				ParseExpression();
			else
			{
				// Only a postfix expression can be assigned to, and inside an expression '=' compares.
				// A tuple of targets is a deconstruction, which '=' alone does (language design §4).
				ParsePostfix();
				if (IsAssignment(Current.Kind))
				{
					if (nodes[count - 1].Kind is not (NodeKind.Name or NodeKind.MemberAccess or NodeKind.Index)
						&& !(nodes[count - 1].Kind == NodeKind.Tuple && Current.Kind == TokenKind.Equals))
						Report(DiagnosticCode.InvalidAssignmentTarget, TextSpan.FromBounds(tokens[startToken].Start, tokens[pos - 1].End));
					var op = pos++;
					ParseExpression();
					Close(NodeKind.Assignment, start, op);
					return;
				}

				var outer = withDepth;
				if (addressDepth > 0 && IsStringStart(firstKind))
					withDepth = bracketDepth;
				ParseBinaryRest(1, start, startToken);
				withDepth = outer;
			}

			if (addressDepth > 0 && IsStringStart(firstKind))
			{
				ParseCommandInput();
				CloseImplicit(NodeKind.Command, start, startToken);
			}
			else if (entry && bodies == 0 && nodes[count - 1].Kind != NodeKind.Await && pos > startToken && !HasLexErrorSince(startToken))
				CloseImplicit(NodeKind.Echo, start, startToken);
			else if (nodes[count - 1].Kind == NodeKind.Call)
				CloseImplicit(NodeKind.CallClause, start, startToken);
			else if (nodes[count - 1].Kind == NodeKind.Await)
				CloseImplicit(NodeKind.AwaitClause, start, startToken);
			else
			{
				if (pos > startToken && !HasLexErrorSince(startToken))
					Report(DiagnosticCode.NotAnInstruction, TextSpan.FromBounds(tokens[startToken].Start, tokens[pos - 1].End), MeantToCall(startToken));
				CloseImplicit(NodeKind.InvalidClause, start, startToken);
			}
		}

		/// <summary>
		/// A directive (language design §3): <c>#abutment</c>, <c>#checked</c> and <c>#dijkstra</c>, <c>on</c> or <c>off</c>, and
		/// <c>#culture</c> with a name, which the binder looks up. Each comes before the first clause
		/// (RQ0031), but for <c>#warn</c>, which counts from where it is; any other is RQ0041, so a misspelt one does not quietly do nothing.
		/// </summary>
		void ParseDirective()
		{
			var span = Current.Span;
			Leaf(NodeKind.Directive);

			// Without the comment that may follow.
			var end = span.Start + DirectiveLength(text.Slice(span.Start, span.Length));
			var rest = text[(span.Start + 1)..end];
			var word = TakeArgument(ref rest);
			string? name = word.SequenceEqual("abutment"u8) ? "abutment" : word.SequenceEqual("checked"u8) ? "checked" : word.SequenceEqual("culture"u8) ? "culture"
				: word.SequenceEqual("dijkstra"u8) ? "dijkstra" : null;
			if (word.SequenceEqual("warn"u8))
			{
				ParseWarnDirective(span, end, rest);
				return;
			}

			if (name is null)
			{
				Report(DiagnosticCode.UnknownDirective, span, Encoding.UTF8.GetString(word));
				return;
			}

			if (sawClause)
				Report(DiagnosticCode.DirectiveTooLate, span, name);
			if (name == "culture")
			{
				if (moduleModes is not null)
				{
					Report(DiagnosticCode.ModuleCulture, span);
					return;
				}

				var all = rest;
				var culture = TakeArgument(ref rest);
				// More than one word ('nl BE') is all of it, so the binder reports the whole as no culture (RQ0190)
				// rather than quietly pinning the first.
				if (!IsBlank(rest))
					culture = all.Trim(" \t\r"u8);
				cultureName = Encoding.UTF8.GetString(culture);
				cultureSpan = span;
				return;
			}

			var setting = TakeWord(ref rest);
			bool? on = setting.SequenceEqual("on"u8) ? true : setting.SequenceEqual("off"u8) ? false : null;
			// 'off, please' is no setting either: only a comment may follow it.
			if (on is not { } value || !IsBlank(rest))
				Report(DiagnosticCode.InvalidSwitchDirective, span, name);
			else if (name == "abutment")
				abutment = value;
			else if (name == "dijkstra")
				SetWarnings(span, [DiagnosticCode.JumpConsideredHarmful], value);
			else
				isChecked = value;
		}

		/// <summary><c>#warn off RQ0205 RQ0224</c>: <paramref name="rest"/> is what follows the word, up to <paramref name="end"/>, in the directive at <paramref name="span"/>.</summary>
		void ParseWarnDirective(TextSpan span, int end, ReadOnlySpan<byte> rest)
		{
			var setting = TakeArgument(ref rest);
			bool? on = setting.SequenceEqual("on"u8) ? true : setting.SequenceEqual("off"u8) ? false : null;
			if (on is not { } value || IsBlank(rest))
			{
				Report(DiagnosticCode.InvalidWarnDirective, span);
				return;
			}

			List<DiagnosticCode> codes = [];
			while (!IsBlank(rest))
			{
				var id = TakeArgument(ref rest);
				if (WarningSettings.Find(id) is { } code)
					codes.Add(code);
				else
					Report(DiagnosticCode.NotAWarning, new(end - rest.Length - id.Length, id.Length), Encoding.UTF8.GetString(id));
			}

			SetWarnings(span, codes, value);
		}

		/// <summary>Turns <paramref name="codes"/> on or off from the end of the directive at <paramref name="span"/> to the end of its file, or the next that names them.</summary>
		void SetWarnings(TextSpan span, List<DiagnosticCode> codes, bool on)
		{
			if (warnings is null)
			{
				warnings = [(0, WarningSettings.Default)];
				AddModuleWarnings();
			}

			var off = WarningSettings.At(warnings, span.Start);
			off = on ? off.Except(codes) : off.Union(codes);
			// Before the settings of the parts and the modules that come after it.
			var i = warnings.Count;
			while (i > 0 && warnings[i - 1].Start > span.End)
				i--;
			warnings.Insert(i, (span.End, off));
		}

		/// <summary>Each module starts with the default, whatever the file before it said.</summary>
		readonly void AddModuleWarnings()
		{
			foreach (var start in moduleStarts ?? [])
				warnings!.Add((start, WarningSettings.Default));
		}

		static bool IsBlank(ReadOnlySpan<byte> s) => s.IndexOfAnyExcept(" \t\r"u8) < 0;

		/// <summary>The next run of characters that are not blanks: a directive's name, or a culture's (<c>nl-BE</c>).</summary>
		static ReadOnlySpan<byte> TakeArgument(ref ReadOnlySpan<byte> s)
		{
			var i = 0;
			while (i < s.Length && s[i] is (byte)' ' or (byte)'\t')
				i++;
			var start = i;
			while (i < s.Length && s[i] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
				i++;
			var argument = s[start..i];
			s = s[i..];
			return argument;
		}

		static ReadOnlySpan<byte> TakeWord(ref ReadOnlySpan<byte> s)
		{
			var i = 0;
			while (i < s.Length && s[i] is (byte)' ' or (byte)'\t')
				i++;
			var start = i;
			while (i < s.Length && (uint)((s[i] | 0x20) - 'a') <= 'z' - 'a')
				i++;
			var word = s[start..i];
			s = s[i..];
			return word;
		}

		// ── Blocks ──────────────────────────────────────────────────────────────────

		void ParseIf()
		{
			var start = count;
			var keyword = pos++;
			var hasClause = ParseConditionThen();

			var i = pos;
			while (tokens[i].Kind == TokenKind.EndOfClause)
				i++;
			// 'if a to 1 else 2' where a clause starts: after its 'else' is no clause either.
			if (!hasClause)
			{
				for (SkipClauseEndsBefore(Keyword.Else); AtLoose(Keyword.Else) && !StartsDefinition(Peek(1)); SkipClauseEndsBefore(Keyword.Else))
				{
					Leaf(NodeKind.Skipped);
					SkipRest();
				}
			}
			else if (IsLoose(tokens[i], Keyword.Else) && !StartsDefinition(tokens[i + 1]))
			{
				pos = i;
				KeywordLeaf();
				ParseClauseAfterKeyword();
			}

			Close(NodeKind.If, start, keyword);
		}

		/// <summary>
		/// The condition of an <c>if</c> or a <c>when</c>, and its <c>then</c>. Without one, <c>if n > 1 say n</c> reads as
		/// <c>1 say n</c>, three values joined, as no keyword is reserved. The condition is then parsed again up to the
		/// instruction, so the missing <c>then</c> is the one error, and the instruction, a <c>do</c> with its <c>end</c> say, is still read as one.
		/// So is <c>if a if b then say n</c>, whose second <c>if</c> starts like a value.
		/// </summary>
		/// <returns>Whether a clause may follow (<see cref="ParseThen"/>).</returns>
		bool ParseConditionThen()
		{
			var (start, first, found, before) = (count, pos, diagnostics.Count, (reported, incomplete));
			// Known when a condition around this one, whose lambda this is in, is parsed again: parsed twice each time too, every level would double the work.
			var instruction = conditionEnds?.GetValueOrDefault(first) ?? 0;
			if (instruction == 0)
			{
				ParseExpression();
				SkipClauseEndsBefore(Keyword.Then);
				if ((!AtLoose(Keyword.Then) || ifValueThen >= first) && !tooDeep && InstructionIn(first, pos) is var at and > 0)
				{
					(count, pos, (reported, incomplete), touching) = (start, first, before, -1);
					diagnostics.RemoveRange(found, diagnostics.Count - found);
					(conditionEnds ??= [])[first] = instruction = at;
				}
			}

			if (instruction > 0)
			{
				var around = conditionEnd;
				conditionEnd = instruction;
				ParseExpression();
				conditionEnd = around;
			}

			return ParseThen();
		}

		/// <summary>The first token from <paramref name="start"/> to <paramref name="end"/>, outside brackets and after a blank, that would start an instruction; -1 for none.</summary>
		readonly int InstructionIn(int start, int end)
		{
			var depth = 0;
			// Whether an 'if' or a 'select' that is a value came by; the condition itself may start with one.
			var inValue = Is(tokens[start], tokens[start].Keyword) && tokens[start].Keyword is Keyword.If or Keyword.Select;
			for (var i = start + 1; i < end; i++)
			{
				ref readonly var token = ref tokens[i];
				if (tokens[i - 1].Kind is TokenKind.OpenParen or TokenKind.OpenBracket)
					depth++;
				if (token.Kind is TokenKind.CloseParen or TokenKind.CloseBracket)
					depth--;
				else if (depth == 0 && (token.Flags & TokenFlags.PrecededByBlank) != 0 && Is(token, token.Keyword) && IsInstruction(token.Keyword)
					&& !StartsDefinition(tokens[i + 1]))
				{
					// 'if x = if a to 1 else 2 say x': an 'if' or a 'select' after an operator can only be a value, and the 'else' is its own.
					ref readonly var last = ref tokens[i - 1];
					if (token.Keyword is Keyword.If or Keyword.Select && (BinaryPrecedence(last) > 0 || Is(last, last.Keyword) && EndsExpression(last.Keyword)))
						inValue = true;
					else if (!inValue || token.Keyword is not (Keyword.Else or Keyword.When or Keyword.Default or Keyword.End))
						return i;
				}
			}

			return -1;
		}

		/// <summary>The clause after <c>then</c>, <c>else</c> or <c>when … then</c>: on the same line or the next.</summary>
		void ParseClauseAfterKeyword()
		{
			var i = pos;
			while (tokens[i].Kind == TokenKind.EndOfClause)
				i++;

			// Nothing after 'then': the text ends, or the 'end' (or the next 'when') of the enclosing
			// block follows, and belongs to that block. The clause ends stay for the caller.
			var atEnd = tokens[i].Kind == TokenKind.EndOfFile;
			// Nor is a directive the clause: '#warn' does nothing when it runs, and the clause after it would run whatever the condition is.
			if (atEnd || tokens[i].Kind == TokenKind.Directive || IsTerminatorAt(i, blockEnds | Bit(Keyword.When) | Bit(Keyword.Default)))
			{
				if (!tooDeep)
				{
					incomplete |= atEnd;
					Report(DiagnosticCode.Expected, Here, "an instruction");
				}

				MissingLeaf(NodeKind.Nop);
				return;
			}

			pos = i;
			ParseStatement();
		}

		void ParseDo(int label)
		{
			var start = count;
			var keyword = pos++;
			var header = NodeKind.Do; // Do: none.
			var control = -1;

			if (!AtClauseEnd())
			{
				var headerStart = count;
				var headerToken = pos;
				if (At(Keyword.Forever))
				{
					Leaf(NodeKind.Forever);
					header = NodeKind.Forever;
				}
				else if (At(Keyword.While) || At(Keyword.Until))
				{
					header = At(Keyword.While) ? NodeKind.While : NodeKind.Until;
					if (header == NodeKind.Until)
						Report(DiagnosticCode.TopTestedUntil, Current.Span);
					pos++;
					ParseExpression();
					Close(header, headerStart, headerToken);
				}
				else if (At(Keyword.Address))
				{
					pos++;
					ExpectName();
					Close(NodeKind.Address, headerStart, headerToken);
					header = NodeKind.Address;
				}
				// 'using' followed by '=', 'over' or 'as' is a loop over a variable that happens to be called using.
				else if (At(Keyword.Using) && Peek(1).Kind != TokenKind.Equals && !Is(Peek(1), Keyword.Over) && !Is(Peek(1), Keyword.As))
				{
					ParseUsingResource();
					// Several, as C#'s several declarations in one using (.NET interop §2): a node each, the comma the next one's token.
					while (Current.Kind == TokenKind.Comma)
						ParseUsingResource();
					header = NodeKind.UsingResource;
				}
				else if (Current.Kind == TokenKind.OpenParen)
				{
					// 'do (key, value) over items': each item deconstructed (language design §4).
					ParseParenthesized();
					if (AtLoose(Keyword.Over))
					{
						var over = TakeKeyword();
						ParseExpression();
						Close(NodeKind.Over, headerStart, over);
						header = NodeKind.Over;
					}
					else
						Report(DiagnosticCode.Expected, Here, "'over'");
				}
				else if (Current.Kind == TokenKind.Identifier)
				{
					control = pos;
					CheckName(control);
					if (Is(Peek(1), Keyword.As))
						ParseDeclaration(allowValue: false);
					else
						Leaf(NodeKind.Name);

					if (Current.Kind == TokenKind.Equals)
					{
						var equals = pos++;
						ParseExpression();
						if (AtLoose(Keyword.To))
						{
							KeywordLeaf();
							ParseExpression();
						}

						if (AtLoose(Keyword.By))
						{
							KeywordLeaf();
							ParseExpression();
						}

						Close(NodeKind.Iteration, headerStart, equals);
						header = NodeKind.Iteration;
					}
					else if (AtLoose(Keyword.Over))
					{
						var over = TakeKeyword();
						ParseExpression();
						Close(NodeKind.Over, headerStart, over);
						header = NodeKind.Over;
					}
					else
						Report(DiagnosticCode.Expected, Here, "'=' or 'over' (to repeat a block n times, write 'do i = 1 to n')");
				}
				else
					Report(DiagnosticCode.Expected, Here, "a loop header ('forever', 'while', 'i = …', 'x over …'), 'using' or 'address'");
			}

			// 'do i = 1 to 10 while x', 'do x over items while y': a test before each pass, a node of its own after the header.
			if (header is NodeKind.Iteration or NodeKind.Over && (At(Keyword.While) || At(Keyword.Until)))
			{
				var test = count;
				if (At(Keyword.Until))
					Report(DiagnosticCode.TopTestedUntil, Current.Span);
				var testToken = pos++;
				ParseExpression();
				Close(NodeKind.While, test, testToken);
			}

			ExpectEndOfClause();

			var isAddress = header == NodeKind.Address;
			if (isAddress)
				addressDepth++;
			ParseStatements(blockEnds);
			if (isAddress)
				addressDepth--;

			// Only 'try' takes catch and finally (language design §7); on a 'do' they are parsed, so the
			// rest of the block still is, and refused.
			while (Current.Kind != TokenKind.EndOfFile && !AtLoose(Keyword.End))
			{
				reported = false;
				Report(DiagnosticCode.CatchOutsideTry, Current.Span);
				if (AtLoose(Keyword.Catch))
					ParseCatch();
				else
					ParseFinally();
			}

			// Any loop may test at its end, after a header too (language design §7, Loops); 'do using' and 'do address' are no loops.
			ParseEnd(keyword, label, control, allowCondition: true,
				notLoop: header switch { NodeKind.UsingResource => "using", NodeKind.Address => "address", _ => null });
			Close(NodeKind.Do, start, keyword);
		}

		/// <summary>
		/// <c>try … catch … finally … end</c>: clauses, then any number of <c>catch</c> clauses and at
		/// most one <c>finally</c>, last. A <c>try</c> with neither is RQ0035. Not a loop, so its
		/// <c>end</c> takes no condition.
		/// </summary>
		void ParseTry(int label)
		{
			var start = count;
			var keyword = pos++;
			ExpectEndOfClause();
			ParseStatements(blockEnds, tryBlock: true);

			var handlers = 0;
			var sawFinally = false;
			while (Current.Kind != TokenKind.EndOfFile && !AtLoose(Keyword.End))
			{
				reported = false;
				if (sawFinally)
					Report(DiagnosticCode.MisplacedKeyword, Current.Span, Keywords.GetText(Current.Keyword));

				handlers++;
				if (AtLoose(Keyword.Catch))
					ParseCatch();
				else
				{
					ParseFinally();
					sawFinally = true;
				}
			}

			if (handlers == 0)
				diagnostics.Add(new Diagnostic(DiagnosticCode.TryWithoutHandler, tokens[keyword].Span));
			ParseEnd(keyword, label, -1, allowCondition: false);
			Close(NodeKind.Try, start, keyword);
		}

		/// <summary>
		/// <c>using name [as Type] = value</c> or <c>using value</c> in a <c>do</c> header. A name is
		/// declared when '=' or 'as' follows it; anything else is the value, which the block holds in a
		/// variable of its own (C#'s <c>using (value)</c>).
		/// </summary>
		void ParseUsingResource()
		{
			var start = count;
			var keyword = Current.Kind == TokenKind.Comma ? pos++ : TakeKeyword();
			if (Current.Kind == TokenKind.Identifier && Is(Peek(1), Keyword.As))
			{
				// ParseDeclaration's shape, with the value required: without one there is nothing to dispose.
				var declaration = count;
				var name = pos++;
				CheckName(name);
				KeywordLeaf();
				ParseType();
				if (Current.Kind == TokenKind.Equals)
				{
					Leaf(NodeKind.Token);
					ParseExpression();
				}
				else
				{
					Report(DiagnosticCode.Expected, Here, "'=' and the value to dispose");
				}

				Close(NodeKind.Declaration, declaration, name);
			}
			else if (Current.Kind == TokenKind.Identifier && Peek(1).Kind == TokenKind.Equals)
			{
				CheckName(pos);
				Leaf(NodeKind.Name);
				Leaf(NodeKind.Token);
				ParseExpression();
			}
			else
			{
				ParseExpression();
			}

			Close(NodeKind.UsingResource, start, keyword);
		}

		void ParseCatch()
		{
			var start = count;
			var keyword = TakeKeyword();
			if (Current.Kind == TokenKind.Identifier && !AtLoose(Keyword.As) && !AtLoose(Keyword.When) && !AtClauseEnd())
			{
				CheckName(pos);
				Leaf(NodeKind.Name);
			}

			if (AtLoose(Keyword.As))
			{
				KeywordLeaf();
				ParseType();
			}

			if (AtLoose(Keyword.When))
			{
				KeywordLeaf();
				ParseExpression();
			}

			ExpectEndOfClause();
			ParseStatements(blockEnds, tryBlock: true);
			Close(NodeKind.Catch, start, keyword);
		}

		void ParseFinally()
		{
			var start = count;
			var keyword = TakeKeyword();
			ExpectEndOfClause();
			ParseStatements(blockEnds, tryBlock: true);
			Close(NodeKind.Finally, start, keyword);
		}

		/// <summary>
		/// The <c>end</c> of a block opened by the keyword at <paramref name="opener"/>. A name after
		/// <c>end</c> must be the block's label or loop variable (<paramref name="label"/>,
		/// <paramref name="control"/>; -1 for none). Where <paramref name="allowCondition"/>, <c>while</c> or <c>until</c>
		/// after <c>end</c> always starts a condition, even when a loop is named so: a <c>do</c> that is no loop
		/// (<paramref name="notLoop"/>, its keyword) has it parsed and refused (RQ0043), and the word with no condition
		/// after it is RQ0044.
		/// </summary>
		void ParseEnd(int opener, int label, int control, bool allowCondition, string? notLoop = null, bool isValue = false)
		{
			if (!AtLoose(Keyword.End))
			{
				// Only the end of the text stops a block without its end; anything else is a clause of
				// the block. After TooDeep, every open block is unclosed for that reason alone.
				if (!tooDeep)
				{
					diagnostics.Add(new Diagnostic(DiagnosticCode.UnclosedBlock, tokens[opener].Span, lex.GetString(tokens[opener])));
					incomplete = true;
				}

				MissingLeaf(NodeKind.End);
				return;
			}

			reported = false;
			var start = count;
			var keyword = TakeKeyword();
			if (allowCondition && (At(Keyword.While) || At(Keyword.Until)))
			{
				if (notLoop is not null)
					Report(DiagnosticCode.EndConditionNotLoop, Current.Span, notLoop);
				var conditionStart = count;
				var condition = pos++;
				var kind = Is(tokens[condition], Keyword.While) ? NodeKind.While : NodeKind.Until;
				// No condition after the word: most likely a loop named 'while' or 'until', which the word cannot name here.
				if (AtClauseEnd())
					Report(DiagnosticCode.EndConditionMissing, tokens[condition].Span, lex.GetString(tokens[condition]));
				else
					ParseExpression();
				Close(kind, conditionStart, condition);
			}
			// A value goes on after its 'end' ('end then', 'end and x', 'end name'), which can name no label; 'end select' is what another language would have.
			else if (Current.Kind == TokenKind.Identifier && !AtClauseEnd() && (!isValue || At(Keyword.Select) && !AtSelectValue()))
			{
				var name = pos;
				Leaf(NodeKind.Name);
				if (!SameText(name, label) && !SameText(name, control))
					Report(DiagnosticCode.EndNameMismatch, tokens[name].Span, lex.GetString(tokens[name]));
			}

			Close(NodeKind.End, start, keyword);
		}

		readonly bool SameText(int a, int b) =>
			b >= 0 && text.Slice(tokens[a].Start, tokens[a].Length).SequenceEqual(text.Slice(tokens[b].Start, tokens[b].Length));

		void ParseSelect(int label)
		{
			var start = count;
			var keyword = pos++;
			var held = ParseSubject();
			// Its 'when' clauses are no try's own, though the select may be in one.
			var outerTry = tryBlock;
			tryBlock = false;
			while (true)
			{
				SkipClauseEnds();
				if (Current.Kind == TokenKind.EndOfFile || IsTerminator(Bit(Keyword.End)))
					break;

				reported = false;
				var before = pos;
				// With a value to test, 'when = 5 then' is the pattern '= 5', as in a 'change'.
				if (held ? AtLoose(Keyword.When) : IsTerminator(Bit(Keyword.When)))
					ParseWhen(held);
				else if (IsTerminator(Bit(Keyword.Default)) || AtOtherwise())
					ParseSelectDefault();
				else
				{
					Report(DiagnosticCode.Expected, Current.Span, "'when', 'default' or 'end'");
					SkipRest();
				}

				if (pos == before)
					Leaf(NodeKind.Skipped);
			}

			tryBlock = outerTry;
			ParseEnd(keyword, label, -1, allowCondition: false);
			Close(NodeKind.Select, start, keyword);
		}

		/// <summary>The value after a <c>select</c> that its <c>when</c>s test; false when there is none. The first <c>when</c> may follow on the line.</summary>
		bool ParseSubject()
		{
			if (AtClauseEnd() || AtLoose(Keyword.When))
				return false;
			ParseExpression();
			if (!AtLoose(Keyword.When))
				ExpectEndOfClause();
			return true;
		}

		/// <summary>
		/// Whether the <c>select</c> here, where a value starts, gives a value: a <c>when</c> follows, on this line or a later one, or on this line a
		/// value to test. Else it is a name: <c>x = select</c>, <c>select + 1</c>, <c>select(x)</c>.
		/// </summary>
		readonly bool AtSelectValue()
		{
			var i = pos + 1;
			while (tokens[i].Kind == TokenKind.EndOfClause)
				i++;
			if (IsLoose(tokens[i], Keyword.When) && !StartsDefinition(tokens[Math.Min(i + 1, tokens.Length - 1)]))
				return true;
			ref readonly var next = ref tokens[pos + 1];
			if ((next.Flags & TokenFlags.PrecededByBlank) == 0 || (next.Flags & TokenFlags.FirstOnLine) != 0)
				return false;
			// 'select .Length', of a lambda's item: a name's own dot has no blank before it.
			return next.Kind == TokenKind.Dot ? (Peek(2).Flags & TokenFlags.PrecededByBlank) == 0 : StartsConcatenationTerm(next) && !IsLoose(next, Keyword.With);
		}

		/// <summary><c>select</c> as a value (<see cref="NodeKind.SelectValue"/>), whose block goes over lines in brackets too, as a block lambda's does.</summary>
		void ParseSelectValue()
		{
			var start = count;
			var keyword = pos++;
			var (outerReported, outerLineBreakDepth) = (reported, lineBreakDepth);
			lineBreakDepth = bracketDepth > 0 ? bracketDepth : -1;
			ParseWhenValues(keyword, ParseSubject(), isValue: true);
			lineBreakDepth = outerLineBreakDepth;
			reported = outerReported;
			Close(NodeKind.SelectValue, start, keyword);
		}

		/// <summary>
		/// Whether the <c>if</c> here, where a value starts, gives a value: on its line, after a blank, a value follows. Else it is a name:
		/// <c>x = if</c>, <c>if + 1</c>, <c>if(x)</c>.
		/// </summary>
		readonly bool AtIfValue()
		{
			ref readonly var next = ref tokens[pos + 1];
			if ((next.Flags & TokenFlags.PrecededByBlank) == 0 || (next.Flags & TokenFlags.FirstOnLine) != 0)
				return false;
			// 'if .Length > 1' and 'if -n > 1', where 'if - n' is a subtraction.
			if (next.Kind is TokenKind.Dot or TokenKind.Minus)
				return (Peek(2).Flags & TokenFlags.PrecededByBlank) == 0;
			return Is(next, Keyword.Not) || StartsConcatenationTerm(next) && !IsLoose(next, Keyword.With);
		}

		/// <summary>The last <c>if</c> read as a value that had a <c>then</c>, outside brackets or in them; -1 for none.</summary>
		int ifValueThen = -1;

		/// <summary>
		/// <c>if test to value else value</c> (<see cref="NodeKind.IfValue"/>). Each value goes as far as an expression does. The <c>to</c>, the
		/// <c>else</c> and what follows either may be on a line of its own, but not after a <c>;</c>, which ends the clause.
		/// </summary>
		void ParseIfValue()
		{
			var start = count;
			var keyword = pos++;
			ParseExpression();
			GoOnBefore(Keyword.To);
			if (AtLoose(Keyword.Then))
			{
				Report(DiagnosticCode.Expected, Current.Span, "'to' and a value; 'then' is for a clause, in an 'if' that starts one");
				ifValueThen = keyword;
			}

			// After a 'then' too: what follows it is most likely the value.
			ParseIfPart(Keyword.To);
			GoOnBefore(Keyword.Else);
			ParseIfPart(Keyword.Else);
			Close(NodeKind.IfValue, start, keyword);
		}

		/// <summary>The <c>to</c> or the <c>else</c> of an <c>if</c> that is a value, and the value after it.</summary>
		void ParseIfPart(Keyword keyword)
		{
			if (!AtLoose(keyword) && !(keyword == Keyword.To && AtLoose(Keyword.Then)))
			{
				// 'x = if a to 1' as the last line: the 'else' may still be typed.
				incomplete |= !tooDeep && (Current.Kind == TokenKind.EndOfFile || AtNewLine() && Peek(1).Kind == TokenKind.EndOfFile);
				Report(DiagnosticCode.Expected, Here, keyword == Keyword.To ? "'to' and a value" : "'else' and a value, for when the condition is false");
				MissingLeaf(NodeKind.Token);
				MissingLeaf(NodeKind.Name);
				return;
			}

			KeywordLeaf();
			// An instruction on the next line is not the value, but one of these is: here 'if' and 'select' give one.
			if (AtNewLine() && (IsLoose(Peek(1), Keyword.If) || IsLoose(Peek(1), Keyword.Select)) && !StartsDefinition(Peek(2)))
				pos++;
			else
				GoOnAfterOperator();
			ParseExpression();
		}

		/// <summary>Whether a clause ends here by the end of its line, not by a <c>;</c>.</summary>
		readonly bool AtNewLine() =>
			Current.Kind == TokenKind.EndOfClause && !(Current.End > Current.Start && text[Current.Start] == ';');

		/// <summary>Moves on to <paramref name="keyword"/> when the next line starts with it.</summary>
		void GoOnBefore(Keyword keyword)
		{
			if (AtNewLine() && IsLoose(Peek(1), keyword) && !StartsDefinition(Peek(2)))
				pos++;
		}

		void ParseWhen(bool held)
		{
			var start = count;
			var keyword = TakeKeyword();
			if (held)
			{
				ParseWhenTest(keyword, held);
				SkipClauseEndsBefore(Keyword.Then);
				ParseThen();
			}
			else
				ParseConditionThen();
			Close(NodeKind.When, start, keyword);
		}

		/// <summary>
		/// The <c>then</c> after a condition, and its clause. A <c>to</c> in its place is an error that names the right word, and what follows it is no
		/// clause, nor is the next line.
		/// </summary>
		/// <returns>False after a <c>to</c>.</returns>
		bool ParseThen()
		{
			if (!AtLoose(Keyword.To))
			{
				ExpectKeyword(Keyword.Then);
				ParseClauseAfterKeyword();
				return true;
			}

			Report(DiagnosticCode.Expected, Current.Span, "'then' and an instruction; 'to' gives a value, in a 'change' or where a value goes, as in 'x = if …'");
			SkipRest();
			MissingLeaf(NodeKind.Token);
			MissingLeaf(NodeKind.Nop);
			return false;
		}

		void ParseSelectDefault()
		{
			var start = count;
			var keyword = TakeDefault();
			ParseStatements(Bit(Keyword.End));
			Close(NodeKind.Default, start, keyword);
		}

		/// <summary>Whether <c>otherwise</c> is here, Rexx's word for <c>default</c> and Reqq's own until 0.3, and not a name being defined.</summary>
		readonly bool AtOtherwise() =>
			Current.Kind == TokenKind.Identifier && text.Slice(Current.Start, Current.Length).SequenceEqual("otherwise"u8) && !StartsDefinition(Peek(1));

		/// <summary>Takes the <c>default</c> here, or an <c>otherwise</c> in its place, which is an error that names the right word; what follows is read all the same.</summary>
		int TakeDefault()
		{
			if (AtOtherwise())
				Report(DiagnosticCode.Expected, Current.Span, otherwiseHint);
			return TakeKeyword();
		}

		const string otherwiseHint = "'default', which is Reqq's word for 'otherwise'";

		/// <summary>The <c>when</c> of a <c>change</c> being parsed, after which a comparison may leave out its left side (<see cref="AfterPatternWord"/>); -1 elsewhere.</summary>
		int changeWhen = -1;

		/// <summary><c>change target when test to value</c>, or a block with a line for each <c>when</c> (<see cref="NodeKind.Change"/>).</summary>
		void ParseChange()
		{
			var start = count;
			var keyword = TakeKeyword();
			var target = pos;
			CheckName(target);
			ParsePostfix();
			if (nodes[count - 1].Kind is not (NodeKind.Name or NodeKind.MemberAccess or NodeKind.Index))
				Report(DiagnosticCode.InvalidAssignmentTarget, TextSpan.FromBounds(tokens[target].Start, tokens[pos - 1].End));

			if (AtLoose(Keyword.When) && !AtLineBreak())
			{
				ParseChangeWhen();
				Close(NodeKind.Change, start, keyword);
				return;
			}

			if (!AtClauseEnd())
			{
				Report(DiagnosticCode.Expected, Current.Span, "'when', here or on the next line");
				SkipRest();
				Close(NodeKind.Change, start, keyword);
				return;
			}

			ParseWhenValues(keyword, held: true, isValue: false);
			Close(NodeKind.Change, start, keyword);
		}

		/// <summary>The block of a <c>change</c>, or of a <c>select</c> that is a value: <c>when test to value</c>s, a <c>default</c> and the <c>end</c>.</summary>
		/// <param name="keyword">The word that opens it.</param>
		/// <param name="held">Whether the tests are of one value (<see cref="ParseWhenTest"/>).</param>
		/// <param name="isValue">Whether it is a value, which may go on after the <c>end</c>.</param>
		void ParseWhenValues(int keyword, bool held, bool isValue)
		{
			// As a select's, its 'when' clauses are no try's own.
			var outerTry = tryBlock;
			tryBlock = false;
			var whens = 0;
			var otherwise = false;
			while (true)
			{
				SkipClauseEnds();
				// 'if select … end = 6': the value goes on, and there is no variable 'end' to assign here.
				if (Current.Kind == TokenKind.EndOfFile || (isValue ? AtLoose(Keyword.End) : IsTerminator(Bit(Keyword.End))))
					break;

				reported = false;
				var before = pos;
				// No clause of the script's is in the block, so 'when = 5 to 6' assigns nothing: it is the pattern '= 5'.
				var isWhen = AtLoose(Keyword.When);
				if (!isWhen && !IsTerminator(Bit(Keyword.Default)) && !AtOtherwise())
				{
					Report(DiagnosticCode.Expected, Current.Span, "'when', 'default' or 'end'");
					SkipRest();
				}
				else if (otherwise)
				{
					// 'default' comes last, and once.
					Report(DiagnosticCode.MisplacedKeyword, Current.Span, Keywords.GetText(Current.Keyword));
					SkipRest();
				}
				else if (isWhen)
				{
					whens++;
					ParseChangeWhen(held);
					ExpectEndOfClause();
				}
				else
				{
					otherwise = true;
					var clause = count;
					var word = TakeDefault();
					ParseExpression();
					Close(NodeKind.ChangeDefault, clause, word);
					ExpectEndOfClause();
				}

				if (pos == before)
					Leaf(NodeKind.Skipped);
			}

			tryBlock = outerTry;
			reported = false;
			if (whens == 0 && Current.Kind != TokenKind.EndOfFile)
				Report(DiagnosticCode.Expected, Current.Span, "'when'");
			ParseEnd(keyword, -1, -1, allowCondition: false, isValue: isValue);
		}

		/// <summary>
		/// <c>when test to value</c> in a <c>change</c>. The test starts with a dot, <c>.Length &gt; 20</c>, or it is what may follow <c>is</c>,
		/// parsed as if the value and an <c>is</c> were before it; either may go on with <c>and</c> and <c>or</c>.
		/// </summary>
		void ParseChangeWhen(bool held = true)
		{
			var start = count;
			var keyword = TakeKeyword();
			ParseWhenTest(keyword, held);
			SkipClauseEndsBefore(Keyword.To);
			if (AtLoose(Keyword.Then))
			{
				Report(DiagnosticCode.Expected, Current.Span, "'to' and the new value; 'then' is for a clause, in a 'select'");
				KeywordLeaf();
				SkipRest();
			}
			else if (AtLoose(Keyword.To))
			{
				KeywordLeaf();
				GoOnAfterOperator();
				ParseExpression();
			}
			else
			{
				// No value then: what the next line has is not it.
				ExpectKeyword(Keyword.To);
				MissingLeaf(NodeKind.Name);
			}

			Close(NodeKind.ChangeWhen, start, keyword);
		}

		/// <summary>
		/// The test after the <c>when</c> at <paramref name="keyword"/>. Of a value that is <paramref name="held"/>, it is a pattern, a condition that
		/// starts with a dot, or both, joined; else a whole condition.
		/// </summary>
		void ParseWhenTest(int keyword, bool held)
		{
			const string Test = "a pattern, as after 'is', or a condition that starts with a dot";
			var (test, first, found, before) = (count, pos, diagnostics.Count, reported);
			if (AtClauseEnd() || AtLoose(Keyword.To) || AtLoose(Keyword.Then))
			{
				Report(DiagnosticCode.Expected, Here, held ? Test : "a condition");
				MissingLeaf(NodeKind.Name);
			}
			else if (!held || Current.Kind == TokenKind.Dot)
				ParseExpression();
			else
			{
				var outer = changeWhen;
				changeWhen = keyword;
				Add(new Node(pos, 1, NodeKind.Changed, NodeFlags.Implicit));
				CloseImplicit(ParsePattern(isPrecedence), test, first);
				changeWhen = outer;
				if (IsComparison(Current.Kind) && !tooDeep)
				{
					// 'when name = ""': the whole comparison, where only its right side belongs.
					(count, pos, reported, touching) = (test, first, before, -1);
					diagnostics.RemoveRange(found, diagnostics.Count - found);
					Report(DiagnosticCode.Expected, Current.Span, Test);
					while (!AtClauseEnd() && !AtLoose(Keyword.To) && !AtLoose(Keyword.Then))
						Leaf(NodeKind.Skipped);
					MissingLeaf(NodeKind.Name);
				}
				else
					ParseBinaryRest(1, test, first);
			}
		}

		void ParseCallInstruction()
		{
			var start = count;
			var keyword = pos++;

			var callee = count;
			ExpectName();
			while (Current.Kind == TokenKind.Dot)
			{
				var dot = pos++;
				ExpectName();
				Close(NodeKind.MemberAccess, callee, dot);
			}

			if (Current.Kind == TokenKind.OpenParen && (Current.Flags & TokenFlags.PrecededByBlank) == 0)
				ParseArgumentList(TokenKind.CloseParen, "')'");
			else if (!AtClauseEnd())
			{
				while (true)
				{
					ParseArgument();
					if (Current.Kind != TokenKind.Comma)
						break;
					Leaf(NodeKind.Token);
				}
			}

			Close(NodeKind.CallInstruction, start, keyword);
		}

		void ParseProcedure(bool async = false)
		{
			var start = count;
			// An 'async procedure' was not checked as an instruction keyword, so both words are checked here.
			var asyncToken = async ? TakeKeyword() : -1;
			var keyword = async ? TakeKeyword() : pos++;
			var name = Current.Kind == TokenKind.Identifier ? pos : -1;
			if (name >= 0)
				CheckName(name);
			ExpectName();
			// After the name, so that the name stays the first child; the node's span still starts at 'async'.
			if (asyncToken >= 0)
				Add(new Node(asyncToken, 1, NodeKind.Token));
			if (Current.Kind == TokenKind.OpenParen)
				ParseParameterList(allowDefaults: true);
			if (AtLoose(Keyword.As))
			{
				KeywordLeaf();
				ParseType();
			}

			if (AtLoose(Keyword.Expose))
				ParseNameList(NodeKind.Expose);
			ExpectEndOfClause();

			// A procedure's body is not inside the 'do address' block the procedure is written in.
			var outerAddressDepth = addressDepth;
			addressDepth = 0;
			bodies++;
			ParseStatements(Bit(Keyword.End));
			bodies--;
			addressDepth = outerAddressDepth;

			ParseEnd(keyword, name, -1, allowCondition: false);
			Close(NodeKind.Procedure, start, keyword);
		}

		void ParseParameterList(bool allowDefaults)
		{
			bracketDepth++;
			Leaf(NodeKind.Token);
			if (Current.Kind != TokenKind.CloseParen)
			{
				while (true)
				{
					ParseParameter(allowDefaults);
					if (Current.Kind != TokenKind.Comma)
						break;
					Leaf(NodeKind.Token);
				}
			}

			Expect(TokenKind.CloseParen, "')'");
			bracketDepth--;
		}

		void ParseParameter(bool allowDefault)
		{
			if (Current.Kind != TokenKind.Identifier)
			{
				Report(DiagnosticCode.Expected, Here, "a parameter name");
				MissingLeaf(NodeKind.Parameter);
				return;
			}

			var start = count;
			// C#'s 'ref a as int': no parameter is by reference. The word is a name before 'as', and in 'lam out to' and 'lam out do'.
			if ((At(Keyword.Ref) || At(Keyword.Out)) && Peek(1).Kind == TokenKind.Identifier
				&& !IsLoose(Peek(1), Keyword.As) && !IsLoose(Peek(1), Keyword.To) && !IsLoose(Peek(1), Keyword.Do))
			{
				Report(DiagnosticCode.NotSupportedYet, Current.Span, $"a '{lex.GetString(Current)}' parameter (return the value instead, or a tuple of several)");
				pos++;
			}

			var name = pos++;
			CheckName(name);
			if (AtLoose(Keyword.As))
			{
				KeywordLeaf();
				ParseType();
			}

			if (allowDefault && Current.Kind == TokenKind.Equals)
			{
				Leaf(NodeKind.Token);
				ParseExpression();
			}

			Close(NodeKind.Parameter, start, name);
		}

		void ParseNameList(NodeKind kind)
		{
			var start = count;
			var keyword = TakeKeyword();
			ExpectName();
			while (Current.Kind == TokenKind.Comma)
			{
				Leaf(NodeKind.Token);
				ExpectName();
			}

			Close(kind, start, keyword);
		}

		/// <summary>
		/// <c>address env command</c>, as a clause or an expression (language design §8). Rexx's
		/// <c>address env</c> alone is RQ0039: Reqq has <c>do address env</c> for several commands.
		/// </summary>
		void ParseAddress()
		{
			var start = count;
			var keyword = pos++;
			var name = pos;
			ExpectName();
			if (!AtClauseEnd())
			{
				var outer = withDepth;
				withDepth = bracketDepth;
				ParseExpression();
				withDepth = outer;
				ParseCommandInput();
			}
			else if (pos > name)
				Report(DiagnosticCode.AddressWithoutCommand, TextSpan.FromBounds(tokens[keyword].Start, tokens[name].End), lex.GetString(tokens[name]));
			Close(NodeKind.Address, start, keyword);
		}

		/// <summary>
		/// <c>with input expression</c> after a command, if it is there (language design §8). In the expression of <c>parse value …
		/// with</c>, the <c>with</c> is the <c>parse</c>'s: a command with an input goes in brackets there.
		/// </summary>
		void ParseCommandInput()
		{
			if (bracketDepth == withDepth || AtLineBreak() || !AtLoose(Keyword.With))
				return;
			var start = count;
			var keyword = TakeKeyword();
			ExpectKeyword(Keyword.Input);
			ParseExpression();
			Close(NodeKind.CommandInput, start, keyword);
		}

		void ParseInterpret()
		{
			var start = count;
			var keyword = pos++;
			ParseExpression();
			// An expose list, a using list, or both, in either order: variables the code may assign, and others it may only read.
			bool exposed = false, used = false;
			while (!exposed && AtLoose(Keyword.Expose) || !used && AtLoose(Keyword.Using))
			{
				if (AtLoose(Keyword.Expose))
				{
					exposed = true;
					ParseNameList(NodeKind.Expose);
				}
				else
				{
					used = true;
					ParseNameList(NodeKind.Using);
				}
			}

			Close(NodeKind.Interpret, start, keyword);
		}

		/// <summary>
		/// <c>parse [upper | lower] [caseless] source template</c> (language design §7, <i>Parsing
		/// text</i>). The options come in any order, each once. Only <c>parse arg</c> takes several
		/// templates, separated by commas.
		/// </summary>
		void ParseParse()
		{
			var start = count;
			var keyword = pos++;
			bool sawCase = false, sawCaseless = false;
			while (AtLoose(Keyword.Upper) || AtLoose(Keyword.Lower) || AtLoose(Keyword.Caseless))
			{
				ref var seen = ref Current.Keyword == Keyword.Caseless ? ref sawCaseless : ref sawCase;
				// A second case option, or a repeated one: what belongs there is the source.
				if (seen)
					Report(DiagnosticCode.Expected, Current.Span, "'var', 'value', 'arg' or 'pull'");
				seen = true;
				KeywordLeaf();
			}

			var commasAllowed = false;
			if (AtLoose(Keyword.Var))
			{
				KeywordLeaf();
				ExpectName();
			}
			else if (AtLoose(Keyword.Arg))
			{
				KeywordLeaf();
				commasAllowed = true;
			}
			else if (AtLoose(Keyword.Value))
			{
				KeywordLeaf();
				// 'parse value with a b' parses "", as in Rexx.
				if (!AtLoose(Keyword.With))
				{
					var outer = withDepth;
					withDepth = bracketDepth;
					ParseExpression();
					withDepth = outer;
				}

				ExpectKeyword(Keyword.With);
			}
			else if (AtLoose(Keyword.Pull))
				KeywordLeaf();
			else
			{
				Report(DiagnosticCode.Expected, Here, "'var', 'value', 'arg' or 'pull'");
				MissingLeaf(NodeKind.Token);
				SkipRest();
				Close(NodeKind.Parse, start, keyword);
				return;
			}

			while (true)
			{
				ParseTemplate();
				if (Current.Kind != TokenKind.Comma)
					break;
				if (!commasAllowed)
					Report(DiagnosticCode.TemplateCommaOutsideArg, Current.Span);
				Leaf(NodeKind.Token);
			}

			Close(NodeKind.Parse, start, keyword);
		}

		/// <summary>One template of a <c>parse</c>, up to a comma or the end of the clause; no node when it is empty.</summary>
		void ParseTemplate()
		{
			var start = count;
			var startToken = pos;
			while (!AtClauseEnd() && Current.Kind != TokenKind.Comma)
			{
				switch (Current.Kind)
				{
					case TokenKind.Identifier:
					{
						var target = count;
						ParseTemplateTarget();
						if (AtLoose(Keyword.Or) && !AtLineBreak())
							ParseTargetDefault(target);
						break;
					}
					case TokenKind.Dot when !AtChainedLine():
					{
						var target = count;
						Leaf(NodeKind.Token);
						if (AtLoose(Keyword.Or) && !AtLineBreak())
						{
							Report(DiagnosticCode.Expected, Current.Span, "a target or a pattern: '.' drops what it takes, so it has no use for a default");
							ParseTargetDefault(target);
						}

						break;
					}
					case TokenKind.String or TokenKind.Number:
						Leaf(NodeKind.Literal);
						break;
					case TokenKind.OpenParen:
						ParseParenthesized();
						break;
					case TokenKind.Equals or TokenKind.Plus or TokenKind.Minus:
					{
						var positionStart = count;
						var sign = pos++;
						if (Current.Kind == TokenKind.Number)
							Leaf(NodeKind.Literal);
						else if (Current.Kind == TokenKind.OpenParen)
							ParseParenthesized();
						else
						{
							Report(DiagnosticCode.Expected, Here, "a number or '('");
							MissingLeaf(NodeKind.Literal);
						}

						Close(NodeKind.TemplatePosition, positionStart, sign);
						break;
					}
					case TokenKind.HexString or TokenKind.BinaryString or TokenKind.Utf8String or TokenKind.Char:
						// Rexx's '09'x is a common pattern; in Reqq those are bytes or a char, and a pattern is text.
						Report(DiagnosticCode.Expected, Current.Span, "a target or a pattern: a pattern is text, so write a string such as \"\\t\" or '(expression)', not a byte or char literal");
						Leaf(NodeKind.Skipped);
						break;
					default:
						if (Current.Kind != TokenKind.Bad)
							Report(DiagnosticCode.Expected, Current.Span, "a target or a pattern");
						Leaf(NodeKind.Skipped);
						break;
				}
			}

			if (count > start)
				CloseImplicit(NodeKind.Template, start, startToken);
		}

		/// <summary>
		/// A target: a name, or <c>name as Type</c>. A member, an element or a call is parsed whole, so that what follows is not
		/// taken for patterns, and reported (RQ0037); a blank before <c>(</c> makes it a pattern, as in
		/// an expression with abutment on.
		/// </summary>
		void ParseTemplateTarget()
		{
			// 'count as int': a typed target, which declares its variable as a declaration does (language design §7).
			if (Is(Peek(1), Keyword.As))
			{
				ParseDeclaration(allowValue: false);
				return;
			}

			ref readonly var next = ref Peek(1);
			if (next.Kind == TokenKind.Dot && (next.Flags & TokenFlags.PrecededByBlank) == 0
				|| next.Kind is TokenKind.OpenParen or TokenKind.OpenBracket && (next.Flags & TokenFlags.PrecededByBlank) == 0)
			{
				var first = pos;
				ParsePostfix();
				Report(DiagnosticCode.ParseTargetNotVariable, TextSpan.FromBounds(tokens[first].Start, tokens[pos - 1].End));
				return;
			}

			CheckName(pos);
			Leaf(NodeKind.Name);
		}

		/// <summary>
		/// <c>or value</c> after the target that starts at <paramref name="start"/>. One literal, a signed number, a name or an expression in
		/// brackets, so that it is plain where the next target or pattern starts: <c>dir or "." "," rest</c>. A member or a call without
		/// brackets is parsed whole and reported, as its <c>(x)</c> would otherwise be taken for a pattern.
		/// </summary>
		void ParseTargetDefault(int start)
		{
			const string Expected = "a value after 'or': a literal, a name or '(expression)'";
			CheckKeywordCase();
			var or = pos++;
			// An assignment on the next line is a clause of its own, not the default that is missing here, though 'or' goes on to 'x = 1' elsewhere.
			if (!(Current.Kind == TokenKind.EndOfClause && Peek(1).Kind == TokenKind.Identifier && Peek(2).Kind == TokenKind.Equals))
				GoOnAfterOperator();
			var value = count;
			var valueToken = pos;
			switch (Current.Kind)
			{
				case TokenKind.Identifier when !AtClauseEnd():
					ParsePrimary();
					break;
				case TokenKind.Minus or TokenKind.Plus when Peek(1).Kind == TokenKind.Number:
				{
					var signed = count;
					var sign = pos++;
					Leaf(NodeKind.Literal);
					Close(NodeKind.Unary, signed, sign);
					break;
				}
				case TokenKind.String or TokenKind.InterpolatedStringStart or TokenKind.Number or TokenKind.Char or TokenKind.HexString or TokenKind.BinaryString
					or TokenKind.Utf8String or TokenKind.OpenParen or TokenKind.Bad:
					ParsePrimary();
					break;
				default:
					Report(DiagnosticCode.Expected, Here, Expected);
					MissingLeaf(NodeKind.Name);
					break;
			}

			if (AtMember())
			{
				Report(DiagnosticCode.Expected, tokens[valueToken].Span, Expected + ". Write this one in brackets");
				do
				{
					if (Current.Kind == TokenKind.Dot)
					{
						var dot = pos++;
						ExpectName();
						Close(NodeKind.MemberAccess, value, dot);
					}
					else
					{
						var call = Current.Kind == TokenKind.OpenParen;
						ParseArgumentList(call ? TokenKind.CloseParen : TokenKind.CloseBracket, call ? "')'" : "']'");
						CloseImplicit(call ? NodeKind.Call : NodeKind.Index, value, valueToken);
					}
				} while (AtMember());
			}

			Close(NodeKind.TargetDefault, start, or);
		}

		/// <summary>Whether a member, a call or an index goes on, without a blank, from the value just parsed.</summary>
		bool AtMember() =>
			!AtLineBreak() && (Current.Flags & TokenFlags.PrecededByBlank) == 0
			&& (Current.Kind is TokenKind.Dot or TokenKind.OpenBracket || Current.Kind == TokenKind.OpenParen && IsCallable(nodes[count - 1].Kind));

		// ── Expressions ─────────────────────────────────────────────────────────────

		void ParseExpression() => ParseBinary(1);

		void ParseBinary(int minPrecedence)
		{
			var start = count;
			var startToken = pos;
			ParseUnary();
			ParseBinaryRest(minPrecedence, start, startToken);
		}

		/// <summary>
		/// Precedence climbing, with the left operand already parsed from node <paramref name="start"/>
		/// and token <paramref name="startToken"/> on. Each operator's node closes over everything from
		/// <paramref name="start"/>, which is how postorder builds left-associative chains.
		/// </summary>
		void ParseBinaryRest(int minPrecedence, int start, int startToken)
		{
			// 'WITH' in another case ends it too, so that ExpectKeyword reports the case (RQ0021) rather than a missing 'with'.
			while (!AtLineBreak() && !(bracketDepth == withDepth && AtLoose(Keyword.With)))
			{
				ref readonly var token = ref Current;
				var precedence = BinaryPrecedence(token);
				if (precedence == 0)
				{
					if (!abutment || !StartsConcatenationTerm(token) || concatenationPrecedence < minPrecedence || pos == conditionEnd)
						return;

					var blank = (token.Flags & TokenFlags.PrecededByBlank) != 0;
					// "he said ""hi""": two quotes that touch, which in Rexx, Visual Basic and SQL are a quote in the string.
					if (tokens[pos - 1].End == token.Start && text[token.Start] == '"' && text[token.Start - 1] == '"')
					{
						if (touching != pos - 1)
							diagnostics.Add(new Diagnostic(DiagnosticCode.StringsTouch, new(token.Start - 1, 2)));
						touching = pos;
					}

					ParseBinary(concatenationPrecedence + 1);
					CloseImplicit(blank ? NodeKind.BlankConcatenation : NodeKind.AbuttalConcatenation, start, startToken);
					continue;
				}

				if (precedence < minPrecedence)
					return;

				var op = pos++;
				GoOnAfterOperator();
				if (Is(token, Keyword.Is))
				{
					Close(ParsePattern(precedence), start, op);
					continue;
				}

				if (token.Kind == TokenKind.EqualsEquals)
					Report(DiagnosticCode.DoubleEquals, token.Span);

				// '**' is right-associative: its right operand may hold another '**'.
				ParseBinary(precedence == powerPrecedence ? precedence : precedence + 1);
				Close(NodeKind.Binary, start, op);
			}
		}

		/// <summary>What follows an <c>is</c> of <paramref name="precedence"/>, up to an <c>and</c> or <c>or</c>; gives back the kind of node it makes of it, <see cref="NodeKind.Is"/> or <see cref="NodeKind.SameAs"/>.</summary>
		NodeKind ParsePattern(int precedence)
		{
			if (At(Keyword.Not))
			{
				Leaf(NodeKind.Token);
				GoOnAfterOperator();
			}

			// 'same as' after 'is': whether two values are one object (numeric model §5). No type test reads so, as
			// 'as' never follows a type there: 'x is same' alone still tests for a type named 'same'.
			if (At(Keyword.Same) && Is(Peek(1), Keyword.As))
			{
				KeywordLeaf();
				KeywordLeaf();
				GoOnAfterOperator();
				ParseBinary(precedence + 1);
				return NodeKind.SameAs;
			}

			if (At(Keyword.Null))
				Leaf(NodeKind.Literal);
			else if (Current.Kind == TokenKind.OpenParen && !AtTupleType())
				ParsePrimary();
			else if (IsComparison(Current.Kind))
				ParseComparison();
			else if (AtPatternValue())
				ParseBinary(concatenationPrecedence); // as the right side of '='
			else
				ParseType();
			return NodeKind.Is;
		}
		static bool IsComparison(TokenKind kind) =>
			kind is TokenKind.Less or TokenKind.LessEquals or TokenKind.Greater or TokenKind.GreaterEquals or TokenKind.Equals or TokenKind.LessGreater;

		/// <summary>A comparison with its left side left out (<see cref="NodeKind.Comparison"/>).</summary>
		void ParseComparison()
		{
			var start = count;
			var op = pos++;
			GoOnAfterOperator();
			ParseBinary(concatenationPrecedence);
			Close(NodeKind.Comparison, start, op);
		}

		/// <summary>
		/// Whether an operand here may leave out a comparison's left side: after <c>and</c>, <c>or</c>, <c>not</c> or <c>is</c>,
		/// brackets between them or not. Whether there is an <c>is</c> to take it from, the binder sees (RQ0212).
		/// </summary>
		readonly bool MayOmitLeft()
		{
			return AfterPatternWord(pos);
		}

		/// <summary>Whether <c>and</c>, <c>or</c>, <c>not</c> or <c>is</c> is before the token at <paramref name="at"/>, brackets between them or not.</summary>
		readonly bool AfterPatternWord(int at)
		{
			var before = at - 1;
			// The end of a line too, which an operator goes on past (GoOnAfterOperator).
			while (before >= 0 && tokens[before].Kind is TokenKind.OpenParen or TokenKind.EndOfClause)
				before--;
			return before >= 0 && (before == changeWhen || Is(tokens[before], Keyword.And) || Is(tokens[before], Keyword.Or) || Is(tokens[before], Keyword.Not) || Is(tokens[before], Keyword.Is));
		}

		/// <summary>Whether a value that no type starts like is next, after <c>is</c>: a number, a text, a sign, <c>true</c> or <c>false</c>.</summary>
		readonly bool AtPatternValue() =>
			Current.Kind is TokenKind.Number or TokenKind.String or TokenKind.Utf8String or TokenKind.HexString or TokenKind.BinaryString or TokenKind.Char
				or TokenKind.InterpolatedStringStart or TokenKind.Minus or TokenKind.Plus
			|| At(Keyword.True) || At(Keyword.False);

		/// <summary>Whether the <c>(</c> here starts a tuple type, which has a comma of its own, rather than a pattern in brackets.</summary>
		readonly bool AtTupleType()
		{
			var depth = 0;
			for (var i = pos; i < tokens.Length; i++)
				switch (tokens[i].Kind)
				{
					case TokenKind.OpenParen or TokenKind.OpenBracket:
						depth++;
						break;
					case TokenKind.CloseParen or TokenKind.CloseBracket:
						if (--depth == 0)
							return i == pos + 1; // '()' is neither: the type's error, as before
						break;
					case TokenKind.Comma when depth == 1:
						return true;
					case TokenKind.EndOfFile:
						return false;
				}
			return false;
		}

		void ParseUnary()
		{
			if (TooDeep())
			{
				MissingLeaf(NodeKind.Name);
				return;
			}

			if (IsComparison(Current.Kind) && MayOmitLeft())
			{
				ParseComparison();
				return;
			}

			if (Current.Kind is TokenKind.Minus or TokenKind.Plus || At(Keyword.Not))
			{
				var start = count;
				var op = pos++;
				GoOnAfterOperator();
				ParseUnary();
				Close(NodeKind.Unary, start, op);
				return;
			}

			if (AtAwait())
			{
				var start = count;
				var keyword = pos++;
				ParseUnary();
				Close(NodeKind.Await, start, keyword);
				return;
			}

			ParsePostfix();
		}

		void ParsePostfix()
		{
			var start = count;
			var startToken = pos;
			ParsePrimary();
			while (!AtLineBreak())
			{
				ref readonly var token = ref Current;
				var last = nodes[count - 1].Kind;
				if (token.Kind == TokenKind.Dot)
				{
					// The line break before a '.' that starts a line is no blank that could concatenate.
					if ((token.Flags & TokenFlags.PrecededByBlank) != 0 && !AtChainedLine() || (Peek(1).Flags & TokenFlags.PrecededByBlank) != 0)
						Report(DiagnosticCode.BlankAroundDot, token.Span);
					var dot = pos++;
					ExpectName();
					Close(NodeKind.MemberAccess, start, dot);
				}
				else if (token.Kind == TokenKind.OpenParen && IsCallable(last) && (!abutment || (token.Flags & TokenFlags.PrecededByBlank) == 0))
				{
					// With abutment on, 'f (x)' is f concatenated with (x); only 'f(x)' is a call.
					ParseArgumentList(TokenKind.CloseParen, "')'");
					CloseImplicit(NodeKind.Call, start, startToken);
				}
				else if (token.Kind == TokenKind.OpenBracket && (!abutment || (token.Flags & TokenFlags.PrecededByBlank) == 0))
				{
					// As with '(': with abutment on, 'xs [1]' is xs concatenated with the array literal [1]; only 'xs[1]' indexes (#17).
					ParseArgumentList(TokenKind.CloseBracket, "']'");
					CloseImplicit(NodeKind.Index, start, startToken);
				}
				else if (token.Kind == TokenKind.Question && IsTypeName(last)
					&& (Is(Peek(1), Keyword.Of) || last != NodeKind.Nullable && AfterPatternWord(startToken) || last == NodeKind.Name && IsArrayWord(pos - 1) && IsRank(pos + 1)))
				{
					var question = pos++;
					Close(NodeKind.Nullable, start, question);
				}
				else if (Is(token, Keyword.Of) && IsTypeName(last) || AtRank(start))
				{
					if (token.Kind == TokenKind.Number)
						Leaf(NodeKind.Literal);
					var of = pos++;
					ParseType();
					Close(NodeKind.Generic, start, of);
				}
				// 'Dictionary of (K, V) default v'. After anything but a type it is the operator, 'x default 0' (BinaryPrecedence).
				else if (Is(token, Keyword.Default) && last == NodeKind.Generic)
				{
					var keyword = pos++;
					ParseUnary();
					Close(NodeKind.DefaultValue, start, keyword);
				}
				else
					return;
			}
		}

		void ParsePrimary()
		{
			ref readonly var token = ref Current;
			switch (token.Kind)
			{
				case TokenKind.Identifier:
					if ((token.Flags & TokenFlags.KeywordCaseMismatch) == 0)
					{
						if (token.Keyword is Keyword.True or Keyword.False or Keyword.Null)
						{
							Leaf(NodeKind.Literal);
							return;
						}

						if (token.Keyword == Keyword.Lam)
						{
							ParseLambda();
							return;
						}

						if (token.Keyword == Keyword.Select && AtSelectValue())
						{
							ParseSelectValue();
							return;
						}

						if (token.Keyword == Keyword.If && AtIfValue())
						{
							ParseIfValue();
							return;
						}

						// 'n = address db "…"' (language design §8). Only before a name and a string, so 'address' stays a name otherwise.
						if (token.Keyword == Keyword.Address && Peek(1).Kind == TokenKind.Identifier && IsStringStart(Peek(2).Kind)
							&& (Peek(1).Flags & TokenFlags.FirstOnLine) == 0 && (Peek(2).Flags & TokenFlags.FirstOnLine) == 0)
						{
							ParseAddress();
							return;
						}
					}

					Leaf(NodeKind.Name);
					return;
				case TokenKind.Number or TokenKind.String or TokenKind.Utf8String or TokenKind.HexString or TokenKind.BinaryString or TokenKind.Char:
					Leaf(NodeKind.Literal);
					return;
				case TokenKind.InterpolatedStringStart:
					ParseInterpolatedString();
					return;
				case TokenKind.OpenParen:
					ParseParenthesized();
					return;
				case TokenKind.OpenBracket:
					// An array literal where a term starts (language design §4); a '[' after a term indexes it (ParsePostfix).
					ParseCollection();
					return;
				case TokenKind.Dot when Peek(1).Kind == TokenKind.Identifier && (Peek(1).Flags & TokenFlags.PrecededByBlank) == 0:
				{
					// '.name' where a value starts: of a terse lambda's item, which the binder finds. After a value, the '.' is that value's (ParsePostfix).
					var start = count;
					Add(new Node(pos, 1, NodeKind.Item, NodeFlags.Implicit));
					var dot = pos++;
					Leaf(NodeKind.Name);
					Close(NodeKind.MemberAccess, start, dot);
					return;
				}
				case TokenKind.Bad:
					// The lexer reported it.
					Leaf(NodeKind.Skipped);
					return;
				default:
					Report(DiagnosticCode.Expected, Here, "an expression");
					MissingLeaf(NodeKind.Name);
					return;
			}
		}

		void ParseArgumentList(TokenKind close, string closeText)
		{
			bracketDepth++;
			Leaf(NodeKind.Token);
			if (Current.Kind != close)
			{
				while (true)
				{
					ParseArgument();
					if (Current.Kind != TokenKind.Comma)
						break;
					Leaf(NodeKind.Token);
				}
			}

			Expect(close, closeText);
			bracketDepth--;
		}

		/// <summary>
		/// One argument of a call or an index. <c>out</c> or <c>ref</c> followed by a blank and a name
		/// passes that by reference, unless a line break between them ends the clause (inside brackets
		/// a line break is only a blank, as anywhere in them); the binder says when what follows is not a
		/// variable, or the argument cannot be passed so. Otherwise the word is a name like any other:
		/// <c>f(out)</c>, <c>f(out + 1)</c>.
		/// </summary>
		void ParseArgument()
		{
			// 'name: value' (.NET interop §2, Named arguments). Any word may be the name, a keyword
			// included: a .NET parameter may be called 'to' or 'by'. A ':' has no other use in an argument.
			if (Current.Kind == TokenKind.Identifier && Peek(1).Kind == TokenKind.Colon)
			{
				var start = count;
				var name = pos++;
				Leaf(NodeKind.Token);
				ParseArgument();
				Close(NodeKind.NamedArgument, start, name);
				return;
			}

			ref readonly var next = ref Peek(1);
			if ((Is(Current, Keyword.Out) || Is(Current, Keyword.Ref)) && next.Kind is TokenKind.Identifier or TokenKind.Number
				&& (next.Flags & TokenFlags.PrecededByBlank) != 0
				&& !(bracketDepth == lineBreakDepth && (next.Flags & TokenFlags.FirstOnLine) != 0))
			{
				var start = count;
				var keyword = pos++;
				var (first, firstToken) = (count, pos);
				ParsePostfix();
				// 'out n + 1' is parsed whole, so that the binder's RQ0157 is all there is to say.
				ParseBinaryRest(1, first, firstToken);
				Close(NodeKind.ByReference, start, keyword);
				return;
			}

			ParseExpression();
		}

		void ParseParenthesized()
		{
			var start = count;
			var startToken = pos;
			bracketDepth++;
			Leaf(NodeKind.Token);
			ParseElement();
			var isTuple = false;
			while (Current.Kind == TokenKind.Comma)
			{
				isTuple = true;
				Leaf(NodeKind.Token);
				ParseElement();
			}

			Expect(TokenKind.CloseParen, "')'");
			bracketDepth--;
			CloseImplicit(isTuple ? NodeKind.Tuple : NodeKind.Parenthesized, start, startToken);
		}

		/// <summary>
		/// An array literal, <c>[2, 3, 5]</c>: its elements, which may be none, with a comma after the last
		/// allowed, so a literal written one element to a line can end each line with one. An element may be a
		/// spread, <c>..xs</c>, or a dictionary's entry, <c>key: value</c> (language design §4).
		/// </summary>
		void ParseCollection()
		{
			var start = count;
			var startToken = pos;
			bracketDepth++;
			Leaf(NodeKind.Token);
			while (Current.Kind != TokenKind.CloseBracket)
			{
				ParseCollectionElement();
				if (Current.Kind != TokenKind.Comma)
					break;
				Leaf(NodeKind.Token);
			}

			Expect(TokenKind.CloseBracket, "']'");
			bracketDepth--;
			CloseImplicit(NodeKind.Collection, start, startToken);
		}

		/// <summary>An element of an array literal: <c>..expression</c>, <c>key: value</c> or an expression.</summary>
		void ParseCollectionElement()
		{
			var start = count;
			// C#'s '..', which the lexer gives as two dots: nothing else in an expression starts with one.
			if (Current.Kind == TokenKind.Dot && Peek(1).Kind == TokenKind.Dot && (Peek(1).Flags & TokenFlags.PrecededByBlank) == 0)
			{
				var dots = pos++;
				Leaf(NodeKind.Token);
				ParseExpression();
				Close(NodeKind.Spread, start, dots);
				return;
			}

			ParseExpression();
			if (Current.Kind == TokenKind.Colon)
			{
				var colon = pos++;
				ParseExpression();
				Close(NodeKind.Entry, start, colon);
			}
		}

		/// <summary>
		/// An element in parentheses: an expression; <c>name: expression</c>, which names a tuple's element
		/// (language design §4); a lone <c>.</c>, which a deconstruction throws away; or <c>name as Type</c>,
		/// a deconstruction's target that declares its variable. The binder says where the last two may be.
		/// </summary>
		void ParseElement()
		{
			if (Current.Kind == TokenKind.Dot && Peek(1).Kind is TokenKind.Comma or TokenKind.CloseParen)
				Leaf(NodeKind.Discard);
			else if (Current.Kind == TokenKind.Identifier && Is(Peek(1), Keyword.As))
				ParseDeclaration(allowValue: false);
			else if (Current.Kind == TokenKind.Identifier && Peek(1).Kind == TokenKind.Colon)
			{
				var start = count;
				var name = pos++;
				Leaf(NodeKind.Token);
				ParseExpression();
				Close(NodeKind.NamedArgument, start, name);
			}
			else
				ParseExpression();
		}

		void ParseInterpolatedString()
		{
			var start = count;
			var startToken = pos;
			Leaf(NodeKind.Token);
			while (true)
			{
				switch (Current.Kind)
				{
					case TokenKind.InterpolatedStringText:
						Leaf(NodeKind.InterpolatedText);
						continue;
					case TokenKind.InterpolationStart:
						ParseInterpolation();
						continue;
					case TokenKind.InterpolatedStringEnd:
						Leaf(NodeKind.Token);
						break;
				}

				// The lexer always ends an interpolated string with an end token; stop anywhere else too.
				break;
			}

			CloseImplicit(NodeKind.InterpolatedString, start, startToken);
		}

		void ParseInterpolation()
		{
			var start = count;
			var startToken = pos;
			bracketDepth++;
			Leaf(NodeKind.Token);
			ParseExpression();
			if (Current.Kind == TokenKind.Comma)
			{
				Leaf(NodeKind.Token);
				ParseExpression();
			}

			if (Current.Kind == TokenKind.InterpolationFormat)
				Leaf(NodeKind.Token);
			Expect(TokenKind.InterpolationEnd, "'}'");
			bracketDepth--;
			CloseImplicit(NodeKind.Interpolation, start, startToken);
		}

		void ParseLambda()
		{
			var start = count;
			var keyword = pos++;
			// 'async' is a keyword only before a parameter: 'lam async to async * 2' has a parameter named async.
			if (IsLoose(Current, Keyword.Async))
			{
				ref readonly var next = ref Peek(1);
				if (next.Kind == TokenKind.OpenParen
					|| next.Kind == TokenKind.Identifier && !IsLoose(next, Keyword.To) && !IsLoose(next, Keyword.Do) && !IsLoose(next, Keyword.As))
					KeywordLeaf();
			}
			if (Current.Kind == TokenKind.OpenParen)
				ParseParameterList(allowDefaults: false);
			else
				ParseParameter(allowDefault: false);

			if (AtLoose(Keyword.To))
			{
				KeywordLeaf();
				ParseExpression();
			}
			else if (AtLoose(Keyword.Do))
			{
				var doToken = pos;
				KeywordLeaf();

				var outerReported = reported;
				var outerLineBreakDepth = lineBreakDepth;
				lineBreakDepth = bracketDepth > 0 ? bracketDepth : -1;
				bodies++;
				ParseStatements(Bit(Keyword.End));
				bodies--;
				ParseEnd(doToken, -1, -1, allowCondition: false);
				lineBreakDepth = outerLineBreakDepth;
				reported = outerReported;
			}
			else
			{
				Report(DiagnosticCode.Expected, Here, "'to' or 'do'");
				MissingLeaf(NodeKind.Token);
			}

			Close(NodeKind.Lambda, start, keyword);
		}

		/// <summary>An element of a tuple type: a type, or <c>name as type</c>, which names the element (language design §4).</summary>
		void ParseTupleTypeElement()
		{
			if (Current.Kind == TokenKind.Identifier && Is(Peek(1), Keyword.As))
			{
				var start = count;
				var name = pos++;
				KeywordLeaf();
				ParseType();
				Add(new Node(name, count - start + 1, NodeKind.Declaration, NodeFlags.TupleElement));
			}
			else
				ParseType();
		}

		/// <summary>A type: <c>Name</c>, <c>A.B</c>, <c>(T, U)</c>, each optionally followed by <c>?</c> and <c>of</c> and a type argument.</summary>
		void ParseType()
		{
			if (TooDeep())
			{
				MissingLeaf(NodeKind.Name);
				return;
			}

			var start = count;
			var startToken = pos;
			if (Current.Kind == TokenKind.OpenParen)
			{
				bracketDepth++;
				Leaf(NodeKind.Token);
				ParseTupleTypeElement();
				while (Current.Kind == TokenKind.Comma)
				{
					Leaf(NodeKind.Token);
					ParseTupleTypeElement();
				}

				Expect(TokenKind.CloseParen, "')'");
				bracketDepth--;
				CloseImplicit(NodeKind.Tuple, start, startToken);
			}
			else if (Current.Kind == TokenKind.Identifier)
			{
				Leaf(NodeKind.Name);
				// A dot with a blank before it ends the type: in a parse template, 'count as int .' is a typed
				// target and the placeholder. A type's own dots have none (System.Text.Rune).
				while (Current.Kind == TokenKind.Dot && (Current.Flags & TokenFlags.PrecededByBlank) == 0)
				{
					var dot = pos++;
					ExpectName();
					Close(NodeKind.MemberAccess, start, dot);
				}
			}
			else
			{
				Report(DiagnosticCode.Expected, Here, "a type");
				MissingLeaf(NodeKind.Name);
				return;
			}

			if (Current.Kind == TokenKind.Question)
			{
				var question = pos++;
				Close(NodeKind.Nullable, start, question);
			}

			if (AtRank(start))
				Leaf(NodeKind.Literal);
			if (At(Keyword.Of))
			{
				var of = pos++;
				ParseType();
				Close(NodeKind.Generic, start, of);
			}
		}

		/// <summary>
		/// Whether the parser is at the rank of an array type, the <c>2d</c> of <c>array 2d of int</c>, after the
		/// <c>array</c> or <c>array?</c> that started at node <paramref name="start"/>. Any number there is taken for one:
		/// the binder says when it is none (RQ0207).
		/// </summary>
		readonly bool AtRank(int start) =>
			Current.Kind == TokenKind.Number && IsRank(pos)
			&& (nodes[count - 1].Kind == NodeKind.Name && count - 1 == start && IsArrayWord(pos - 1)
				|| nodes[count - 1].Kind == NodeKind.Nullable && count - 2 == start && nodes[start].Kind == NodeKind.Name && IsArrayWord(pos - 2));

		/// <summary>Whether the token at <paramref name="at"/> is a number with <c>of</c> after it.</summary>
		readonly bool IsRank(int at) =>
			at + 1 < tokens.Length && tokens[at].Kind == TokenKind.Number && Is(tokens[at + 1], Keyword.Of);

		readonly bool IsArrayWord(int at) =>
			at >= 0 && tokens[at].Kind == TokenKind.Identifier && text.Slice(tokens[at].Start, tokens[at].Length).SequenceEqual("array"u8);
	}
}
