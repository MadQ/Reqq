using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// The types nested in a generic type (.NET interop §1, <i>Types nested in a generic type</i>, #37):
/// <c>Dictionary.KeyCollection of (string, int)</c>. The type arguments of the whole path come last, those of the outer type
/// first, so the name before the <c>of</c> says nothing of how many parameters each part has, and is looked up by their sum.
/// </summary>
sealed partial class BodyBinder
{
	const int MaxTypeParameters = 8; // of an outer type, as far as a name without its count is looked up

	/// <summary>What the name of a type nested in a generic one was found to be: that <see cref="Type"/>'s definition, or an error, which was reported.</summary>
	readonly record struct NestedInGeneric(Type? Type);

	/// <summary>
	/// The type nested in a generic type that <paramref name="node"/>, a dotted name, is with <paramref name="count"/> type
	/// arguments; <see langword="null"/> when it is no such name, or already means something else: a variable's member, or a
	/// type that is in no generic one.
	/// </summary>
	NestedInGeneric? FindNestedInGeneric(SyntaxNode node, int count)
	{
		if (NameParts(node) is not { } parts || !IsNestedInGeneric(parts, count, out var granted))
			return null;

		var fitting = granted.FindAll(t => t.GetGenericArguments().Length == count);
		if (fitting.Count == 1)
			return Found(fitting[0], fitting[0]);
		if (fitting.Count > 1)
		{
			ReportAmbiguousType(node, string.Join('.', parts), fitting.ToArray());
			return Found(null, fitting[0]);
		}

		if (granted.Count == 0)
		{
			var ungranted = UngrantedInGeneric(parts);
			if (ungranted.Count == 0)
				return null;
			var meant = ungranted.Find(t => t.GetGenericArguments().Length == count) ?? ungranted[0];
			ReportNotGranted(node, meant);
			return Found(null, meant);
		}

		Report(DiagnosticCode.TypeArgumentCount, node, Text(node), TypeArgumentsOf(Text(node), granted[0].GetGenericArguments().Length));
		return Found(null, granted[0]);

		// Nobody binds the parts of the name one by one, so what they are is noted here, whether the name can be used or not.
		NestedInGeneric Found(Type? type, Type named)
		{
			NotePath(node, named);
			return new(type);
		}
	}

	/// <summary>
	/// Whether <paramref name="node"/>, a dotted name where a value may stand, names a type nested in a generic one with
	/// <paramref name="count"/> type arguments rather than a member: <c>Dictionary.KeyCollection of (string, int)(d)</c>. A
	/// member of a type that is not generic comes first: <c>ImmutableArray.CreateBuilder of int()</c>.
	/// </summary>
	bool IsNestedInGenericValue(SyntaxNode node, int count)
	{
		// .NET's types start with a capital, and most values do not: 's.Length' is cheap to pass over. A type of a host's that does
		// not only gets another error for its missing type arguments.
		if (count == 0 && node.Children[0] is { Kind: NodeKind.Name, IsMissing: false } first && !char.IsUpper(first.Text[0]))
			return false;
		if (NameParts(node) is not { } parts)
			return false;
		// Without an 'of' only a name that starts with nothing known can be one, with its type arguments left out.
		if (count == 0 && (parts.Length != 2 || program.Types.Find(parts[0], 0).Length > 0 || program.Types.IsNamespace(parts[0])))
			return false;
		if (!IsNestedInGeneric(parts, count, out var granted))
			return false;
		if (count > 0 && FindTypeQuietly(string.Join('.', parts, 0, parts.Length - 1)) is { } outer && outer.GetMember(parts[^1]).Length > 0)
			return false;
		return granted.Count > 0 || count > 0 && UngrantedInGeneric(parts).Count > 0;
	}

	/// <summary>Whether a list of <paramref name="count"/> type arguments after <paramref name="node"/> is one tuple type: as after a simple name, <c>List.Enumerator of (int, string)</c>.</summary>
	bool IsOneTupleNested(SyntaxNode node, int count) =>
		NameParts(node) is { } parts && IsNestedInGeneric(parts, count, out var granted)
		// By its simple name only: a full one says '((int, string))', as anyone may.
		&& granted.Exists(t => t.GetGenericArguments().Length == 1 && Outermost(t).Name == $"{parts[0]}`1")
		&& !granted.Exists(t => t.GetGenericArguments().Length == count);

