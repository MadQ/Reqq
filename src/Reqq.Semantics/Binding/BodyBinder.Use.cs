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

		// Both messages name the type as the script wrote it: dots for a nested type, 'of (K, V)' for a generic one.
		if (FindNamed(program.Types, qualified, arity) is not { } type)
		{
			Report(DiagnosticCode.UnknownType, node, Text(node));
			return;
		}

		if (program.Types.IsGranted(type))
			return;
		if (!program.Requested.Contains(type))
		{
			Report(DiagnosticCode.UseNotGranted, node, Text(node));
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
	/// loaded one; or a type nested in one, <c>System.Environment.SpecialFolder</c>, whose outer type
	/// may be generic, <c>System.Collections.Generic.List.Enumerator</c>. The longest namespace is
	/// tried first, as C# reads <c>A.B.C</c> as type <c>C</c> in <c>A.B</c> before a type nested in
	/// <c>A.B</c>.
	/// </summary>
	static Type? FindNamed(TypeScope types, string name, int arity)
	{
		var parts = name.Split('.');
		for (var i = parts.Length - 1; i >= 1; i--)
		{
			var ns = string.Join('.', parts, 0, i);
			var isLast = i == parts.Length - 1;

			// The type the 'of' is on has the arity written; an outer one, any (List.Enumerator is nested in List`1).
			for (var outer = isLast ? arity : 0; outer <= (isLast ? arity : 8); outer++)
			{
				var type = types.FindQualified(ns, parts[i], outer) ?? TypeScope.FindLoaded($"{ns}.{parts[i]}", outer);
				for (var j = i + 1; type is not null && j < parts.Length; j++)
					type = NestedNamed(type, parts[j], j == parts.Length - 1 ? arity : -1);
				if (type is not null)
					return type;
			}
		}

		return null;
	}

	/// <summary>The public type <paramref name="name"/> nested in <paramref name="outer"/>, with <paramref name="arity"/> type parameters of its own, or any number for -1.</summary>
	static Type? NestedNamed(Type outer, string name, int arity)
	{
		if (arity >= 0)
			return outer.GetNestedType(arity == 0 ? name : $"{name}`{arity}", BindingFlags.Public);
		foreach (var nested in outer.GetNestedTypes(BindingFlags.Public))
			if (nested.Name == name || nested.Name.StartsWith($"{name}`", StringComparison.Ordinal))
				return nested;
		return null;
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
	/// Whether a simple name with no granted type means a type a <c>use</c> asked for, which the host
	/// did not grant and RQ0177 has reported: one called <paramref name="name"/> (with
	/// <paramref name="arity"/> type parameters), unless the binder's guess at an ungranted type of
	/// the name finds another one, in another namespace, which is then reported as without the
	/// <c>use</c>. <c>use Foo.Bar.Path</c> does not silence a use of <c>System.IO.Path</c>.
	/// </summary>
	bool RequestedByName(string name, int arity)
	{
		var metadataName = arity == 0 ? name : $"{name}`{arity}";
		foreach (var type in program.Requested)
			if (type.Name == metadataName)
				return TypeScope.FindNotGranted(name, arity) is not { } guess || program.Requested.Contains(guess);
		return false;
	}
}
