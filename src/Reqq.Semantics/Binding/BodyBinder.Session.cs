using Reqq.Semantics.Symbols;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// The variables of a REPL session (language design §13). One that no entry declared with a type has the type of the
// value it was last given, as a script's has that of its first. A later entry that gives it a value of another type
// makes a new variable in its place, as declaring it again does, where that is certain to run: what follows in the entry
// is bound with the new type. A branch that may not run cannot change a type, as in a script (RQ0102).
sealed partial class BodyBinder
{
	/// <summary>
	/// The type a session's variable gets from a value of <paramref name="type"/>. An <c>object</c> says nothing about what it
	/// is, so the variable is <c>dynamic</c>, and its members are found when the entry runs.
	/// </summary>
	static TypeSymbol SessionType(TypeSymbol type) => type == TypeSymbol.Object ? TypeSymbol.Dynamic : type;

	/// <summary>
	/// <paramref name="value"/> as <paramref name="variable"/> is to take it, at <paramref name="at"/>: as it is where the variable may
	/// change its type. What has no type of its own (<c>[]</c>, a method's name, an enum member's) first tries the type the variable has.
	/// </summary>
	BoundExpression ForSessionVariable(VariableSymbol variable, BoundExpression value, SyntaxNode at, SyntaxNode where)
	{
		if (value is not BoundUnboundFunction unbound || !MayTakeAnyType(variable, at))
			return value;
		if (unbound is BoundUnboundEnum || variable.Type!.Kind != TypeKind.Dynamic && unbound.ConvertsTo(variable.Type))
			return Convert(value, variable.Type!, where);
		return unbound.Natural();
	}

	/// <summary>
	/// The variable an assignment at <paramref name="at"/> of a value of <paramref name="type"/> assigns: <paramref name="variable"/>, or a new
	/// one in its place where it is a session's that may change its type.
	/// </summary>
	VariableSymbol Taking(VariableSymbol variable, TypeSymbol type, SyntaxNode at, bool isOut = false)
	{
		type = SessionType(type);
		if (type == variable.Type || type.Kind is TypeKind.Null or TypeKind.Error || !MayTakeAnyType(variable, at, isOut))
		{
			NoteAssigned(variable);
			return variable;
		}

		scope.Remove(variable.Name);
		var made = Define(variable.Name, type, null);
		made.Replaces = true;
		return made;
	}

	/// <summary>
	/// Whether an assignment at <paramref name="at"/> may give <paramref name="variable"/> a value of any type: a session's variable no entry
	/// declared with a type, which this entry has not made anew. Not once a procedure the entry has called shares it, which is
	/// bound with the type it had.
	/// </summary>
	bool MayTakeAnyType(VariableSymbol variable, SyntaxNode at, bool isOut = false)
	{
		if (!variable.MayChangeType || !variable.IsGiven || !program.IsEntry || owner is not null || program.Exposes.Exists(e => e.Variable == variable))
			return false;

		// Down from the entry to the place: a clause of the entry itself runs whatever happens, and so does its loop's header.
		var start = at.Span.Start;
		var node = SyntaxNode.RootOf(program.Tree);
		for (var depth = 0; ; depth++)
		{
			SyntaxNode? inside = null;
			foreach (var child in node.Children)
				if (child.Span.Start <= start && start < child.Span.End)
					inside = child;
			if (inside is not { } next)
				return isOut && !IsNamedBefore(at, start);
			// An 'out' argument may stand where it doesn't run ('ok = c and f(out x)'), so only where no clause before it uses the name. The
			// clause's own uses are of the old variable: 'ok = int.TryParse(n, out n)'. Not 'n += f(out n)', which would add to the new one.
			if (depth == 0 && next.Kind is NodeKind.Assignment or NodeKind.Parse)
				return !isOut || !IsNamedBefore(at, next.TokenKind == TokenKind.Equals ? next.Span.Start : start);
			// 'do x over xs', in another loop too: people use the same few names for their loops. There only where nothing
			// before it uses the name, as that would go on reading the old variable in the next pass.
			if (next.Kind is NodeKind.Iteration or NodeKind.Over && next.Children is [var control, ..] && start < control.Span.End)
				return depth == 1 || !IsNamedBefore(at, start);
			node = next;
		}
	}

	/// <summary>Whether the entry has the name at <paramref name="at"/> anywhere before <paramref name="start"/>.</summary>
	static bool IsNamedBefore(SyntaxNode at, int start)
	{
		var nodes = at.Tree.Nodes;
		var name = at.Text;
		for (var i = 0; i < nodes.Length; i++)
			if (nodes[i].Kind == NodeKind.Name && at.Tree.GetSpan(i).Start < start && at.Tree.GetText(i) == name)
				return true;
		return false;
	}
}
