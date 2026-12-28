using System.Text;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>Gives a name of a script another one, for an editor (<see cref="ReqqEngine.Rename"/>; language design §13, <i>Editors</i>).</summary>
/// <remarks>
/// It does not try to foresee what a new name can break. It compiles the text it makes, and compares that with the script: the same tree, the same
/// meaning of every word, and no error that was not there. So too every other script that loads a file it changes.
/// </remarks>
static class Renamer
{
	/// <summary>The changes that name the word at <paramref name="position"/> <paramref name="newName"/>, or why there are none. Without a new name, only whether there can be one.</summary>
	public static ScriptRename Rename(ScriptGroup group, string source, int position, string? newName)
	{
		var asked = group.Asked;
		var tree = asked.Tree;
		var text = tree.Source;
		if (tree.IsTooDeep || Describer.WordAt(tree, Encoding.UTF8.GetByteCount(source.AsSpan(0, position))) is not { } word)
			return new(null, "There is no name here to change.", [], source, []);

		group.Bind(asked);
		var name = text.ToString(word);
		var here = asked.View.SameAs(word.Start);
		if (here.Count == 0)
			return Refuse($"The script does not declare '{name}', so it can't be renamed.");

		var meaning = asked.View.At(word.Start)!.Meaning;
		var isProcedure = meaning is ProcedureSymbol && Describer.IsSeenByOthers(tree, meaning);
		if (isProcedure && name is "main" or "Main")
			return Refuse($"'{name}' is the procedure that runs the script, and has to be called that.");

		// What a script that requires this one can name may be in any of them.
		var isSeen = Describer.IsSeenByOthers(tree, meaning);
		var declared = asked.View.DeclaredAt(meaning) is { } at ? asked.InFile(at.Start) : ((string File, int Start)?)null;
		var programs = isSeen && asked.View.DeclaredAt(meaning) is { } declaration ? group.ProgramsThatName(asked, declaration) : [asked];
		foreach (var program in programs)
		{
			var words = program == asked ? here : program.View.SameAs(program.Find(declared!.Value.File, declared.Value.Start)!.Value);
			if (words.FirstOrDefault(place => !group.Texts.ContainsKey(program.InFile(place.Place.Start).File)) is { } outside)
				return Refuse($"'{name}' is also in the module {ScriptRange.Of(program.Tree.Source, outside.Place).Path}, which other scripts may use, so it can't be renamed.");
			if (words.FirstOrDefault(place => place.Or is not null) is { } either)
				return Refuse($"{Line(program, either.Place.Start, capital: true)} calls the variable or the procedure '{name}', whichever fits when it runs, so neither can be renamed.");
			if (words.FirstOrDefault(place => program.View.IsGivenToCode(place.Place.Start)) is { } given)
				return Refuse($"{Line(program, given.Place.Start, capital: true)} gives '{name}' to the code of an 'interpret', which is text that names it too, so it can't be renamed.");
		}

		if (isSeen && !group.KnowsOthers && (tree.IsScriptRequired || SyntaxNode.RootOf(tree).Children.All(clause => tree.InModule(clause.Span.Start) || IsModules(clause.Kind))))
			return Refuse($"This file is a module, as it holds only procedures and constants. Other scripts may use '{name}', so it can't be renamed.");

		if (newName is null || newName == name)
			return new(ScriptRange.Of(text, word), null, [], source, []);
		if (!Lexer.IsName(newName))
			return Refuse($"'{newName}' is not a name: one has letters, digits and '_', and does not start with a digit.");
		if (isProcedure && newName is "main" or "Main")
			return Refuse($"A procedure called '{newName}' is what runs the script.");

		var places = GroupedPlace.Together(asked.Places(here).Concat(programs.Skip(1).SelectMany(program => program.PlacesOf(declared!.Value.File, declared.Value.Start))));
		var changed = places.Select(place => place.File).ToHashSet(ModuleResolvers.Paths);

		// First with the names alone, which leave the tree as it is unless the new one is a keyword there, or grows together with what is next to it.
		var plain = Apply(named: false);
		var result = places.Any(place => place.NamesElement) ? Apply(named: true) : plain;
		foreach (var program in programs.Concat(group.OthersThatLoad(changed)))
			if (WhatBreaks(program) is { } why)
				return Refuse(why);

		var own = asked.InFile(0).File;
		return new(ScriptRange.Of(text, word), null, [.. places.Select(place => new ScriptEdit(place.Range, Prefix(place) + newName))], result[own],
			[.. places.DistinctBy(place => place.File, ModuleResolvers.Paths).Where(place => !ModuleResolvers.Paths.Equals(place.File, own)).Select(place => new ScriptFile(place.File, result[place.File]))]);

		ScriptRename Refuse(string why) => new(ScriptRange.Of(text, word), why, [], source, []);

		// The name an element of a tuple had from the variable, which stays: 'pair.total' may be anywhere the tuple gets to.
		string Prefix(GroupedPlace place) => place.NamesElement ? name + ": " : "";

		// The texts with the changes made.
		Dictionary<string, string> Apply(bool named)
		{
			var texts = new Dictionary<string, string>(group.Texts, ModuleResolvers.Paths);
			foreach (var file in places.GroupBy(place => place.File, ModuleResolvers.Paths))
			{
				var bytes = Encoding.UTF8.GetBytes(texts[file.Key]);
				var made = new StringBuilder();
				var at = 0;
				foreach (var place in file)
				{
					made.Append(Encoding.UTF8.GetString(bytes, at, place.Start - at)).Append(named ? Prefix(place) : "").Append(newName);
					at = place.Start + place.Length;
				}

				texts[file.Key] = made.Append(Encoding.UTF8.GetString(bytes, at, bytes.Length - at)).ToString();
			}

			return texts;
		}

		// Why a script would not be what it was with the changes; null when it would.
		string? WhatBreaks(GroupedProgram before)
		{
			// All that its files have, also where it doesn't look: a module's 'main' is only the module's.
			var edits = places.Select(place => (At: before.Find(place.File, place.Start), Place: place)).Where(edit => edit.At is not null).OrderBy(edit => edit.At).ToArray();
			var after = group.Again(before, plain);
			if (FirstDifference(before.Tree, after.Tree) is { } differs)
				return $"{Line(after, differs, capital: true)} would not be read the same way with the name '{newName}'.";
			if (edits.Any(edit => edit.Place.NamesElement))
				after = group.Again(before, result);
			group.Bind(after);

			var declaredThere = declared is var (file, start) ? before.Find(file, start) : null;
			if (before.View.FirstChanged(after.View, Moved, declaredThere is { } there ? Moved(there) : null) is { } other)
				return $"'{newName}' has a meaning already: with that name, {Line(after, other)} would mean something else.";

			var known = before.Bound.Diagnostics.Where(IsError).Select(d => (d.Code, Moved(d.Span.Start))).ToHashSet();
			foreach (var error in after.Bound.Diagnostics)
				if (IsError(error) && !known.Contains((error.Code, error.Span.Start)))
					return $"With the name '{newName}', {Line(after, error.Span.Start)} would have an error: {error.Message}";
			return null;

			// Where what starts at a place of the script starts in the text made of it: of a renamed word, the new name.
			int Moved(int start)
			{
				var by = 0;
				foreach (var (place, edit) in edits)
				{
					if (place > start)
						break;
					by += Encoding.UTF8.GetByteCount(Prefix(edit));
					if (place < start)
						by += Encoding.UTF8.GetByteCount(newName) - edit.Length;
				}

				return start + by;
			}
		}

		// 'line 2', and of which file when that is another than the one asked about.
		string Line(GroupedProgram program, int at, bool capital = false)
		{
			var (path, place) = program.Tree.Source.GetPlace(at);
			return $"{(capital ? "Line" : "line")} {place.Line + 1}{(ModuleResolvers.Paths.Equals(program.InFile(at).File, asked.InFile(0).File) ? "" : $" of {path}")}";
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
}
