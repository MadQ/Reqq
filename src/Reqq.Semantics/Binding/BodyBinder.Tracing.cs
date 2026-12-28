using System.Collections.Immutable;
using System.Text;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Semantics.Binding;

// Tracing (language design §7, Tracing): the trace instruction, and the trace points the binder adds to a
// program that can trace (BoundProgram.Traces). Both tiers run what is bound here, so the text of every
// clause is made once, and the two cannot trace differently.
sealed partial class BodyBinder
{
	/// <summary>How deep in blocks the clauses being bound are: the trace indents them by it, two blanks a level.</summary>
	int traceDepth = -1;

	/// <summary>Whether to add trace points: the program can trace.</summary>
	bool Traces => program.Traces;

	/// <summary>
	/// <c>trace setting</c>, <c>trace value text</c>, <c>trace ?setting</c> and a bare <c>trace ?</c> (interactive tracing). A
	/// <c>?</c> needs a run that can pause (RQ0200 in the code of an <c>interpret</c> where it cannot), and a host that allows
	/// <c>interpret</c> (RQ0178), as each line typed at a pause is one. <c>trace ?off</c> is <c>trace off</c>.
	/// </summary>
	BoundStatement? BindTrace(SyntaxNode clause)
	{
		var children = clause.Children;
		if (children.Length == 0)
			return TraceOff(clause);
		if (children[0].Is(Keyword.Value))
		{
			if (children.Length < 2)
				return null; // the parser reported the missing expression
			SetsTrace();
			return new BoundTrace(clause, TraceSetting.Off, Convert(BindExpression(children[1]), TypeSymbol.String, children[1]));
		}

		var pauses = children[0].Kind == NodeKind.Token;
		if (pauses)
		{
			if (!program.CanPause)
			{
				Report(DiagnosticCode.PauseInInterpret, clause);
				return null;
			}

			if (!program.Types.AllowsInterpret)
			{
				Report(DiagnosticCode.InterpretNotAllowed, clause);
				return null;
			}

			if (children.Length == 1)
			{
				SetsTrace();
				return new BoundTrace(clause, TraceSetting.Off, null) { Pause = program.IsTypedLine ? TracePause.ToggleTyped : TracePause.Toggle };
			}
		}

		var name = children[pauses ? 1 : 0];
		if (name.IsMissing)
			return null;
		if (ScriptTracer.Parse(name.Text) is not { } setting || name.Text.Length == 0)
		{
			Report(DiagnosticCode.UnknownTraceSetting, name, name.Text);
			return null;
		}

		if (setting == TraceSetting.Off)
			return TraceOff(clause);
		SetsTrace();
		return new BoundTrace(clause, setting, null) { Pause = pauses ? TracePause.On : program.CanPause ? TracePause.Off : null };
	}

	/// <summary>
	/// <c>trace off</c>: nothing in a program with no setting to turn off, so it does not make a program trace. One that
	/// can trace, or that interprets (whose code can turn tracing on), turns it off, and the body gives its caller's
	/// setting back as for any other <c>trace</c>.
	/// </summary>
	BoundStatement TraceOff(SyntaxNode clause)
	{
		if (!program.KeepsTraceSetting)
			return new BoundBlock(clause, []);
		SetsTrace();
		return new BoundTrace(clause, TraceSetting.Off, null) { Pause = program.CanPause ? TracePause.Off : null };
	}

	/// <summary>Marks the body being bound as one that may change the trace setting (<see cref="ProcedureSymbol.SetsTrace"/>).</summary>
	void SetsTrace()
	{
		if (owner is null)
			program.MainSetsTrace = true;
		else
			owner.SetsTrace = true;
	}

	/// <summary>
	/// A clause bound, with its trace: a <see cref="BoundTracePoint"/> before it and, for a clause that computes a
	/// value, that value shown once it is known. A loop traces itself at each pass (<see cref="TraceLoop"/>), so it
	/// is left as it is; so is a statement that ends up empty.
	/// </summary>
	BoundStatement TraceClause(SyntaxNode clause, BoundStatement statement)
	{
		if (statement is BoundLoop or BoundForEach)
			return statement;

		var traced = statement switch
		{
			BoundAssignment a => new BoundAssignment(a.Syntax, a.Variable, Result(a.Value)),
			BoundMemberAssignment m => new BoundMemberAssignment(m.Syntax, m.Target, Result(m.Value)),
			BoundSay { Value: { } value } say => new BoundSay(say.Syntax, Result(value)) { IsEcho = say.IsEcho, IsWarning = say.IsWarning },
			BoundReturn { Value: { } value } ret => new BoundReturn(ret.Syntax, Result(value)),
			BoundExit { Value: { } value } exit => new BoundExit(exit.Syntax, Result(value)),
			BoundIf branch => new BoundIf(branch.Syntax, Result(branch.Condition), branch.Then, branch.Else),
			_ => statement,
		};
		return new BoundBlock(clause, [Point(TraceSetting.All, clause, HeaderEnd(clause)), traced]);

		static BoundExpression Result(BoundExpression value) => new BoundTraced(value.Syntax, value, null);
	}

