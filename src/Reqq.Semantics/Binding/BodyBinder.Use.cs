using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// <c>use</c> (.NET interop §1, <i>Stating what a script needs</i>): a script states the .NET types
/// it needs. A request, not an import or a grant: a granted type is in scope with or without one,
/// and one the host did not grant is RQ0177 at the <c>use</c>, after which the uses of that type
/// report nothing more. Either way the type is a missing grant (<see cref="BoundProgram.MissingGrants"/>).
/// </summary>
sealed partial class BodyBinder
{
	/// <summary>
	/// Binds the top level's <c>use</c> clauses, before anything else is bound, so that every use of a
	/// type a <c>use</c> asked for knows it was asked for, in a procedure's signature too.
	/// </summary>
	public void BindUses(SyntaxNode[] clauses)
	{
		foreach (var clause in clauses)
		{
			if (clause.Kind != NodeKind.Use)
				continue;
			foreach (var child in clause.Children)
				if (child.Kind != NodeKind.Token)
					BindUsedType(child);
		}
	}

	void BindUsedType(SyntaxNode node)
	{
		var name = node;
		var arity = 0;
		if (node.Kind == NodeKind.Generic)
		{
			// The type arguments are placeholders, 'ConcurrentDictionary of (K, V)': only their number counts.
			var arguments = node.Children[^1];
			arity = arguments.Kind == NodeKind.Tuple ? arguments.Children.Count(c => c.Kind != NodeKind.Token) : 1;
			name = node.Children[0];
		}

		if (name.Kind == NodeKind.Nullable)
		{
			Report(DiagnosticCode.Expected, name, "a type without '?': a 'use' names the type itself");
			return;
		}

		// Anything else is not a qualified name, which the parser has reported.
		if (name.Kind != NodeKind.MemberAccess || QualifiedName(name) is not { } qualified)
			return;

		if (FindNamed(program.Types, qualified, arity) is not { } type)
		{
			Report(DiagnosticCode.UnknownType, node, arity == 0 ? qualified : $"{qualified}`{arity}");
			return;
		}

		if (program.Types.IsGranted(type))
			return;
		if (!program.Requested.Contains(type))
		{
			Report(DiagnosticCode.UseNotGranted, node, type.FullName);
			program.Requested.Add(type);
		}

		program.NeedGrant(type, node.Span.Start);
	}

	/// <summary><c>System.IO.File</c> as one string; <see langword="null"/> when a part of it is missing.</summary>
	static string? QualifiedName(SyntaxNode node)
	{
		if (node.Kind == NodeKind.Name)
			return node.IsMissing ? null : node.Text;
		if (node.Kind != NodeKind.MemberAccess)
			return null;
		var children = node.Children;
		if (children[^1].IsMissing || children[^1].Kind != NodeKind.Name || QualifiedName(children[0]) is not { } left)
			return null;
		return $"{left}.{children[^1].Text}";
	}

	/// <summary>
	/// The public type <paramref name="name"/> names, granted or not: a granted one first, then any
	/// loaded one, then a type nested in one (<c>System.Environment.SpecialFolder</c>).
	/// </summary>
	static Type? FindNamed(TypeScope types, string name, int arity)
	{
		var dot = name.LastIndexOf('.');
		if (dot <= 0)
			return null;
		var last = name[(dot + 1)..];
		return types.FindQualified(name[..dot], last, arity)
			?? TypeScope.FindLoaded(name, arity)
			?? FindNamed(types, name[..dot], 0)?.GetNestedType(arity == 0 ? last : $"{last}`{arity}", BindingFlags.Public);
	}

	/// <summary>
	/// RQ0133 for a use of <paramref name="type"/>, which the host did not grant, and a missing grant;
	/// nothing more when a <c>use</c> asked for the type, as RQ0177 has said it there.
	/// </summary>
	void ReportNotGranted(SyntaxNode at, Type type, string? name = null)
	{
		// Null for a type no host grants (a generic parameter): reported, but nothing to tell a host to grant.
		var needed = program.Types.MissingGrant(type);
		if (needed is not null && program.Requested.Contains(needed))
			return;
		Report(DiagnosticCode.TypeNotGranted, at, type.FullName ?? name ?? type.Name);
		if (needed is not null)
			program.NeedGrant(needed, at.Span.Start);
	}

	/// <summary>
	/// Whether a <c>use</c> asked for a type called <paramref name="name"/> (with <paramref name="arity"/>
	/// type parameters) that the host did not grant: a simple name that finds no granted type is that
	/// one, which RQ0177 has reported, rather than a guess at another type of the name.
	/// </summary>
	bool RequestedByName(string name, int arity)
	{
		var metadataName = arity == 0 ? name : $"{name}`{arity}";
		foreach (var type in program.Requested)
			if (type.Name == metadataName)
				return true;
		return false;
	}
}
