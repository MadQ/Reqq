using System.Reflection;
using System.Text;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;
using Binder = Reqq.Semantics.Binding.Binder;

namespace Reqq.Hosting;

/// <summary>
/// What a word of a script means, where else it is, and what the script declares, for an editor (<see cref="ReqqEngine.Describe"/>,
/// <see cref="ReqqEngine.FindReferences"/>, <see cref="ReqqEngine.Outline"/>).
/// </summary>
static class Describer
{
	/// <summary>What the word at <paramref name="position"/> means, from the binder, which binds the whole script for it; null for what is no name, or a name of nothing.</summary>
	public static ScriptWord? Describe(string source, int position, string path, ModuleResolver? modules, TypeScope scope, bool grantUses)
	{
		var tree = ProgramCache.Parse(source, path, modules, out _);
		if (tree.IsTooDeep || WordAt(tree, Encoding.UTF8.GetByteCount(source.AsSpan(0, position))) is not { } word)
			return null;
		var view = new NameView(word.Start);
		Binder.BindInterpreted(tree, scope, given: null, grantUses: grantUses, word: view);
		if (view.At(word.Start) is not { } found)
			return null;

		var name = tree.Source.ToString(word);
		var (detail, definition) = found.Meaning switch
		{
			VariableSymbol variable => (Value(name, variable.Type, variable.IsReadOnly), view.DefinitionOf(variable)),
			ConstantSymbol constant => (Completer.TextOf(constant.Declaration), constant.Declaration.Token.Span),
			ProcedureSymbol { Declaration: var declaration } => (Completer.TextOf(declaration), declaration.Children[0].Token.Span),
			LabelSymbol label => ($"{name}: a label", view.DefinitionOf(label)),
			TypeSymbol { Kind: TypeKind.Dynamic } => ("dynamic: any value", null),
			TypeSymbol { Kind: TypeKind.Clr } type => (TitleOf(type.ClrType), null),
			Type type => (TitleOf(type), null),
			MethodInfo method => (Method(method, found), null),
			MemberInfo member => (Member(member, found.Type), null),
			NamedValue { Type.Kind: TypeKind.Error } value => ($"{name}: {value.About}", null),
			NamedValue value => ($"{Value(name, value.Type, isReadOnly: false)}, {value.About}", null),
			string ns => ("namespace " + ns, null),
			_ => ("", (TextSpan?)null),
		};
		return detail.Length == 0 ? null : new(ScriptRange.Of(tree.Source, word), detail, definition is { } span ? ScriptRange.Of(tree.Source, span) : null);
	}

	/// <summary>
	/// Every word that means what the one at <paramref name="position"/> does, from one binding of the whole script, and one of each other that loads the file that declares
	/// it; null where that is nothing a script declares.
	/// </summary>
	public static ScriptReferences? References(ScriptGroup group, string source, int position)
	{
		var asked = group.Asked;
		var tree = asked.Tree;
		if (tree.IsTooDeep || WordAt(tree, Encoding.UTF8.GetByteCount(source.AsSpan(0, position))) is not { } word)
			return null;
		var here = group.Bind(asked).View.SameAs(word.Start);
		if (here.Count == 0)
			return null;
		var places = asked.Places(here);
		var meaning = asked.View.At(word.Start)!.Meaning;
		if (asked.View.DeclaredAt(meaning) is not { } declared)
			return new(places.Select(place => place.Range), null);
		if (IsSeenByOthers(tree, meaning))
		{
			var (file, start) = asked.InFile(declared.Start);
			places = places.Concat(group.ProgramsThatName(asked, declared).Skip(1).SelectMany(program => program.PlacesOf(file, start)));
		}

		return new(group.Together(places).Select(place => place.Range), group.Shown(ScriptRange.Of(tree.Source, declared), asked.InFile(declared.Start).File));
	}

