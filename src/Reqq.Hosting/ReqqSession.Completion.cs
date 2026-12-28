using System.Text;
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
	/// entry with the session's variables, constants and procedures: <c>xs.Where(.</c> offers those of an item of <c>xs</c>. For a <c>dynamic</c> variable of the
	/// session, those of the type of the value it holds now. A type's are its static members and the types nested in
	/// it, a namespace's the namespaces and types in it. A generic type with its type arguments, <c>(Comparer of int).</c>, has
	/// its static members, and without them, <c>Dictionary.</c>, the types nested in it, as those take their type arguments last.
	/// Where a type must stand, after an <c>as</c>, an <c>of</c> or a <c>use</c>, only types and namespaces are offered.
	/// Elsewhere, the session's variables, constants and procedures, then the keywords, then the types and namespaces the script may use;
	/// <c>default</c> is among them only where it fits, after a value. Where a <c>select</c> or a <c>change</c> goes on, <c>when</c>, <c>default</c> and <c>end</c>.
	/// </para>
	/// <para>
	/// Only what a script may use: the members of a type the host did not grant are not offered (RQ0133), nor
	/// indexers, operators, constructors and events. A variable the entry itself assigns is not offered yet, as the
	/// entry has not run; its members are after its dot, when the entry gives it a type. Nothing runs, but for a dot the entry
	/// is bound, so call it when the user asks for completion, not for every key.
	/// </para>
	/// <para>
	/// Binding the left side of a dot asks the engine's <see cref="ReqqEngine.Modules"/> for the session's modules, as an
	/// entry does (language design §7, <i>Modules</i>): an exception the resolver throws is thrown to the caller. The engine's
	/// <see cref="ReqqEngine.Libraries"/> is not asked: a library's types are known once the entry that requires it has run.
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
		// Part of a number (1e5, 0x1F, 1.5) or something no name can be: nothing to complete.
		if (word.Length > 0 && !Lexer.IsName(word))
			return new(start, word.Length, []);

		// The entry up to the word, with a name in the word's place: whether there is one to complete, the parser says.
		var before = text.AsSpan(0, start);
		var tree = Parser.ParseEntry(SourceText.From(string.Concat(before, "x")), abutment);
		var at = Encoding.UTF8.GetByteCount(before);
		var place = Completer.PlaceOf(tree, at, out var access);
		var takesDefault = false;
		if (access < 0)
			place = Completer.TryDefault(place, Parser.ParseEntry(SourceText.From(string.Concat(before, "default x")), abutment), at, out takesDefault);
		if (place == CaretPlace.None)
			return new(start, word.Length, []);

		var items = new Completer.Completions(word.ToString());
		// An entry that runs (RunAsync) keeps what it defined when it ends, on its script thread.
		lock (state)
		{
			var completer = new SessionCompleter(this);
			if (access >= 0)
				completer.Members(tree, access, place, items);
			else
				completer.Words(place, takesDefault, items);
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

	/// <summary>Completion with what the entries so far have defined.</summary>
	sealed class SessionCompleter(ReqqSession session) : Completer
	{
		protected override TypeScope Scope => session.Scope;

		protected override void OwnNames(CaretPlace place, Completions items)
		{
			foreach (var variable in session.variables.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
				items.Add(variable.Name, ScriptCompletionKind.Variable, $"{variable.Name} as {variable.Type.Name}");
			if (place == CaretPlace.Expose)
				return;
			foreach (var constant in session.constants.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
				items.Add(constant.Name, ScriptCompletionKind.Constant, FirstLine(constant.Text));
			// What the host exposes reads as a variable (language design §12).
			foreach (var (name, (type, _)) in Scope.ExposedNames.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
				items.Add(name, ScriptCompletionKind.Variable, $"{name} as {TypeSymbol.From(type.IsVisible ? type : Scope.Seen(type)).Name}, exposed by the host");
			foreach (var procedure in session.procedures.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
				items.Add(procedure.Name, ScriptCompletionKind.Procedure, FirstLine(procedure.Text));
			foreach (var (name, procedure, text) in session.moduleDeclarations.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
				items.Add(name, procedure ? ScriptCompletionKind.Procedure : ScriptCompletionKind.Constant, FirstLine(text));
		}

		/// <summary>
		/// Its type where it stands in the entry, so that a lambda's parameter and the item of a terse one have the type the call around
		/// them gives. Else bound as an entry of its own with the session's variables, as it can be a whole one where the entry is not yet;
		/// for a <c>dynamic</c> variable of the session, the type of the value it holds.
		/// </summary>
		protected override TypeSymbol? ValueType(SyntaxNode target, SyntaxNode inner, out bool isDynamic)
		{
			isDynamic = false;
			var caret = new CaretView(target.Tree.Source.Length, target.Index);
			// Without the libraries the entry itself requires: to look for one can load it, or tell a user it needs allowing, for an entry not yet entered.
			session.Bind(target.Tree, Scope.WithLibraryLookup(null).WithPackageLookup(null), echo: true, trace: TraceBinding.Default, session.engine.Modules, out _, out _, caret);
			if (caret.Value is { Kind: TypeKind.Clr } known)
				return known;

			var own = Parser.ParseEntry(SourceText.From(target.Tree.Source.ToString(target.Span)), session.abutment, isChecked: session.isChecked);
			if (own.IsIncomplete || own.Diagnostics.Count > 0)
				return null;
			var program = session.Bind(own, Scope, echo: true, trace: TraceBinding.Default, session.engine.Modules, out _, out _);
			if (program.HasErrors || program.Main.Statements is not [BoundSay { IsEcho: true, Value: { } value }, ..])
				return null;

			var type = value.Type;
			if (type.Kind == TypeKind.Clr)
				return type;
			if (type.Kind == TypeKind.Dynamic && inner.Kind == NodeKind.Name && session.variables.FindIndex(v => v.Name == inner.Text) is var at and >= 0)
			{
				isDynamic = true;
				return session.cells[at].Load().ToObject()?.GetType() is { } held ? TypeSymbol.From(held) : null;
			}
			return null;
		}

		protected override Type? ConstructedType(SyntaxNode target)
		{
			var name = "completed";
			while (session.variables.Exists(v => v.Name == name) || session.constants.Exists(c => c.Name == name) || session.procedures.Exists(p => p.Name == name)
				|| session.moduleDeclarations.Any(d => d.Name == name) || Scope.ExposedNames.Any(e => e.Key == name))
				name += "_";
			var own = Parser.ParseEntry(SourceText.From($"{name} as {target.Tree.Source.ToString(target.Span)}"), session.abutment, isChecked: session.isChecked);
			if (own.IsIncomplete || own.Diagnostics.Count > 0)
				return null;
			var program = session.Bind(own, Scope, echo: true, trace: TraceBinding.Default, session.engine.Modules, out _, out _);
			if (program.HasErrors)
				return null;
			foreach (var variable in program.Variables)
				if (variable.Name == name)
					return variable.Type is { Kind: TypeKind.Clr } type ? type.ClrType : null;
			return null;
		}
	}
}
