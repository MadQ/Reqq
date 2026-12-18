using Reqq.Syntax.Lexing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Parsing;

/// <summary>
/// A node of a <see cref="ParseResult"/> together with its tree: a handle to read the node and
/// walk to its children without passing the tree around. 16 bytes, no allocation.
/// </summary>
/// <remarks>
/// The children of a clause are its parts in source order, keywords and punctuation included as
/// <see cref="NodeKind.Token"/> leaves. That makes the parts findable by the word in front of
/// them (<see cref="After(Keyword)"/>: the type after <c>as</c>, the limit after <c>to</c>), which
/// is what a reader of most clauses needs, so there is one handle rather than a view type per kind.
/// </remarks>
public readonly struct SyntaxNode(ParseResult tree, int index) : IEquatable<SyntaxNode>
{
	/// <summary>The tree.</summary>
	public ParseResult Tree { get; } = tree;

	/// <summary>The node's index in <see cref="ParseResult.Nodes"/>.</summary>
	public int Index { get; } = index;

	/// <summary>What the node is.</summary>
	public NodeKind Kind => Tree[Index].Kind;

	/// <summary>Whether the parser made the node up; a diagnostic says what is missing.</summary>
	public bool IsMissing => Tree[Index].IsMissing;

	/// <summary>The token the node stands for (see <see cref="Node.Token"/>).</summary>
	public Token Token => Tree.GetToken(Index);

	/// <summary>The kind of <see cref="Token"/>.</summary>
	public TokenKind TokenKind => Token.Kind;

	/// <summary>The keyword the node's own token is, or <see cref="Keyword.None"/>.</summary>
	public Keyword Keyword => Tree[Index].OwnsToken ? Token.Keyword : Keyword.None;

	/// <summary>The text of the node's own token: a name, an operator, a keyword. <c>""</c> for an implicit or missing node.</summary>
	public string Text => Tree.GetText(Index);

	/// <summary>The source the whole subtree covers.</summary>
	public TextSpan Span => Tree.GetSpan(Index);

	/// <summary>The children, in source order. Allocates the array.</summary>
	public SyntaxNode[] Children
	{
		get
		{
			var indexes = Tree.GetChildren(Index);
			var children = new SyntaxNode[indexes.Length];
			for (var i = 0; i < indexes.Length; i++)
				children[i] = new(Tree, indexes[i]);
			return children;
		}
	}

	/// <summary>Whether this is a <see cref="NodeKind.Token"/> leaf for <paramref name="keyword"/>.</summary>
	public bool Is(Keyword keyword) => Kind == NodeKind.Token && !IsMissing && Token.Keyword == keyword;

	/// <summary>Whether this is a <see cref="NodeKind.Token"/> leaf for a token of <paramref name="kind"/>.</summary>
	public bool Is(TokenKind kind) => Kind == NodeKind.Token && !IsMissing && Token.Kind == kind;

	/// <summary>
	/// Whether one of the node's children is a <see cref="NodeKind.Token"/> leaf for <paramref name="keyword"/>: an
	/// <c>async</c> procedure or lambda has one (<see cref="NodeKind.Procedure"/>, <see cref="NodeKind.Lambda"/>).
	/// </summary>
	public bool Has(Keyword keyword)
	{
		foreach (var child in Tree.GetChildren(Index))
			if (Tree[child].Kind == NodeKind.Token && new SyntaxNode(Tree, child).Is(keyword))
				return true;
		return false;
	}

	/// <summary>The child right after the <see cref="NodeKind.Token"/> leaf for <paramref name="keyword"/>, if there is one.</summary>
	public SyntaxNode? After(Keyword keyword)
	{
		var children = Tree.GetChildren(Index);
		for (var i = 0; i + 1 < children.Length; i++)
		{
			var child = new SyntaxNode(Tree, children[i]);
			if (child.Is(keyword))
				return new SyntaxNode(Tree, children[i + 1]);
		}

		return null;
	}

	/// <summary>The child right after the <see cref="NodeKind.Token"/> leaf for a token of <paramref name="kind"/> (such as <c>=</c>), if there is one.</summary>
	public SyntaxNode? After(TokenKind kind)
	{
		var children = Tree.GetChildren(Index);
		for (var i = 0; i + 1 < children.Length; i++)
		{
			var child = new SyntaxNode(Tree, children[i]);
			if (child.Is(kind))
				return new SyntaxNode(Tree, children[i + 1]);
		}

		return null;
	}

	/// <summary>The first child of <paramref name="kind"/>, if there is one.</summary>
	public SyntaxNode? First(NodeKind kind)
	{
		foreach (var child in Children)
			if (child.Kind == kind)
				return child;
		return null;
	}

	/// <inheritdoc/>
	public bool Equals(SyntaxNode other) => ReferenceEquals(Tree, other.Tree) && Index == other.Index;

	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is SyntaxNode other && Equals(other);

	/// <inheritdoc/>
	public override int GetHashCode() => HashCode.Combine(Tree, Index);

	/// <summary>The node's kind and text, for the debugger.</summary>
	public override string ToString() => $"{Kind} {Tree.Source.ToString(Span)}";

	/// <summary>The root of <paramref name="tree"/>.</summary>
	public static SyntaxNode RootOf(ParseResult tree) => new(tree, tree.Root);
}