	/// <summary>
	/// Reports <c>(Dictionary of (string, int)).KeyCollection</c>, and the same without the outer parentheses, with the name
	/// <paramref name="nested"/> has: one way to write it is enough, and these would not do after an <c>as</c>. A type nested in
	/// one that is not generic is no such case. One with type parameters of its own comes as its definition, which names them all.
	/// </summary>
	bool RefuseNestedAfterArguments(SyntaxNode node, Type nested)
	{
		if (node.Children[0].Kind is not (NodeKind.Parenthesized or NodeKind.Generic) || nested.DeclaringType is not { IsGenericType: true })
			return false;
		Report(DiagnosticCode.UnknownType, node, Text(node), $"The type arguments come last: '{(nested.IsGenericTypeDefinition ? NameWithParameters(nested) : TypeSymbol.From(nested).Name)}'.");
		return true;
	}

	/// <summary>How a nested type that takes several type arguments is written, with its parameters: <c>Dictionary.AlternateLookup of (TKey, TValue, TAlternateKey)</c>.</summary>
	static string NameWithParameters(Type definition)
	{
		var name = WithoutArity(definition.Name).ToString();
		for (var outer = definition.DeclaringType; outer is not null; outer = outer.DeclaringType)
			name = $"{WithoutArity(outer.Name)}.{name}";
		return $"{name} of ({string.Join(", ", definition.GetGenericArguments().Select(p => p.Name))})";
	}

	/// <summary>
	/// What <c>Comparer of int.Default</c> means, where <c>int.Default</c> is no type but <c>Comparer</c> has a static member
	/// <c>Default</c>: the type and that member, for the error to say how it is written. Null when the argument is a type, or
	/// nothing is found, for the usual errors.
	/// </summary>
	(string Type, string Member)? MeantStaticMember(SyntaxNode name, SyntaxNode argument)
	{
		if (argument.Kind != NodeKind.MemberAccess || QualifiedName(name) is not { } generic
			|| QualifiedName(argument) is not { } written || FindTypeQuietly(written) is not null)
			return null;
		// 'int.Default.Comparer' too: the longest part that is a type, and what comes right after it.
		for (var dot = written.LastIndexOf('.'); dot > 0; dot = written.LastIndexOf('.', dot - 1))
		{
			var type = written[..dot];
			if (TypeSymbol.FromKeyword(type) is null && FindTypeQuietly(type) is null)
				continue;
			var rest = written[(dot + 1)..];
			var member = rest.IndexOf('.') is >= 0 and var next ? rest[..next] : rest;
			var definition = name.Kind == NodeKind.MemberAccess ? FindNamed(program.Types, generic, 1)
				: program.Types.Find(generic, 1) is [var one] ? one : null;
			return definition?.GetMember(member, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy) is { Length: > 0 }
				? ($"{generic} of {type}", member) : null;
		}

		return null;
	}

	/// <summary>Whether <paramref name="node"/> is a simple name that only generic types have, and nothing of the script's.</summary>
	bool IsOnlyGeneric(SyntaxNode node)
	{
		if (node.Kind != NodeKind.Name || node.IsMissing || FindConstant(node.Text) is not null || FindExposed(node.Text) is not null || Peek(node.Text) is { Type: not null }
			|| program.Types.Find(node.Text, 0).Length > 0 || program.Types.FindOuter(node.Text).Length > 0 || program.Types.IsNamespace(node.Text))
			return false;
		for (var arity = 1; arity <= MaxTypeParameters; arity++)
			if (program.Types.Find(node.Text, arity).Length > 0)
				return true;
		return false;
	}

	static Type Outermost(Type type)
	{
		while (type.DeclaringType is { } outer)
			type = outer;
		return type;
	}

