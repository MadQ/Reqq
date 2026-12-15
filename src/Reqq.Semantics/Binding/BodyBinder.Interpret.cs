using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// <c>interpret</c> (language design §9): code given as text, compiled and run when the statement
/// runs, on the interpreter whatever tier runs the script. Here only the statement is bound; the code
/// is the host's to compile (<c>InterpretCode</c> in the runtime).
/// </summary>
sealed partial class BodyBinder
{
	/// <summary>
	/// <c>interpret code [expose …|using …]</c>: the code is a <c>string</c>. RQ0178 where the host does
	/// not allow it. The lists that hand the code variables are not built yet.
	/// </summary>
	BoundStatement? BindInterpret(SyntaxNode clause)
	{
		var node = clause.Children[0];
		var code = Convert(BindExpression(node), TypeSymbol.String, node);
		if (clause.Children is [_, { Kind: NodeKind.Expose or NodeKind.Using } list, ..])
			return NotSupported(list, list.Kind == NodeKind.Expose ? "interpret … expose" : "interpret … using");
		if (!program.Types.AllowsInterpret)
		{
			Report(DiagnosticCode.InterpretNotAllowed, clause);
			return null;
		}

		program.Interprets = true;
		return new BoundInterpret(clause, code, program.Tree.Abutment);
	}
}
