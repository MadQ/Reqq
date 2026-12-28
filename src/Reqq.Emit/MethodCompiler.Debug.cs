using System.Reflection.Emit;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Emit;

// Which code is which clause, in a program that is built (ScriptBuilder.Debug). A debugger stops where a point is, and takes all code up
// to the next point for the same clause. So a point is where a clause starts, where a loop's test runs again, and where code
// starts that is no clause's but would count as the one before it: after an 'if' whose condition was false, say, which jumps
// past its 'then' into what follows that.
sealed partial class MethodCompiler
{
	/// <summary>The part of the source the last point is of; null after hidden code.</summary>
	TextSpan? lastPoint;

	/// <summary>The offset of the last point: there can't be two at one.</summary>
	int lastPointOffset = -1;

	/// <summary>
	/// What is emitted next is the clause at <paramref name="node"/>. Nothing when the last point has it already, as when one clause is several
	/// statements of the binder's, unless <paramref name="again"/>: where a branch leads.
	/// </summary>
	void Point(SyntaxNode node, bool again = false)
	{
		if (!script.HasSymbols || ScriptBuilder.EndOf(node) is not { } end)
			return;
		var start = node.Span.Start;
		if (!again && lastPoint is { } last && start >= last.Start && end <= last.End)
			return;
		Separate();
		script.MarkPoint(il, node, end);
		lastPoint = TextSpan.FromBounds(start, end);
	}

	/// <summary>What is emitted next is a loop's bottom test: the one after its <c>end</c>, or the count's own, which is of the header, where the next pass stops anyway.</summary>
	void PointBottom(SyntaxNode loop, SyntaxNode test)
	{
		if (script.HasSymbols && test.Span.Start < ScriptBuilder.EndOf(loop))
			Hide();
		else
			Point(test, again: true);
	}
	/// <summary>What is emitted next is no clause of the script's.</summary>
	void Hide()
	{
		if (!script.HasSymbols)
			return;
		Separate();
		script.MarkHidden(il, procedure);
		lastPoint = null;
	}

	void Separate()
	{
		if (il.ILOffset == lastPointOffset)
			il.Emit(OpCodes.Nop);
		lastPointOffset = il.ILOffset;
	}

	/// <summary>Gives <paramref name="local"/>, which holds <paramref name="variable"/> or its box, the variable's name, unless the binder made it up.</summary>
	void Name(LocalBuilder local, VariableSymbol variable)
	{
		if (script.HasSymbols && variable.Kind != VariableKind.Temporary && !variable.Name.StartsWith('<'))
			local.SetLocalSymInfo(variable.Name);
	}

	/// <summary>
	/// Whether <paramref name="statement"/> is one the binder added to a block of the script's, whose place it has: the disposing of a <c>do using</c>, say, or
	/// letting go of what the block held. It runs at the block's end, where its header would be a surprise.
	/// </summary>
	static bool IsOfTheBinders(BoundStatement statement) => statement.Syntax.Kind switch
	{
		NodeKind.If => statement is not BoundIf,
		NodeKind.Do => statement is not (BoundLoop or BoundForEach),
		NodeKind.Select => statement is not BoundSelect,
		NodeKind.Try => true,
		_ => false,
	};

	/// <summary>Whether <paramref name="block"/> is one clause that the binder made several statements of, and not a block of the script's.</summary>
	static bool IsOneClause(BoundBlock block) =>
		// A select that tests a value, which is held before it (BindSelect).
		block.Syntax.Kind == NodeKind.Select && block.Statements is [BoundAssignment, BoundSelect]
		|| !block.Statements.IsEmpty && block.Syntax.Kind is not (NodeKind.CompilationUnit or NodeKind.Procedure or NodeKind.Do or NodeKind.If or NodeKind.Select
			or NodeKind.When or NodeKind.Otherwise or NodeKind.Try or NodeKind.Catch or NodeKind.Finally or NodeKind.Lambda);
}
