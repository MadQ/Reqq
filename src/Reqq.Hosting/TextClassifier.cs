using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Hosting;

/// <summary>
/// The pieces of a parsed text and what each is, for <see cref="ReqqSession.Classify"/> (language design §13).
/// </summary>
/// <remarks>
/// From the parse tree, not from the tokens alone: Reqq's keywords are not reserved, so a word is a keyword only
/// where the parser read it as one, and a name is a type only in a type's place. Comments are not tokens: they are
/// what is left between tokens once the blanks are taken away (<see cref="ParseResult"/> loses no text).
/// </remarks>
static class TextClassifier
{
	public static List<ScriptTextSpan> Classify(ParseResult tree)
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
				NodeKind.Name => Plus(inType[n] ? ScriptTextKind.Type : ScriptTextKind.Name),
				NodeKind.Declaration or NodeKind.Constant or NodeKind.ReadOnly or NodeKind.Parameter or NodeKind.NamedArgument or NodeKind.Skipped => Plus(ScriptTextKind.Name),
				_ => Plus(ScriptTextKind.Keyword),
			};
		}

		return Spans(tree, kinds);
	}

	static byte Plus(ScriptTextKind kind) => (byte)(kind + 1);

	/// <summary>What a token is by its kind alone, before the tree says more about words.</summary>
	static byte Lexical(TokenKind kind) => kind switch
	{
		TokenKind.Identifier => Plus(ScriptTextKind.Name),
		TokenKind.Number => Plus(ScriptTextKind.Number),
		TokenKind.String or TokenKind.Utf8String or TokenKind.HexString or TokenKind.BinaryString or TokenKind.Char
			or TokenKind.InterpolatedStringStart or TokenKind.InterpolatedStringText or TokenKind.InterpolatedStringEnd
			or TokenKind.InterpolationFormat => Plus(ScriptTextKind.String),
		TokenKind.Directive => Plus(ScriptTextKind.Directive),
		TokenKind.Plus or TokenKind.Minus or TokenKind.Star or TokenKind.Slash or TokenKind.Percent or TokenKind.StarStar
			or TokenKind.BarBar or TokenKind.Equals or TokenKind.EqualsEquals or TokenKind.LessGreater or TokenKind.Less
			or TokenKind.Greater or TokenKind.LessEquals or TokenKind.GreaterEquals or TokenKind.PlusEquals
			or TokenKind.MinusEquals or TokenKind.StarEquals or TokenKind.SlashEquals or TokenKind.PercentEquals
			or TokenKind.StarStarEquals or TokenKind.BarBarEquals or TokenKind.Question => Plus(ScriptTextKind.Operator),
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
	static List<ScriptTextSpan> Spans(ParseResult tree, byte[] kinds)
	{
		var tokens = tree.Lex.Tokens;
		var utf8 = tree.Source.Utf8.Span;
		var chars = new CharOffsets(utf8);
		var spans = new List<ScriptTextSpan>(tokens.Length);
		var gapStart = 0;
		for (var t = 0; t < tokens.Length; t++)
		{
			var token = tokens[t];
			Comment(utf8, gapStart, token.Start, chars, spans);
			if (kinds[t] != 0 && token.Length > 0)
				Add(spans, Span(token.Start, token.End, (ScriptTextKind)(kinds[t] - 1), chars));
			gapStart = Math.Max(gapStart, token.End);
		}
		Comment(utf8, gapStart, utf8.Length, chars, spans);
		return spans;
	}

	/// <summary>
	/// Adds <paramref name="span"/>, or makes the last span longer when it is of the same kind and ends where this one
	/// starts: an interpolated string's start and its text are two tokens, <c>$"</c> and <c>n=</c>, but one string.
	/// </summary>
	static void Add(List<ScriptTextSpan> spans, ScriptTextSpan span)
	{
		if (spans.Count > 0 && spans[^1] is var last && last.Kind == span.Kind && last.Start + last.Length == span.Start)
			spans[^1] = new(last.Start, last.Length + span.Length, span.Kind);
		else
			spans.Add(span);
	}

	/// <summary>A comment, when the gap from <paramref name="start"/> to <paramref name="end"/> holds more than blanks.</summary>
	static void Comment(ReadOnlySpan<byte> utf8, int start, int end, CharOffsets chars, List<ScriptTextSpan> spans)
	{
		if (end <= start)
			return;
		var gap = utf8[start..end];
		var first = gap.IndexOfAnyExcept(Blanks);
		if (first < 0)
			return;
		var last = gap.LastIndexOfAnyExcept(Blanks);
		spans.Add(Span(start + first, start + last + 1, ScriptTextKind.Comment, chars));
	}

	static ReadOnlySpan<byte> Blanks => " \t\r\n\f\v"u8;

	static ScriptTextSpan Span(int start, int end, ScriptTextKind kind, CharOffsets chars)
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
