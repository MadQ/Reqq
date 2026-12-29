using Reqq.Syntax.Lexing;

namespace Reqq.Syntax.Parsing;

/// <summary>What a <see cref="TextPiece"/> is. The hosting API has the same list, <c>ScriptTextKind</c>, which says more of each.</summary>
public enum TextKind
{
	/// <summary>A word the parser read as a keyword, or <c>true</c>, <c>false</c> or <c>null</c>.</summary>
	Keyword,

	/// <summary>A name of anything but a type.</summary>
	Name,

	/// <summary>A name in a type's place.</summary>
	Type,

	/// <summary>A number.</summary>
	Number,

	/// <summary>A string or a character, or the text of an interpolated string around its holes.</summary>
	String,

	/// <summary>A comment.</summary>
	Comment,

	/// <summary>A directive's whole line.</summary>
	Directive,

	/// <summary>An operator that is not a word.</summary>
	Operator,

	// The rest only when the binder has said what the names are (TextClassifier.Classify's 'names').

	/// <summary>A constant's name.</summary>
	Constant,

	/// <summary>A procedure's name.</summary>
	Procedure,

	/// <summary>The name of a .NET method that is called.</summary>
	Method,

	/// <summary>The name of any other member: a property, a field, an event, an enum's value.</summary>
	Member,

	/// <summary>A namespace, or a part of one.</summary>
	Namespace,
}

/// <summary>A piece of a text: where it is, in UTF-16 characters, and what.</summary>
public readonly record struct TextPiece(int Start, int Length, TextKind Kind);

/// <summary>An <c>and</c> that is one side of an <c>or</c>: where its text is, in UTF-16 characters, and in how many others like it, from 0.</summary>
public readonly record struct TextGroup(int Start, int Length, int Depth);

/// <summary>
/// The pieces of a parsed text and what each is, to color it: for a session's <c>Classify</c> (language design §13), and for
/// Explorer's preview pane, which loads the parser without the engine (§12).
/// </summary>
/// <remarks>
/// From the parse tree, not from the tokens alone: Reqq's keywords are not reserved, so a word is a keyword only
/// where the parser read it as one, and a name is a type only in a type's place. Comments are not tokens: they are
/// what is left between tokens once the blanks are taken away (<see cref="ParseResult"/> loses no text).
/// </remarks>
public static class TextClassifier
{
	/// <summary>
	/// The pieces of <paramref name="tree"/>'s text, in order; blanks and punctuation are left out. With <paramref name="names"/>,
	/// what the binder found the names to be, by the index of the node that owns each, names are told apart further
	/// (<see cref="TextKind.Constant"/> and what follows it).
	/// </summary>
	public static List<TextPiece> Classify(ParseResult tree, IReadOnlyDictionary<int, TextKind>? names = null)
	{
		var tokens = tree.Lex.Tokens;
		var nodes = tree.Nodes;

		// Each token's kind, plus one, so that 0 is a token that gets no color: punctuation and clause ends.
		var kinds = new byte[tokens.Length];
		for (var t = 0; t < tokens.Length; t++)
			kinds[t] = Lexical(tokens[t].Kind);

		var inType = TypePlaces(tree);
		for (var n = 0; n < nodes.Length; n++)
		{
			var node = nodes[n];
			if (!node.OwnsToken || tokens[node.Token].Kind != TokenKind.Identifier)
				continue;
			// A word that a Name owns is a name, or a type in a type's place; a declaration, a constant, a parameter and
			// a named argument own the name they declare or name; one that a Skipped owns was not read as anything. Any
			// other node that owns a word owns it as a keyword: a Token leaf, a Literal's true, false or null, or an
			// operator such as 'and', 'not', 'is' or 'await'.
			kinds[node.Token] = node.Kind switch
			{
				NodeKind.Name => Plus(inType[n] ? TextKind.Type : TextKind.Name),
				NodeKind.Declaration or NodeKind.Constant or NodeKind.ReadOnly or NodeKind.Parameter or NodeKind.NamedArgument or NodeKind.Skipped => Plus(TextKind.Name),
				_ => Plus(TextKind.Keyword),
			};
		}

		if (names is not null)
		{
			NamesByPlace(tree, inType, kinds);
			foreach (var (n, kind) in names)
				kinds[nodes[n].Token] = Plus(kind);
		}

		return Spans(tree, kinds);
	}

