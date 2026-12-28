using System.Text;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>Gives a name of a script another one, for an editor (<see cref="ReqqEngine.Rename"/>; language design §13, <i>Editors</i>).</summary>
/// <remarks>
/// It does not try to foresee what a new name can break. It compiles the text it makes, and compares that with the script: the same tree, the same
/// meaning of every word, and no error that was not there.
/// </remarks>
static class Renamer
{
	/// <summary>The changes that name the word at <paramref name="position"/> <paramref name="newName"/>, or why there are none. Without a new name, only whether there can be one.</summary>
	public static ScriptRename Rename(string source, int position, string? newName, string path, ModuleResolver? modules, TypeScope scope, bool grantUses)
	{
		var tree = ProgramCache.Parse(source, path, modules, out _);
		var text = tree.Source;
		if (tree.IsTooDeep || Describer.WordAt(tree, Encoding.UTF8.GetByteCount(source.AsSpan(0, position))) is not { } word)
			return new(null, "There is no name here to change.", [], source);

		var (before, view) = Bind(tree);
		var name = text.ToString(word);
		var places = view.SameAs(word.Start);
		if (places.Count == 0)
			return Refuse($"The script does not declare '{name}', so it can't be renamed.");

		var meaning = view.At(word.Start)!.Meaning;
		if (places.FirstOrDefault(place => tree.InModule(place.Place.Start)) is { } outside)
			return Refuse($"'{name}' is also in the module {ScriptRange.Of(text, outside.Place).Path}, which other scripts may use, so it can't be renamed.");
		if (places.FirstOrDefault(place => place.Or is not null) is { } either)
			return Refuse($"{Line(text, either.Place.Start, capital: true)} calls the variable or the procedure '{name}', whichever fits when it runs, so neither can be renamed.");
		if (places.FirstOrDefault(place => view.IsGivenToCode(place.Place.Start)) is { } given)
			return Refuse($"{Line(text, given.Place.Start, capital: true)} gives '{name}' to the code of an 'interpret', which is text that names it too, so it can't be renamed.");

		// What a script that requires this one can name: a procedure or a constant of the top level, and a parameter, in 'f(x: 1)'.
		var clauses = SyntaxNode.RootOf(tree).Children;
		var isProcedure = meaning is ProcedureSymbol asked && IsAtTopLevel(asked.Declaration);
		if (isProcedure && name is "main" or "Main")
			return Refuse($"'{name}' is the procedure that runs the script, and has to be called that.");
		var isVisible = isProcedure || meaning is ConstantSymbol constant && IsAtTopLevel(constant.Declaration)
			|| meaning is ParameterSymbol { Owner: { } owner } && IsAtTopLevel(owner.Declaration);
		if (isVisible && (tree.IsScriptRequired || clauses.All(clause => tree.InModule(clause.Span.Start) || IsModules(clause.Kind))))
			return Refuse($"This file is a module, as it holds only procedures and constants. Other scripts may use '{name}', so it can't be renamed.");

		if (newName is null || newName == name)
			return new(ScriptRange.Of(text, word), null, [], source);
		if (!Lexer.IsName(newName))
			return Refuse($"'{newName}' is not a name: one has letters, digits and '_', and does not start with a digit.");
		if (isProcedure && newName is "main" or "Main")
			return Refuse($"A procedure called '{newName}' is what runs the script.");

		// First with the names alone, which leave the tree as it is unless the new one is a keyword there, or grows together with what is next to it.
		var bytes = Encoding.UTF8.GetBytes(source);
		var result = Apply(named: false);
		var renamed = ProgramCache.Parse(result, path, modules, out _);
		if (FirstDifference(tree, renamed) is { } differs)
			return Refuse($"{Line(renamed.Source, differs, capital: true)} would not be read the same way with the name '{newName}'.");

		if (places.Any(place => view.NamesElement(place.Place.Start)))
		{
			result = Apply(named: true);
			renamed = ProgramCache.Parse(result, path, modules, out _);
		}

		var (after, changed) = Bind(renamed);
		if (view.FirstChanged(changed, Moved, view.DeclaredAt(meaning) is { } declared ? Moved(declared.Start) : null) is { } other)
			return Refuse($"'{newName}' has a meaning already: with that name, {Line(renamed.Source, other)} would mean something else.");

		var known = before.Diagnostics.Where(IsError).Select(d => (d.Code, Moved(d.Span.Start))).ToHashSet();
		foreach (var error in after.Diagnostics)
			if (IsError(error) && !known.Contains((error.Code, error.Span.Start)))
				return Refuse($"With the name '{newName}', {Line(renamed.Source, error.Span.Start)} would have an error: {error.Message}");

		return new(ScriptRange.Of(text, word), null, [.. places.Select(place => new ScriptEdit(ScriptRange.Of(text, place.Place), Prefix(place) + newName))], result);

		ScriptRename Refuse(string why) => new(ScriptRange.Of(text, word), why, [], source);

		(BoundProgram, NameView) Bind(ParseResult parsed)
		{
			var names = new NameView();
			return (Binder.BindInterpreted(parsed, scope, given: null, grantUses: grantUses, word: names), names);
		}

		bool IsAtTopLevel(SyntaxNode declaration) => clauses.Contains(declaration);

		// The name an element of a tuple had from the variable, which stays: 'pair.total' may be anywhere the tuple gets to.
		string Prefix(WordMeaning place) => view.NamesElement(place.Place.Start) ? name + ": " : "";

		string Apply(bool named)
		{
			var made = new StringBuilder();
			var at = 0;
			foreach (var place in places)
			{
				made.Append(Encoding.UTF8.GetString(bytes, at, place.Place.Start - at)).Append(named ? Prefix(place) : "").Append(newName);
				at = place.Place.End;
			}

			return made.Append(Encoding.UTF8.GetString(bytes, at, bytes.Length - at)).ToString();
		}

		// Where what starts at a place of the script starts in the text made of it: of a renamed word, the new name.
		int Moved(int start)
		{
			var by = 0;
			foreach (var place in places)
			{
				if (place.Place.Start > start)
					break;
				by += Encoding.UTF8.GetByteCount(Prefix(place));
				if (place.Place.Start < start)
					by += Encoding.UTF8.GetByteCount(newName) - place.Place.Length;
			}

			return start + by;
		}
	}

	/// <summary>Where <paramref name="other"/> starts to be another tree than <paramref name="tree"/>, names aside; null where it doesn't.</summary>
	static int? FirstDifference(ParseResult tree, ParseResult other)
	{
		var a = tree.Nodes;
		var b = other.Nodes;
		var same = a.CommonPrefixLength(b);
		return same == a.Length && same == b.Length ? null : other.GetToken(Math.Min(same, b.Length - 1)).Start;
	}

	/// <summary>What a module holds, and no script has to have more than (language design §7, <i>Modules</i>).</summary>
	static bool IsModules(NodeKind kind) => kind is NodeKind.Procedure or NodeKind.Constant or NodeKind.Use or NodeKind.Requires or NodeKind.RequiresLibrary
		or NodeKind.RequiresPackage or NodeKind.Directive or NodeKind.Skipped;

	static bool IsError(Diagnostic diagnostic) => diagnostic.Severity == DiagnosticSeverity.Error;

	static string Line(SourceText source, int at, bool capital = false) => $"{(capital ? "Line" : "line")} {source.GetPlace(at).Position.Line + 1}";
}
