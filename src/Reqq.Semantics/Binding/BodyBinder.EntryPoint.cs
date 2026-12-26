using System.Collections.Immutable;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// The script's arguments by name, 'args', and the procedure a script without instructions of its own starts with, 'main'
// (language design §7, Script arguments). Both are lowered to what a script could write itself: 'return main(args)'.
sealed partial class BodyBinder
{
	/// <summary>The name that reads the script's arguments, where nothing in scope has it.</summary>
	const string ArgumentsName = "args";

	/// <summary>
	/// <c>args</c>, as the array the host passed; null for any other name. In a procedure or a lambda the place is kept, as the
	/// top level, or the body around, may have or get a variable of that name, which this one does not see (<see cref="ProgramBinder.ArgumentReads"/>).
	/// </summary>
	BoundExpression? ReadArguments(SyntaxNode node)
	{
		if (node.Text != ArgumentsName || constantBeingBound is not null)
			return null;
		if (owner is not null)
			program.ArgumentReads.Add((node, this));
		return new BoundScriptArguments(node);
	}

	/// <summary>The name whose <c>path</c> and <c>folder</c> are the script's own, where nothing in scope has it.</summary>
	const string ScriptName = "script";

	/// <summary>
	/// <c>script.path</c> and <c>script.folder</c>: the full path of the file the words are in, a module's own in a module, and
	/// its folder; null when it is no file (<see cref="ParseResult.FileOf"/>). Null for anything else. Known as the script is bound, so
	/// it is a constant to both tiers, and stays what it was when the script changes the current folder. A name of the script's own
	/// comes first, as for <see cref="ReadArguments"/>. In a script built into a program they are the program's, read as it runs: a
	/// constant would be a path of the machine it was built on.
	/// </summary>
	BoundExpression? ReadScriptFile(SyntaxNode node)
	{
		if (node.Children is not [{ Kind: NodeKind.Name, IsMissing: false } script, .., { Kind: NodeKind.Name, IsMissing: false } member]
			|| script.Text != ScriptName || member.Text is not ("path" or "folder") || constantBeingBound is not null
			|| FindConstant(ScriptName) is not null || FindExposed(ScriptName) is not null || Lookup(ScriptName) is not null)
			return null;
		if (owner is not null)
			program.ArgumentReads.Add((script, this));
		MeanNamed(script, TypeSymbol.Error, "its path and its folder");
		MeanNamed(member, TypeSymbol.String, member.Text == "path" ? "the full path of this script" : "the folder this script is in");
		if (program.IsBuilt)
			return new BoundPropertyAccess(node, null, typeof(ProgramFile).GetProperty(member.Text == "folder" ? nameof(ProgramFile.Folder) : nameof(ProgramFile.Path))!, []);
		var path = program.Tree.FileOf(node.Span.Start);
		if (member.Text == "folder")
			path = Path.GetDirectoryName(path);
		return path is null ? Convert(new BoundLiteral(node, null, TypeSymbol.Null), TypeSymbol.String, node) : new BoundLiteral(node, path, TypeSymbol.String);
	}

	/// <summary>Whether a body around this one has a variable called <paramref name="name"/>, <c>args</c> or <c>script</c>, once they are all bound.</summary>
	internal bool HidesArguments(string name)
	{
		for (var around = parent; around is not null; around = around.parent)
			if (around.owner is not null && around.scope.ContainsKey(name))
				return true;
		return false;
	}

	/// <summary>
	/// What the top level of <paramref name="clauses"/> does when it has no instruction (a <c>trace</c> is a setting): calls the script's <c>main</c>, if it has
	/// one, waits for it when it is async, and ends with what it returns. With instructions, those are the script, and a
	/// <c>main</c> that nothing names is a mistake (<see cref="DiagnosticCode.EntryPointIgnored"/>). A module's is never declared
	/// (<see cref="ProgramBinder.TopLevelClauses"/>), and an entry or the code of an <c>interpret</c> has none.
	/// </summary>
	BoundStatement? BindEntryPoint(SyntaxNode[] clauses)
	{
		if (program.IsEntry || program.IsInterpreted)
			return null;
		var lower = program.Procedures.GetValueOrDefault("main");
		var upper = program.Procedures.GetValueOrDefault("Main");
		if ((lower ?? upper) is not { } main)
			return null;

		var name = main.Declaration.Children[0];
		if (Array.Exists(clauses, clause => clause.Kind is not (NodeKind.Procedure or NodeKind.Constant or NodeKind.Use or NodeKind.Requires or NodeKind.RequiresLibrary or NodeKind.RequiresPackage
			or NodeKind.Directive or NodeKind.Trace or NodeKind.Skipped)))
		{
			if (EntryPointProblem(main) is null && !IsNamedElsewhere(name))
				Report(DiagnosticCode.EntryPointIgnored, name, main.Name, main.Parameters.Length == 0 ? "" : ArgumentsName);
			return null;
		}

		if (lower is not null && upper is not null)
		{
			Report(DiagnosticCode.EntryPointShape, upper.Declaration.Children[0], "Main", "there is a 'main' too");
			return null;
		}

		if (EntryPointProblem(main) is { } problem)
		{
			// An error in its signature or its body has been reported there.
			if (problem.Length > 0)
				Report(DiagnosticCode.EntryPointShape, name, main.Name, problem);
			return null;
		}

		ImmutableArray<BoundExpression> arguments = main.Parameters is [var parameter]
			? [Convert(new BoundScriptArguments(name), parameter.Type!, name)]
			: [];
		var call = CallProcedure(name, main, arguments, name);
		if (main.IsAsync)
			call = AwaitValue(name, name, call);
		return main.ReturnType!.Kind == TypeKind.Void ? new BoundExpressionStatement(name, call) : new BoundReturn(name, call);
	}

	/// <summary>Why a script cannot start with <paramref name="main"/>; empty when an error elsewhere says so, null when it can.</summary>
	string? EntryPointProblem(ProcedureSymbol main)
	{
		if (main.Parameters.Length > 1)
			return $"it has {main.Parameters.Length} parameters";
		if (main.Parameters is [var parameter] && parameter.Type!.ClrType != typeof(string[]))
			return parameter.Type.Kind == TypeKind.Error ? "" : $"its parameter is of type '{parameter.Type.Name}'";
		var returns = program.ReturnTypeOf(main, main.Declaration.Children[0]);
		return returns.Kind == TypeKind.Error ? "" : returns.Kind == TypeKind.Void || returns == TypeSymbol.Int ? null : $"it returns '{returns.Name}'";
	}

	/// <summary>Whether the script has the word <paramref name="name"/> anywhere but where it is declared: a call, or a delegate made of it.</summary>
	bool IsNamedElsewhere(SyntaxNode name)
	{
		var nodes = program.Tree.Nodes;
		for (var i = 0; i < nodes.Length; i++)
			if (i != name.Index && nodes[i].Kind == NodeKind.Name && new SyntaxNode(program.Tree, i).Text == name.Text)
				return true;
		return false;
	}
}
