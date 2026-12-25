using System.Text.Json.Nodes;
using Reqq.Hosting;

namespace Reqq.LanguageServer;

/// <summary>
/// What the words of a script are, as the protocol has it (<i>semantic tokens</i>). Words alone: an editor's grammar gets strings,
/// comments, numbers and operators right by their looks, and shows more in them, such as the escapes in a string.
/// </summary>
static class SemanticTokens
{
	// A token says its type and its modifiers by their places in these. The names are the protocol's own, which every theme knows,
	// but for the modifiers of keywords: editors/vscode/package.json gives each the color the grammar gives such a word, and to an
	// editor that does not know them, the word is a keyword.
	static readonly string[] types = ["keyword", "variable", "type", "function", "method", "property", "namespace", "variable", "keyword"];

	// The same in Visual Studio's own words, by which it has the colors of C#. It takes the protocol's names too, but shows a variable, a
	// procedure and a member in the text's color, and nothing for a modifier. So a constant and a keyword that decides what runs next have a
	// type of their own, the last two, which mean nothing more in the protocol's words.
	static readonly string[] visualStudioTypes = ["keyword", "local name", "class name", "method name", "method name", "property name", "namespace name", "constant name", "keyword - control"];

	static readonly string[] modifiers = ["readonly", "wordOperator", "declarator", "typeWord", "literal"];

	const int ReadOnly = 1 << 0, WordOperator = 1 << 1, Declarator = 1 << 2, TypeWord = 1 << 3, Literal = 1 << 4;

	/// <summary>What the numbers in <see cref="Of"/> mean, which a server says once; in Visual Studio's names for them, or in the protocol's.</summary>
	public static JsonObject Legend(bool forVisualStudio) => new()
	{
		["tokenTypes"] = new JsonArray([.. (forVisualStudio ? visualStudioTypes : types).Select(t => JsonValue.Create(t))]),
		["tokenModifiers"] = new JsonArray([.. modifiers.Select(m => JsonValue.Create(m))]),
	};

	/// <summary>
	/// The words among <paramref name="pieces"/> of <paramref name="text"/>, five numbers each: how many lines after the word before
	/// it, how many characters after that word's start, or from the line's when it is on another, its length, type and modifiers.
	/// </summary>
	public static JsonArray Of(string text, IReadOnlyList<ScriptTextSpan> pieces)
	{
		var data = new JsonArray();
		var line = 0; // since the last word
		var lineStart = 0;
		var last = 0;
		foreach (var piece in pieces)
		{
			var word = text.AsSpan(piece.Start, piece.Length);
			if (Meaning(piece.Kind, word) is not var (type, modifier))
				continue;
			// As the protocol counts lines: a CR alone ends one too.
			for (var ahead = text.AsSpan(lineStart, piece.Start - lineStart); ahead.IndexOfAny('\r', '\n') is >= 0 and var end; ahead = text.AsSpan(lineStart, piece.Start - lineStart))
			{
				lineStart += end + (ahead[end..].StartsWith("\r\n") ? 2 : 1);
				line++;
			}

			var column = piece.Start - lineStart;
			data.Add(line);
			data.Add(line == 0 ? column - last : column);
			data.Add(piece.Length);
			data.Add(type);
			data.Add(modifier);
			(line, last) = (0, column);
		}

		return data;
	}

	static (int Type, int Modifiers)? Meaning(ScriptTextKind kind, ReadOnlySpan<char> word) => kind switch
	{
		// Those that C# has, or has another word for, are the ones Visual Studio gives a color of their own.
		ScriptTextKind.Keyword when word is "if" or "then" or "else" or "do" or "end" or "forever" or "over" or "while" or "until" or "select" or "when" or "otherwise"
			or "leave" or "iterate" or "jump" or "return" or "exit" or "raise" or "try" or "catch" or "finally" => (8, 0),
		ScriptTextKind.Keyword => (0, word switch
		{
			"and" or "or" or "xor" or "not" or "is" or "same" or "shl" or "shr" or "ushr" or "await" => WordOperator,
			"procedure" or "lam" or "async" => Declarator,
			"as" or "of" => TypeWord,
			"true" or "false" or "null" => Literal,
			_ => 0,
		}),
		ScriptTextKind.Name => (1, 0),
		ScriptTextKind.Constant => (7, ReadOnly),
		ScriptTextKind.Type => (2, 0),
		ScriptTextKind.Procedure => (3, 0),
		ScriptTextKind.Method => (4, 0),
		ScriptTextKind.Member => (5, 0),
		ScriptTextKind.Namespace => (6, 0),
		_ => null,
	};
}
