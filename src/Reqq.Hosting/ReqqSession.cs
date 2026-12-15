using System.Globalization;
using System.Text;
using Reqq.Interpreter;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>
/// A REPL session (language design §13): entries, each a piece of Reqq, run one after another and
/// share the variables and procedures they define.
/// </summary>
/// <remarks>
/// <para>
/// A variable an entry assigns at its top level is the session's: the entries after it read and
/// assign it. One assigned without a declaration is <c>dynamic</c>, so a later entry may give it a
/// value of another type; one declared with a type (<c>n as int = 1</c>) keeps that type, and a later
/// entry may declare it again with another. A procedure an entry defines can be called by the entries
/// after it, and an entry that defines it again replaces it.
/// </para>
/// <para>
/// An entry that is an expression, or a call that has a value, says the value, as <c>say</c> would.
/// An entry with compile-time errors does not run and changes nothing. A run-time error is thrown to
/// the caller, as <see cref="ReqqEngine.Run"/> throws it, and what the entry assigned before it stays.
/// <c>exit</c> ends the session (<see cref="Ended"/>), with its value in the result; <c>return</c> at the
/// top level ends only the entry.
/// </para>
/// <para>
/// Entries run on <see cref="ExecutionTier.Interpreter"/>, whatever the engine's
/// <see cref="ReqqEngine.Tier"/>, with the engine's output, culture, grants and <c>address</c>
/// environments as they are when each entry starts, on a script thread as <see cref="ReqqEngine.Run"/>
/// runs a script. A session runs one entry at a time: it is not for several threads at once.
/// </para>
/// </remarks>
public sealed class ReqqSession
{
	readonly ReqqEngine engine;

	/// <summary>The session's variables, in the order they were first defined: the order of the cells an entry gets.</summary>
	readonly List<GivenVariable> variables = [];
	readonly List<VariableCell> cells = [];

	/// <summary>The text of each procedure the entries defined, in the order they were first defined.</summary>
	readonly List<(string Name, string Text)> procedures = [];

	/// <summary>Starts a session that runs its entries with <paramref name="engine"/>'s settings.</summary>
	/// <param name="engine">The engine whose output, culture, grants and environments the entries have.</param>
	/// <exception cref="ArgumentNullException"><paramref name="engine"/> is null.</exception>
	public ReqqSession(ReqqEngine engine)
	{
		ArgumentNullException.ThrowIfNull(engine);
		this.engine = engine;
	}

	/// <summary>Whether an entry ran <c>exit</c>, which ends the session: it runs no more entries.</summary>
	public bool Ended { get; private set; }

	/// <summary>
	/// Whether <paramref name="text"/> is a whole entry, rather than one that ends inside something that
	/// goes on to another line: an open block (<c>do</c>, <c>select</c>, <c>try</c>, <c>procedure</c>, a
	/// block lambda), an open bracket, a <c>/*</c> comment, a raw string, or a <c>then</c> or <c>else</c>
	/// with nothing after it. A REPL reads another line while the entry is not whole. An entry with an
	/// error that more lines cannot fix is whole: running it reports the error.
	/// </summary>
	/// <param name="text">The lines of the entry so far.</param>
	/// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
	public bool IsComplete(string text)
	{
		ArgumentNullException.ThrowIfNull(text);
		return !Parser.ParseEntry(SourceText.From(text), abutment: true).IsIncomplete;
	}

