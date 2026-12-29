using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>What can stand where a word is completed.</summary>
enum CaretPlace
{
	/// <summary>Nothing to offer: a string, a comment, a number, or a name that is new there, as a procedure's or a parameter's.</summary>
	None,

	/// <summary>A clause or a value.</summary>
	Any,

	/// <summary>A type: after an <c>as</c> or an <c>of</c>.</summary>
	Type,

	/// <summary>What a <c>use</c> asks for.</summary>
	Use,

	/// <summary>A variable of the script, in an <c>expose</c>.</summary>
	Expose,

	/// <summary>The next part of a <c>select</c> or a <c>change</c>: a <c>when</c>, a <c>default</c> or the <c>end</c>.</summary>
	Case,

	/// <summary>Only a <c>default</c>: after the dictionary type of a declaration.</summary>
	Default,
}

/// <summary>
/// What a word may be completed with (language design §13, <i>Completion</i>): the part that is the same for a REPL's session
/// (<see cref="ReqqSession.Complete"/>) and for a script in an editor (<see cref="ReqqEngine.Complete"/>). They differ in what the
/// names are that the code sees, and in how the type of an expression is found.
/// </summary>
abstract class Completer
{
	/// <summary>What the script may use.</summary>
	protected abstract TypeScope Scope { get; }

	/// <summary>Whether a <c>use</c> is offered every type there is, as it grants what it names, rather than those granted already.</summary>
	protected virtual bool OffersEverythingToUse => false;

	/// <summary>Adds the variables, constants and procedures; only the variables of the script for <see cref="CaretPlace.Expose"/>.</summary>
	protected abstract void OwnNames(CaretPlace place, Completions items);

	/// <summary>
	/// The type of the value <paramref name="target"/>, whose parentheses are around <paramref name="inner"/>; <see langword="null"/>
	/// when it is not a value, or has an error: a type or a namespace, say. <paramref name="isDynamic"/> says it is the run-time type.
	/// </summary>
	protected abstract TypeSymbol? ValueType(SyntaxNode target, SyntaxNode inner, out bool isDynamic);

	/// <summary>The type <paramref name="target"/> names, a generic one with its type arguments, as the binder reads it after an <c>as</c>; <see langword="null"/> when that is an error.</summary>
	protected abstract Type? ConstructedType(SyntaxNode target);

	/// <summary>What may be offered: each name once, the first offered, among those that start with the word typed.</summary>
	public sealed class Completions(string prefix)
	{
		readonly HashSet<string> names = new(StringComparer.Ordinal);

		public List<ScriptCompletion> List { get; } = [];

		public void Add(string name, ScriptCompletionKind kind, string detail, bool endsLine = false, CallBrackets brackets = CallBrackets.None)
		{
			if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && names.Add(name))
				List.Add(new(name, kind, detail) { EndsLine = endsLine, Brackets = brackets });
		}

		/// <summary>Whether anything offered brings the brackets of a call.</summary>
		public bool HasCalls => List.Exists(item => item.Brackets != CallBrackets.None);

		/// <summary>Takes the brackets away again, where what is offered is named and not called.</summary>
		public void NameOnly()
		{
			foreach (ref var item in CollectionsMarshal.AsSpan(List))
				item = item with { Brackets = CallBrackets.None };
		}

