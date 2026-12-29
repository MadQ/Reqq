using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// What a CaretView and a NameView are told. Each of these does nothing for a program that nobody asked for one of.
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
				if (binder.blockVariables[i].Name != ItemName && names.Add(binder.blockVariables[i].Name))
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

	/// <summary>Tells the caret's view whether <paramref name="value"/>, when it is the word to complete, is to be a function, as it goes to <paramref name="type"/>.</summary>
	void LookWhereTo(SyntaxNode value, TypeSymbol? type)
	{
		if (program.Caret is { Word: >= 0 } caret && caret.IsWord(Unparenthesized(ArgumentValue(value))))
			caret.TakesFunction = type is { IsDelegate: true };
	}

	/// <summary>As <see cref="LookWhereTo"/> for the arguments of a call, before a method is chosen: a function where every method it may be of takes one.</summary>
	void LookAtArguments(List<SyntaxNode> nodes, IReadOnlyList<MethodBase> methods, MethodInfo[] extensions)
	{
		if (program.Caret is not { Word: >= 0 } caret)
			return;
		for (var i = 0; i < nodes.Count; i++)
			if (ArgumentValue(nodes[i]) is var value && caret.IsWord(Unparenthesized(value)))
				caret.TakesFunction = !program.HasItem(value) && Taken(i, nodes, methods, extensions, type => type.IsSubclassOf(typeof(MulticastDelegate))).All;
	}

	/// <summary>Tells the view of a call what <paramref name="call"/> may be of, when it is the one asked for.</summary>
	void LookAtCall(SyntaxNode call, IReadOnlyList<MethodBase> methods, MethodInfo[]? extensions = null)
	{
		if (program.Call is { } view && view.Asks(call))
			view.Offers(methods, extensions ?? []);
	}

	/// <summary>Tells the view of a call which method <paramref name="call"/> turned out to be of, when it is the one asked for.</summary>
	void LookAtChosen(SyntaxNode call, MethodBase method)
	{
		if (program.Call is { } view && view.Asks(call))
			view.Chose(method);
	}
	/// <summary>Tells the view of the words what <paramref name="node"/>, which has a name for its token, means, when it asks for that word. The rest is as in <see cref="NameView"/>.</summary>
	void Mean(SyntaxNode node, object? meaning, TypeSymbol? type = null, int? others = 0, bool isExtension = false)
	{
		if (meaning is not null && program.Word is { } word && word.Asks(node))
			word.Means(node, meaning, type, others, isExtension);
	}

	/// <summary>As <see cref="Mean"/> for a <see cref="NamedValue"/>, which is made only when somebody asked.</summary>
	void MeanNamed(SyntaxNode node, TypeSymbol type, string about)
	{
		if (program.Word is not null)
			Mean(node, new NamedValue(type, about));
	}
	/// <summary><see cref="Mean"/> for the name of the member or type that <paramref name="node"/>, <c>a.b</c>, <c>a.b of T</c> or a call of one, ends with. When <paramref name="named"/> is given, only for a name that is that.</summary>
	void MeanMember(SyntaxNode node, object? meaning, TypeSymbol? type = null, int? others = 0, bool isExtension = false, string? named = null)
	{
		if (program.Word is null)
			return;
		while (node.Kind is NodeKind.Call or NodeKind.CallInstruction or NodeKind.Generic or NodeKind.Nullable or NodeKind.MemberAccess && node.Children is [var first, ..] children)
			node = node.Kind == NodeKind.MemberAccess ? children[^1] : first;
		if (named is null || node.Text == named)
			Mean(node, meaning, type, others, isExtension);
	}

	/// <summary><see cref="Mean"/> for a name that was bound to <paramref name="value"/>.</summary>
	void MeanValue(SyntaxNode node, BoundExpression value)
	{
		if (program.Word is null)
			return;
		Mean(node, FindConstant(node.Text) ?? value switch
		{
			BoundVariable { Variable: { Kind: not VariableKind.Temporary } variable } => variable,
			BoundProcedureGroup group => group.Procedure,
			BoundScriptArguments => new NamedValue(value.Type, "the script's arguments"),
			_ => (object?)null,
		});
	}

	/// <summary><see cref="Mean"/> for a name where only a constant or a variable is looked for, before it is known whether it may stand there.</summary>
	void MeanVariable(SyntaxNode node)
	{
		if (program.Word is not null)
			Mean(node, (object?)FindConstant(node.Text) ?? Peek(node.Text));
	}

	/// <summary>Tells the view of a word that <paramref name="node"/> gives <paramref name="variable"/> a value: the first to do so is where it is declared.</summary>
	void Defines(SyntaxNode node, VariableSymbol variable)
	{
		if (program.Word is not { } word)
			return;
		word.Defines(variable, node);
		Mean(node, variable);
	}

	/// <summary>Tells the view what the name in <c>name: value</c> is, a parameter of <paramref name="procedure"/>, also in a call that is wrong otherwise.</summary>
	void MeanArguments(List<SyntaxNode> arguments, ProcedureSymbol procedure)
	{
		if (program.Word is null)
			return;
		foreach (var argument in arguments)
			if (argument.Kind == NodeKind.NamedArgument)
				Mean(argument, procedure.Parameters.FirstOrDefault(p => p.Name == argument.Text));
	}

	/// <summary>
	/// Tells the view what the words mean in those of <paramref name="arguments"/> that a call with an error in it leaves unbound: a lambda, which gets no
	/// types from it, an expression with a <c>.name</c>, and an <c>out</c> or <c>ref</c>. What is wrong in them is not said, as before. With <paramref name="all"/>, in every argument.
	/// </summary>
	void MeanSkipped(List<SyntaxNode> arguments, bool all = false)
	{
		if (program.Word is null)
			return;
		foreach (var argument in arguments)
		{
			var value = ArgumentValue(argument);
			if (value.Kind == NodeKind.ByReference)
			{
				if (value.Children is [.., { Kind: NodeKind.Name } name])
					MeanVariable(name);
				continue;
			}

			var start = program.Diagnostics.Count;
			if (Unparenthesized(value) is { Kind: NodeKind.Lambda } lambda)
				BindLambda(lambda, null);
			else if (program.HasItem(value))
				BindLambda(value, null);
			else if (all)
				BindValue(value);
			// Only what lies in the argument, as in ProbeLambda.
			for (var i = program.Diagnostics.Count - 1; i >= start; i--)
				if (Within(program.Diagnostics[i], value))
					program.Diagnostics.RemoveAt(i);
		}
	}
	/// <summary>Tells the view what the name after a <c>leave</c> or an <c>iterate</c> is: the label of <paramref name="loop"/>, or its control variable.</summary>
	void MeanLoop(SyntaxNode node, LoopSymbol loop)
	{
		if (program.Word is null)
			return;
		if (node.Text == loop.Label)
			Mean(node, labelBlocks.FirstOrDefault(labels => labels.ContainsKey(node.Text))?[node.Text]);
		else
			MeanVariable(node);
	}

	/// <summary>The name after the <c>end</c> of <paramref name="block"/> when it is <paramref name="name"/> and somebody asked what words mean; else null.</summary>
	SyntaxNode? EndNamed(SyntaxNode block, string? name) =>
		program.Word is not null && name is not null && block.Children is [.., { Kind: NodeKind.End, Children: [{ Kind: NodeKind.Name } end, ..] }] && end.Text == name ? end : null;
	/// <summary>Tells the caret's view what <paramref name="node"/> is, when it is what is left of the caret's dot.</summary>
	void LookLeft(SyntaxNode node, Target target)
	{
		if (program.Caret is { } caret && caret.IsLeft(node))
			caret.SawLeft(target.Value?.Type, target.Type);
	}
}