	/// <summary>
	/// Where the text a trace shows of <paramref name="clause"/> ends: a block's header, not its clauses, which are
	/// traced as they run; a simple clause in full.
	/// </summary>
	static int HeaderEnd(SyntaxNode clause) => clause.Kind switch
	{
		NodeKind.If when clause.Children is [var condition, ..] => condition.Span.End,
		NodeKind.Do when clause.Children is [var header, ..] && header.Kind is NodeKind.Forever or NodeKind.While or NodeKind.Until
			or NodeKind.Iteration or NodeKind.Over or NodeKind.Address or NodeKind.UsingResource => LastResource(clause, header).Span.End,
		NodeKind.Change when clause.Children is [var target, .., { Kind: NodeKind.End }] => target.Span.End,
		NodeKind.Select when SubjectOf(clause) is { } subject => subject.Span.End,
		NodeKind.Do or NodeKind.Select or NodeKind.Try or NodeKind.Otherwise => clause.Token.End,
		_ => clause.Span.End,
	};

	/// <summary>
	/// The last of a <c>do using</c>'s resources, which follow its first as headers of their own, or the <c>while</c> of a
	/// <c>do i = 1 to 10 while x</c>; <paramref name="header"/> for any other block.
	/// </summary>
	static SyntaxNode LastResource(SyntaxNode clause, SyntaxNode header)
	{
		var children = clause.Children;
		if (header.Kind is NodeKind.Iteration or NodeKind.Over && children is [_, { Kind: NodeKind.While } test, ..])
			return test;
		if (header.Kind != NodeKind.UsingResource)
			return header;
		var last = 0;
		while (last + 1 < children.Length && children[last + 1].Kind == NodeKind.UsingResource)
			last++;
		return children[last];
	}

	/// <summary>A trace point for <paramref name="clause"/>, its text up to <paramref name="end"/>.</summary>
	BoundTracePoint Point(TraceSetting level, SyntaxNode clause, int end, BoundExpression? result = null) =>
		new(clause, level, TraceText(clause.Span.Start, end), result);

	/// <summary>
	/// A loop's body with its trace in front, shown at each pass: the header's text and, for <c>do i = …</c> and
	/// <c>do x over …</c>, the variable's value for the pass. A <c>do while</c> traces its test instead
	/// (<see cref="TraceTest"/>), which is made before the pass, so its body has nothing in front.
	/// <paramref name="conversions"/> is how many statements at the body's start convert the element, which run first.
	/// </summary>
	BoundBlock TraceLoop(SyntaxNode clause, SyntaxNode? header, string? control, BoundBlock body, int conversions)
	{
		// A pause last, in a program that pauses: the one due after the pass's last clause is taken before the loop
		// steps its variable or makes its test again, so a line typed there sees the pass as it ended. Made after the
		// body, so it sees what the body declares. Not after a body that ends the flow, which never gets there; an
		// iterate skips it too, and the pause is then taken at the next pass's first clause.
		if (program.Pauses && !EndsFlow(body))
			body = new BoundBlock(body.Syntax, [.. body.Statements, PausePoint(clause)]);
		if (header?.Kind is NodeKind.While or NodeKind.Until)
			return body;

		BoundExpression? result = control is not null && Lookup(control) is { } variable ? new BoundVariable(header!.Value, variable) : null;
		var point = Point(TraceSetting.All, clause, HeaderEnd(clause), result);
		var statements = body.Statements;
		return new BoundBlock(body.Syntax, [.. statements[..conversions], point, .. statements[conversions..]]);
	}

	/// <summary>
	/// A test that a loop or a <c>select</c> makes again each time (<c>do while x</c>, <c>end until x</c>,
	/// <c>when x</c>): its clause's text, from <paramref name="start"/>, then the test's value, as written.
	/// </summary>
	BoundExpression TraceTest(BoundExpression test, int start, SyntaxNode testNode) =>
		new BoundTraced(test.Syntax, test, TraceText(start, testNode.Span.End));

	/// <summary>The statements of a label's block, after the label: shown when it is passed or jumped to, at <c>trace labels</c>.</summary>
	BoundTracePoint LabelPoint(SyntaxNode label) => Point(TraceSetting.Labels, label, label.Span.End);

	/// <summary>
	/// A procedure's body, traced: its first line shown when it is entered, at <c>trace labels</c>; and, when it may
	/// change the setting, its caller's kept (<see cref="KeepTraceSetting"/>). One that cannot change it needs nothing
	/// kept: what it calls gives the setting back.
	/// </summary>
	BoundBlock TraceProcedure(ProcedureSymbol procedure, BoundBlock body)
	{
		var declaration = procedure.Declaration;
		var entered = Point(TraceSetting.Labels, declaration, LineEnd(declaration.Span.Start, declaration.Span.End));
		body = new BoundBlock(body.Syntax, [entered, .. body.Statements]);
		return procedure.SetsTrace ? KeepTraceSetting(declaration, body) : body;
	}