	/// <summary>
	/// The granted types nested in generic ones that <paramref name="parts"/> may name, whatever their number of type
	/// parameters; <see langword="false"/> when the name with <paramref name="count"/> of them is another type already.
	/// </summary>
	bool IsNestedInGeneric(string[] parts, int count, out List<Type> granted)
	{
		granted = [];
		// The common case first, a type in a namespace: System.Collections.Generic.List of int.
		if (program.Types.FindQualified(string.Join('.', parts, 0, parts.Length - 1), parts[^1], count) is not null)
			return false;
		granted = NestedTypes(parts, granted: true);
		var others = granted.RemoveAll(t => !t.DeclaringType!.IsGenericType && t.GetGenericArguments().Length == count);
		granted.RemoveAll(t => !t.DeclaringType!.IsGenericType);
		return others == 0;
	}

	/// <summary>The types nested in generic ones that <paramref name="parts"/> may name and the script may not use. Only for errors: it searches the loaded assemblies.</summary>
	List<Type> UngrantedInGeneric(string[] parts)
	{
		var found = NestedTypes(parts, granted: false);
		found.RemoveAll(t => !t.DeclaringType!.IsGenericType);
		return found;
	}

	/// <summary>The parts of a dotted name that may be a type's; <see langword="null"/> when it is something else, or starts with a value of the script's.</summary>
	string[]? NameParts(SyntaxNode node)
	{
		if (node.Kind != NodeKind.MemberAccess)
			return null;
		var first = node;
		while (first.Kind == NodeKind.MemberAccess)
			first = first.Children[0];
		if (first.Kind != NodeKind.Name || first.IsMissing)
			return null;
		var name = first.Text;
		if (FindConstant(name) is not null || FindExposed(name) is not null || Peek(name) is { Type: not null })
			return null;
		return QualifiedName(node)?.Split('.');
	}

	/// <summary>
	/// The nested types <paramref name="parts"/> name, with any number of type parameters, the outermost by its simple name or
	/// its full one: the granted ones, or with <paramref name="granted"/> false those that are not, for an error.
	/// </summary>
	List<Type> NestedTypes(string[] parts, bool granted)
	{
		var found = new List<Type>();
		for (var arity = 0; arity <= MaxTypeParameters; arity++)
		{
			var suffix = arity == 0 ? "" : $"`{arity}";
			// One that is not granted may be in a type that is: the host denied it.
			foreach (var type in program.Types.Find(parts[0], arity))
				Walk(type, 1);
			foreach (var type in program.Types.FindOuter(parts[0] + suffix))
				Walk(type, 1);
			if (!granted && NotGranted(parts[0], arity) is { } guess)
				Walk(guess, 1);

			for (var i = 1; i < parts.Length - 1; i++)
			{
				var ns = string.Join('.', parts, 0, i);
				var name = parts[i] + suffix;
				if ((program.Types.FindQualified(ns, parts[i], arity) ?? program.Types.FindOuter(ns, name) ?? (granted ? null : LoadableTypes.Find(ns, name, program.Types))) is not { } type)
					continue;
				// Those of two libraries, if there are, so that the name is ambiguous.
				foreach (var each in program.Types.Namesakes(type) is { Length: > 0 } same ? same : [type])
					Walk(each, i + 1);
			}
		}

		return found;

		void Walk(Type type, int next)
		{
			if (next == parts.Length)
			{
				if (program.Types.IsGranted(type) == granted && !found.Contains(type))
					found.Add(type);
				return;
			}

			foreach (var nested in type.GetNestedTypes(BindingFlags.Public))
				if (WithoutArity(nested.Name).SequenceEqual(parts[next]))
					Walk(nested, next + 1);
		}
	}

	static ReadOnlySpan<char> WithoutArity(string name) => name.IndexOf('`') is >= 0 and var tick ? name.AsSpan(0, tick) : name;

	/// <summary>What RQ0141 says a type takes: <c>1 type argument: 'List of T'</c>.</summary>
	static string TypeArgumentsOf(string name, int count) => count switch
	{
		0 => "no type arguments",
		1 => $"1 type argument: '{name} of T'",
		_ => $"{count} type arguments: '{name} of ({string.Join(", ", Enumerable.Range(1, count).Select(i => $"T{i}"))})'",
	};
}
