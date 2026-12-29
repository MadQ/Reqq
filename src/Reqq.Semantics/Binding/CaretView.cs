using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// What a program has at one place in its text, for an editor's completion there (language design §13, <i>Editors</i>): the names
/// that can be used, and the value left of the dot. Whoever asks makes one, and the binder fills it as it comes by
/// (<see cref="Binder.BindInterpreted"/>).
/// </summary>
/// <remarks>
/// The binder comes by more than once where it tries things out, such as a lambda for each overload of a call. The last time
/// counts, as what it chose is bound last, but for one that knows less than a time before at the same node: with the call still
/// unfinished, the last try may be of an overload that doesn't fit, with a parameter that has no type.
/// </remarks>
/// <param name="position">Where the place is, in UTF-8 bytes from the start of the text.</param>
/// <param name="left">The index of the node left of the dot, or -1.</param>
public sealed class CaretView(int position, int left = -1)
{
	/// <summary>What there was in each node the caret is in, by its index, at the best time, with how many of the variables had an error for a type.</summary>
	readonly Dictionary<int, (int Untyped, List<VariableSymbol> Variables)> best = [];

	/// <summary>The variables that can be used there: those that have a type by then, a name nearer first.</summary>
	public IReadOnlyList<VariableSymbol> Variables { get; private set; } = [];

	/// <summary>The constants that can be used there; null when the binder never came by.</summary>
	public IReadOnlyList<ConstantSymbol>? Constants { get; private set; }

	/// <summary>The procedures that can be called there; null when the binder never came by.</summary>
	public IReadOnlyList<ProcedureSymbol>? Procedures { get; private set; }

	/// <summary>
	/// In an <c>expose</c>, the variables it can list: a nested procedure's are those of the procedure around it, an <c>interpret</c>'s those
	/// used where it is. Null in a procedure's of the script, which are the top level's (<see cref="BoundProgram.Variables"/>).
	/// </summary>
	public IReadOnlyList<VariableSymbol>? Exposable { get; internal set; }

	/// <summary>The type of the value left of the dot; null when it is not a value, or an error.</summary>
	public TypeSymbol? Value { get; private set; }

	/// <summary>The type that is named left of the dot, such as <c>(Comparer of int)</c>; null when none is.</summary>
	public TypeSymbol? Type { get; private set; }

	/// <summary>Where the name that stands for the word to complete starts, in UTF-8 bytes; -1 when nobody asks for <see cref="TakesFunction"/>.</summary>
	public int Word { get; init; } = -1;

	/// <summary>Whether that word goes where only a function can: an argument or a value that is to be a delegate, so that a method there is named and not called.</summary>
	public bool TakesFunction { get; internal set; }

	/// <summary>Whether <paramref name="value"/> is nothing but the word, or ends with it after a dot.</summary>
	internal bool IsWord(SyntaxNode value) =>
		(value.Kind == NodeKind.MemberAccess ? value.Children[^1] : value) is { Kind: NodeKind.Name, IsMissing: false } name && name.Span.Start == Word;

	internal bool IsIn(SyntaxNode node) => node.Span is var span && span.Start <= position && position < span.Start + span.Length;

	internal bool IsLeft(SyntaxNode node) => node.Index == left;

	internal void Saw(SyntaxNode node, List<VariableSymbol> variables, List<ConstantSymbol> constants, List<ProcedureSymbol> procedures)
	{
		var unknown = variables.Count(v => v.Type is null or { Kind: TypeKind.Error });
		// The best time's again, not just nothing: a node around this one may have come by since, which knows fewer names.
		if (!best.TryGetValue(node.Index, out var before) || unknown <= before.Untyped)
			best[node.Index] = before = (unknown, variables);
		(Variables, Constants, Procedures) = (before.Variables, constants, procedures);
	}

	internal void SawLeft(TypeSymbol? value, TypeSymbol? type)
	{
		if (value is { Kind: TypeKind.Error })
			value = null;
		if (value is null && type is null)
			return;
		(Value, Type) = (value, type);
	}
}
