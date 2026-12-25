using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Semantics.Binding;

/// <summary>
/// What one word of a program means, for an editor that points at it (language design §13, <i>Editors</i>), and where that is
/// declared. Whoever asks makes one, and the binder fills it as it comes by (<see cref="Binder.BindInterpreted"/>).
/// </summary>
/// <remarks>As for a <see cref="CaretView"/>, the last time the binder comes by counts, but for one that knows less than a time before.</remarks>
/// <param name="position">Where the word starts, in UTF-8 bytes from the start of the text.</param>
public sealed class NameView(int position)
{
	readonly Dictionary<VariableSymbol, TextSpan> definitions = [];

	/// <summary>
	/// What the word means, or null: a <see cref="VariableSymbol"/>, a <see cref="ConstantSymbol"/>, a <see cref="ProcedureSymbol"/>, a
	/// <see cref="TypeSymbol"/>, the <see cref="Type"/> a generic type is made of, a <see cref="MemberInfo"/>, a <see cref="NamedValue"/>, or a
	/// string, the full name of a namespace.
	/// </summary>
	public object? Meaning { get; private set; }

	/// <summary>The type of a field, a property or an event as the script sees it, with the names of a tuple's elements; null for anything else.</summary>
	public TypeSymbol? Type { get; private set; }

	/// <summary>How many more methods of its name a call could choose, for a method.</summary>
	public int Others { get; private set; }

	/// <summary>Whether a method is an extension method, called on the value it takes.</summary>
	public bool IsExtension { get; private set; }

	/// <summary>The name in the text that gave <paramref name="variable"/> its type, the first time the binder came to one; null when none did.</summary>
	public TextSpan? DefinitionOf(VariableSymbol variable) => definitions.TryGetValue(variable, out var span) ? span : null;

	internal bool IsAt(SyntaxNode node) => !node.IsMissing && node.Tree[node.Index].OwnsToken && node.Token.Start == position;

	/// <param name="meaning">As <see cref="Meaning"/>.</param>
	/// <param name="type">As <see cref="Type"/>.</param>
	/// <param name="others">As <see cref="Others"/>, or null to leave it, for the method chosen of those counted before.</param>
	/// <param name="isExtension">As <see cref="IsExtension"/>.</param>
	internal void Means(object meaning, TypeSymbol? type, int? others, bool isExtension)
	{
		// A lambda's parameter at a try that gives it no type.
		if (meaning is VariableSymbol { Type: null or { Kind: TypeKind.Error } } && Meaning is VariableSymbol { Type.Kind: not TypeKind.Error })
			return;
		(Meaning, Type, Others, IsExtension) = (meaning, type, others ?? Others, isExtension);
	}

	internal void Defines(VariableSymbol variable, SyntaxNode at) => definitions.TryAdd(variable, at.Token.Span);
}

/// <summary>A value with a name that is no variable of the script and no member of a type: what the host exposes, <c>args</c>, a tuple's element.</summary>
/// <param name="Type">Its type.</param>
/// <param name="About">What it is, in a few words: <c>exposed by the host</c>.</param>
public sealed record NamedValue(TypeSymbol Type, string About);
