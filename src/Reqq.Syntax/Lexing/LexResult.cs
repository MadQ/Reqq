using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Lexing;

/// <summary>What <see cref="Lexer.Lex"/> made of a source text: its tokens, and what went wrong.</summary>
public sealed class LexResult
{
	readonly Token[] tokens;

	internal LexResult(SourceText source, Token[] tokens, int count, List<Diagnostic> diagnostics, List<TextSpan> docComments, bool isIncomplete)
	{
		Source = source;
		this.tokens = tokens;
		Count = count;
		Diagnostics = diagnostics;
		DocComments = docComments;
		IsIncomplete = isIncomplete;
	}

	/// <summary>The text that was lexed.</summary>
	public SourceText Source { get; }

	/// <summary>The number of tokens, the final <see cref="TokenKind.EndOfFile"/> included.</summary>
	public int Count { get; }

	/// <summary>The tokens, in source order. The last one is always <see cref="TokenKind.EndOfFile"/>.</summary>
	public ReadOnlySpan<Token> Tokens => tokens.AsSpan(0, Count);

	/// <summary>A token by its index.</summary>
	public ref readonly Token this[int index]
	{
		get
		{
			ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count, nameof(index));
			return ref tokens[index];
		}
	}

	/// <summary>The problems found, in source order.</summary>
	public IReadOnlyList<Diagnostic> Diagnostics { get; }

	/// <summary>
	/// The doc comments (<c>///</c> and <c>---</c> lines), one span per line, from the comment
	/// marker to the end of the line. A token after one has <see cref="TokenFlags.PrecededByDocComment"/>.
	/// </summary>
	public IReadOnlyList<TextSpan> DocComments { get; }

	/// <summary>
	/// Whether the text ended inside something that can go on to another line: an open bracket,
	/// a <c>/*</c> comment, a verbatim or raw string, or an interpolation hole. The REPL reads
	/// another line when it is set, instead of reporting the errors.
	/// </summary>
	public bool IsIncomplete { get; }

	/// <summary>Whether any diagnostic is an error.</summary>
	public bool HasErrors => Diagnostics.Count > 0;

	/// <summary>The bytes of a token.</summary>
	public ReadOnlySpan<byte> GetText(in Token token) => Source[token.Span];

	/// <summary>The text of a token, decoded. Escapes in strings are not interpreted.</summary>
	public string GetString(in Token token) => Source.ToString(token.Span);
}
