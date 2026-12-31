using System.Text;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>
/// Finds the fixes of a script's diagnostics (<see cref="ScriptDiagnostic.Fixes"/>), each when it is asked for: a run that shows errors has no use for them.
/// </summary>
/// <remarks>
/// A fix is only offered where there is no doubt about it, as somebody picks it without reading what it did. What is a guess, such as the name a misspelled
/// one was meant to be, is no fix.
/// </remarks>
sealed partial class ScriptFixes(ParseResult tree, IReadOnlyList<Diagnostic> diagnostics)
{
	/// <summary>A change of the text at one diagnostic.</summary>
	/// <param name="Title">What it does.</param>
	/// <param name="Every">What it does to every diagnostic of its kind in the file, which also says which those are.</param>
	/// <param name="Edits">The changes, by places in the tree's text.</param>
	readonly record struct Change(string Title, string Every, params (TextSpan Span, string Text)[] Edits);

	SourceText Source => tree.Source;

	/// <summary>The fixes of the diagnostic at <paramref name="index"/>, the one to pick first being first.</summary>
	public IReadOnlyList<ScriptFix> Of(int index)
	{
		var diagnostic = diagnostics[index];
		var fixes = new List<ScriptFix>();
		if (ChangeOf(diagnostic) is { } change)
		{
			fixes.Add(Fix(change.Title, change.Edits));
			if (Every(diagnostic, change.Every) is { } every)
				fixes.Add(every);
		}

		fixes.AddRange(Additions(diagnostic));
		if (diagnostic.Severity != DiagnosticSeverity.Error && TurnOff(diagnostic) is { } off)
			fixes.Add(off);
		return fixes;
	}

	ScriptFix Fix(string title, IEnumerable<(TextSpan Span, string Text)> edits) =>
		new(title, [.. edits.OrderBy(edit => edit.Span.Start).Select(edit => new ScriptEdit(ScriptRange.Of(Source, edit.Span), Apart(edit.Span, edit.Text)))]);

	/// <summary><paramref name="text"/>, with a blank where it would grow together with the word beside <paramref name="span"/>: <c>x=null</c> is not to become <c>xisnull</c>.</summary>
	string Apart(TextSpan span, string text)
	{
		var source = Source.Utf8.Span;
		var before = span.Start > 0 && IsWord(source[span.Start - 1]);
		var after = span.End < source.Length && IsWord(source[span.End]);
		if (text.Length == 0)
			return before && after ? " " : "";
		return $"{(before && IsWord(text[0]) ? " " : "")}{text}{(after && IsWord(text[^1]) ? " " : "")}";

		// Beyond ASCII it takes any byte for a letter's: a blank too many does no harm.
		static bool IsWord(int c) => c is '_' or >= 0x80 || char.IsAsciiLetterOrDigit((char)c);
	}

	/// <summary>The fix for all diagnostics in the file of <paramref name="like"/> whose change is of the same kind; null when that is the only one.</summary>
	ScriptFix? Every(Diagnostic like, string kind)
	{
		var file = Source.GetPlace(like.Span.Start).Path;
		var edits = new List<(TextSpan, string)>();
		var changes = 0;
		var end = -1;
		foreach (var diagnostic in diagnostics.Where(d => d.Code == like.Code || IsOtherwise(d)).OrderBy(d => d.Span.Start))
		{
			if (Source.GetPlace(diagnostic.Span.Start).Path != file || ChangeOf(diagnostic) is not { } change || change.Every != kind || change.Edits[0].Span.Start < end)
				continue;
			edits.AddRange(change.Edits);
			end = change.Edits[^1].Span.End;
			changes++;
		}

		return changes > 1 ? Fix(kind, edits) : null;
	}

