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

		if (name.Kind == NodeKind.Name && !name.IsMissing)
		{
			BindUsedName(name, arity);
			return;
		}

		// Anything else is not a qualified name, which the parser has reported.
		if (name.Kind != NodeKind.MemberAccess || QualifiedName(name) is not { } qualified)
			return;

		// Both messages name the type as the script wrote it: dots for a nested type, 'of (K, V)' for a generic one.
		var type = FindNamed(program.Types, qualified, arity);
		NotePath(name, type);
		if (type is null)
		{
			if (arity == 0 && UseLibraryNamespace(qualified))
				return;
			// Not a type: a namespace, met only by a grant of the namespace, not by grants of its types one by one.
			if (arity == 0 && program.Types.IsNamespaceGranted(qualified))
				return;
			// The answers from here on would else depend on what the process has loaded. The second time there is nothing left to load.
			if (program.Types.LoadNeeded())
			{
				BindUsedType(node);
				return;
			}
			if (arity == 0 && program.Types.AllowsNamespace(qualified))
			{
				program.Types = program.Types.WithNamespace(qualified);
				return;
			}

			// Of a library the script did not ask for: no grant would do, and one of the namespace would not last, as the library may not be loaded the next time.
			if (arity == 0 && program.Types.NeededLibraryWith(qualified) is { } library)
			{
				if (program.RequestedNamespaces.Add(qualified))
					Report(DiagnosticCode.LibraryNotRequired, node, qualified, program.Types.NeededName(library));
				return;
			}
			// Then what nothing has loaded yet, a type or a namespace: last, as looking there is slow the first time.
			if ((arity != 0 || !TypeScope.IsLoadedNamespace(qualified)) && FindNamed(program.Types, qualified, arity, unloaded: true) is { } found)
				NotePath(name, type = found);
			else if (arity == 0 && (TypeScope.IsLoadedNamespace(qualified) || LoadableTypes.LoadNamespace(qualified)))
			{
				if (program.GrantsUses && LoadableTypes.LoadNamespace(qualified))
				{
					program.Types = program.Types.WithNamespace(qualified);
					return;
				}

				if (program.RequestedNamespaces.Add(qualified))
					Report(DiagnosticCode.UseNotGranted, node, qualified);
				program.NeedNamespace(qualified, node.Span.Start);
				return;
			}

			else
			{
				Report(DiagnosticCode.UnknownType, node, Text(node));
				return;
			}
		}

		if (IsInTwoLibraries(node, type))
		{
			program.Requested.Add(type);
			return;
		}

		if (program.Types.IsGranted(type))
		{
			// Where everything is allowed, a 'use' does what the grant it asks for would: the name is this type's, not another
			// of the same name, and a static class's extension methods are in scope.
			if (program.Types.AllowsEverything && !type.IsNested)
				program.Types = program.Types.With([type]);
			return;
		}

		// A library's own type needs no grant beyond the library's. What a check takes for a grant does not reach a collectible
		// assembly, as for a namespace: that is a plug-in's, or a library of another script.
		if (program.Types.MissingGrant(type) is { } asked && (program.GrantsUses && !program.Types.IsNeededByLibrary(asked) && !asked.Assembly.IsCollectible || program.Types.IsFromLibrary(asked)))
		{
			program.Types = program.Types.With([asked]);
			return;
		}

		if (program.Types.IsNeededByLibrary(type))
		{
			Report(DiagnosticCode.LibraryNotRequired, node, Text(node), program.Types.NeededName(type.Assembly));
			program.Requested.Add(type);
			return;
		}

		if (!program.Requested.Contains(type))
		{
			Report(DiagnosticCode.UseNotGranted, node, Text(node));
			program.Requested.Add(type);
		}

		// Nothing to grant for a type the host denied: it knows.
		if (program.Types.MissingGrant(type) is { } lacking)
			program.NeedGrant(lacking, node.Span.Start);
	}

	/// <summary>
	/// A <c>use</c> of a lone name: the namespace of a library, <c>use Dapper</c>, and nothing else. A type's simple name would say nothing
	/// to a host that has not granted it, as <c>File</c> could be any File, and .NET's own <c>System</c> would ask for far more than it seems to.
	/// </summary>
	void BindUsedName(SyntaxNode name, int arity)
	{
		var ns = Text(name);
		if (arity == 0)
		{
			NotePath(name, null);
			if (UseLibraryNamespace(ns))
				return;
			program.Types.LoadNeeded();
			if (program.Types.NeededLibraryWith(ns) is { } library)
			{
				if (program.RequestedNamespaces.Add(ns))
					Report(DiagnosticCode.LibraryNotRequired, name, ns, program.Types.NeededName(library));
				return;
			}
		}

		Report(DiagnosticCode.Expected, name, Parser.UseNeeds);
	}

	/// <summary>Notes what the parts of the dotted <paramref name="name"/> are: <paramref name="type"/>, the types it is nested in, and namespaces.</summary>
	void NotePath(SyntaxNode name, Type? type)
	{
		if (program.Names is null && program.Word is null)
			return;
		for (; ; name = name.Children[0], type = type?.DeclaringType)
		{
			var isLast = name.Kind != NodeKind.MemberAccess;
			Note(isLast ? name : name.Children[^1], type is null ? TextKind.Namespace : TextKind.Type);
			Mean(isLast ? name : name.Children[^1], type is null ? Text(name) : type);
			if (isLast)
				return;
		}
	}

	/// <summary>
	/// A public type called <paramref name="name"/> that is not granted, for a diagnostic that says so: one in a
	/// namespace a <c>use</c> asked for first, as that is the one the script means, then the binder's guess among .NET's
	/// own (<see cref="LoadableTypes.FindNotGranted"/>), but for one of a library the script requires, which comes first. Only for errors: it searches the loaded assemblies, then the names in the others.
	/// </summary>
	Type? NotGranted(string name, int arity) => InRequestedNamespace(name, arity)
		?? program.Types.FindInLibraries(name, arity) ?? LoadableTypes.FindNotGranted(name, arity);

	/// <summary>The type <paramref name="name"/> in a namespace a <c>use</c> asked for and the host did not grant.</summary>
	Type? InRequestedNamespace(string name, int arity)
	{
		foreach (var ns in program.RequestedNamespaces)
			if (LoadableTypes.Find(ns, arity == 0 ? name : $"{name}`{arity}", program.Types) is { } type)
				return type;
		return null;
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
	/// loaded one, with <paramref name="unloaded"/> any other that .NET can load too (<see cref="LoadableTypes"/>); or a type nested in one, <c>System.Environment.SpecialFolder</c>, whose outer type
	/// may be generic, <c>System.Collections.Generic.List.Enumerator</c>. The longest namespace is
	/// tried first, as C# reads <c>A.B.C</c> as type <c>C</c> in <c>A.B</c> before a type nested in
	/// <c>A.B</c>.
	/// </summary>
	static Type? FindNamed(TypeScope types, string name, int arity, bool unloaded = false)
	{
		var parts = name.Split('.');
		for (var i = parts.Length - 1; i >= 1; i--)
		{
			var ns = string.Join('.', parts, 0, i);
			var isLast = i == parts.Length - 1;

			// The type the 'of' is on has the arity written; an outer one, any (List.Enumerator is nested in List`1).
			for (var outer = isLast ? arity : 0; outer <= (isLast ? arity : MaxTypeParameters); outer++)
			{
				var type = types.FindQualified(ns, parts[i], outer) ?? types.FindQualifiedInLibraries($"{ns}.{parts[i]}", outer) ?? (unloaded ? LoadableTypes.Find(ns, outer == 0 ? parts[i] : $"{parts[i]}`{outer}", types) : TypeScope.FindLoaded($"{ns}.{parts[i]}", outer, types));
				for (var j = i + 1; type is not null && j < parts.Length; j++)
				{
					if (j < parts.Length - 1)
					{
						type = NestedNamed(type, parts[j], -1);
						continue;
					}

					// 'Dictionary.KeyCollection', or as code writes it, with the outer type's parameters too: 'of (K, V)'.
					var before = type.GetGenericArguments().Length;
					type = NestedNamed(type, parts[j], arity) ?? (before > 0 && arity >= before ? NestedNamed(type, parts[j], arity - before) : null);
				}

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
		if (needed is not null && (Requested(needed) || needed.Namespace is { } ns && program.RequestedNamespaces.Contains(ns)))
			return;
		// The part that lacks a grant: of a 'List of Item' the Item, as the list is in the safe core. Of a generic type, its
		// definition: the full name of one with arguments holds their assemblies' names and versions.
		var lacking = needed ?? type;
		// Not the host's to grant: the script has the library, or can require it.
		if (needed is not null && (program.Types.IsFromLibrary(needed) || program.Types.IsNeededByLibrary(needed)))
		{
			var own = program.Types.IsFromLibrary(needed);
			Report(own ? DiagnosticCode.LibraryTypeNotUsed : DiagnosticCode.LibraryNotRequired,
				at, needed.FullName!.Replace('+', '.'), own ? needed.Assembly.GetName().Name : program.Types.NeededName(needed.Assembly));
			return;
		}

		// With dots for a nested type, as the script writes it, where .NET has a '+'. The last argument is for an editor's fix: a 'use' doesn't help where there is nothing to grant
		// (""), and may be a guess where the script's name has no namespace, which the fix finds out (Binder.IsNameOfSeveral), as that takes a while.
		Report(DiagnosticCode.TypeNotGranted, at, (lacking.IsConstructedGenericType ? lacking.GetGenericTypeDefinition() : lacking).FullName?.Replace('+', '.') ?? name ?? lacking.Name, needed is null ? "" : FoundByName(needed));
		if (needed is not null)
			program.NeedGrant(needed, at.Span.Start);

		// The full name of a type written without its namespace, 'Timer' or 'Timer.Nested': the outer one's. Else null.
		string? FoundByName(Type type)
		{
			while (type.DeclaringType is { } outer)
				type = outer;
			return Text(at).Split('.', ' ', '(')[0] == type.Name.Split('`')[0] ? $"{type.Namespace}.{type.Name}" : null;
		}
		// A grant of a type would bring the types nested in it.
		bool Requested(Type type)
		{
			for (var t = type; t is not null; t = t.DeclaringType)
				if (program.Requested.Contains(t))
					return true;
			return false;
		}
	}

	/// <summary>
	/// Whether a simple name with no granted type means a type a <c>use</c> asked for, which the host
	/// did not grant and RQ0177 has reported: one called <paramref name="name"/> (with
	/// <paramref name="arity"/> type parameters), unless the binder's guess at an ungranted type of
	/// the name finds another one, in another namespace, which is then reported as without the
	/// <c>use</c>. <c>use Foo.Bar.Path</c> does not silence a use of <c>System.IO.Path</c>. Only a type of the core library is such a
	/// guess: it is always there, where one in another library would count or not by what the process had loaded.
	/// </summary>
	bool RequestedByName(string name, int arity)
	{
		if (InRequestedNamespace(name, arity) is { } requested)
		{
			// A grant of a namespace that is in the core library covers its types there only, so one of another library
			// ('ObservableCollection', in System.ObjectModel) is a grant of its own.
			var core = typeof(object).Assembly;
			if (requested.Assembly != core && program.Types.MissingGrant(requested) is { } needed && core.GetExportedTypes().Any(t => t.Namespace == requested.Namespace))
				program.NeedGrant(needed, int.MaxValue);
			return true;
		}
		var metadataName = arity == 0 ? name : $"{name}`{arity}";
		foreach (var type in program.Requested)
			if (type.Name == metadataName)
				return LoadableTypes.FindInCore(metadataName) is not { } guess || program.Requested.Contains(guess);
		return false;
	}
}
