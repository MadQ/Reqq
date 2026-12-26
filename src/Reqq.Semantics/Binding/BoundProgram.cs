using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>What <see cref="Binder.Bind"/> made of a syntax tree: the program's meaning, and what is wrong with it.</summary>
public sealed class BoundProgram
{
	internal BoundProgram(ParseResult syntax, BoundBlock main, ImmutableArray<ProcedureSymbol> procedures, ImmutableArray<VariableSymbol> variables, IReadOnlyList<Diagnostic> diagnostics, ImmutableArray<string> environments, ImmutableArray<Type> missingGrants)
	{
		MissingGrants = missingGrants;
		Environments = environments;
		Syntax = syntax;
		Main = main;
		Procedures = procedures;
		Variables = variables;
		Diagnostics = diagnostics;
	}

	/// <summary>The syntax tree it was bound from.</summary>
	public ParseResult Syntax { get; }

	/// <summary>The top level: every clause outside a procedure, in order.</summary>
	public BoundBlock Main { get; }

	/// <summary>
	/// The syntax of <see cref="Main"/>'s last statement, null for none: the place a run waits for its <c>async</c> calls at its
	/// end (<see cref="Runtime.ScriptRun.FinishCalls"/>), which both tiers give an RQ1010 there, as neither has a statement
	/// running then.
	/// </summary>
	public SyntaxNode? MainEnd => Main.Statements.IsEmpty ? null : Main.Statements[^1].Syntax;

	/// <summary>The procedures, in source order.</summary>
	public ImmutableArray<ProcedureSymbol> Procedures { get; }

	/// <summary>The top level's variables and temporaries, in slot order. Hoisted ones (<see cref="VariableSymbol.IsHoisted"/>) are among them.</summary>
	public ImmutableArray<VariableSymbol> Variables { get; }

	/// <summary>
	/// The <c>address</c> environments the program sends commands to, by name, in the order of
	/// <see cref="BoundEnvironment.Index"/>: a run is given their handlers in this order.
	/// </summary>
	public ImmutableArray<string> Environments { get; }

	/// <summary>
	/// The .NET types the script needs that its host did not grant, asked for by a <c>use</c> (RQ0177)
	/// or used (RQ0133), in source order, each once. A generic type is its definition, as a host
	/// grants it. Only what this compile found: the members of a value whose type is not granted are
	/// not bound, so a type reached through one is found once that type is granted.
	/// </summary>
	public ImmutableArray<Type> MissingGrants { get; }

	/// <summary>
	/// The namespaces a <c>use</c> asked for (RQ0177) that the host did not grant as namespaces, in source order, each
	/// once: what to pass to <c>AllowNamespace</c>. A namespace whose types were granted one by one is among them, as the
	/// script asked for the whole namespace.
	/// </summary>
	public ImmutableArray<string> MissingNamespaces { get; internal init; } = [];

	/// <summary>What the program's <c>requires library</c> clauses asked the scope's <see cref="TypeScope.LibraryLookup"/>, in order, and its answers.</summary>
	public ImmutableArray<LibraryLoad> LibraryLoads { get; internal init; } = [];

	/// <summary>The packages the program's <c>requires package</c> clauses asked the scope's <see cref="ScopePackages.Lookup"/> for, and its answer; null when it asked nothing.</summary>
	public (ImmutableArray<PackageRequest> Packages, PackageAnswer Found)? PackageLoad { get; internal init; }

	/// <summary>
	/// The .NET types the program may use: those it was bound with, and what its <c>use</c>s settled when everything is allowed
	/// (<see cref="TypeScope.AllowsEverything"/>). The code its <c>interpret</c>s run is bound with it.
	/// </summary>
	public required TypeScope Types { get; init; }

	/// <summary>Whether the program has an <c>interpret</c>, so a run of it needs something to interpret code with.</summary>
	public bool Interprets { get; internal init; }

	/// <summary>
	/// Whether a run of the program may move from the interpreter to the IL tier while it runs (language design §11,
	/// <i>Tiering</i>): <see cref="Binder.BindTiered"/>. Then every top-level variable a procedure or a lambda shares lives in a
	/// cell, the IL tier's kind on both tiers, which the compiled code takes over from the interpreter when the run moves.
	/// </summary>
	public bool MayMove { get; internal init; }

	/// <summary>
	/// In a program that may move (<see cref="MayMove"/>), the loops a run can move to the IL tier at a pass, numbered for both
	/// tiers (<see cref="MovableLoop"/>); empty in any other. Not those in the bodies of lambdas, which <see cref="Movable"/> numbers after them.
	/// </summary>
	public ImmutableArray<MovableLoop> Loops { get; internal init; } = [];

	readonly Dictionary<LambdaSymbol, MovableLambda> movableLambdas = [];

	/// <summary>How many of the loops in the bodies of lambdas have their numbers.</summary>
	int lambdaLoops;