	/// <summary>What to change at <paramref name="diagnostic"/>; null when it has no fix, or not here.</summary>
	Change? ChangeOf(Diagnostic diagnostic)
	{
		var span = diagnostic.Span;
		if (IsOtherwise(diagnostic))
			return new("Change 'otherwise' to 'default'", "Change every 'otherwise' in this file to 'default'", (span, "default"));
		var at = TokenAt(span.Start);
		var tokens = tree.Lex.Tokens;
		switch (diagnostic.Code)
		{
			case DiagnosticCode.KeywordCase:
				return new($"Change '{Source.ToString(span)}' to '{diagnostic.Argument}'", "Make every keyword in this file lowercase", (span, diagnostic.Argument!));

			case DiagnosticCode.DoubleEquals:
				// '=' would only be the next error there (RQ0107).
				var right = IsNull(tokens[at + 1]) ? "is" : "=";
				return new($"Change '==' to '{right}'", "Change every '==' in this file", (span, right));

			case DiagnosticCode.BlankAroundDot:
				// A line that starts with the dot goes on with the one above, as it may.
				var before = (tokens[at].Flags & TokenFlags.FirstOnLine) != 0 ? default(TextSpan?) : TextSpan.FromBounds(tokens[at - 1].End, span.Start);
				var after = TextSpan.FromBounds(span.End, tokens[at + 1].Start);
				if (tokens[at + 1].Kind != TokenKind.Identifier || !IsBlank(after) || before is { } blank && !IsBlank(blank))
					return null;
				var blanks = new[] { before ?? after, after }.Distinct().Where(b => b.Length > 0);
				return new("Remove the blank at the '.'", "Remove every blank at a '.' in this file", [.. blanks.Select(b => (b, ""))]);

			case DiagnosticCode.BlankBeforeIndex when TextSpan.FromBounds(tokens[at - 1].End, span.Start) is var gap && IsBlank(gap):
				return new("Remove the blank before the '['", "Remove every such blank before a '[' in this file", (gap, ""));

			case DiagnosticCode.MethodNotCalled when diagnostic.Argument2 == "before a blank":
				return new("Remove the blank before the '('", "Remove every such blank before a '(' in this file", (TextSpan.FromBounds(span.End, tokens[TokenAt(span.End)].Start), ""));

			case DiagnosticCode.MethodNotCalled when diagnostic.Argument2 == "without arguments":
				return new($"Call it: '{diagnostic.Argument}()'", "Add every missing '()' in this file", (new(span.End, 0), "()"));

			case DiagnosticCode.EqualsNull when diagnostic.Argument2 is null:
				var last = TokenAt(span.End) - 1;
				if (!IsNull(tokens[last]) || tokens[last - 1].Kind is not (TokenKind.Equals or TokenKind.LessGreater))
					return null;
				var op = tokens[last - 1];
				var (test, word) = op.Kind == TokenKind.Equals ? ("is null", "is") : ("is not null", "is not");
				// With nothing on its left it comes after an 'is', or a 'when' that stands for one.
				(TextSpan, string) edit = op.Start > span.Start ? (op.Span, word) : (TextSpan.FromBounds(op.Start, tokens[last].Start), word["is".Length..].TrimStart() is { Length: > 0 } not ? not + " " : "");
				return new($"Test with '{(op.Start > span.Start ? test : test["is ".Length..])}'", "Change every such comparison with null in this file", edit);

			case DiagnosticCode.PlusDoesNotConcatenate:
				return Joined(span) is { } joins ? new("Change '+' to '||'", "Change every '+' at text in this file to '||'", joins) : null;

			case DiagnosticCode.DigitAsNumber:
				var digits = new List<TextSpan>();
				for (; tokens[at].Start < span.End; at++)
					if (tokens[at].Kind == TokenKind.Char && Source.ToString(tokens[at].Span) == $"'{diagnostic.Argument}'")
						digits.Add(tokens[at].Span);
				return digits is [var digit] ? new($"Leave the quotes out: {diagnostic.Argument}", "Leave the quotes out at every such digit in this file", (digit, diagnostic.Argument!)) : null;

			case DiagnosticCode.JumpConsideredHarmful:
				return new("Write 'jump anyway'", "Write 'jump anyway' for every 'jump' in this file", (new(span.End, 0), " anyway"));

			default:
				return null;
		}
	}

