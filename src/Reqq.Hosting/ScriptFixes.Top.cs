using System.Text;
using Reqq.Semantics.Binding;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>The fixes that add a line at the top of the file: a <c>use</c>, or a <c>requires package</c>.</summary>
sealed partial class ScriptFixes
{
	/// <summary>Adds what <paramref name="diagnostic"/> says is missing at the top; none when it is about something else, or says that nothing would do.</summary>
	IEnumerable<ScriptFix> Additions(Diagnostic diagnostic)
	{
		if (UsedBy(diagnostic) is { } use)
		{
			if (AtTop(diagnostic, null, [use]) is not { } edits)
				yield break;
			yield return Fix($"Add '{use}' at the top", edits);

			var path = Source.GetPlace(diagnostic.Span.Start).Path;
			string[] all = [.. diagnostics.Where(d => Source.GetPlace(d.Span.Start).Path == path).OrderBy(d => d.Span.Start).Select(UsedBy).OfType<string>().Distinct()];
			if (all.Length > 1 && AtTop(diagnostic, null, all) is { } every)
				yield return Fix("Add every missing 'use' at the top", every);
		}
		else if (diagnostic is { Code: DiagnosticCode.LibraryNotRequired, Argument2: ['"', ..] package })
		{
			var requires = $"requires package {package}";
			// Without a 'use' the type would be the next error (RQ0225), unless a 'use' is what this one is about.
			var also = IsInUse(diagnostic.Span) ? null : UseOf(diagnostic.Argument!);
			if (AtTop(diagnostic, requires, also is null ? [] : [also]) is { } edits)
				yield return Fix(also is null ? $"Add '{requires}' at the top" : $"Add '{requires}' and '{also}' at the top", edits);
		}
	}

	/// <summary>The <c>use</c> that <paramref name="diagnostic"/> asks for; null when it asks for none, or no <c>use</c> would do.</summary>
	string? UsedBy(Diagnostic diagnostic) =>
		diagnostic.Code == DiagnosticCode.LibraryTypeNotUsed
			|| diagnostic.Code == DiagnosticCode.TypeNotGranted && !LacksLibrary && (diagnostic.Argument2 is null || diagnostic.Argument2 is { Length: > 0 } byName && !Binder.IsNameOfSeveral(byName))
			? UseOf(diagnostic.Argument!) : null;

	/// <summary>Whether a library or a package of the script's is not there. A name may be of a type in it then, where the binder could only find one of .NET's own.</summary>
	bool LacksLibrary => diagnostics.Any(d => d.Code is DiagnosticCode.NoLibraryResolver or DiagnosticCode.LibraryNotFound or DiagnosticCode.LibraryRefused
		or DiagnosticCode.NoPackageResolver or DiagnosticCode.PackageNotFound or DiagnosticCode.PackageRefused or DiagnosticCode.PackageInTwoVersions);

	/// <summary>
	/// The <c>use</c> of the type with the full name <paramref name="type"/>, where a generic one has its number of type parameters: <c>`2</c> at the end becomes placeholders,
	/// and one before a nested type goes, as a <c>use</c> has none there. Null for a type in no namespace, which a <c>use</c> can't name.
	/// </summary>
	static string? UseOf(string type)
	{
		var parts = type.Split('.');
		if (parts.Length == 1)
			return null;
		var count = parts[^1].Split('`') is [_, var digits] ? int.Parse(digits) : 0;
		var name = string.Join('.', parts.Select(part => part.Split('`')[0]));
		return count switch
		{
			0 => $"use {name}",
			1 => $"use {name} of T",
			_ => $"use {name} of ({string.Join(", ", Enumerable.Range(1, count).Select(i => $"T{i}"))})",
		};
	}

	bool IsInUse(TextSpan span)
	{
		for (var node = 0; node < tree.Nodes.Length; node++)
			if (tree.Nodes[node].Kind == NodeKind.Use && tree.GetSpan(node) is var use && use.Start <= span.Start && span.End <= use.End)
				return true;
		return false;
	}

