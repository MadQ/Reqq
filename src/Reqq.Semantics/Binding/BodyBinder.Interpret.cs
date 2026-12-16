using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// <c>interpret</c> (language design §9): code given as text, compiled and run when the statement
/// runs, on the interpreter whatever tier runs the script. Here the statement and its lists are bound;
/// the code is the host's to compile (<c>InterpretCode</c> in the runtime), with the variables the lists
/// give it (<see cref="Binder.BindInterpreted"/>).
/// </summary>
sealed partial class BodyBinder
{
	/// <summary>
	/// <c>interpret code [expose …] [using …]</c>: the code is a <c>string</c>. Each listed name is a
	/// variable in reach here (RQ0100 if not), listed once (RQ0180), which then lives in a cell the code
	/// shares; an <c>expose</c>d one must be one that may be assigned there (RQ0181), as the code may.
	/// RQ0178 where the host does not allow <c>interpret</c>.
	/// </summary>
	BoundStatement? BindInterpret(SyntaxNode clause)
	{
		var node = clause.Children[0];
		var code = Convert(BindExpression(node), TypeSymbol.String, node);

		var variables = ImmutableArray.CreateBuilder<VariableSymbol>();
		var writable = ImmutableArray.CreateBuilder<bool>();
		foreach (var list in clause.Children)
		{
			if (list.Kind is not (NodeKind.Expose or NodeKind.Using))
				continue;
			var exposes = list.Kind == NodeKind.Expose;
			foreach (var name in list.Children)
			{
				if (name.Kind != NodeKind.Name || name.IsMissing)
					continue;
				var variable = Lookup(name.Text);
				if (variable?.Type is null)
				{
					Report(DiagnosticCode.UndefinedName, name, name.Text);
					continue;
				}

				if (variables.Contains(variable))
				{
					Report(DiagnosticCode.GivenTwice, name, name.Text);
					continue;
				}

				// A do using variable, or one this code is itself given with using: the code could assign it.
				if (exposes && variable.IsReadOnly)
				{
					Report(DiagnosticCode.ExposedReadOnly, name, name.Text);
					continue;
				}

				// In a cell, as a lambda's capture is: the code reads and writes the variable itself, not a copy.
				variable.IsCaptured = true;
				if (variable.Kind == VariableKind.TopLevel)
					variable.IsHoisted = true;
				variables.Add(variable);
				writable.Add(exposes);
			}
		}

		if (!program.Types.AllowsInterpret)
		{
			Report(DiagnosticCode.InterpretNotAllowed, clause);
			return null;
		}

		program.Interprets = true;
		// A lambda bound on trial (ProbeLambda) adds a list too, which nothing refers to: harmless, and cheaper than undoing it.
		var index = -1;
		if (variables.Count > 0)
		{
			index = program.InterpretLists.Count;
			program.InterpretLists.Add((variables.ToImmutable(), writable.ToImmutable()));
		}

		return new BoundInterpret(clause, code, program.Tree.AbutmentAt(clause.Span.Start), IsChecked, index, variables.ToImmutable());
	}
}