	/// <summary>
	/// Whether <paramref name="diagnostic"/> is about an <c>otherwise</c> where a <c>default</c> goes: one the parser saw (RQ0019), or one read as a variable's name
	/// (RQ0100), as in <c>a otherwise 0</c>, with a value on both sides. Alone, as in <c>say otherwise</c>, it can only have been meant as a name.
	/// </summary>
	bool IsOtherwise(Diagnostic diagnostic)
	{
		if (diagnostic.Code is not (DiagnosticCode.Expected or DiagnosticCode.UndefinedName) || !Source[diagnostic.Span].SequenceEqual("otherwise"u8))
			return false;
		if (diagnostic.Code == DiagnosticCode.Expected)
			return diagnostic.Argument!.StartsWith("'default'", StringComparison.Ordinal);
		var at = TokenAt(diagnostic.Span.Start);
		var tokens = tree.Lex.Tokens;
		return at > 0 && (tokens[at].Flags & TokenFlags.FirstOnLine) == 0
			&& (tokens[at - 1].Kind is TokenKind.CloseParen or TokenKind.CloseBracket or TokenKind.InterpolatedStringEnd or TokenKind.String or TokenKind.Number
				|| tokens[at - 1] is { Kind: TokenKind.Identifier, Keyword: Keyword.None })
			&& tokens[at + 1].Kind is TokenKind.Identifier or TokenKind.Number or TokenKind.String or TokenKind.Char or TokenKind.InterpolatedStringStart
				or TokenKind.OpenParen or TokenKind.OpenBracket or TokenKind.Minus;
	}

	/// <summary>
	/// The <c>||</c> for the <c>+</c> of the operation or the <c>+=</c> at <paramref name="span"/>, and for those after it: <c>"a" + b + 1</c> with only the first
	/// changed would add <c>b</c> and 1. Null where a <c>-</c> follows, as it is not clear then what is a number.
	/// </summary>
	(TextSpan, string)[]? Joined(TextSpan span)
	{
		var nodes = tree.Nodes;
		var at = 0;
		while (at < nodes.Length && !(nodes[at].OwnsToken && tree.GetToken(at) is { Kind: TokenKind.Plus or TokenKind.PlusEquals } plus && plus.Start > span.Start && plus.End < span.End && tree.GetSpan(at) == span))
			at++;
		if (at == nodes.Length)
			return null;
		if (tree.GetToken(at).Kind == TokenKind.PlusEquals)
			return [(tree.GetToken(at).Span, "||=")];

		var edits = new List<(TextSpan, string)> { (tree.GetToken(at).Span, "||") };
		var first = at - nodes[at].SubtreeSize;
		// The one around it that has it on its left ends with it and what is on its right, and begins where it does.
		for (var around = at + 1; around < nodes.Length; around++)
		{
			if (around - nodes[around].SubtreeSize > first)
				continue;
			if (around - nodes[around].SubtreeSize < first || nodes[around].Kind != NodeKind.Binary || tree.GetToken(around).Kind is not (TokenKind.Plus or TokenKind.Minus))
				break;
			if (tree.GetToken(around).Kind == TokenKind.Minus)
				return null;
			edits.Add((tree.GetToken(around).Span, "||"));
		}

		return [.. edits];
	}

