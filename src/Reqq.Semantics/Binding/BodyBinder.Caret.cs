using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// What a CaretView is told. Each of these does nothing for a program that nobody asked for one of.
sealed partial class BodyBinder
{
	/// <summary>Tells the caret's view what can be used here, when the caret is in <paramref name="node"/>, which is about to be bound: the innermost node that says so comes last.</summary>
	void LookAround(SyntaxNode node)
	{
		if (program.Caret is not { } caret || !caret.IsIn(node))
			return;

		var variables = new List<VariableSymbol>();
		var names = new HashSet<string>(StringComparer.Ordinal);
		for (var binder = this; binder is not null; binder = binder.IsNestedBody ? null : binder.parent)
		{
			for (var i = binder.blockVariables.Count - 1; i >= 0; i--)
				if (names.Add(binder.blockVariables[i].Name))
					variables.Add(binder.blockVariables[i].Variable);
			foreach (var (name, variable) in binder.scope)
				if (variable.Type is not null && name != ItemName && names.Add(name))
					variables.Add(variable);
		}

		var constants = new List<ConstantSymbol>();
		var procedures = new List<ProcedureSymbol>();
		for (var binder = this; binder is not null; binder = binder.parent)
		{
			constants.AddRange(binder.constants.Values.Where(c => FindConstant(c.Name) == c));
			if (binder.nestedProcedures is { } nested)
				procedures.AddRange(nested.Values);
		}

		if (owner is not null)
			constants.AddRange(program.Constants.Values.Where(c => FindConstant(c.Name) == c));
		procedures.AddRange(program.Procedures.Values.Where(p => FindProcedure(p.Name) == p));
		caret.Saw(node, variables, constants, procedures);
	}

	/// <summary>Tells the caret's view what <paramref name="node"/> is, when it is what is left of the caret's dot.</summary>
	void LookLeft(SyntaxNode node, Target target)
	{
		if (program.Caret is { } caret && caret.IsLeft(node))
			caret.SawLeft(target.Value?.Type, target.Type);
	}
}
