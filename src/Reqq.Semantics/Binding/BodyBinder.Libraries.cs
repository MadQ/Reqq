using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// <c>requires library</c> (.NET interop §1, <i>Libraries of a script's own</i>): the host's lookup loads the library, and a
/// <c>use</c> in the script then brings its types into scope, with no further grant.
/// </summary>
sealed partial class BodyBinder
{
	/// <summary>Loads the libraries the top level's clauses name, before a <c>use</c> of what is in them is bound (<see cref="BindUses"/>).</summary>
	public void BindLibraries(SyntaxNode[] clauses)
	{
		foreach (var clause in clauses)
		{
			if (clause.Kind != NodeKind.RequiresLibrary)
				continue;
			var node = clause.Children[^1];
			if (program.Types.LibraryLookup is not { } lookup)
			{
				Report(DiagnosticCode.NoLibraryResolver, node);
				continue;
			}

			var tree = program.Tree;
			var name = Literals.DecodeString(tree.Lex, tree.Lex.Tokens[tree[node.Index].Token]);
			var from = tree.PathOf(clause.Span.Start);
			program.IsAskingHost = true;
			var found = lookup(name, from);
			program.IsAskingHost = false;
			program.LibraryLoads.Add((new(name, from, found), node.Span));
			if (found is not { } answer)
				Report(DiagnosticCode.LibraryNotFound, node, name);
			else if (answer.Assembly is { } assembly)
				program.Types = program.Types.WithLibrary(assembly);
			else
				Report(DiagnosticCode.LibraryRefused, node, name, answer.Refused);
		}
	}

	/// <summary>
	/// Whether a <c>use</c> of namespace <paramref name="ns"/> is met by the libraries alone, whose types in it are then in scope.
	/// Where .NET has that namespace too, the libraries' part of it is in scope, and the rest is the host's to grant as ever.
	/// </summary>
	bool UseLibraryNamespace(string ns)
	{
		if (program.Types.WithLibraryNamespace(ns) is not { } types)
			return false;
		program.Types = types;
		return !LoadableTypes.IsPlatformNamespace(ns);
	}
}