	/// <summary>What the place of a name alone says, for those the binder says nothing of: a declaration's, and a member's of a value it knows nothing of.</summary>
	static void NamesByPlace(ParseResult tree, bool[] inType, byte[] kinds)
	{
		var nodes = tree.Nodes;
		for (var n = 0; n < nodes.Length; n++)
			switch (nodes[n].Kind)
			{
				case NodeKind.Constant when nodes[n].OwnsToken:
					kinds[nodes[n].Token] = Plus(TextKind.Constant);
					break;
				case NodeKind.Procedure:
					Set(First(tree, n), TextKind.Procedure);
					break;
				// The last child, the name after the dot, is the node just before it.
				case NodeKind.MemberAccess when !inType[n]:
					Set(n - 1, TextKind.Member);
					break;
				// After what it calls, so this says the last word.
				case NodeKind.Call when First(tree, n) is >= 0 and var callee && nodes[callee].Kind == NodeKind.MemberAccess:
					Set(callee - 1, TextKind.Method);
					break;
			}

		void Set(int n, TextKind kind)
		{
			var nodes = tree.Nodes;
			if (n >= 0 && nodes[n] is { Kind: NodeKind.Name, OwnsToken: true } name && tree.Lex.Tokens[name.Token].Kind == TokenKind.Identifier)
				kinds[name.Token] = Plus(kind);
		}

		static int First(ParseResult tree, int n)
		{
			var first = -1;
			foreach (var child in tree.ChildrenReversed(n))
				first = child;
			return first;
		}
	}

	/// <summary>
	/// Each <c>and</c> that is a side of an <c>or</c> with no brackets between them, which a reader has to know binds tighter:
	/// <c>a is &gt;= 2 and &lt; 10</c> and <c>&gt; 22 and &lt; 30</c> in <c>a is &gt;= 2 and &lt; 10 or &gt; 22 and &lt; 30</c> (language design §13).
	/// In order, one inside another after it, with a <see cref="TextGroup.Depth"/> one more.
	/// </summary>
	public static List<TextGroup> Groups(ParseResult tree)
	{
		var nodes = tree.Nodes;
		var groups = new List<TextGroup>();
		for (var n = 0; n < nodes.Length; n++)
		{
			if (!Is(tree, n, Keyword.Or))
				continue;
			// The right side is the node before the 'or', the left one the node before all of the right one.
			var right = n - 1;
			var left = right - nodes[right].SubtreeSize;
			Add(tree, right, groups);
			Add(tree, left, groups);
		}

		// In the order of the text, the longer of two that start together first, so each is inside those still open.
		if (groups.Count == 0)
			return groups;
		var chars = new CharOffsets(tree.Source.Utf8.Span);
		for (var g = 0; g < groups.Count; g++)
		{
			var start = chars[groups[g].Start];
			groups[g] = new(start, chars[groups[g].Start + groups[g].Length] - start, 0);
		}
		groups.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.Length.CompareTo(a.Length));
		var ends = new Stack<int>();
		for (var g = 0; g < groups.Count; g++)
		{
			while (ends.TryPeek(out var end) && end <= groups[g].Start)
				ends.Pop();
			groups[g] = groups[g] with { Depth = ends.Count };
			ends.Push(groups[g].Start + groups[g].Length);
		}
		return groups;

