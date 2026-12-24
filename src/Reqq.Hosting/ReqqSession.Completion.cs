using System.Reflection;
using System.Text;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

public sealed partial class ReqqSession
{
	/// <summary>
	/// What the word before <paramref name="caret"/> in <paramref name="text"/> may be completed with, for a REPL's
	/// completion list (language design §13).
	/// </summary>
	/// <remarks>
	/// <para>
	/// After a dot, the members of what is left of it. A value's are those of its type, found by binding the
	/// expression with the session's variables, constants and procedures; for a <c>dynamic</c> variable of the
	/// session, those of the type of the value it holds now. A type's are its static members and the types nested in
	/// it, a namespace's the namespaces and types in it. A generic type with its type arguments, <c>(Comparer of int).</c>, has
	/// its static members, and without them, <c>Dictionary.</c>, the types nested in it, as those take their type arguments last.
	/// Where a type must stand, after an <c>as</c>, an <c>of</c> or a <c>use</c>, only types and namespaces are offered.
	/// Elsewhere, the session's variables, constants and procedures, then the keywords, then the types and namespaces the script may use.
	/// </para>
	/// <para>
	/// Only what a script may use: the members of a type the host did not grant are not offered (RQ0133), nor
	/// indexers, operators, constructors and events. A variable the entry itself assigns is not known yet, as the
	/// entry has not run, so neither are its members. Nothing runs, but the left side of a dot is bound, so call it
	/// when the user asks for completion, not for every key.
	/// </para>
	/// <para>
	/// Binding the left side of a dot asks the engine's <see cref="ReqqEngine.Modules"/> for the session's modules, as an
	/// entry does (language design §7, <i>Modules</i>): an exception the resolver throws is thrown to the caller.
	/// </para>
	/// <para>
	/// It may be called while an entry runs (<see cref="RunAsync(string, CancellationToken)"/>): it offers what the entries
	/// before it kept, and the entry, if it ends meanwhile, keeps what it defined once the completions are made. So a
	/// resolver that completing a dot calls delays the end of a running entry until it returns: keep it quick, or cached.
	/// </para>
	/// </remarks>
	/// <param name="text">The lines of the entry so far.</param>
	/// <param name="caret">Where the caret is, in UTF-16 characters from the start of <paramref name="text"/>.</param>
	/// <returns>The word before the caret, which may be empty, and what may replace it.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="caret"/> is not in <paramref name="text"/>.</exception>
	public ScriptCompletions Complete(string text, int caret)
	{
		ArgumentNullException.ThrowIfNull(text);
		ArgumentOutOfRangeException.ThrowIfNegative(caret);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, text.Length);

		var start = WordStart(text, caret);
		var word = text.AsSpan(start, caret - start);
		var dot = start > 0 && text[start - 1] == '.';
		// Part of a number (1e5, 0x1F, 1.5) or something no name can be: nothing to complete.
		if (word.Length > 0 && !Lexer.IsName(word) || InStringOrComment(text, start))
			return new(start, word.Length, []);

