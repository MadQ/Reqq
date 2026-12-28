using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Semantics.Binding;

/// <summary>
/// What the words of a program mean, for an editor that points at one or looks for all of one meaning (language design §13,
/// <i>Editors</i>), and where that is declared. Whoever asks makes one, and the binder fills it as it comes by
/// (<see cref="Binder.BindInterpreted"/>).
/// </summary>
/// <remarks>As for a <see cref="CaretView"/>, the last time the binder comes by counts, but for one that knows less than a time before.</remarks>
/// <param name="position">Where the only word asked for starts, in UTF-8 bytes from the start of the text; null for every word.</param>
public sealed class NameView(int? position = null)
{
	readonly Dictionary<Symbol, TextSpan> definitions = [];
	readonly Dictionary<int, WordMeaning> words = [];

	/// <summary>What the word that starts at <paramref name="start"/> means; null when it means nothing, or was not asked for.</summary>
	public WordMeaning? At(int start) => words.GetValueOrDefault(start);

	/// <summary>
	/// The name in the text that gave a variable its type, the first time the binder came to one, or the one that is a label; null when none did,
	/// as for a variable that is only exposed.
	/// </summary>
	public TextSpan? DefinitionOf(Symbol symbol) => definitions.TryGetValue(symbol, out var span) ? span : null;

	/// <summary>
	/// Every word that means what the one at <paramref name="start"/> does, itself among them, in the order of the text; none when that is nothing the
	/// program declares. Only a view of every word has them all.
	/// </summary>
	public IReadOnlyList<TextSpan> SameAs(int start) => At(start) is { } word && Declared(word.Meaning) is { } declared
		? [.. words.Values.Where(w => declared.Equals(Declared(w.Meaning)) || w.Or is { } or && declared.Equals(Declared(or))).Select(w => w.Place).OrderBy(place => place.Start)]
		: [];

	/// <summary>
	/// What tells one declared thing from another: its place, not its symbol, as a lambda is bound once per overload that could take it, with new symbols
	/// each time. The symbol for a variable that nothing gives a value.
	/// </summary>
	object? Declared(object meaning) => meaning switch
	{
		VariableSymbol or LabelSymbol => DefinitionOf((Symbol)meaning) ?? meaning,
		ConstantSymbol constant => constant.Declaration.Token.Span,
		ProcedureSymbol procedure => procedure.Declaration.Children[0].Token.Span,
		_ => null,
	};

	internal bool Asks(SyntaxNode node) => !node.IsMissing && node.Tree[node.Index].OwnsToken && (position is null || node.Token.Start == position);

	/// <param name="node">The word, which was asked for (<see cref="Asks"/>).</param>
	/// <param name="meaning">As <see cref="WordMeaning.Meaning"/>.</param>
	/// <param name="type">As <see cref="WordMeaning.Type"/>.</param>
	/// <param name="others">As <see cref="WordMeaning.Others"/>, or null to leave it, for the method chosen of those counted before.</param>
	/// <param name="isExtension">As <see cref="WordMeaning.IsExtension"/>.</param>
	internal void Means(SyntaxNode node, object meaning, TypeSymbol? type, int? others, bool isExtension)
	{
		var place = node.Token.Span;
		var before = At(place.Start);
		// A lambda's parameter at a try that gives it no type.
		if (meaning is VariableSymbol { Type: null or { Kind: TypeKind.Error } } && before?.Meaning is VariableSymbol { Type.Kind: not TypeKind.Error })
			return;
		words[place.Start] = new(place, meaning, type, others ?? before?.Others ?? 0, isExtension);
	}

	/// <summary>Says that <paramref name="node"/>, whose meaning was given, may turn out to be <paramref name="procedure"/> when the program runs.</summary>
	internal void MayMean(SyntaxNode node, ProcedureSymbol procedure)
	{
		if (At(node.Token.Start) is { } word)
			words[node.Token.Start] = word with { Or = procedure };
	}

	internal void Defines(Symbol symbol, SyntaxNode at) => definitions.TryAdd(symbol, at.Token.Span);
}

/// <summary>What one word of a program means (<see cref="NameView"/>).</summary>
/// <param name="Place">Where the word is.</param>
/// <param name="Meaning">
/// A <see cref="VariableSymbol"/>, a <see cref="ConstantSymbol"/>, a <see cref="ProcedureSymbol"/>, a <see cref="LabelSymbol"/>, a
/// <see cref="TypeSymbol"/>, the <see cref="System.Type"/> a generic type is made of, a <see cref="MemberInfo"/>, a <see cref="NamedValue"/>, or a
/// string, the full name of a namespace.
/// </param>
/// <param name="Type">The type of a field, a property or an event as the script sees it, with the names of a tuple's elements; null for anything else.</param>
/// <param name="Others">How many more methods of its name a call could choose, for a method.</param>
/// <param name="IsExtension">Whether a method is an extension method, called on the value it takes.</param>
public sealed record WordMeaning(TextSpan Place, object Meaning, TypeSymbol? Type, int Others, bool IsExtension)
{
	/// <summary>The procedure a call may turn out to be of, when <see cref="Meaning"/> is a <c>dynamic</c> variable of its name (.NET interop §2); else null.</summary>
	public ProcedureSymbol? Or { get; init; }
}

/// <summary>A value with a name that is no variable of the script and no member of a type: what the host exposes, <c>args</c>, a tuple's element.</summary>
/// <param name="Type">Its type.</param>
/// <param name="About">What it is, in a few words: <c>exposed by the host</c>.</param>
public sealed record NamedValue(TypeSymbol Type, string About);