	/// <summary>
	/// A <c>#warn off</c> above the place of <paramref name="diagnostic"/> and a <c>#warn on</c> below it, around as few lines as can have them: a directive goes between
	/// clauses, but not between all of them (language design §3). Null where none can be.
	/// </summary>
	ScriptFix? TurnOff(Diagnostic diagnostic)
	{
		var path = Source.GetPlace(diagnostic.Span.Start).Path;
		var text = Source.GetText(path).Span;
		var start = Source.StartOf(path);
		var (errors, directives, _) = Count(Source.GetText(path));

		var token = TokenAt(diagnostic.Span.Start);
		var nodes = tree.Nodes;
		var leaf = 0;
		while (leaf < nodes.Length && !(nodes[leaf].OwnsToken && nodes[leaf].Token == token))
			leaf++;
		var tried = (-1, -1);
		// The node at the place, and each one around it.
		for (var node = leaf; node < nodes.Length; node++)
		{
			if (node - nodes[node].SubtreeSize >= leaf)
				continue;
			var span = tree.GetSpan(node);
			// The root goes on into the modules.
			var from = Math.Max(Math.Min(span.Start, diagnostic.Span.Start) - start, 0);
			var to = Math.Min(Math.Max(span.End, diagnostic.Span.End) - start, text.Length);
			from = text[..from].LastIndexOfAny((byte)'\r', (byte)'\n') + 1;
			var rest = text[to..].IndexOfAny((byte)'\r', (byte)'\n');
			to = rest < 0 ? text.Length : to + rest;
			if (tried == (from, to))
				continue;
			tried = (from, to);

			var line = text[from..];
			var indentation = Encoding.UTF8.GetString(line[..(line.IndexOfAnyExcept((byte)' ', (byte)'\t') is var n and > 0 ? n : 0)]);
			var lineBreak = text.IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";
			var off = $"{indentation}#warn off {diagnostic.Id}{lineBreak}";
			var on = $"{lineBreak}{indentation}#warn on {diagnostic.Id}";
			byte[] changed = [.. text[..from], .. Encoding.UTF8.GetBytes(off), .. text[from..to], .. Encoding.UTF8.GetBytes(on), .. text[to..]];
			// A '#warn off' within these lines may count below them too, where the new '#warn on' would end it. More lines have it as well.
			if (tree.WarningsOffAt(start + to).Contains(diagnostic.Code))
				return null;

			// Tried rather than worked out. Two directives more also says that neither is in a string or a comment. And a '#warn on' within these lines
			// may turn the warning on again before its place.
			if (Count(changed) is var (errorsThen, directivesThen, parsedThen) && errorsThen <= errors && directivesThen == directives + 2
				&& parsedThen.WarningsOffAt(diagnostic.Span.Start - start + Encoding.UTF8.GetByteCount(off)).Contains(diagnostic.Code))
				return Fix($"Turn {diagnostic.Id} off here, with '#warn off'", [(new(start + from, 0), off), (new(start + to, 0), on)]);
		}

		return null;

		static (int Errors, int Directives, ParseResult Parsed) Count(ReadOnlyMemory<byte> text)
		{
			var parsed = Parser.Parse(SourceText.FromUtf8(text));
			var directives = 0;
			foreach (ref readonly var token in parsed.Lex.Tokens)
				if (token.Kind == TokenKind.Directive)
					directives++;
			return (parsed.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error), directives, parsed);
		}
	}

	/// <summary>The index of the first token that starts at <paramref name="position"/> or after it.</summary>
	int TokenAt(int position)
	{
		var tokens = tree.Lex.Tokens;
		var (low, high) = (0, tokens.Length - 1);
		while (low < high)
		{
			var middle = (low + high) / 2;
			if (tokens[middle].Start < position)
				low = middle + 1;
			else
				high = middle;
		}

		return low;
	}

	bool IsNull(in Token token) => token.Kind == TokenKind.Identifier && tree.Lex.GetText(token).SequenceEqual("null"u8);

	/// <summary>Whether <paramref name="span"/> has only blanks, which can go: no comment, and no end of a line.</summary>
	bool IsBlank(TextSpan span) => Source[span].IndexOfAnyExcept((byte)' ', (byte)'\t') < 0;
}