	/// <summary>
	/// Compiles and runs <paramref name="entry"/> in the session. With compile-time errors it does not
	/// run, and the result has its diagnostics, placed in the entry. A run-time error is thrown to the
	/// caller as <see cref="ReqqEngine.Run"/> throws it.
	/// </summary>
	/// <param name="entry">The entry: one or more clauses, as a script's.</param>
	/// <returns>The diagnostics, and the value of <c>exit</c> when the entry ran it.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
	/// <exception cref="InvalidOperationException">The session has ended (<see cref="Ended"/>).</exception>
	public RunResult Run(string entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		if (Ended)
			throw new InvalidOperationException("The session has ended: an entry ran 'exit'.");

		// Read on the caller's thread: the properties as they are when the entry starts.
		var scope = engine.Scope;
		var output = engine.Output;
		var culture = engine.Culture ?? CultureInfo.CurrentCulture;

		var program = Bind(entry, scope, out var length);
		var diagnostics = ScriptDiagnostic.From(program);
		if (program.HasErrors)
			return new RunResult(diagnostics, program.MissingGrants, ran: false, exitValue: null);

		Delegate[] environments = [.. program.Environments.Select(name => scope.FindEnvironment(name)!.Value.Handler)];
		var interpret = program.Interprets ? new CodeInterpreter(engine.Interpreted, scope, program).Run : (InterpretCode?)null;
		var given = cells.ToArray();
		var made = new VariableCell?[program.Variables.Length];
		var exited = false;
		var exitValue = ReqqValue.Null;
		OnScriptThread(() =>
		{
			try
			{
				exited = ScriptInterpreter.RunEntry(program, output, culture, environments, given, made, interpret, out exitValue);
			}
			finally
			{
				// Kept after a run-time error too: what the entry assigned and defined before it stays, as in Python's REPL.
				Keep(program, made, length);
			}
		});

		Ended = exited;
		return new RunResult(diagnostics, program.MissingGrants, ran: true, exited ? exitValue.ToObject() : null);
	}

	/// <summary>
	/// Binds <paramref name="entry"/> with the session's variables and, after its own text, the
	/// procedures of earlier entries that it does not define again: bound again with each entry, so a
	/// procedure sees the session's variables as they are now. The entry's own lines keep their numbers.
	/// <paramref name="length"/> is where the entry's text ends in the program's, in UTF-8 bytes.
	/// </summary>
	BoundProgram Bind(string entry, TypeScope scope, out int length)
	{
		var own = Parser.ParseEntry(SourceText.From(entry), abutment: true);
		length = own.Source.Length;

		HashSet<string>? defined = null;
		foreach (var clause in SyntaxNode.RootOf(own).Children)
			if (clause.Kind == NodeKind.Procedure && clause.Children is [{ IsMissing: false } name, ..])
				(defined ??= new(StringComparer.Ordinal)).Add(name.Text);

		var tree = own;
		if (procedures.Count > 0)
		{
			var text = new StringBuilder(entry);
			foreach (var (name, procedure) in procedures)
				if (defined is null || !defined.Contains(name))
					text.Append('\n').Append(procedure);
			if (text.Length > entry.Length)
				tree = Parser.ParseEntry(SourceText.From(text.ToString()), abutment: true);
		}

		return Binder.BindEntry(tree, scope, variables.Count == 0 ? null : new GivenVariables([.. variables]));
	}

	/// <summary>Keeps what an entry defined: its variables' cells, from <paramref name="made"/>, and its procedures' text.</summary>
	void Keep(BoundProgram program, VariableCell?[] made, int length)
	{
		foreach (var variable in program.EntryVariables)
			if (made[variable.Slot] is { } cell)
			{
				var kept = new GivenVariable(variable.Name, variable.Type!, Writable: true);
				var at = variables.FindIndex(v => v.Name == variable.Name);
				if (at < 0)
				{
					variables.Add(kept);
					cells.Add(cell);
				}
				else
				{
					variables[at] = kept;
					cells[at] = cell;
				}
			}

		foreach (var procedure in program.Procedures)
		{
			var span = procedure.Declaration.Span;
			if (span.Start >= length)
				continue; // one an earlier entry defined, bound again
			var text = program.Syntax.Source.ToString(span);
			var at = procedures.FindIndex(p => p.Name == procedure.Name);
			if (at < 0)
				procedures.Add((procedure.Name, text));
			else
				procedures[at] = (procedure.Name, text);
		}
	}

	/// <summary>Runs <paramref name="work"/> as <see cref="ReqqEngine.Run"/> runs a script: on a script thread, with the caller's cultures.</summary>
	static void OnScriptThread(Action work)
	{
		if (OperatingSystem.IsBrowser() || OperatingSystem.IsWasi())
		{
			work();
			return;
		}

		var callerCulture = CultureInfo.CurrentCulture;
		var callerUICulture = CultureInfo.CurrentUICulture;
		ScriptThreads.Run(() =>
		{
			CultureInfo.CurrentCulture = callerCulture;
			CultureInfo.CurrentUICulture = callerUICulture;
			work();
		});
	}
}
