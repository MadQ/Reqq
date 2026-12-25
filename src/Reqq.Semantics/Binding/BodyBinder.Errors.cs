using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// try, catch, finally and raise (language design §7, Errors). A 'try' is lowered to a BoundTryCatch,
// inside a BoundTryFinally when it has a 'finally', as C# compiles it; each catch keeps what it caught
// in a hidden variable, which a bare 'raise' rethrows. The tiers know try/catch, try/finally and a
// throw, and nothing of the rules below, so they cannot disagree about them.
sealed partial class BodyBinder
{
	static readonly TypeSymbol ExceptionType = TypeSymbol.From(typeof(Exception));

	/// <summary>
	/// The <c>finally</c> blocks being bound, innermost last: how many loops and label blocks were
	/// around each, which a <c>leave</c>, <c>iterate</c> or <c>jump</c> inside it cannot reach (RQ0173).
	/// </summary>
	readonly List<(int Loops, int LabelBlocks)> finallyBlocks = [];

	/// <summary>
	/// The hidden variable of the <c>catch</c> whose clauses are being bound, which a bare <c>raise</c>
	/// rethrows; <see langword="null"/> outside one, and in a <c>finally</c> inside one (RQ0172), as C#
	/// refuses <c>throw;</c> there. A lambda has a binder of its own, so it never sees one.
	/// </summary>
	VariableSymbol? rethrowable;

	/// <summary>
	/// <c>try … [catch …]* [finally …] end</c>. The parser has reported a <c>try</c> with neither
	/// (RQ0035), a <c>catch</c> after the <c>finally</c>, and a second <c>finally</c>.
	/// </summary>
	BoundStatement BindTry(SyntaxNode clause)
	{
		var body = new List<SyntaxNode>();
		var catchNodes = new List<SyntaxNode>();
		SyntaxNode? finallyNode = null;
		foreach (var child in clause.Children)
		{
			if (child.Kind == NodeKind.Catch)
				catchNodes.Add(child);
			else if (child.Kind == NodeKind.Finally)
				finallyNode ??= child;
			else if (child.Kind != NodeKind.End)
				body.Add(child);
		}

		var block = BindStatements(body, clause);
		var catches = ImmutableArray.CreateBuilder<BoundCatch>(catchNodes.Count);
		var covering = new List<TypeSymbol>();
		foreach (var node in catchNodes)
			catches.Add(BindCatch(node, covering));
		if (catches.Count > 0)
			block = new BoundBlock(clause, [new BoundTryCatch(clause, block, catches.ToImmutable())]);
		if (finallyNode is not { } f)
			return block;

		finallyBlocks.Add((loops.Count, labelBlocks.Count));
		var outer = rethrowable;
		rethrowable = null;
		var awaitsBefore = awaits;
		var @finally = BindStatements(f.Children, f);
		rethrowable = outer;
		finallyBlocks.RemoveAt(finallyBlocks.Count - 1);
		return new BoundTryFinally(clause, block, @finally, awaits > awaitsBefore);
	}

