using System.Text;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>Completion in a script (<see cref="ReqqEngine.Complete"/>), with what the binder saw at the caret when it bound the whole of it.</summary>
sealed class FileCompleter : Completer
{
	readonly BoundProgram program;
	readonly CaretView view;

	/// <summary>The name that stands in the text for the word to complete.</summary>
	readonly string standIn;

	FileCompleter(BoundProgram program, CaretView view, string standIn, bool grantUses)
	{
		(this.program, this.view, this.standIn) = (program, view, standIn);
		OffersEverythingToUse = grantUses;
	}

	/// <summary>What the word from <paramref name="start"/> to <paramref name="caret"/> may be replaced with.</summary>
	public static IReadOnlyList<ScriptCompletion> Complete(string source, int start, int caret, string path, ModuleResolver? modules, TypeScope scope, bool grantUses)
	{
		var word = source[start..caret];
		// Part of a number (1e5, 0x1F, 1.5) or something no name can be: nothing to complete.
		if (word.Length > 0 && !Lexer.IsName(word) || start > 1 && source[start - 1] == '.' && EndsNumber(source, start - 1))
			return [];

		// A name of its own in the place of the word, and of what is left of it after the caret. So 's.' at a line's end does not take
		// the first word of the next line, and what the word happens to be so far means nothing.
		var end = caret;
		while (end < source.Length && (char.IsLetterOrDigit(source[end]) || source[end] == '_' || char.IsSurrogate(source[end])))
			end++;
		var name = "completed";
		while (source.Contains(name, StringComparison.Ordinal))
			name += "_";
		var before = source.AsSpan(0, start);
		var tree = ProgramCache.Parse(string.Concat(before, name, source.AsSpan(end)), path, modules, out _);
		if (tree.IsTooDeep)
			return [];
		var at = Encoding.UTF8.GetByteCount(before);
		var place = PlaceOf(tree, at, out var access);
		var takesDefault = false;
		// The modules say nothing of where a word can stand, so they are left out here.
		if (access < 0)
			place = TryDefault(place, Parser.Parse(SourceText.From(string.Concat(before, "default x", source.AsSpan(end)))), at, out takesDefault);
		if (place == CaretPlace.None)
			return [];

		var view = new CaretView(at, access < 0 ? -1 : new SyntaxNode(tree, access).Children[0].Index) { Word = at };
		var program = Binder.BindInterpreted(tree, scope, given: null, grantUses: grantUses, caret: view);
		var completer = new FileCompleter(program, view, name, grantUses);
		var items = new Completions(word);
		if (access < 0)
			completer.Words(place, takesDefault, items);
		else if (completer.IsScriptItself(new SyntaxNode(tree, access).Children[0]))
			foreach (var member in (ReadOnlySpan<string>)["folder", "path"])
				items.Add(member, ScriptCompletionKind.Property, $"{member} as string (read-only)");
		else
			completer.Members(tree, access, place, items);
		if (view.TakesFunction || IsCallee(tree, at, access))
			items.NameOnly();
		return items.List;
	}

	/// <summary>Whether the digits before <paramref name="dot"/> are a number, whose decimal point it is about to be.</summary>
	static bool EndsNumber(string source, int dot) => ReqqSession.WordStart(source, dot) is var number && number < dot && char.IsAsciiDigit(source[number]);

	protected override TypeScope Scope => program.Types;

	protected override bool OffersEverythingToUse { get; }

	protected override void OwnNames(CaretPlace place, Completions items)
	{
		if (place == CaretPlace.Expose)
		{
			AddVariables(view.Exposable ?? program.Variables.Where(v => v is { Kind: VariableKind.TopLevel, Type.Kind: not TypeKind.Error }), items);
			return;
		}

		AddVariables(view.Variables, items);
		foreach (var constant in Known(view.Constants ?? program.Constants))
			items.Add(constant.Name, ScriptCompletionKind.Constant, TextOf(constant.Declaration));
		// What the host exposes reads as a variable (language design §12).
		foreach (var (name, (type, _)) in Scope.ExposedNames.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
			items.Add(name, ScriptCompletionKind.Variable, $"{name} as {TypeSymbol.From(type.IsVisible ? type : Scope.Seen(type)).Name}, exposed by the host");
		foreach (var procedure in Known(view.Procedures ?? program.Procedures))
			items.Add(procedure.Name, ScriptCompletionKind.Procedure, TextOf(procedure.Declaration), brackets: procedure.Parameters.Length > 0 ? CallBrackets.Arguments : CallBrackets.Empty);
		// After the script's own of these names, which come first in the script too (language design §7, Script arguments).
		items.Add("args", ScriptCompletionKind.Variable, $"args as {TypeSymbol.From(typeof(string[])).Name}, the script's arguments");
		items.Add("script", ScriptCompletionKind.Variable, "script: its path and its folder");
	}

	void AddVariables(IEnumerable<VariableSymbol> variables, Completions items)
	{
		foreach (var variable in Known(variables))
			items.Add(variable.Name, ScriptCompletionKind.Variable, variable.Type is { Kind: not TypeKind.Error } type ? $"{variable.Name} as {type.Name}" : variable.Name);
	}

	/// <summary>Those that have a name a script can write, by name: not the binder's own, and not the word's stand-in.</summary>
	IEnumerable<T> Known<T>(IEnumerable<T> symbols) where T : Symbol =>
		symbols.Where(s => Lexer.IsName(s.Name) && s.Name != standIn).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase);

	/// <summary>Whether <paramref name="left"/> is <c>script</c>, and nothing the script calls so.</summary>
	bool IsScriptItself(SyntaxNode left) =>
		left is { Kind: NodeKind.Name, IsMissing: false, Text: "script" } && view.Value is null && Scope.FindExposed("script") is null
		&& !view.Variables.Any(v => v.Name == "script");

	protected override TypeSymbol? ValueType(SyntaxNode target, SyntaxNode inner, out bool isDynamic)
	{
		isDynamic = false;
		return view.Value is { Kind: TypeKind.Clr } type ? type : null;
	}

	protected override Type? ConstructedType(SyntaxNode target) => view.Type is { Kind: TypeKind.Clr } type ? type.ClrType : null;
}