		var items = new Completions(word.ToString());
		// An entry that runs (RunAsync) keeps what it defined when it ends, on its script thread.
		lock (state)
		{
			if (dot)
				Members(text, start - 1, items);
			else
				Words(items);
		}
		return new(start, word.Length, items.List);
	}

	/// <summary>
	/// Where the word that ends at <paramref name="caret"/> starts: the start of the run of letters, digits and
	/// <c>_</c> before it, or <paramref name="caret"/> itself when there is none. The word <see cref="Complete"/>
	/// replaces, worked out without parsing or binding, for an editor that asks for it at every key.
	/// </summary>
	/// <param name="text">The lines of the entry so far.</param>
	/// <param name="caret">Where the caret is, in UTF-16 characters from the start of <paramref name="text"/>.</param>
	/// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="caret"/> is not in <paramref name="text"/>.</exception>
	public static int WordStart(string text, int caret)
	{
		ArgumentNullException.ThrowIfNull(text);
		ArgumentOutOfRangeException.ThrowIfNegative(caret);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, text.Length);
		var start = caret;
		while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_' || char.IsSurrogate(text[start - 1])))
			start--;
		return start;
	}

	/// <summary>
	/// Whether <paramref name="at"/> is inside a string or a comment, an unclosed one included. The lexer says, not a
	/// scan of its own: the text up to <paramref name="at"/> with a letter after it is classified, and the letter is in a
	/// string or a comment span exactly when <paramref name="at"/> is. A blank-trimmed comment span alone could not
	/// say whether a <c>--</c> or <c>//</c> comment runs on past its last word, and copying the lexer's rules (nested
	/// <c>/* */</c>, line breaks inside brackets) would drift from them. <paramref name="at"/> is the word's start, after
	/// any dot: a letter on a closing quote would be read as the string's suffix (<c>"abc"x</c>), one after the dot
	/// cannot be (<c>"abc".x</c>), while in a string or a comment the dot changes nothing (<c>"s.x</c>, <c>-- s.x</c>).
	/// </summary>
	bool InStringOrComment(string text, int at)
	{
		foreach (var span in TextClassifier.Classify(Parser.ParseEntry(SourceText.From(string.Concat(text.AsSpan(0, at), "x")), abutment)))
			if (span.Kind is TextKind.String or TextKind.Comment && span.Start <= at && at < span.Start + span.Length)
				return true;
		return false;
	}

	/// <summary>What may be offered: each name once, the first offered, among those that start with the word typed.</summary>
	sealed class Completions(string prefix)
	{
		readonly HashSet<string> names = new(StringComparer.Ordinal);

		public List<ScriptCompletion> List { get; } = [];

		public void Add(string name, ScriptCompletionKind kind, string detail)
		{
			if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && names.Add(name))
				List.Add(new(name, kind, detail));
		}

		/// <summary>Whether <paramref name="name"/> could be offered: whether it starts with the word typed.</summary>
		public bool Wants(string name) => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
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

	void Words(Completions items)
	{
		foreach (var variable in variables.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
			items.Add(variable.Name, ScriptCompletionKind.Variable, $"{variable.Name} as {variable.Type.Name}");
		foreach (var constant in constants.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
			items.Add(constant.Name, ScriptCompletionKind.Constant, FirstLine(constant.Text));
		// What the host exposes reads as a variable (language design §12).
		foreach (var (name, (type, _)) in Scope.ExposedNames.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
			items.Add(name, ScriptCompletionKind.Variable, $"{name} as {TypeSymbol.From(type.IsVisible ? type : Scope.Seen(type)).Name}, exposed by the host");
		foreach (var procedure in procedures.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
			items.Add(procedure.Name, ScriptCompletionKind.Procedure, FirstLine(procedure.Text));
		foreach (var (name, procedure, text) in moduleDeclarations.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
			items.Add(name, procedure ? ScriptCompletionKind.Procedure : ScriptCompletionKind.Constant, FirstLine(text));
		foreach (var keyword in keywords)
			items.Add(keyword, ScriptCompletionKind.Keyword, "keyword");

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
			if (items.Wants(SimpleName(type)))
				types.Add(type);
			if (type.Namespace is { Length: > 0 } ns)
				namespaces.Add(ns.IndexOf('.') is var dot and > 0 ? ns[..dot] : ns);
		}

		types.Sort((a, b) => string.Compare(SimpleName(a), SimpleName(b), StringComparison.OrdinalIgnoreCase) is var c and not 0 ? c : string.CompareOrdinal(a.FullName, b.FullName));
		foreach (var type in types)
			items.Add(SimpleName(type), ScriptCompletionKind.Type, TypeTitle(type));
		foreach (var ns in namespaces)
			items.Add(ns, ScriptCompletionKind.Namespace, "namespace " + ns);
	}

	static string FirstLine(string text) => text.AsSpan().Trim() is var trimmed && trimmed.IndexOfAny('\r', '\n') is var end and >= 0 ? trimmed[..end].TrimEnd().ToString() : text.Trim();

	// ── Members ───────────────────────────────────────────────────────────────────

	/// <summary>The members of what is left of the dot at <paramref name="dot"/>.</summary>
	void Members(string text, int dot, Completions items)
	{
		// The entry up to the dot, read as far as it goes: the member access that owns the dot has what is left of it.
		var prefix = text[..(dot + 1)];
		var tree = Parser.ParseEntry(SourceText.From(prefix), abutment);
		if (tree.IsTooDeep)
			return; // DottedName recurses over a chain of dots
		var dotByte = Encoding.UTF8.GetByteCount(prefix.AsSpan(0, dot));
		var nodes = tree.Nodes;
		var tokens = tree.Lex.Tokens;
		SyntaxNode? left = null;
		var typesOnly = false;
		for (var n = 0; n < nodes.Length; n++)
			if (nodes[n] is { Kind: NodeKind.MemberAccess, OwnsToken: true } node && tokens[node.Token].Start == dotByte)
			{
				left = new SyntaxNode(tree, n).Children[0];
				typesOnly = IsTypePlace(tree, n);
				break;
			}

		if (left is not { IsMissing: false } target)
			return;

		var scope = Scope;
		// '(ages)' is what 'ages' is, and '(Math)' what 'Math' is. The value is bound as written: '(a = b)' is no assignment.
		var inner = target;
		while (inner.Kind == NodeKind.Parenthesized && inner.Children is [_, var grouped, ..])
			inner = grouped;
		if (ValueType(tree.Source.ToString(target.Span), inner, out var isDynamic) is { } valueType)
		{
			if (!typesOnly && scope.IsGranted(valueType))
			{
				AddMembers(valueType, instance: true, items);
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
			if (!typesOnly && ConstructedType(tree.Source.ToString(target.Span)) is { } constructed && scope.IsGranted(constructed))
				AddMembers(constructed, instance: false, items);
			return;
		}

		if (DottedName(inner) is not { } name)
			return;
		if (scope.IsNamespace(name))
		{
			// Parentheses group a type or a value, and '(System)' is neither.
			if (target.Kind != NodeKind.Parenthesized)
				NamespaceMembers(name, items);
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
			if (nodes[n].Kind is NodeKind.Generic or NodeKind.Use)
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

	/// <summary>The type <paramref name="text"/> names, a generic one with its type arguments, as the binder reads it after an <c>as</c>; <see langword="null"/> when that is an error.</summary>
	Type? ConstructedType(string text)
	{
		var name = "completed";
		while (variables.Exists(v => v.Name == name) || constants.Exists(c => c.Name == name) || procedures.Exists(p => p.Name == name)
			|| moduleDeclarations.Any(d => d.Name == name) || Scope.ExposedNames.Any(e => e.Key == name))
			name += "_";
		var own = Parser.ParseEntry(SourceText.From($"{name} as {text}"), abutment, isChecked: isChecked);
		if (own.IsIncomplete || own.Diagnostics.Count > 0)
			return null;
		var program = Bind(own, Scope, echo: true, trace: TraceBinding.Default, engine.Modules, out _, out _);
		if (program.HasErrors)
			return null;
		foreach (var variable in program.Variables)
			if (variable.Name == name)
				return variable.Type is { Kind: TypeKind.Clr } type ? type.ClrType : null;
		return null;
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

	/// <summary>
	/// The type of the expression <paramref name="text"/>, bound as an entry of its own with the session's variables;
	/// for a <c>dynamic</c> variable of the session, the type of the value it holds. <see langword="null"/> when it is
	/// not a value, or has an error: a type or a namespace, say. <paramref name="isDynamic"/> says it is the run-time type.
	/// </summary>
	Type? ValueType(string text, SyntaxNode syntax, out bool isDynamic)
	{
		isDynamic = false;
		var own = Parser.ParseEntry(SourceText.From(text), abutment, isChecked: isChecked);
		if (own.IsIncomplete || own.Diagnostics.Count > 0)
			return null;
		var program = Bind(own, Scope, echo: true, trace: TraceBinding.Default, engine.Modules, out _, out _);
		if (program.HasErrors || program.Main.Statements is not [BoundSay { IsEcho: true, Value: { } value }, ..])
			return null;

		var type = value.Type;
		if (type.Kind == TypeKind.Clr)
			return type.ClrType;
		if (type.Kind == TypeKind.Dynamic && syntax.Kind == NodeKind.Name && variables.FindIndex(v => v.Name == syntax.Text) is var at and >= 0)
		{
			isDynamic = true;
			return cells[at].Load().ToObject()?.GetType();
		}
		return null;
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

	void NamespaceMembers(string ns, Completions items)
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
		var found = new Dictionary<string, (MemberInfo First, int Count)>(StringComparer.Ordinal);
		Collect(type.GetMembers(flags));
		if (instance && type.IsInterface)
		{
			foreach (var inherited in type.GetInterfaces())
				Collect(inherited.GetMembers(BindingFlags.Public | BindingFlags.Instance));
			Collect(typeof(object).GetMembers(BindingFlags.Public | BindingFlags.Instance));
		}

		foreach (var (name, (member, count)) in found.OrderBy(m => m.Key, StringComparer.OrdinalIgnoreCase))
		{
			var (kind, detail) = member switch
			{
				MethodInfo method => (ScriptCompletionKind.Method, Signature(method) + (count > 1 ? $" (+{count - 1} overload{(count > 2 ? "s" : "")})" : "")),
				PropertyInfo property => (ScriptCompletionKind.Property, $"{name} as {ReqqText.TypeName(property.PropertyType)}" + (property.CanWrite && property.SetMethod is { IsPublic: true } ? "" : " (read-only)")),
				FieldInfo field => (ScriptCompletionKind.Field, $"{name} as {ReqqText.TypeName(field.FieldType)}" + (field.IsLiteral || field.IsInitOnly ? " (read-only)" : "")),
				Type nested => (ScriptCompletionKind.Type, TypeTitle(nested)),
				_ => throw new InvalidOperationException("Not a member that Collect keeps: " + member),
			};
			items.Add(name, kind, detail);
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
				found[name] = found.TryGetValue(name, out var seen) ? (seen.First, seen.Count + 1) : (member, 1);
			}
		}
	}

	/// <summary><c>Substring(startIndex as int, length as int) as string</c>: a method as Reqq would declare it.</summary>
	static string Signature(MethodInfo method)
	{
		var text = new StringBuilder(method.Name).Append('(');
		var parameters = method.GetParameters();
		for (var i = 0; i < parameters.Length; i++)
		{
			if (i > 0)
				text.Append(", ");
			var parameter = parameters[i];
			var type = parameter.ParameterType;
			if (type.IsByRef)
			{
				text.Append(parameter.IsOut ? "out " : "ref ");
				type = type.GetElementType()!;
			}
			text.Append(parameter.Name).Append(" as ").Append(ReqqText.TypeName(type));
		}

		text.Append(')');
		if (method.ReturnType != typeof(void))
			text.Append(" as ").Append(ReqqText.TypeName(method.ReturnType));
		return text.ToString();
	}

	/// <summary>A type's name as a script writes it: <c>List</c> for <c>List`1</c>.</summary>
	static string SimpleName(Type type) => type.Name.IndexOf('`') is var tick and > 0 ? type.Name[..tick] : type.Name;

	/// <summary><c>class System.Text.StringBuilder</c>, <c>enum System.DayOfWeek</c>, <c>class System.Collections.Generic.List of T</c>.</summary>
	static string TypeTitle(Type type)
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
