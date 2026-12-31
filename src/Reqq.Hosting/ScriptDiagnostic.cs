using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>
/// A problem the compiler found in a script, with its place (language design §12): what a host
/// shows its user, without knowing how the compiler keeps spans.
/// </summary>
/// <remarks>A class with read-only properties rather than a record: nothing about it is for a host to copy, change or take apart.</remarks>
public sealed class ScriptDiagnostic
{
	ScriptDiagnostic(string id, ScriptSeverity severity, string message, string path, int line, int column, int endLine, int endColumn)
	{
		Id = id;
		Severity = severity;
		Message = message;
		Path = path;
		Line = line;
		Column = column;
		EndLine = endLine;
		EndColumn = endColumn;
	}

	/// <summary>Its ID, such as <c>RQ0101</c>; each has a page in <c>docs/diagnostics/</c>.</summary>
	public string Id { get; }

	/// <summary>The address of the page about an ID, such as <c>RQ0101</c>, for an editor or a console that can show a link.</summary>
	/// <param name="id">The ID, a diagnostic's or a run-time error's (<see cref="ReqqException.Id"/>).</param>
	/// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
	public static string HelpLink(string id)
	{
		ArgumentNullException.ThrowIfNull(id);
		// The site's addresses are in lower case, and GitHub Pages tells the cases apart.
		return $"https://madq.github.io/Reqq/diagnostics/{id.ToLowerInvariant()}/";
	}

	/// <summary>Whether it is an error, which stops the script from running, or a warning.</summary>
	public ScriptSeverity Severity { get; }

	/// <summary>What is wrong, in a sentence or two.</summary>
	public string Message { get; }

	/// <summary>
	/// The path the script was run with; empty when it had none. In a REPL entry (<see cref="ReqqSession"/>),
	/// <c>&lt;procedure q&gt;</c> for a place in a procedure an earlier entry defined, with its line counted in it.
	/// </summary>
	public string Path { get; }

	/// <summary>The line it starts on, from 1.</summary>
	public int Line { get; }

	/// <summary>The column it starts at, from 1, in UTF-16 characters, as editors count.</summary>
	public int Column { get; }

	/// <summary>The line it ends on, from 1: <see cref="Line"/> for most.</summary>
	public int EndLine { get; }

	/// <summary>
	/// The column after its last character, from 1, in UTF-16 characters. The same place as its start for one that is about a
	/// place and no text there, such as something missing.
	/// </summary>
	public int EndColumn { get; }

	/// <summary>
	/// The changes that would take it away, the one to pick first being first; none when only the writer knows what was meant. After the ones for its
	/// text comes, for a warning, one that turns it off at its place with <c>#warn off</c>. They are looked for when asked for, and for nothing else.
	/// </summary>
	public IReadOnlyList<ScriptFix> Fixes => found ??= fixes?.Of(index) ?? [];

	ScriptFixes? fixes;
	int index;
	IReadOnlyList<ScriptFix>? found;

	/// <summary>
	/// The form compilers use, which editors and build logs link to the place:
	/// <c>hello.reqq(3,5): error RQ0101: …</c>.
	/// </summary>
	public override string ToString()
	{
		var severity = Severity switch
		{
			ScriptSeverity.Error => "error",
			ScriptSeverity.Warning => "warning",
			_ => "info",
		};
		return $"{Path}({Line},{Column}): {severity} {Id}: {Message}";
	}

	/// <summary>A warning of the host's own, not the compiler's, such as a <see cref="ReqqSession"/>'s (RQ9004), at <paramref name="offset"/> in <paramref name="source"/>.</summary>
	internal static ScriptDiagnostic Warning(string id, string message, SourceText source, int offset)
	{
		var (path, position) = source.GetPlace(offset);
		return new(id, ScriptSeverity.Warning, message, path, position.Line + 1, position.Character + 1, position.Line + 1, position.Character + 1);
	}

	/// <summary>The diagnostics of <paramref name="program"/>, in source order, each placed in its source.</summary>
	internal static IReadOnlyList<ScriptDiagnostic> From(BoundProgram program) => From(program.Diagnostics, program.Syntax.Source, program.Syntax);

	/// <summary><paramref name="diagnostics"/>, each placed in <paramref name="source"/>, with the fixes there are when its <paramref name="tree"/> is given.</summary>
	internal static IReadOnlyList<ScriptDiagnostic> From(IReadOnlyList<Diagnostic> diagnostics, SourceText source, ParseResult? tree = null)
	{
		if (diagnostics.Count == 0)
			return [];

		var fixes = tree is null ? null : new ScriptFixes(tree, diagnostics);
		var placed = new ScriptDiagnostic[diagnostics.Count];
		for (var i = 0; i < placed.Length; i++)
		{
			var d = diagnostics[i];
			var (path, position) = source.GetPlace(d.Span.Start);
			// One that ends where its file does ends where the next begins, when that one is a module's.
			var end = source.GetPlace(d.Span.End) is var (endPath, at) && endPath == path && at.Line >= position.Line ? at : position;
			var severity = d.Severity switch
			{
				DiagnosticSeverity.Error => ScriptSeverity.Error,
				DiagnosticSeverity.Warning => ScriptSeverity.Warning,
				_ => ScriptSeverity.Info,
			};
			placed[i] = new(d.Id, severity, d.Message, path, position.Line + 1, position.Character + 1, end.Line + 1, end.Character + 1) { fixes = fixes, index = i };
		}

		return placed;
	}
}
