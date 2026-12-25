using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Constants (language design §4, Constants): 'constant Name [as Type] = value'. A body's constants are bound
// before anything else in it, in source order, so a use finds one wherever it stands in the body (a parameter's
// default included, for the script's), and a constant's value finds the constants above it, and in a REPL entry
// those kept from earlier entries, wherever their text is placed (KeptConstantBelow). A use is the value itself,
// a BoundLiteral where it stands: nothing is stored, so neither tier knows constants exist.
sealed partial class BodyBinder
{
	/// <summary>The name of the constant whose value is being bound, while it is: a name or a call in it is then no constant.</summary>
	string? constantBeingBound;

	/// <summary>Where the constant whose value is being bound starts, while it is: which part of the text it is in (<see cref="KeptConstantBelow"/>).</summary>
	int constantStart;

	/// <summary>The names of the body's constants, for a use of one declared below another's value (RQ0100, not RQ0191).</summary>
	HashSet<string>? constantNames;

	/// <summary>The body's constants not bound yet, the first of each name: those a value may use from another part (<see cref="KeptConstantBelow"/>).</summary>
	Dictionary<string, SyntaxNode>? unboundConstants;

	/// <summary>The constants a value bound before their turn came, by node index: <see cref="BindConstants"/> skips them.</summary>
	HashSet<int>? boundEarly;

	/// <summary>
	/// Binds the constants inside <paramref name="clauses"/>, in source order: those in the blocks among them
	/// too, as a body is one scope (§7), but not a procedure's or a lambda's, which are bodies of their own.
	/// </summary>
	public void BindConstants(IReadOnlyList<SyntaxNode> clauses)
	{
		var tree = program.Tree;
		var nodes = tree.Nodes;
		List<int>? found = null;
		// A subtree is contiguous in Nodes, its root last: walked backwards, a procedure or a lambda is skipped whole,
		// with no array of children made per node, as SyntaxNode.Children would.
		for (var c = clauses.Count - 1; c >= 0; c--)
		{
			var end = clauses[c].Index;
			for (var i = end; i > end - nodes[end].SubtreeSize; i--)
			{
				var kind = nodes[i].Kind;
				if (kind == NodeKind.Constant)
					(found ??= []).Add(i);
				else if (kind is NodeKind.Procedure or NodeKind.Lambda)
					i -= nodes[i].SubtreeSize - 1;
			}
		}

		if (found is null)
			return;
		constantNames = new(StringComparer.Ordinal);
		unboundConstants = new(StringComparer.Ordinal);
		// found is in reverse source order: walked backwards, the first constant of a name is the one kept.
		for (var k = found.Count - 1; k >= 0; k--)
		{
			var constant = new SyntaxNode(tree, found[k]);
			constantNames.Add(constant.Text);
			unboundConstants.TryAdd(constant.Text, constant);
		}

		for (var k = found.Count - 1; k >= 0; k--)
			if (boundEarly is null || !boundEarly.Contains(found[k]))
				BindConstant(new SyntaxNode(tree, found[k]));
	}

	/// <summary>
	/// The constant <paramref name="name"/> stands for in the value being bound although it is below and not bound
	/// yet, or null: one in another part of the text. A REPL entry's text is followed by the constants kept from
	/// earlier entries, each a part of its own (§13), which count as above the entry and above the constants kept
	/// after them, as they were defined earlier. Within one text, a constant below stays out of reach (RQ0100).
	/// </summary>
	SyntaxNode? KeptConstantBelow(string name)
	{
		if (unboundConstants is null || !unboundConstants.TryGetValue(name, out var below) || HiddenHere(below))
			return null;
		var source = program.Tree.Source;
		if (source.GetPlace(below.Span.Start).Path == source.GetPlace(constantStart).Path)
			return null;
		(boundEarly ??= []).Add(below.Index);
		return below;
	}

	/// <summary>
	/// Whether <paramref name="name"/>, in a constant's value and no constant above it, is reported as no constant
	/// (RQ0191): a variable, a parameter or a procedure. Not a constant declared below, nor a type or a namespace,
	/// which <see cref="BindName"/> reports as it does anywhere.
	/// </summary>
	bool NotConstantName(SyntaxNode node, string name)
	{
		if (constantNames?.Contains(name) == true || TypeSymbol.FromKeyword(name) is not null
			|| program.Types.Find(name, 0).Length > 0 || program.Types.IsNamespace(name))
			return false;
		Report(DiagnosticCode.NotConstant, node, constantBeingBound, name);
		return true;
	}

	/// <summary>Whether the subtree of <paramref name="node"/> holds a lambda, or the <c>.name</c> of a terse one.</summary>
	static bool HasLambda(SyntaxNode node)
	{
		var nodes = node.Tree.Nodes;
		for (var i = node.Index; i > node.Index - nodes[node.Index].SubtreeSize; i--)
			if (nodes[i].Kind is NodeKind.Lambda or NodeKind.Item)
				return true;
		return false;
	}