	/// <summary>
	/// <c>catch [name] [as Type] [when condition]</c> and its clauses. The type must be an exception
	/// type (RQ0169), not one an earlier <c>catch</c> without <c>when</c> already takes
	/// (<paramref name="covering"/>, RQ0170). The name, like a <c>do using</c> variable, lives only in
	/// its clause, the <c>when</c> included.
	/// </summary>
	BoundCatch BindCatch(SyntaxNode node, List<TypeSymbol> covering)
	{
		var children = node.Children;
		var i = 0;
		SyntaxNode? nameNode = children.Length > 0 && children[0].Kind == NodeKind.Name ? children[i++] : null;
		SyntaxNode? typeNode = null;
		SyntaxNode? whenNode = null;
		var type = ExceptionType;
		if (i + 1 < children.Length && children[i].Is(Keyword.As))
		{
			typeNode = children[i + 1];
			type = BindType(typeNode.Value);
			i += 2;
		}

		if (i + 1 < children.Length && children[i].Is(Keyword.When))
		{
			whenNode = children[i + 1];
			i += 2;
		}

		if (type.Kind != TypeKind.Error && (type.Kind != TypeKind.Clr || !typeof(Exception).IsAssignableFrom(type.ClrType)))
		{
			Report(DiagnosticCode.NotAnExceptionType, typeNode!.Value, type.Name);
			type = TypeSymbol.Error;
		}

		if (type.Kind != TypeKind.Error)
		{
			foreach (var earlier in covering)
			{
				if (!earlier.ClrType.IsAssignableFrom(type.ClrType))
					continue;
				var at = typeNode?.Span ?? node.Token.Span;
				program.Diagnostics.Add(new Diagnostic(DiagnosticCode.CatchCovered, at, type.Name, earlier.Name));
				break;
			}

			if (whenNode is null)
				covering.Add(type);
		}

		// An error type still binds the clause, so its names are checked; the variable then has the error type too, as
		// what is wrong with the type is said, and 'e.StatusCode' of an Exception would be a second error for it.
		var held = type.Kind == TypeKind.Error ? ExceptionType : type;
		var caught = Temporary(held, 'c');

		BoundAssignment? store = null;
		VariableSymbol? variable = null;
		if (nameNode is { } named)
		{
			// A name the body has already, or a lambda's outer body: C# refuses a local that hides another.
			if (!DeclaresExposed(named.Text, named) && (Peek(named.Text) is { Type: not null } || FindConstant(named.Text) is not null))
				Report(DiagnosticCode.AlreadyDeclared, named, named.Text);
			variable = new VariableSymbol(named.Text, type, owner is null ? VariableKind.TopLevel : VariableKind.Local, owner, slots.Count);
			slots.Add(variable);
			Defines(named, variable);
			store = new BoundAssignment(named, variable, new BoundVariable(named, caught));
			blockVariables.Add((variable.Name, variable));
		}

		var filter = whenNode is { } w ? BindCondition(w) : null;
		var outer = rethrowable;
		rethrowable = caught;
		var clauses = new List<SyntaxNode>(children.Length - i);
		for (; i < children.Length; i++)
			clauses.Add(children[i]);
		var body = BindStatements(clauses, node);
		rethrowable = outer;
		if (variable is not null)
			blockVariables.RemoveAt(blockVariables.Count - 1);

		return new BoundCatch(held.ClrType, caught, store, filter, body);
	}

	/// <summary>
	/// <c>raise value</c>, whose value must be an exception (RQ0171) or <c>dynamic</c>, which converts
	/// when it runs; or a bare <c>raise</c>, inside a <c>catch</c> (RQ0172).
	/// </summary>
	BoundStatement? BindRaise(SyntaxNode clause)
	{
		if (clause.Children is not [var valueNode, ..])
		{
			if (rethrowable is null)
			{
				Report(DiagnosticCode.RethrowOutsideCatch, clause);
				return null;
			}

			return new BoundRaise(clause, null, rethrowable);
		}

		var value = Natural(BindValue(valueNode));
		if (value is BoundError || value.Type.Kind == TypeKind.Error)
			return null;
		if (value.Type.Kind is not (TypeKind.Dynamic or TypeKind.Null)
			&& Conversions.ClassifyImplicit(value.Type, ExceptionType, null) == ConversionKind.None)
		{
			Report(DiagnosticCode.RaiseNotException, valueNode, value.Type.Name);
			return null;
		}

		return new BoundRaise(clause, Convert(value, ExceptionType, valueNode), null);
	}

	/// <summary>Whether a <c>leave</c> or <c>iterate</c> of the loop at <paramref name="loopIndex"/> would leave a <c>finally</c> (RQ0173, reported here).</summary>
	bool LeavesFinally(int loopIndex, SyntaxNode clause, string verb)
	{
		if (finallyBlocks.Count == 0 || loopIndex >= finallyBlocks[^1].Loops)
			return false;
		Report(DiagnosticCode.LeavesFinally, clause, verb);
		return true;
	}
}
