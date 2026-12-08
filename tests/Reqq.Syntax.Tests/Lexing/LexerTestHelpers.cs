using Reqq.Syntax.Lexing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Tests.Lexing;

/// <summary>
/// Turns lexer output into short strings, so a test states the whole expected token stream in
/// one readable line instead of a list of struct comparisons.
/// </summary>
/// <remarks>
/// A token is written <c>Kind:text</c>, and tokens are separated by <c> | </c> (a separator that
/// none of the test inputs contain outside a string). <see cref="TokenKind.EndOfClause"/> is
/// written <c>;</c> whatever its text (a newline, a <c>;</c>, or nothing at the end), and the
/// final <see cref="TokenKind.EndOfFile"/> is left out, because every stream has one.
/// </remarks>
static class LexerTestHelpers
{
	public static LexResult Lex(string source) => Lexer.Lex(SourceText.From(source));

	/// <summary>The token stream of <paramref name="source"/>, as described on the class.</summary>
	public static string Tokens(string source) => Describe(Lex(source));

	public static string Describe(LexResult result)
	{
		var parts = new List<string>(result.Count);
		foreach (ref readonly var token in result.Tokens)
		{
			if (token.Kind == TokenKind.EndOfFile)
				continue;
			parts.Add(token.Kind == TokenKind.EndOfClause ? ";" : $"{token.Kind}:{result.GetString(token)}");
		}

		return string.Join(" | ", parts);
	}

	/// <summary>The IDs of the diagnostics for <paramref name="source"/>, in order, separated by blanks; empty when there are none.</summary>
	public static string DiagnosticIds(string source) => string.Join(" ", Lex(source).Diagnostics.Select(d => d.Id));

	/// <summary>The first token of <paramref name="source"/>.</summary>
	public static Token First(string source) => Lex(source)[0];
}