	/// <summary>One <c>constant</c>: its value must fold (RQ0191), to the type written after <c>as</c> if there is one.</summary>
	void BindConstant(SyntaxNode node)
	{
		var name = node.Text;
		if (unboundConstants is not null && unboundConstants.TryGetValue(name, out var first) && first.Index == node.Index)
			unboundConstants.Remove(name);
		var type = node.After(Keyword.As) is { } typeNode ? BindType(typeNode) : null;
		object? value = null;
		// A module's constants are bound with the script's top level, but fold in the module's own #checked (language
		// design §7, Modules). Most folds are the same in either mode (an overflow is RQ0108), but an enum's + and - wrap
		// where unchecked: 'DayOfWeek.Saturday + 2147483647' must mean the same in a module whichever script requires it.
		var outerChecked = IsChecked;
		if (owner is null && parent is null && program.Tree.InModule(node.Span.Start))
			IsChecked = program.Tree.CheckedAt(node.Span.Start);
		if (node.After(TokenKind.Equals) is { } valueNode)
		{
			BoundExpression bound;
			// A lambda never folds, and its body, bound in a binder of its own, could call a procedure before the signatures are bound.
			if (HasLambda(valueNode))
			{
				Report(DiagnosticCode.NotConstant, valueNode, name);
				bound = new BoundError(valueNode);
			}
			else
			{
				// Saved, as binding the value may bind a kept constant it uses first (KeptConstantBelow).
				var (outerName, outerStart) = (constantBeingBound, constantStart);
				constantBeingBound = name;
				constantStart = node.Span.Start;
				try
				{
					bound = type is null ? Natural(BindExpression(valueNode)) : Convert(BindMember(valueNode), type, valueNode);
				}
				finally
				{
					(constantBeingBound, constantStart) = (outerName, outerStart);
				}
			}

			if (bound is BoundLiteral literal && literal.Type.Kind != TypeKind.Error)
			{
				value = literal.Value;
				type = literal.Type;
				if (type.Kind == TypeKind.Null)
				{
					Report(DiagnosticCode.CannotInferFromNull, node, name);
					type = TypeSymbol.Error;
				}
			}
			else
			{
				if (bound.Type.Kind != TypeKind.Error && type?.Kind != TypeKind.Error)
					Report(DiagnosticCode.NotConstant, valueNode, name, bound is BoundConcatenation { Left: BoundLiteral, Right: BoundLiteral } ? "||" : null);
				type = TypeSymbol.Error;
			}
		}

		IsChecked = outerChecked;

		// No value: the parser has reported it (RQ0042).
		type ??= TypeSymbol.Error;
		if (ConstantNameTaken(name, node))
			return;

		var constant = new ConstantSymbol(name, type, value, node, owner);
		constants.Add(name, constant);
		Mean(node, constant);
		if (owner is null)
			program.TopLevelConstants.Add(constant);
	}

	/// <summary>
	/// Whether <paramref name="name"/> is taken where a constant of it is declared (RQ0104): by a constant it
	/// would hide, or a variable of the body, such as a parameter, or one a lambda sees. A REPL entry may make a
	/// session variable a constant, which the session then keeps instead (§13).
	/// </summary>
	bool ConstantNameTaken(string name, SyntaxNode at)
	{
		if (DeclaresExposed(name, at))
			return true;
		if (FindConstant(name) is null && (parent is null || IsNestedBody || !parent.Sees(name)))
		{
			if (!scope.TryGetValue(name, out var variable))
				return false;
			if (program.IsEntry && owner is null && variable.IsGiven)
			{
				scope.Remove(name);
				return false;
			}
		}

		// Two top-level constants of one name may be in two files of the program (RQ0198).
		if (owner is null && parent is null && FindConstant(name) is { Owner: null } other)
			program.Diagnostics.Add(program.Redeclared(name, at, other.Declaration, DiagnosticCode.AlreadyDeclared));
		else
			Report(DiagnosticCode.AlreadyDeclared, at, name);
		return true;
	}

	/// <summary>
	/// The constant <paramref name="name"/> stands for here: one of this body, of a body a lambda is written in,
	/// or of the script's top level, which every procedure sees without <c>expose</c>.
	/// </summary>
	ConstantSymbol? FindConstant(string name) =>
		constants.TryGetValue(name, out var constant) && !(constant.Owner is null && HiddenHere(constant.Declaration)) ? constant
		: parent is not null ? parent.FindConstant(name)
		: owner is not null && program.Constants.TryGetValue(name, out constant) && !HiddenHere(constant.Declaration) ? constant
		: null;

	/// <summary>A use of <paramref name="constant"/>: its value, as a literal written at <paramref name="node"/> would be.</summary>
	static BoundExpression UseConstant(SyntaxNode node, ConstantSymbol constant) =>
		constant.Type.Kind == TypeKind.Error ? new BoundError(node) : new BoundLiteral(node, constant.Value, constant.Type);

	/// <summary>
	/// Whether <paramref name="name"/>, which a clause is about to assign at <paramref name="at"/>, is a constant,
	/// reported as RQ0192: <c>=</c>, a compound assignment, a loop's variable, a <c>parse</c> target, a
	/// deconstruction's or an <c>out</c> argument. A name the host exposed is reported here too, as RQ0202, where only a
	/// variable can be assigned: <paramref name="asWhat"/> says what the clause makes of it, "a loop's variable".
	/// </summary>
	bool AssignsConstant(string name, SyntaxNode at, string? asWhat = null)
	{
		if (FindConstant(name) is null)
		{
			if (FindExposed(name) is not { } exposed)
				return false;
			Report(DiagnosticCode.ExposedNotAssignable, at, name, exposed.Settable ? asWhat ?? "assigned here" : null);
			return true;
		}

		Report(DiagnosticCode.AssignConstant, at, name);
		return true;
	}

	/// <summary>Whether <paramref name="name"/>, which a clause is about to declare as a variable at <paramref name="at"/>, is a constant's (RQ0104).</summary>
	bool DeclaresConstant(string name, SyntaxNode at)
	{
		if (FindConstant(name) is null)
			return DeclaresExposed(name, at);
		Report(DiagnosticCode.AlreadyDeclared, at, name);
		return true;
	}
}
