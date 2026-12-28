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
		List<BoundStatement>? setup = null;
		foreach (var list in clause.Children)
		{
			if (list.Kind is not (NodeKind.Expose or NodeKind.Using))
				continue;
			var exposes = list.Kind == NodeKind.Expose;
			if (exposes && program.Caret is { } caret && caret.IsIn(list))
				caret.Exposable = [.. caret.Variables.Where(v => !v.IsReadOnly)];
			foreach (var name in list.Children)
			{
				if (name.Kind != NodeKind.Name || name.IsMissing)
					continue;
				MeanVariable(name);
				program.Word?.GivenToCode(name);
				if (FindConstant(name.Text) is { } constant)
				{
					GiveConstant(name, constant, exposes, variables, writable, ref setup);
					continue;
				}

				// A name the host exposed: the code sees it as this body does, so 'using' has nothing to give it, and 'expose',
				// which gives a variable to assign, has no variable to give (RQ0202).
				if (FindExposed(name.Text) is { } exposed)
				{
					if (exposes)
						Report(DiagnosticCode.ExposedNotAssignable, name, name.Text, "given with 'expose'");
					continue;
				}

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

				// A readonly or do using variable, or one this code is itself given with using: the code could assign it.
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
		SetsTrace(); // its code's trace is the run's
		// A lambda bound on trial (ProbeLambda) adds one too, which nothing refers to: harmless, and cheaper than undoing it.
		// The code's requires count from the file the interpret is in: a module's, or the program's own (§7, Modules).
		var index = program.InterpretSites.Count;
		var tree = program.Tree;
		var from = tree.InModule(clause.Span.Start) ? tree.Source.GetPlace(clause.Span.Start).Path : tree.Source.Path;
		program.InterpretSites.Add((variables.ToImmutable(), writable.ToImmutable(), from, false, tree.ModuleName(clause.Span.Start) ?? ""));

		var interpret = new BoundInterpret(clause, code, program.Tree.AbutmentAt(clause.Span.Start), IsChecked, index, variables.ToImmutable());
		return setup is null ? interpret : new BoundBlock(clause, [.. setup, interpret]);
	}

	/// <summary>
	/// A constant in an <c>interpret</c>'s list: <c>expose</c> cannot give it (RQ0193), as the code could assign
	/// it; <c>using</c> gives the code its value, in a read-only variable of its name that the clause fills
	/// first (in <paramref name="setup"/>). The code is compiled when it runs, so to it the name is a variable.
	/// </summary>
	void GiveConstant(SyntaxNode name, ConstantSymbol constant, bool exposes, ImmutableArray<VariableSymbol>.Builder variables, ImmutableArray<bool>.Builder writable, ref List<BoundStatement>? setup)
	{
		if (exposes)
		{
			Report(DiagnosticCode.ConstantExposed, name, name.Text, "interpret");
			return;
		}

		foreach (var given in variables)
			if (given.Name == constant.Name)
			{
				Report(DiagnosticCode.GivenTwice, name, name.Text);
				return;
			}

		if (constant.Type.Kind == TypeKind.Error)
			return;

		// Not in the scope, as a catch variable is not after its block: no name of the body reaches it.
		var held = new VariableSymbol(constant.Name, constant.Type, owner is null ? VariableKind.TopLevel : VariableKind.Local, owner, slots.Count)
			{ IsCaptured = true, IsHoisted = owner is null };
		slots.Add(held);
		(setup ??= []).Add(new BoundAssignment(name, held, UseConstant(name, constant)));
		variables.Add(held);
		writable.Add(false);
	}
}
