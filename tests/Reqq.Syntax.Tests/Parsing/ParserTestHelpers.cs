using System.Text;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Tests.Parsing;

/// <summary>
/// Turns parser output into short strings, so a test states a whole tree in one readable line.
/// </summary>
/// <remarks>
/// <para>
/// The format is an S-expression per clause, clauses separated by <c> | </c>. A leaf is
/// <c>Kind:text</c> (<c>Name:x</c>, <c>Literal:42</c>). A node with children is
/// <c>(Kind child child …)</c>; operators, assignments, parameters, declarations and named
/// arguments add their token, <c>(Binary:+ …)</c>, <c>(Declaration:x …)</c>, because the kind alone would not say
/// which. A missing node is <c>Kind!</c>.
/// </para>
/// <para>
/// <see cref="Tree"/> leaves out <see cref="NodeKind.Token"/> leaves (brackets, commas, keywords
/// such as <c>then</c>), which are only places, so a test shows the structure; <see cref="FullTree"/>
/// keeps them, for the tests about the tokens themselves.
/// </para>
/// </remarks>
static class ParserTestHelpers
{
	public static ParseResult Parse(string source) => Parser.Parse(SourceText.From(source));

	/// <summary>The tree of <paramref name="source"/> without place-marking tokens, as described on the class.</summary>
	public static string Tree(string source) => Describe(Parse(source), withTokens: false);

	/// <summary>The tree of <paramref name="source"/> with every token leaf.</summary>
	public static string FullTree(string source) => Describe(Parse(source), withTokens: true);

	/// <summary>The IDs of the diagnostics for <paramref name="source"/>, in order, separated by blanks; empty when there are none.</summary>
	public static string DiagnosticIds(string source) => string.Join(" ", Parse(source).Diagnostics.Select(d => d.Id));

	public static string Describe(ParseResult result, bool withTokens)
	{
		var clauses = result.GetChildren(result.Root).Select(c => Describe(result, c, withTokens)).Where(s => s.Length > 0);
		return string.Join(" | ", clauses);
	}

	static string Describe(ParseResult result, int index, bool withTokens)
	{
		var node = result[index];
		if (node.IsMissing)
			return $"{node.Kind}!";
		if (node.Kind == NodeKind.Token && !withTokens)
			return "";
		if (node.SubtreeSize == 1 && node.OwnsToken)
			return $"{node.Kind}:{result.GetText(index)}";

		var text = new StringBuilder("(").Append(node.Kind);
		if (node.Kind is NodeKind.Binary or NodeKind.Unary or NodeKind.Assignment or NodeKind.Parameter or NodeKind.Declaration or NodeKind.NamedArgument)
			text.Append(':').Append(result.GetText(index));
		foreach (var child in result.GetChildren(index))
		{
			var described = Describe(result, child, withTokens);
			if (described.Length > 0)
				text.Append(' ').Append(described);
		}

		return text.Append(')').ToString();
	}

	/// <summary>
	/// Checks the properties every tree must have, whatever the input: the root is last and spans
	/// every node; each node's children tile its subtree exactly; and every token except clause ends
	/// is owned by exactly one node. Returns the first violation, or an empty string.
	/// </summary>
	public static string CheckInvariants(ParseResult result)
	{
		var nodes = result.Nodes;
		if (nodes.Length == 0 || nodes[^1].Kind != NodeKind.CompilationUnit || nodes[^1].SubtreeSize != nodes.Length)
			return "the root is not a CompilationUnit spanning every node";

		for (var i = 0; i < nodes.Length; i++)
		{
			var size = nodes[i].SubtreeSize;
			if (size < 1 || i - size + 1 < 0)
				return $"node {i} has subtree size {size}";

			var covered = 1;
			foreach (var child in result.ChildrenReversed(i))
			{
				if (child - nodes[child].SubtreeSize + 1 < i - size + 1)
					return $"child {child} of node {i} reaches outside its parent";
				covered += nodes[child].SubtreeSize;
			}

			if (covered != size)
				return $"the children of node {i} cover {covered} nodes, not {size}";
		}

		var owners = new int[result.Lex.Count];
		foreach (var node in nodes)
			if (node.OwnsToken)
				owners[node.Token]++;
		for (var t = 0; t < owners.Length; t++)
		{
			var expected = result.Lex[t].Kind == TokenKind.EndOfClause ? 0 : 1;
			if (owners[t] != expected)
				return $"token {t} ({result.Lex[t].Kind} '{result.Lex.GetString(result.Lex[t])}') is owned {owners[t]} times";
		}

		return "";
	}
}