		/// <summary>Whether <paramref name="name"/> could be offered: whether it starts with the word typed.</summary>
		public bool Wants(string name) => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
	}

	// ── Places ────────────────────────────────────────────────────────────────────

	/// <summary>
	/// What can stand at <paramref name="at"/>, in UTF-8 bytes, where <paramref name="tree"/> has a name that was put there for the
	/// word to complete: the parser says what it is. Inside a string or a comment there is no such name. <paramref name="access"/>
	/// is the member access it is the name of, or -1.
	/// </summary>
	public static CaretPlace PlaceOf(ParseResult tree, int at, out int access)
	{
		access = -1;
		var nodes = tree.Nodes;
		var tokens = tree.Lex.Tokens;
		var n = 0;
		while (n < nodes.Length && !(nodes[n].OwnsToken && tokens[nodes[n].Token].Start == at && nodes[n].Kind != NodeKind.Token))
			n++;
		if (n == nodes.Length)
		{
			// A name the parser could make nothing of, in a clause with an error.
			foreach (var token in tokens)
				if (token.Start == at)
					return token.Kind == TokenKind.Identifier ? CaretPlace.Any : CaretPlace.None;
			return CaretPlace.None;
		}

		// Another node that owns its name declares it: a parameter, a constant, 'x as int'.
		if (nodes[n].Kind != NodeKind.Name || tokens[nodes[n].Token].Kind != TokenKind.Identifier)
			return CaretPlace.None;
		// The last child, the name after the dot, is the node just before it.
		if (n + 1 < nodes.Length && nodes[n + 1].Kind == NodeKind.MemberAccess)
		{
			access = n + 1;
			n = access;
		}
		// 'constant Top' is a constant's only once its '=' is typed.
		else if (IsNew(tree, n) || nodes[n].Token > 0 && tokens[nodes[n].Token - 1].Keyword == Keyword.Constant)
			return CaretPlace.None;

		for (var parent = n + 1; parent < nodes.Length; parent++)
			if (parent - nodes[parent].SubtreeSize + 1 <= n)
			{
				if (nodes[parent].Kind == NodeKind.Use)
					return CaretPlace.Use;
				if (nodes[parent].Kind == NodeKind.Expose)
					return CaretPlace.Expose;
			}

		return IsTypePlace(tree, n) ? CaretPlace.Type : CaretPlace.Any;
	}

	/// <summary>
	/// What can stand at <paramref name="at"/>, which is <paramref name="place"/> for a name, now that <c>default</c> is tried there: <paramref name="tried"/>
	/// is the text with that word and a value in the place of the word to complete. A name can't follow a declaration's type, nor start a clause
	/// between the <c>when</c>s of a <c>select</c>, but <c>default</c> can. <paramref name="takesDefault"/> says whether it can.
	/// </summary>
	public static CaretPlace TryDefault(CaretPlace place, ParseResult tried, int at, out bool takesDefault)
	{
		takesDefault = false;
		if (place is not (CaretPlace.Any or CaretPlace.None) || tried.IsTooDeep)
			return place;
		var nodes = tried.Nodes;
		var n = 0;
		while (n < nodes.Length && !(nodes[n].OwnsToken && tried.Lex.Tokens[nodes[n].Token].Start == at))
			n++;
		if (n == nodes.Length)
			return place;
		switch (nodes[n].Kind)
		{
			// Where a name can stand, a clause is still missing: 'when n > 1 then', and the next line.
			case NodeKind.Default or NodeKind.ChangeDefault when place == CaretPlace.None:
				takesDefault = true;
				return CaretPlace.Case;
			case NodeKind.Binary:
				takesDefault = true;
				return place;
			case NodeKind.DefaultValue when new SyntaxNode(tried, n).Children[0] is { Kind: NodeKind.Generic } type && DottedName(type.Children[0]) is { } name
				&& (name == "Dictionary" || name.EndsWith(".Dictionary", StringComparison.Ordinal)):
				takesDefault = true;
				return place == CaretPlace.None ? CaretPlace.Default : place;
			default:
				return place;
		}
	}

	/// <summary>Whether the name at <paramref name="at"/>, in UTF-8 bytes, or the member access <paramref name="access"/> it ends, is what a <c>call</c> calls: its arguments need no brackets.</summary>
	public static bool IsCallee(ParseResult tree, int at, int access)
	{
		var nodes = tree.Nodes;
		var n = access >= 0 ? access : 0;
		while (n < nodes.Length && access < 0 && !(nodes[n].Kind == NodeKind.Name && nodes[n].OwnsToken && tree.Lex.Tokens[nodes[n].Token].Start == at))
			n++;
		if (n == nodes.Length)
			return false;
		var start = n - nodes[n].SubtreeSize + 1;
		for (var parent = n + 1; parent < nodes.Length; parent++)
			if (parent - nodes[parent].SubtreeSize + 1 <= start)
				return nodes[parent].Kind == NodeKind.CallInstruction && parent - nodes[parent].SubtreeSize + 1 == start;
		return false;
	}

	/// <summary>Whether the name <paramref name="at"/> is not one the script has: a procedure's, a label's, a caught error's, or the label of a <c>leave</c>.</summary>
	static bool IsNew(ParseResult tree, int at)
	{
		var nodes = tree.Nodes;
		for (var n = at + 1; n < nodes.Length; n++)
			if (n - nodes[n].SubtreeSize + 1 <= at)
				return nodes[n].Kind is NodeKind.Procedure or NodeKind.Catch or NodeKind.Label or NodeKind.Leave or NodeKind.Iterate or NodeKind.Jump
					&& n - nodes[n].SubtreeSize + 1 == at;
		return false;
	}

	/// <summary>
	/// Whether only a type can stand where node <paramref name="at"/> is: after an <c>as</c> or an <c>of</c>, or in a <c>use</c>. After
	/// an <c>is</c> a constant can stand too: <c>day is DayOfWeek.Monday</c>.
	/// </summary>
	static bool IsTypePlace(ParseResult tree, int at)
	{
		var nodes = tree.Nodes;
		var tokens = tree.Lex.Tokens;
		var start = nodes.Length;
		var afterAs = false;
		// Children come before their parent, so those around a node are the later ones whose subtree reaches back over it.
		for (var n = at; n < nodes.Length; n++)
		{
			var first = n - nodes[n].SubtreeSize + 1;
			if (first > at)
				continue;
			if (nodes[n].Kind == NodeKind.Use)
				return true;
			// After its 'of'. What is before it may be a method: 'xs.Cast of int()'.
			if (nodes[n].Kind == NodeKind.Generic && first != start)
				return true;
			// An 'await' or a '-' starts where its operand does: what the 'as' belongs to is the first that starts before it.
			if (first == start)
				continue;
			// The 'as' of 'x is same as y' has a value after it.
			if (afterAs && nodes[n].Kind != NodeKind.SameAs)
				return true;
			start = first;
			// The node right before a subtree is the leaf before it, or ends the part before.
			afterAs = start > 0 && nodes[start - 1] is { Kind: NodeKind.Token, OwnsToken: true } before && tokens[before.Token].Keyword == Keyword.As;
		}

		return false;
	}

	// ── Words ─────────────────────────────────────────────────────────────────────

	/// <summary>
	/// The keyword types of <see cref="TypeSymbol.FromKeyword"/>, which every script may use: the binder names them
	/// in a switch, so they are listed here again.
	/// </summary>
	static readonly string[] keywordTypes =
	[
		"bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "nint", "nuint", "char", "float", "double",
		"decimal", "string", "object", "dynamic", "Half", "Int128", "UInt128", "BigInteger", "Complex",
	];

	static readonly string[] keywords = [.. Enum.GetValues<Keyword>().Where(k => k != Keyword.None).Select(Keywords.GetText).Order(StringComparer.Ordinal)];

	/// <summary>What can stand at the start of a word in <paramref name="place"/>; <c>default</c> only with <paramref name="takesDefault"/> (<see cref="TryDefault"/>).</summary>
	public void Words(CaretPlace place, bool takesDefault, Completions items)
	{
		if (place is CaretPlace.Case or CaretPlace.Default)
		{
			foreach (var keyword in (ReadOnlySpan<string>)(place == CaretPlace.Case ? ["when", "default", "end"] : ["default"]))
				items.Add(keyword, ScriptCompletionKind.Keyword, "keyword", endsLine: keyword == "default" && place == CaretPlace.Case);
			return;
		}

		if (place is CaretPlace.Any or CaretPlace.Expose)
			OwnNames(place, items);
		if (place == CaretPlace.Expose)
			return;
		if (place == CaretPlace.Any)
		{
			foreach (var keyword in keywords)
				if (takesDefault || keyword != "default")
					items.Add(keyword, ScriptCompletionKind.Keyword, "keyword");
		}
		else if (place == CaretPlace.Type)
			items.Add("array", ScriptCompletionKind.Keyword, "keyword"); // 'array of int'

		// A 'use' names a type with its namespace.
		if (place != CaretPlace.Use)
			foreach (var name in keywordTypes)
				if (items.Wants(name))
					items.Add(name, ScriptCompletionKind.Type, name == "dynamic" ? "dynamic: any value" : TypeTitle(TypeSymbol.FromKeyword(name)!.ClrType));

		// Every granted type is in scope by its simple name (.NET interop §1), and every namespace by its first part.
		var scope = Scope;
		var types = new List<Type>();
		var namespaces = new SortedSet<string>(StringComparer.Ordinal);
		foreach (var type in scope.Granted.Concat(scope.Outers.Where(t => !t.IsGenericType)))
		{
			if (type.IsNested)
				continue;
			if (place != CaretPlace.Use && items.Wants(SimpleName(type)))
				types.Add(type);
			if (type.Namespace is { Length: > 0 } ns)
				namespaces.Add(ns.IndexOf('.') is var dot and > 0 ? ns[..dot] : ns);
		}

		if (place == CaretPlace.Use && OffersEverythingToUse)
			namespaces.UnionWith(scope.Usable("").Namespaces);
		types.Sort((a, b) => string.Compare(SimpleName(a), SimpleName(b), StringComparison.OrdinalIgnoreCase) is var c and not 0 ? c : string.CompareOrdinal(a.FullName, b.FullName));
		foreach (var type in types)
			items.Add(SimpleName(type), ScriptCompletionKind.Type, TypeTitle(type));
		foreach (var ns in namespaces)
			items.Add(ns, ScriptCompletionKind.Namespace, "namespace " + ns);
	}

	protected static string FirstLine(string text) => text.AsSpan().Trim() is var trimmed && trimmed.IndexOfAny('\r', '\n') is var end and >= 0 ? trimmed[..end].TrimEnd().ToString() : text.Trim();

	/// <summary>The first line of <paramref name="declaration"/>, a procedure's or a constant's.</summary>
	public static string TextOf(SyntaxNode declaration) => FirstLine(declaration.Tree.Source.ToString(declaration.Span));
	// ── Members ───────────────────────────────────────────────────────────────────

	/// <summary>The members of what is left of the dot of node <paramref name="access"/>, a member access.</summary>
	public void Members(ParseResult tree, int access, CaretPlace place, Completions items)
	{
		if (tree.IsTooDeep)
			return; // DottedName recurses over a chain of dots
		var left = new SyntaxNode(tree, access).Children[0];
		var typesOnly = place is CaretPlace.Type or CaretPlace.Use;
		if (left is not { IsMissing: false } target)
			return;

		var scope = Scope;
		// '(ages)' is what 'ages' is, and '(Math)' what 'Math' is. The value is bound as written: '(a = b)' is no assignment.
		var inner = target;
		while (inner.Kind == NodeKind.Parenthesized && inner.Children is [_, var grouped, ..])
			inner = grouped;
		if (ValueType(target, inner, out var isDynamic) is { } symbol)
		{
			var valueType = symbol.ClrType;
			if (!typesOnly && scope.IsGranted(valueType))
			{
				if (!isDynamic)
					AddElements(symbol, items); // found as the script is bound, too
				AddMembers(valueType, instance: true, items);
				if (!isDynamic)
					AddExtensions(valueType, items); // an extension method is found as the script is bound
				// A value named like its own type reaches the type's static members too, by C#'s Color Color rule, as the binder
				// does (BodyBinder.ColorColor), which a dynamic one does not. The name is looked up as the binder looks it up,
				// among the granted types only: a variable called string is not the keyword type there.
				if (!isDynamic && target.Kind == NodeKind.Name && scope.Find(target.Text, 0) is [var named] && named == valueType)
					AddMembers(valueType, instance: false, items);
			}
			return;
		}

		if (inner.Kind == NodeKind.Generic)
		{
			if (!typesOnly && ConstructedType(target) is { } constructed && scope.IsGranted(constructed))
				AddMembers(constructed, instance: false, items);
			return;
		}

		if (DottedName(inner) is not { } name)
			return;
		if (scope.IsNamespace(name) || place == CaretPlace.Use && OffersEverythingToUse)
		{
			// Parentheses group a type or a value, and '(System)' is neither.
			if (target.Kind != NodeKind.Parenthesized)
				NamespaceMembers(name, place, items);
			if (scope.IsNamespace(name) || items.List.Count > 0)
				return;
		}

		if (ResolveType(name) is { } type)
		{
			if (!typesOnly && scope.IsGranted(type))
				AddMembers(type, instance: false, items);
			else
				AddNestedTypes(type, items); // of a type that is not granted, only the way to one that is
		}

		if (target.Kind != NodeKind.Parenthesized)
			foreach (var definition in GenericTypes(name))
				AddNestedTypes(definition, items);
	}

	/// <summary>What a tuple's type alone has no field for: its elements by the names it gives them, <c>(x as int, y as int)</c>, and those past the seventh.</summary>
	static void AddElements(TypeSymbol type, Completions items)
	{
		if (!type.IsTuple)
			return;
		const int ownFields = 7; // a longer tuple keeps the others in its Rest
		var elements = type.TupleElements;
		for (var i = 0; i < elements.Length; i++)
			foreach (var name in (ReadOnlySpan<string?>)[type.ElementName(i), i >= ownFields ? $"Item{i + 1}" : null])
				if (name is not null)
					items.Add(name, ScriptCompletionKind.Field, $"{name} as {elements[i].Name}");
	}

	/// <summary>The public types nested in <paramref name="type"/> that the script may use, or that lead to one it may.</summary>
	void AddNestedTypes(Type type, Completions items)
	{
		var scope = Scope;
		foreach (var nested in type.GetNestedTypes(BindingFlags.Public).OrderBy(SimpleName, StringComparer.OrdinalIgnoreCase))
			if (scope.IsGranted(nested) || scope.Outers.Contains(nested))
				items.Add(SimpleName(nested), ScriptCompletionKind.Type, TypeTitle(nested));
	}

	/// <summary>
	/// The generic types <paramref name="name"/> may be the name of, without their type arguments: <c>Dictionary</c>, and
	/// <c>Dictionary.KeyCollection</c>, which is generic as what it is nested in is.
	/// </summary>
	List<Type> GenericTypes(string name)
	{
		const int maxArity = 8; // as far as the binder looks up a name without its count
		var scope = Scope;
		var found = new List<Type>();
		var dot = name.LastIndexOf('.');
		var outer = dot < 0 ? "" : name[..dot];
		var last = name[(dot + 1)..];
		if (dot < 0 || scope.IsNamespace(outer))
		{
			for (var arity = 1; arity <= maxArity; arity++)
			{
				if (dot >= 0)
				{
					if ((scope.FindQualified(outer, last, arity) ?? scope.FindOuter(outer, $"{last}`{arity}")) is { } type)
						found.Add(type);
					continue;
				}

				foreach (var type in scope.Find(last, arity))
					found.Add(type);
				foreach (var type in scope.FindOuter($"{last}`{arity}"))
					found.Add(type);
			}

			return found;
		}

		var outers = GenericTypes(outer);
		if (ResolveType(outer) is { } plain)
			outers.Add(plain);
		foreach (var type in outers)
			foreach (var nested in type.GetNestedTypes(BindingFlags.Public))
				if (nested.IsGenericTypeDefinition && SimpleName(nested) == last)
					found.Add(nested);
		return found;
	}

	/// <summary><c>a.b.c</c> as text, when <paramref name="node"/> is only names and dots.</summary>
	static string? DottedName(SyntaxNode node) => node.Kind switch
	{
		NodeKind.Name when !node.IsMissing => node.Text,
		NodeKind.MemberAccess when node.Children is [var left, { Kind: NodeKind.Name, IsMissing: false } right] && DottedName(left) is { } prefix => prefix + "." + right.Text,
		_ => null,
	};

	/// <summary>The type <paramref name="name"/> names, as a script would write it: a keyword type, a granted type by its simple or qualified name, or a type nested in one.</summary>
	Type? ResolveType(string name)
	{
		var scope = Scope;
		var dot = name.LastIndexOf('.');
		if (dot < 0)
		{
			if (TypeSymbol.FromKeyword(name) is { Kind: TypeKind.Clr } keyword)
				return keyword.ClrType;
			return scope.Find(name, 0) is [var only] ? only : scope.FindOuter(name) is [var path] ? path : null;
		}

		var outer = name[..dot];
		var last = name[(dot + 1)..];
		if (scope.IsNamespace(outer))
			return scope.FindQualified(outer, last, 0) ?? scope.FindOuter(outer, last);
		return ResolveType(outer)?.GetNestedType(last, BindingFlags.Public);
	}

	void NamespaceMembers(string ns, CaretPlace place, Completions items)
	{
		var namespaces = new SortedSet<string>(StringComparer.Ordinal);
		var types = new List<Type>();
		foreach (var type in Scope.Granted.Concat(Scope.Outers.Where(t => !t.IsGenericType)))
		{
			if (type.IsNested || type.Namespace is not { } typeNs)
				continue;
			if (typeNs == ns)
				types.Add(type);
			else if (typeNs.Length > ns.Length && typeNs.StartsWith(ns, StringComparison.Ordinal) && typeNs[ns.Length] == '.')
			{
				var rest = typeNs[(ns.Length + 1)..];
				namespaces.Add(rest.IndexOf('.') is var dot and > 0 ? rest[..dot] : rest);
			}
		}

		types.Sort((a, b) => string.Compare(SimpleName(a), SimpleName(b), StringComparison.OrdinalIgnoreCase));
		foreach (var type in types)
			items.Add(SimpleName(type), ScriptCompletionKind.Type, TypeTitle(type));
		if (place == CaretPlace.Use && OffersEverythingToUse)
		{
			var usable = Scope.Usable(ns);
			foreach (var name in usable.Types)
				items.Add(name, ScriptCompletionKind.Type, $"{ns}.{name}");
			namespaces.UnionWith(usable.Namespaces);
		}

		foreach (var child in namespaces)
			items.Add(child, ScriptCompletionKind.Namespace, $"namespace {ns}.{child}");
	}

	/// <summary>
	/// The members of <paramref name="type"/> that a script may use, a value's or the type's own: as the binder finds
	/// them (BodyBinder.FindMembers), inherited ones included, and for an interface, those of the interfaces it
	/// extends and of <see cref="object"/>. A type's own include the types nested in it, but not those in a generic type: they are
	/// named with the type arguments last (.NET interop §1), not after a type that has them.
	/// </summary>
	static void AddMembers(Type type, bool instance, Completions items)
	{
		var flags = BindingFlags.Public | BindingFlags.FlattenHierarchy | (instance ? BindingFlags.Instance : BindingFlags.Static);
		var found = new Dictionary<string, List<MemberInfo>>(StringComparer.Ordinal);
		Collect(type.GetMembers(flags));
		if (instance && type.IsInterface)
		{
			foreach (var inherited in type.GetInterfaces())
				Collect(inherited.GetMembers(BindingFlags.Public | BindingFlags.Instance));
			Collect(typeof(object).GetMembers(BindingFlags.Public | BindingFlags.Instance));
		}

		foreach (var (name, all) in found.OrderBy(m => m.Key, StringComparer.OrdinalIgnoreCase))
		{
			if (!items.Wants(name))
				continue;
			var member = all[0];
			var (kind, detail) = member switch
			{
				MethodInfo method => (ScriptCompletionKind.Method, Signature(method) + Overloads(all.Count)),
				PropertyInfo property => (ScriptCompletionKind.Property, $"{name} as {ReqqText.TypeName(property.PropertyType)}" + (property.CanWrite && property.SetMethod is { IsPublic: true } ? "" : " (read-only)")),
				FieldInfo field => (ScriptCompletionKind.Field, $"{name} as {ReqqText.TypeName(field.FieldType)}" + (field.IsLiteral || field.IsInitOnly ? " (read-only)" : "")),
				Type nested => (ScriptCompletionKind.Type, TypeTitle(nested)),
				_ => throw new InvalidOperationException("Not a member that Collect keeps: " + member),
			};
			items.Add(name, kind, detail, brackets: BracketsOf(all.OfType<MethodInfo>()));
		}

		void Collect(MemberInfo[] members)
		{
			foreach (var member in members)
			{
				var keep = member switch
				{
					MethodInfo method => !method.IsSpecialName,
					PropertyInfo property => property.GetIndexParameters().Length == 0 && property.GetMethod is { IsPublic: true },
					FieldInfo => true,
					Type nested => !instance && nested.IsNestedPublic && !type.IsGenericType,
					_ => false, // constructors, events
				};
				if (!keep)
					continue;
				var name = member is Type t ? SimpleName(t) : member.Name;
				if (found.TryGetValue(name, out var seen))
					seen.Add(member);
				else
					found[name] = [member];
			}
		}
	}

	/// <summary>The extension methods a value of <paramref name="type"/> may be given, as it is written: without the parameter that takes it.</summary>
	void AddExtensions(Type type, Completions items)
	{
		foreach (var (name, methods) in Scope.ExtensionsFor(type).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
			items.Add(name, ScriptCompletionKind.Method, Signature(methods[0], isExtension: true) + Overloads(methods.Length) + ", an extension method", brackets: BracketsOf(methods, isExtension: true));
	}

	/// <summary>
	/// The brackets of a call of one of <paramref name="methods"/>, the overloads of a name; an extension method's first parameter is not passed in them. None when each needs its
	/// type arguments written, <c>xs.OfType of int()</c>: no parameter could tell them.
	/// </summary>
	static CallBrackets BracketsOf(IEnumerable<MethodInfo> methods, bool isExtension = false)
	{
		var brackets = CallBrackets.None;
		foreach (var method in methods)
		{
			var parameters = method.GetParameters();
			if (method.IsGenericMethodDefinition && !Array.TrueForAll(method.GetGenericArguments(), a => Array.Exists(parameters, p => Mentions(p.ParameterType, a))))
				continue;
			if (parameters.Length > (isExtension ? 1 : 0))
				return CallBrackets.Arguments;
			brackets = CallBrackets.Empty;
		}

		return brackets;

		static bool Mentions(Type type, Type argument) =>
			type == argument || type.HasElementType && Mentions(type.GetElementType()!, argument) || Array.Exists(type.GetGenericArguments(), a => Mentions(a, argument));
	}

	public static string Overloads(int count) => count > 1 ? $" (+{count - 1} overload{(count > 2 ? "s" : "")})" : "";

	/// <summary><c>Substring(startIndex as int, length as int) as string</c>: a method as Reqq would declare it.</summary>
	public static string Signature(MethodInfo method, bool isExtension = false)
	{
		var text = new StringBuilder(method.Name).Append('(');
		var parameters = method.GetParameters();
		var first = isExtension ? 1 : 0;
		for (var i = first; i < parameters.Length; i++)
		{
			if (i > first)
				text.Append(", ");
			text.Append(ParameterText(parameters[i]));
		}

		text.Append(')');
		if (method.ReturnType != typeof(void))
			text.Append(" as ").Append(ReqqText.TypeName(method.ReturnType));
		return text.ToString();
	}

	/// <summary><c>length as int</c>, <c>out result as int</c>: a parameter of a method, as <see cref="Signature"/> writes it.</summary>
	public static string ParameterText(ParameterInfo parameter)
	{
		var type = parameter.ParameterType;
		var passing = type.IsByRef ? parameter.IsOut ? "out " : "ref " : "";
		return $"{passing}{parameter.Name} as {ReqqText.TypeName(type.IsByRef ? type.GetElementType() : type)}";
	}
	/// <summary>A type's name as a script writes it: <c>List</c> for <c>List`1</c>.</summary>
	static string SimpleName(Type type) => type.Name.IndexOf('`') is var tick and > 0 ? type.Name[..tick] : type.Name;

	/// <summary><c>class System.Text.StringBuilder</c>, <c>enum System.DayOfWeek</c>, <c>class System.Collections.Generic.List of T</c>.</summary>
	public static string TypeTitle(Type type)
	{
		var kind = type.IsEnum ? "enum"
			: type.IsInterface ? "interface"
			: type.IsValueType ? "struct"
			: typeof(Delegate).IsAssignableFrom(type) ? "delegate"
			: "class";
		var name = new StringBuilder();
		for (var outer = type.DeclaringType; outer is not null; outer = outer.DeclaringType)
			name.Insert(0, SimpleName(outer) + ".");
		if (type.Namespace is { Length: > 0 } ns)
			name.Insert(0, ns + ".");
		name.Append(SimpleName(type));
		if (type.IsGenericTypeDefinition)
		{
			// All of them after the whole name, a nested type's outer type's first, as it is written (.NET interop §1).
			var own = type.GetGenericArguments();
			if (own.Length == 1)
				name.Append(" of ").Append(own[0].Name);
			else if (own.Length > 1)
				name.Append(" of (").AppendJoin(", ", own.Select(p => p.Name)).Append(')');
		}

		return $"{kind} {name}";
	}
}