	/// <summary>
	/// <paramref name="body"/> with its caller's trace setting kept as it starts and given back however it ends, an
	/// error included, as Rexx gives it back: for a procedure or a block lambda that may change it.
	/// </summary>
	public BoundBlock KeepTraceSetting(SyntaxNode at, BoundBlock body)
	{
		var kept = Temporary(TypeSymbol.Int, 'r');
		BoundStatement giveBack = new BoundTrace(at, TraceSetting.Off, new BoundVariable(at, kept));
		return new BoundBlock(at,
		[
			new BoundAssignment(at, kept, new BoundTraceSetting(at)),
			new BoundTryFinally(at, body, new BoundBlock(at, [giveBack])),
		]);
	}

	/// <summary>
	/// The pause in front of <paramref name="clause"/>, in a program that pauses (<see cref="ProgramBinder.Pauses"/>), made before
	/// the clause is bound: what a line typed at it sees is every variable in reach there with a type by now, as an
	/// <c>interpret</c> that lists them all would, in cells. A <c>do using</c> or catch variable, which may not be assigned there,
	/// it may read only; in a lambda, the lambda's own variables, not those it shares with the body around it.
	/// </summary>
	BoundPause PausePoint(SyntaxNode clause)
	{
		// By name, so a block variable hides a variable of the body of its name, as it does for Lookup.
		var reach = new Dictionary<string, VariableSymbol>(StringComparer.Ordinal);
		foreach (var (name, variable) in scope)
			reach[name] = variable;
		foreach (var (name, variable) in blockVariables)
			reach[name] = variable;
		// The value of a 'change' around the clause, which has no name.
		reach.Remove(ItemName);

		var variables = ImmutableArray.CreateBuilder<VariableSymbol>(reach.Count);
		var writable = ImmutableArray.CreateBuilder<bool>(reach.Count);
		foreach (var variable in reach.Values)
		{
			if (variable.Type is null or { Kind: TypeKind.Error } || variable.Kind == VariableKind.Temporary)
				continue;
			// In a cell, as an interpret's listed variable is: a line reads and writes the variable itself.
			variable.IsCaptured = true;
			if (variable.Kind == VariableKind.TopLevel)
				variable.IsHoisted = true;
			variables.Add(variable);
			writable.Add(!variable.IsReadOnly);
		}

		var tree = program.Tree;
		var from = tree.InModule(clause.Span.Start) ? tree.Source.GetPlace(clause.Span.Start).Path : tree.Source.Path;
		var index = program.InterpretSites.Count;
		program.InterpretSites.Add((variables.ToImmutable(), writable.ToImmutable(), from, true, tree.ModuleName(clause.Span.Start) ?? ""));
		return new BoundPause(clause, tree.AbutmentAt(clause.Span.Start), IsChecked, index, variables.ToImmutable());
	}

	/// <summary>Where the line that <paramref name="start"/> is on ends, but no further than <paramref name="end"/>.</summary>
	int LineEnd(int start, int end)
	{
		var text = program.Tree.Source.Utf8.Span[start..end];
		var at = text.IndexOfAny((byte)'\r', (byte)'\n');
		return at < 0 ? end : start + at;
	}

	/// <summary>
	/// The lines a trace shows for the text from <paramref name="start"/> to <paramref name="end"/>, as Rexx shows a
	/// clause: the first as its line number in six columns, <c>*-*</c> and the text, the rest as <c>*,*</c>, each
	/// indented by how deep the clause is in blocks. Lines are separated by <c>\n</c>; <see cref="ScriptTracer.Clause"/>
	/// writes each with the writer's own line break. A REPL procedure's lines count from its own first line. A module's
	/// clause names its file before the number, <c>lib/text.reqq:12 *-* …</c> (language design §7, Modules): the number
	/// alone would read as the main script's. Its <c>*,*</c> lines stay under its <c>*-*</c>.
	/// </summary>
	string TraceText(int start, int end)
	{
		var tree = program.Tree;
		var source = tree.Source;
		var line = source.GetPlace(start).Position.Line + 1;
		var place = tree.ModuleName(start) is { } module ? $"{module}:{line}" : $"{line,6}";
		var indent = new string(' ', 2 * Math.Max(traceDepth, 0));
		var text = new StringBuilder();
		var first = true;
		foreach (var part in source.ToString(TextSpan.FromBounds(start, end)).AsSpan().EnumerateLines())
		{
			if (first)
				text.Append(place).Append(" *-* ").Append(indent).Append(part.TrimEnd());
			else
				text.Append('\n').Append(' ', place.Length + 1).Append("*,* ").Append(indent).Append(part.Trim());
			first = false;
		}

		return text.ToString();
	}
}