	/// <summary>
	/// In a program that may move (<see cref="MayMove"/>), what both tiers know <paramref name="lambda"/> and its loops by. The numbers
	/// are given the first time either tier asks, as it compiles the lambda: lambdas are in expressions, and the binder also binds
	/// some on trial that it drops, so only the tiers know which there are. Safe on any thread, as one tier compiles while the other runs.
	/// </summary>
	public MovableLambda Movable(LambdaSymbol lambda)
	{
		lock (movableLambdas)
		{
			if (!movableLambdas.TryGetValue(lambda, out var movable))
			{
				movableLambdas[lambda] = movable = new(movableLambdas.Count, MovableLoops.Find(lambda, Loops.Length + lambdaLoops));
				lambdaLoops += movable.Loops.Length;
			}

			return movable;
		}
	}

	/// <summary>
	/// Whether the program can trace (language design §7, <i>Tracing</i>): it has a <c>trace</c> other than
	/// <c>trace off</c>, or its host asked for one. Only then has it trace points, and a run of it needs a
	/// <see cref="Runtime.ScriptTracer"/>. Its bodies that may change the setting (<see cref="Symbols.ProcedureSymbol.SetsTrace"/>,
	/// <see cref="MainSetsTrace"/>) always run traced; the others run a copy without tracing while the setting is off.
	/// </summary>
	public bool Traces { get; internal init; }

	/// <summary>
	/// Whether a run of the program can pause (interactive tracing, language design §7): it has a <c>trace ?</c>, or its host
	/// starts it pausing, or it is the code of an <c>interpret</c> in such a run, or a line typed at a pause. Only then may a
	/// <c>trace</c> turn pausing on. A script or REPL entry that can pause has a <see cref="BoundPause"/> in front of each
	/// clause's trace, whose variables live in cells, and it <see cref="Interprets"/>, as each line typed at a pause is code
	/// its run interprets.
	/// </summary>
	public bool CanPause { get; internal init; }

	/// <summary>
	/// Whether this is a line typed at a pause, or the code of an <c>interpret</c> in one, which runs with the run's tracing
	/// suspended (language design §7, <i>Tracing</i>): the code its own <c>interpret</c>s run is bound as such a line too, so a
	/// bare <c>trace ?</c> in it toggles the suspended pausing, as one typed directly does.
	/// </summary>
	public bool IsTypedLine { get; internal init; }

	/// <summary>Whether the top level may change the trace setting: <see cref="Symbols.ProcedureSymbol.SetsTrace"/>, for <see cref="Main"/>.</summary>
	public bool MainSetsTrace { get; internal init; }

	/// <summary>
	/// Whether a run of the program needs a <see cref="Runtime.ScriptTracer"/> from its start: it can trace, or it
	/// interprets, whose code traces with the run's setting, which the program's own <c>trace off</c> and the give-back
	/// of its procedures and lambdas then read and set (<see cref="Interprets"/>).
	/// </summary>
	public bool NeedsTracer => Traces || Interprets;

	/// <summary>
	/// The culture the program's <c>#culture</c> names (numeric model §6), which the tiers write and parse
	/// values in instead of the one the host gives the run; <see langword="null"/> without a <c>#culture</c>.
	/// It is not the thread's culture: .NET's own <c>ToString</c> and <c>Parse</c> keep the host's.
	/// </summary>
	public System.Globalization.CultureInfo? Culture { get; internal init; }

	/// <summary>
	/// What each <c>interpret</c> gives its code, by <see cref="BoundInterpret.List"/>: the host binds the
	/// code with it, and the tiers pass the index.
	/// </summary>
	public ImmutableArray<InterpretSite> InterpretSites { get; internal init; } = [];

	/// <summary>
	/// For a REPL entry (<see cref="Binder.BindEntry"/>), the top-level variables it defines, each in a cell
	/// the session keeps for the entries after it: the ones it assigns or declares first, and a session
	/// variable it declares again, which this one replaces. Empty for a script.
	/// </summary>
	public ImmutableArray<VariableSymbol> EntryVariables { get; internal init; } = [];

	/// <summary>
	/// The constants of the script's top level, in the order they are declared (language design §4,
	/// <i>Constants</i>): what a REPL session keeps of an entry's, by their text (§13).
	/// </summary>
	public ImmutableArray<ConstantSymbol> Constants { get; internal init; } = [];

	/// <summary>The problems the lexer, the parser and the binder found, in source order.</summary>
	public IReadOnlyList<Diagnostic> Diagnostics { get; }

	/// <summary>Whether any diagnostic is an error, so the program cannot run.</summary>
	public bool HasErrors
	{
		get
		{
			foreach (var d in Diagnostics)
				if (d.Severity == DiagnosticSeverity.Error)
					return true;
			return false;
		}
	}
}