	/// <summary>
	/// The changes that put <paramref name="requires"/> and <paramref name="uses"/> in lines of their own at the top of the file of <paramref name="diagnostic"/>: each after the last line of its kind,
	/// or of the other, else before the first clause. Null when the file can't have them, being one long line, say.
	/// </summary>
	(TextSpan, string)[]? AtTop(Diagnostic diagnostic, string? requires, string[] uses)
	{
		var path = Source.GetPlace(diagnostic.Span.Start).Path;
		var memory = Source.GetText(path);
		var text = memory.Span;
		var start = Source.StartOf(path);
		var lineBreak = text.IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";
		var (errors, clauses) = Count(memory);
		string[] lines = requires is null ? uses : [requires, .. uses];

		var (lastRequires, last) = (-1, -1);
		for (var node = 0; node < tree.Nodes.Length; node++)
			if (IsTopClause(tree.Nodes[node].Kind) && tree.GetSpan(node).End - start is var end && end > 0 && end <= text.Length)
			{
				last = Math.Max(last, end);
				if (tree.Nodes[node].Kind != NodeKind.Use)
					lastRequires = Math.Max(lastRequires, end);
			}

		if (last >= 0)
		{
			var (after, afterRequires) = (LineEnd(text, last), LineEnd(text, lastRequires >= 0 ? lastRequires : last));
			(int, string)[] edits = requires is null || uses.Length == 0 || after == afterRequires
				? [(requires is null ? after : afterRequires, string.Concat(lines.Select(line => lineBreak + line)))]
				: [(afterRequires, lineBreak + requires), (after, string.Concat(uses.Select(line => lineBreak + line)))];
			if (Checked(edits) is { } found)
				return found;
		}

		var (above, first) = BeforeFirst(text, start);
		var block = string.Concat(lines.Select(line => line + lineBreak));
		return Checked([(above, WithBlankLine(above))]) ?? (above == first ? null : Checked([(first, WithBlankLine(first))]));

		// Apart from what comes below, unless that has a blank line above it, or is another of them.
		string WithBlankLine(int at) => last >= 0 || IsBlankLine(memory.Span[at..]) ? block : block + lineBreak;

		// Tried rather than worked out, as for a '#warn off': what is in a comment is no clause, and one that comes too late is an error.
		(TextSpan, string)[]? Checked((int At, string Text)[] edits)
		{
			var changed = new List<byte>(memory.Length + 100);
			var from = 0;
			foreach (var (at, added) in edits)
			{
				changed.AddRange(memory.Span[from..at]);
				changed.AddRange(Encoding.UTF8.GetBytes(added));
				from = at;
			}

			changed.AddRange(memory.Span[from..]);
			var (errorsThen, clausesThen) = Count(changed.ToArray());
			return errorsThen <= errors && clausesThen == clauses + lines.Length ? [.. edits.Select(edit => (new TextSpan(start + edit.At, 0), edit.Text))] : null;
		}

		static (int Errors, int Clauses) Count(ReadOnlyMemory<byte> text)
		{
			var parsed = Parser.Parse(SourceText.FromUtf8(text));
			var clauses = 0;
			foreach (ref readonly var node in parsed.Nodes)
				if (IsTopClause(node.Kind))
					clauses++;
			return (parsed.Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error), clauses);
		}
	}

	static bool IsTopClause(NodeKind kind) => kind is NodeKind.Use or NodeKind.Requires or NodeKind.RequiresLibrary or NodeKind.RequiresPackage;

	/// <summary>
	/// Where the lines go in a file that has none of them yet. <c>First</c> is the line of its first clause, after the directives. <c>Above</c> is that of the comment right above it, which is about
	/// that clause, but not a comment that starts the file: that one is about the script, and stays the first thing in it.
	/// </summary>
	(int Above, int First) BeforeFirst(ReadOnlySpan<byte> text, int start)
	{
		var tokens = tree.Lex.Tokens;
		var at = TokenAt(start);
		// The end of a shebang, which is no token, or of the last directive.
		var top = text.StartsWith("#!"u8) ? NextLine(text, 0) : 0;
		for (; tokens[at].Kind is TokenKind.Directive or TokenKind.EndOfClause; at++)
			if (tokens[at].Kind == TokenKind.Directive)
				top = NextLine(text, tokens[at].Start - start);
		var first = Math.Max(text[..(tokens[at].Start - start)].LastIndexOf((byte)'\n') + 1, top);

		var above = first;
		while (above > top)
		{
			var line = text[..(above - 1)].LastIndexOf((byte)'\n') + 1;
			if (line < top || IsBlankLine(text[line..]))
				return (above, first);
			above = line;
		}

		return (text[above..].StartsWith("///"u8) ? above : first, first);
	}

	/// <summary>Where the line of <paramref name="at"/> ends, before its line break.</summary>
	static int LineEnd(ReadOnlySpan<byte> text, int at) => text[at..].IndexOfAny((byte)'\r', (byte)'\n') is var rest and >= 0 ? at + rest : text.Length;

	static int NextLine(ReadOnlySpan<byte> text, int at) => text[at..].IndexOf((byte)'\n') is var rest and >= 0 ? at + rest + 1 : text.Length;

	static bool IsBlankLine(ReadOnlySpan<byte> text) => text[..LineEnd(text, 0)].IndexOfAnyExcept((byte)' ', (byte)'\t') < 0;
}