		// In UTF-8 offsets for now.
		static void Add(ParseResult tree, int side, List<TextGroup> groups)
		{
			var nodes = tree.Nodes;
			if (side < 0 || !Is(tree, side, Keyword.And))
				return;
			int first = int.MaxValue, last = -1;
			for (var i = side - nodes[side].SubtreeSize + 1; i <= side; i++)
				if (nodes[i].OwnsToken)
				{
					first = Math.Min(first, nodes[i].Token);
					last = Math.Max(last, nodes[i].Token);
				}
			var start = tree.Lex.Tokens[first].Start;
			groups.Add(new(start, tree.Lex.Tokens[last].End - start, 0));
		}

		static bool Is(ParseResult tree, int n, Keyword word) =>
			tree.Nodes[n] is { Kind: NodeKind.Binary, OwnsToken: true } node && tree.Lex.Tokens[node.Token].Keyword == word;
	}

	static byte Plus(TextKind kind) => (byte)(kind + 1);

	/// <summary>What a token is by its kind alone, before the tree says more about words.</summary>
	static byte Lexical(TokenKind kind) => kind switch
	{
		TokenKind.Identifier => Plus(TextKind.Name),
		TokenKind.Number => Plus(TextKind.Number),
		TokenKind.String or TokenKind.Utf8String or TokenKind.HexString or TokenKind.BinaryString or TokenKind.Char
			or TokenKind.InterpolatedStringStart or TokenKind.InterpolatedStringText or TokenKind.InterpolatedStringEnd
			or TokenKind.InterpolationFormat => Plus(TextKind.String),
		TokenKind.Directive => Plus(TextKind.Directive),
		TokenKind.Plus or TokenKind.Minus or TokenKind.Star or TokenKind.Slash or TokenKind.Percent or TokenKind.StarStar
			or TokenKind.BarBar or TokenKind.Equals or TokenKind.EqualsEquals or TokenKind.LessGreater or TokenKind.Less
			or TokenKind.Greater or TokenKind.LessEquals or TokenKind.GreaterEquals or TokenKind.PlusEquals
			or TokenKind.MinusEquals or TokenKind.StarEquals or TokenKind.SlashEquals or TokenKind.PercentEquals
			or TokenKind.StarStarEquals or TokenKind.BarBarEquals or TokenKind.Question => Plus(TextKind.Operator),
		_ => 0,
	};

	/// <summary>
	/// Which nodes are in a type's place: the subtree after an <c>as</c> (a declaration, a parameter, a procedure's
	/// result, a <c>catch</c>, a typed target), a generic or nullable type whole, the type after <c>is</c>, and the
	/// types of a <c>use</c>.
	/// </summary>
	static bool[] TypePlaces(ParseResult tree)
	{
		var nodes = tree.Nodes;
		var tokens = tree.Lex.Tokens;
		var inType = new bool[nodes.Length];
		for (var n = 0; n < nodes.Length; n++)
		{
			var node = nodes[n];
			switch (node.Kind)
			{
				case NodeKind.Generic or NodeKind.Nullable or NodeKind.Use:
					Mark(inType, nodes, n);
					break;
				case NodeKind.Is when node.SubtreeSize > 1 && nodes[n - 1].Kind is NodeKind.Name or NodeKind.MemberAccess or NodeKind.Tuple:
					// The last child of 'x is T' is the node just before it.
					Mark(inType, nodes, n - 1);
					break;
				default:
					// The 'as' of 'x is same as y' has a value after it.
					if (node.SubtreeSize == 1 || node.Kind == NodeKind.SameAs)
						break;
					// Children come last first: 'next' is the child after the one at hand.
					var next = -1;
					foreach (var child in tree.ChildrenReversed(n))
					{
						var c = nodes[child];
						if (next >= 0 && c.Kind == NodeKind.Token && c.OwnsToken && tokens[c.Token].Keyword == Keyword.As)
							Mark(inType, nodes, next);
						next = child;
					}
					break;
			}
		}
		return inType;
	}

	/// <summary>Marks the subtree of node <paramref name="root"/>: the nodes just before it, itself included.</summary>
	static void Mark(bool[] inType, ReadOnlySpan<Node> nodes, int root) =>
		inType.AsSpan(root - nodes[root].SubtreeSize + 1, nodes[root].SubtreeSize).Fill(true);

	/// <summary>
	/// The colored tokens and the comments between them, in order, with their UTF-8 offsets turned into UTF-16 ones.
	/// </summary>
	static List<TextPiece> Spans(ParseResult tree, byte[] kinds)
	{
		var tokens = tree.Lex.Tokens;
		var utf8 = tree.Source.Utf8.Span;
		var chars = new CharOffsets(utf8);
		var spans = new List<TextPiece>(tokens.Length);
		var gapStart = 0;
		for (var t = 0; t < tokens.Length; t++)
		{
			var token = tokens[t];
			Comment(utf8, gapStart, token.Start, chars, spans);
			var end = token.End;
			// A directive's token is its whole line. A comment after it, '#warn off RQ0049 -- why', is colored as any other: as the gap that follows.
			if (token.Kind == TokenKind.Directive)
				end = token.Start + Parser.DirectiveLength(utf8.Slice(token.Start, token.Length));
			if (kinds[t] != 0 && token.Length > 0)
				Add(spans, Span(token.Start, end, (TextKind)(kinds[t] - 1), chars));
			gapStart = Math.Max(gapStart, end);
		}
		Comment(utf8, gapStart, utf8.Length, chars, spans);
		return spans;
	}

	/// <summary>
	/// Adds <paramref name="span"/>, or makes the last span longer when it is of the same kind and ends where this one
	/// starts: an interpolated string's start and its text are two tokens, <c>$"</c> and <c>n=</c>, but one string.
	/// </summary>
	static void Add(List<TextPiece> spans, TextPiece span)
	{
		if (spans.Count > 0 && spans[^1] is var last && last.Kind == span.Kind && last.Start + last.Length == span.Start)
			spans[^1] = new(last.Start, last.Length + span.Length, span.Kind);
		else
			spans.Add(span);
	}

	/// <summary>A comment, when the gap from <paramref name="start"/> to <paramref name="end"/> holds more than blanks.</summary>
	static void Comment(ReadOnlySpan<byte> utf8, int start, int end, CharOffsets chars, List<TextPiece> spans)
	{
		if (end <= start)
			return;
		var gap = utf8[start..end];
		var first = gap.IndexOfAnyExcept(Blanks);
		if (first < 0)
			return;
		var last = gap.LastIndexOfAnyExcept(Blanks);
		spans.Add(Span(start + first, start + last + 1, TextKind.Comment, chars));
	}

	static ReadOnlySpan<byte> Blanks => " \t\r\n\f\v"u8;

	static TextPiece Span(int start, int end, TextKind kind, CharOffsets chars)
	{
		var from = chars[start];
		return new(from, chars[end] - from, kind);
	}

	/// <summary>
	/// UTF-16 offsets for UTF-8 ones. The same numbers for an ASCII text, the usual entry; otherwise a table, as a
	/// character above U+FFFF is four bytes and two UTF-16 characters, and one above U+007F two or three bytes and one.
	/// </summary>
	readonly struct CharOffsets
	{
		readonly int[]? table;

		public CharOffsets(ReadOnlySpan<byte> utf8)
		{
			if (System.Text.Ascii.IsValid(utf8))
				return;
			table = new int[utf8.Length + 1];
			var count = 0;
			for (var i = 0; i < utf8.Length; i++)
			{
				table[i] = count;
				var b = utf8[i];
				// A lead byte starts a character; 11110xxx starts one that takes two UTF-16 characters.
				if ((b & 0xC0) != 0x80)
					count += b >= 0xF0 ? 2 : 1;
			}
			table[utf8.Length] = count;
		}

		public int this[int offset] => table is null ? offset : table[offset];
	}
}