	/// <summary>Whether a script that requires this one can name <paramref name="meaning"/>: a procedure or a constant of the top level, this file's or a module's, or a parameter of such a procedure, in <c>f(x: 1)</c>.</summary>
	internal static bool IsSeenByOthers(ParseResult tree, object meaning)
	{
		var declaration = meaning switch
		{
			ProcedureSymbol procedure => procedure.Declaration,
			ConstantSymbol constant => constant.Declaration,
			ParameterSymbol { Owner: { } owner } => owner.Declaration,
			_ => (SyntaxNode?)null,
		};
		return declaration is { } found && SyntaxNode.RootOf(tree).Children.Contains(found);
	}

	/// <summary>The word <paramref name="offset"/>, in UTF-8 bytes, is in, or right after, as a caret is after the word just typed.</summary>
	internal static TextSpan? WordAt(ParseResult tree, int offset)
	{
		TextSpan? before = null;
		foreach (var token in tree.Lex.Tokens)
		{
			if (token.Start > offset)
				break;
			if (offset > token.End || !Lexer.IsName(tree.Source.ToString(token.Span)))
				continue;
			if (offset < token.End)
				return token.Span;
			before = token.Span;
		}

		return before;
	}

	static string Value(string name, TypeSymbol? type, bool isReadOnly) =>
		type is { Kind: not TypeKind.Error } ? $"{name} as {type.Name}{(isReadOnly ? " (read-only)" : "")}" : name;

	/// <summary>A generic type by its own names for its type arguments, as completion shows it: what it is, not what it is used with here.</summary>
	static string TitleOf(Type type) => Completer.TypeTitle(type.IsConstructedGenericType ? type.GetGenericTypeDefinition() : type);

	static string Method(MethodInfo method, WordMeaning found)
	{
		var overloads = Completer.Overloads(found.Others + 1);
		return found.IsExtension
			? $"{Completer.Signature(method, isExtension: true)}{overloads}, an extension method of {ReqqText.TypeName(method.DeclaringType)}"
			: $"{ReqqText.TypeName(method.DeclaringType)}.{Completer.Signature(method)}{overloads}";
	}

	static string Member(MemberInfo member, TypeSymbol? type)
	{
		var (clr, note) = member switch
		{
			PropertyInfo property => (property.PropertyType, property.SetMethod is { IsPublic: true } ? "" : " (read-only)"),
			FieldInfo field => (field.FieldType, field.IsLiteral || field.IsInitOnly ? " (read-only)" : ""),
			EventInfo { EventHandlerType: { } handler } => (handler, ", an event"),
			_ => (null, ""),
		};
		return clr is null ? "" : $"{ReqqText.TypeName(member.DeclaringType)}.{member.Name} as {type?.Name ?? ReqqText.TypeName(clr)}{note}";
	}

	/// <summary>The procedures and constants of <paramref name="source"/>, from the parser alone, so a script with errors has them too.</summary>
	public static IReadOnlyList<ScriptOutlineItem> Outline(string source, string path)
	{
		var tree = Parser.Parse(SourceText.From(source, path));
		return tree.IsTooDeep ? [] : ItemsOf(SyntaxNode.RootOf(tree));
	}

	static List<ScriptOutlineItem> ItemsOf(SyntaxNode parent)
	{
		var items = new List<ScriptOutlineItem>();
		foreach (var node in parent.Children)
			if (node.Kind == NodeKind.Constant && !node.IsMissing && node.Text.Length > 0)
				items.Add(Item(node, node, ScriptTextKind.Constant, []));
			else if (node.Kind == NodeKind.Procedure && node.Children is [{ IsMissing: false } name, ..])
				items.Add(Item(node, name, ScriptTextKind.Procedure, ItemsOf(node)));
		return items;

		static ScriptOutlineItem Item(SyntaxNode node, SyntaxNode name, ScriptTextKind kind, List<ScriptOutlineItem> items) =>
			new(name.Text, kind, Completer.TextOf(node), ScriptRange.Of(node.Tree.Source, node.Span), ScriptRange.Of(node.Tree.Source, name.Token.Span), items);
	}
}
