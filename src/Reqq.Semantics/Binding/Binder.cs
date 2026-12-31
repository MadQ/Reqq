using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// Turns a syntax tree into a <see cref="BoundProgram"/>: resolves names, works out types, makes
/// conversions explicit, folds constants and reports what is wrong.
/// </summary>
/// <remarks>
/// <para>
/// The core language, and the .NET types the host grants: their members, events and delegates,
/// generic methods, lambdas and <c>dynamic</c> values (.NET interop). What is still missing reports
/// "not supported yet" (RQ0030).
/// </para>
/// <para>
/// Order: procedures are collected first (they are hoisted); then the script's constants are bound,
/// which a parameter's default may use (BodyBinder.Constants.cs), and the signatures; then the
/// top level, in source order; then the procedures not bound yet, in source order. A procedure
/// whose return type is inferred is bound when a call first needs that type, so a variable's type
/// comes from its first assignment in that order.
/// </para>
/// </remarks>
public static class Binder
{
	/// <summary>
	/// Whether several of .NET's namespaces have a type of the name of <paramref name="type"/>, a full metadata name: a script that wrote only <c>Timer</c> may have meant either.
	/// For an editor's fix. The first call reads the names in all of .NET's assemblies.
	/// </summary>
	public static bool IsNameOfSeveral(string type) =>
		type.LastIndexOf('.') is var dot and > 0 && LoadableTypes.IsElsewhere(type[..dot], type[(dot + 1)..]);

	/// <summary>
	/// Binds <paramref name="tree"/>, with the .NET types of <paramref name="types"/> in scope
	/// (<see cref="TypeScope.SafeCore"/> when it is <see langword="null"/>). Binds even when the tree
	/// has errors, so one pass reports as much as it can. <paramref name="trace"/> makes the program able to trace, or
	/// to pause, though it has no <c>trace</c>, for a host that starts its run with a setting (<see cref="BoundProgram.Traces"/>).
	/// <paramref name="built"/>: it is bound to be built into a program, whose file the script's own is there (<see cref="Runtime.ProgramFile"/>).
	/// </summary>
	public static BoundProgram Bind(ParseResult tree, TypeScope? types = null, TraceBinding trace = TraceBinding.Default, bool built = false) => new ProgramBinder(tree, types ?? TypeScope.SafeCore, null, trace) { IsBuilt = built }.Bind();

	/// <summary>
	/// Binds the code of an <c>interpret</c> (language design §9), with <paramref name="given"/>: the
	/// variables its lists give it, which are top-level variables of the code, in the first slots, each
	/// living in a cell the run that interprets it hands over (<see cref="VariableSymbol.IsGiven"/>).
	/// <paramref name="trace"/>: <see cref="TraceBinding.Traces"/> for a run that can trace, so the code must too, as its <c>trace</c>
	/// setting is the run's; <see cref="TraceBinding.Pauses"/> for one that can pause, where the code may turn pausing on
	/// (RQ0200 elsewhere) but has no pauses of its own; <see cref="TraceBinding.Untraced"/> for a line typed at a pause, or the
	/// code of an <c>interpret</c> in one.
	/// A script that runs on the interpreter alone is bound here too, with no <paramref name="given"/>: <paramref name="code"/>
	/// says which it is, the code of an <c>interpret</c> or a script. With <paramref name="grantUses"/>, each <c>use</c> is taken
	/// for a grant of what it asks for, but not of what the host denied: for a check of a script that does not run it.
	/// <paramref name="names"/>, when there is one, gets what names were found to be, by the index of the node that owns each, for
	/// <see cref="TextClassifier.Classify"/>, <paramref name="caret"/> what there is at its place, <paramref name="word"/> what its words mean, and <paramref name="call"/> what its call may be of.
	/// <paramref name="built"/>: a built program interprets it, whose file <c>script</c> is there, as for <see cref="Bind"/>.
	/// </summary>
	public static BoundProgram BindInterpreted(ParseResult tree, TypeScope types, GivenVariables? given, TraceBinding trace = TraceBinding.Default, bool code = false, bool grantUses = false, Dictionary<int, TextKind>? names = null, CaretView? caret = null, NameView? word = null, bool built = false, CallView? call = null) =>
		new ProgramBinder(tree, grantUses ? types.ForCheck() : types, given, trace) { IsBuilt = built, IsInterpreted = code, GrantsUses = grantUses, Names = names, Caret = caret, Word = word, Call = call }.Bind();

	/// <summary>
	/// Binds <paramref name="tree"/> as <see cref="Bind"/> does, for a run that may move from the interpreter to the IL tier
	/// (<see cref="BoundProgram.MayMove"/>, language design §11, <i>Tiering</i>): every top-level variable that is shared
	/// with a procedure or a lambda (<see cref="VariableSymbol.IsHoisted"/>) lives in a cell.
	/// </summary>
	public static BoundProgram BindTiered(ParseResult tree, TypeScope? types = null, TraceBinding trace = TraceBinding.Default) => new ProgramBinder(tree, types ?? TypeScope.SafeCore, null, trace) { MayMove = true }.Bind();

	/// <summary>
	/// Binds a REPL entry (language design §13), parsed by <see cref="Parser.ParseEntry"/>, with
	/// <paramref name="given"/>: the session's variables so far, given as an <c>interpret</c>'s list gives
	/// them. Each top-level variable the entry defines lives in a cell, which the session keeps
	/// (<see cref="BoundProgram.EntryVariables"/>), and one not declared with a type may change it (<see cref="VariableSymbol.MayChangeType"/>).
	/// <paramref name="trace"/>: the session traces, or pauses, as a setting an entry makes goes on to the entries after it.
	/// </summary>
	public static BoundProgram BindEntry(ParseResult tree, TypeScope types, GivenVariables? given, TraceBinding trace = TraceBinding.Default, CaretView? caret = null, CallView? call = null) => new ProgramBinder(tree, types, given, trace) { IsEntry = true, Caret = caret, Call = call }.Bind();

	/// <summary>
	/// Whether the top-level <paramref name="clause"/> of <paramref name="tree"/> is a module's <c>main</c>, or <c>Main</c>: what the
	/// file does when it is run as a script (language design §7, <i>Script arguments</i>), which one that requires it does not get.
	/// </summary>
	public static bool IsModuleEntryPoint(ParseResult tree, SyntaxNode clause) =>
		clause.Kind == NodeKind.Procedure && tree.InModule(clause.Span.Start) && clause.Children is [{ IsMissing: false, Text: "main" or "Main" }, ..];
}

/// <summary>What a program is bound for, as to tracing (language design §7, <i>Tracing</i>), beyond what its own <c>trace</c>s ask.</summary>
public enum TraceBinding : byte
{
	/// <summary>What its <c>trace</c>s ask: it can trace if one can turn tracing on, and pause if one has a <c>?</c>.</summary>
	Default,

	/// <summary>Able to trace: its host starts the run with a setting, or it is the code of an <c>interpret</c>, which shares its run's.</summary>
	Traces,

	/// <summary>
	/// Able to pause too: its host starts the run pausing (a script), or the run it is the code of an <c>interpret</c> of can pause, so
	/// it may turn pausing on.
	/// </summary>
	Pauses,

	/// <summary>A line typed at a pause: its <c>trace</c>s set the run's setting, and pausing, but its own clauses are not traced.</summary>
	Untraced,
}

/// <summary>Where a procedure's binding stands.</summary>
enum BindState : byte { NotStarted, InProgress, Done }

/// <summary>The binder's state for the whole program: procedures, top-level variables, diagnostics.</summary>
sealed class ProgramBinder(ParseResult tree, TypeScope types, GivenVariables? given, TraceBinding trace = TraceBinding.Default)
{
	public readonly ParseResult Tree = tree;
	/// <summary>What the program may use; a <c>use</c> adds to it when everything is allowed or it <see cref="GrantsUses"/> (<see cref="BodyBinder.BindUses"/>), before anything else is bound.</summary>
	public TypeScope Types = types;

	/// <summary>Whether a <c>use</c> grants what it asks for: only for a check, which runs nothing (<see cref="Binder.BindInterpreted"/>).</summary>
	public bool GrantsUses { get; init; }

	/// <summary>What names were found to be, by their nodes (<see cref="BodyBinder.Note"/>); null when nobody asked, as for every run.</summary>
	public Dictionary<int, TextKind>? Names { get; init; }

	/// <summary>The place whose names are asked for (<see cref="BodyBinder.LookAround"/>); null when nobody asked, as for every run.</summary>
	public CaretView? Caret { get; init; }

	/// <summary>The word whose meaning is asked for, or every word (<see cref="BodyBinder.Mean"/>); null when nobody asked, as for every run.</summary>
	public NameView? Word { get; init; }

	/// <summary>The call whose methods are asked for (<see cref="BodyBinder.LookAtCall"/>); null when nobody asked, as for every run.</summary>
	public CallView? Call { get; init; }

	/// <summary>
	/// Whether the program can trace (<see cref="BoundProgram.Traces"/>): its host asked, or it has a <c>trace</c> that
	/// can turn tracing on. Not for an <c>interpret</c>: tracing must cost nothing while it is off, so its code's
	/// <c>trace</c> traces that code, and its caller's clauses only in a program that traces for a reason of its own.
	/// A line typed at a pause (<see cref="TraceBinding.Untraced"/>) has none: Rexx does not trace what is typed there.
	/// </summary>
	public readonly bool Traces = trace is TraceBinding.Traces or TraceBinding.Pauses || trace != TraceBinding.Untraced && CanTrace(tree);

	/// <summary>
	/// Whether the program keeps the trace setting as it should, though it may have no trace points: it can trace, it
	/// has an <c>interpret</c>, whose code can change the run's setting, or it is a line typed at a pause. Then its <c>trace
	/// off</c> turns that setting off, and a procedure or block lambda that may change it gives its caller's back, as in a
	/// program that traces.
	/// </summary>
	public bool KeepsTraceSetting => Traces || hasInterpret || trace == TraceBinding.Untraced;

	/// <summary>
	/// Whether a run of the program can pause (<see cref="BoundProgram.CanPause"/>): a script, or REPL entry, with a <c>trace ?</c>
	/// or whose host asks; the code of an <c>interpret</c> in such a run, or a line typed at a pause there. Only then may its
	/// <c>trace</c> turn pausing on: elsewhere, a run would have nowhere to pause, and <c>trace ?</c> is RQ0200.
	/// </summary>
	public bool CanPause => IsInterpreted ? trace is TraceBinding.Pauses or TraceBinding.Untraced : trace == TraceBinding.Pauses || hasPause;

	/// <summary>
	/// Whether this is a line typed at a pause, or the code of an <c>interpret</c> in one (<see cref="TraceBinding.Untraced"/>), which runs with the run's tracing
	/// suspended: its own bare <c>trace ?</c> toggles the suspended pausing (<see cref="TracePause.ToggleTyped"/>).
	/// </summary>
	public bool IsTypedLine => trace == TraceBinding.Untraced;

	/// <summary>
	/// Whether the program has pauses (<see cref="BoundPause"/>): one that can pause, but not the code of an <c>interpret</c>,
	/// which sees only what its lists give it, and whose clauses are not its script's.
	/// </summary>
	public bool Pauses => CanPause && !IsInterpreted;

	readonly bool hasPause = HasPause(tree);

	/// <summary>Whether the program is the code of an <c>interpret</c> (<see cref="Binder.BindInterpreted"/>).</summary>
	public bool IsInterpreted { get; init; }

	// From the syntax, as a trace off can come before the interpret is bound. It must imply BoundProgram.NeedsTracer, or
	// the trace nodes this adds read a tracer the run does not have: it does, as an interpret that is in the tree but
	// does not set Interprets (BindInterpret, not allowed) is an error, and a program with errors never runs.
	readonly bool hasInterpret = HasInterpret(tree);

	/// <summary>Whether the top level may change the trace setting (<see cref="BoundProgram.MainSetsTrace"/>).</summary>
	public bool MainSetsTrace;

	static bool HasInterpret(ParseResult tree)
	{
		foreach (var node in tree.Nodes)
			if (node.Kind == NodeKind.Interpret)
				return true;
		return false;
	}

	/// <summary>
	/// Whether the tree has a <c>trace ?</c>: its parser makes the <c>?</c> a token, the clause's first child, as it makes
	/// the <c>value</c> of <c>trace value</c>, which does not pause.
	/// </summary>
	static bool HasPause(ParseResult tree)
	{
		for (var i = 0; i < tree.Nodes.Length; i++)
			if (tree.Nodes[i].Kind == NodeKind.Trace && new SyntaxNode(tree, i).Children is [{ Kind: NodeKind.Token } first, ..] && !first.Is(Syntax.Lexing.Keyword.Value))
				return true;
		return false;
	}

	static bool CanTrace(ParseResult tree)
	{
		for (var i = 0; i < tree.Nodes.Length; i++)
			if (tree.Nodes[i].Kind == NodeKind.Trace && !IsTraceOff(new SyntaxNode(tree, i)))
				return true;
		return false;
	}

	/// <summary>Whether <paramref name="trace"/> is <c>trace off</c>, or a bare <c>trace</c>, which can only turn tracing off.</summary>
	static bool IsTraceOff(SyntaxNode trace) =>
		trace.Children is [] or [{ Kind: NodeKind.Name, IsMissing: false, Text: "off" }];

	/// <summary>Whether the program is a REPL entry (<see cref="Binder.BindEntry"/>).</summary>
	public bool IsEntry { get; init; }

	/// <summary>Whether a run of the program may move to the IL tier (<see cref="Binder.BindTiered"/>).</summary>
	public bool MayMove { get; init; }

	/// <summary>Whether it is bound to be built into a program (<see cref="Binder.Bind"/>).</summary>
	public bool IsBuilt { get; init; }
	public readonly List<Diagnostic> Diagnostics = [];
	public readonly Dictionary<string, ProcedureSymbol> Procedures = new(StringComparer.Ordinal);
	public readonly Dictionary<string, VariableSymbol> Globals = new(StringComparer.Ordinal);

	/// <summary>
	/// The names the top level declares <c>readonly</c> (language design §4), outside procedures and lambdas, found before
	/// any body is bound: a procedure's <c>expose</c> of one shares it read-only even when the procedure is bound first.
	/// </summary>
	public readonly HashSet<string> ReadOnlyGlobals = new(StringComparer.Ordinal);
	public readonly List<VariableSymbol> GlobalSlots = [];

	/// <summary>The script's top-level constants, which every body sees (language design §4, <i>Constants</i>).</summary>
	public readonly Dictionary<string, ConstantSymbol> Constants = new(StringComparer.Ordinal);

	/// <summary>The same, in source order: <see cref="BoundProgram.Constants"/>.</summary>
	public readonly List<ConstantSymbol> TopLevelConstants = [];

	/// <summary>Top-level variables the top level itself declares or assigns: what <c>expose</c> may name.</summary>
	public readonly HashSet<VariableSymbol> DefinedAtTopLevel = [];

	/// <summary>
	/// Where a procedure or a lambda reads the script's arguments as <c>args</c>, and the binder of its body: an unknown name
	/// (RQ0100) when the top level, or a body around it, has a variable of that name after all, which the body does not see
	/// without an <c>expose</c>. The script's own variables are nothing to a module, which cannot expose one.
	/// </summary>
	public readonly List<(SyntaxNode Name, BodyBinder Body)> ArgumentReads = [];

	/// <summary>Every <c>expose</c>d name, checked against <see cref="DefinedAtTopLevel"/> at the end.</summary>
	public readonly List<(VariableSymbol Variable, SyntaxNode Name)> Exposes = [];

	/// <summary>
	/// What trial binding found for a lambda and a delegate type (<see cref="BodyBinder.ProbeLambda"/>), so
	/// a lambda in a lambda is not bound again for each candidate each time the one around it is.
	/// </summary>
	public readonly Dictionary<LambdaProbe, (bool Converts, TypeSymbol? Returns)> LambdaProbes = [];

	/// <summary>
	/// Where the text has a <see cref="NodeKind.Item"/>, in order: most texts nowhere, so that asking costs nothing. And where the
	/// innermost <see cref="NodeKind.Change"/> around each is, whose value it is within that, or -1.
	/// </summary>
	int[]? items;
	int[] itemChanges = [];

	/// <summary>
	/// Whether <paramref name="node"/> has a <c>.name</c> in it that starts with its dot, the mark of a terse lambda; not one in a
	/// <c>change</c> in it, <c>f(lam x do change x when .Length &gt; 3 to "" end)</c>, which is that clause's own.
	/// </summary>
	public bool HasItem(SyntaxNode node)
	{
		if (items is null)
		{
			var found = new List<int>();
			var nodes = Tree.Nodes;
			for (var i = 0; i < nodes.Length; i++)
				if (nodes[i].Kind == NodeKind.Item)
					found.Add(i);
			items = [.. found];
			itemChanges = new int[items.Length];
			Array.Fill(itemChanges, -1);
			// In postorder an inner one comes first, and keeps what it has.
			for (var i = 0; i < nodes.Length && items.Length > 0; i++)
			{
				if (nodes[i].Kind is not (NodeKind.Change or NodeKind.Select or NodeKind.SelectValue))
					continue;
				// The value a select tests is outside it, and a select without one gives its dots nothing.
				var outside = nodes[i].Kind == NodeKind.Change ? -1 : BodyBinder.SubjectOf(new SyntaxNode(Tree, i))?.Index ?? i;
				for (var at = FirstItem(i); at < items.Length && items[at] < i; at++)
					if (itemChanges[at] < 0 && items[at] > outside)
						itemChanges[at] = i;
			}
		}

		if (items.Length == 0)
			return false;
		for (var at = FirstItem(node.Index); at < items.Length && items[at] <= node.Index; at++)
			if (itemChanges[at] < 0 || itemChanges[at] > node.Index)
				return true;
		return false;

		// The first item in the node at 'index' or after it.
		int FirstItem(int index)
		{
			var first = Array.BinarySearch(items, index - Tree[index].SubtreeSize + 1);
			return first < 0 ? ~first : first;
		}
	}

	/// <summary>
	/// The delegate each procedure was converted to, one per procedure and delegate type, held in a
	/// hidden top-level variable that <see cref="Prologue"/> fills when the program starts. One
	/// delegate, not one per conversion, so <c>timer.Elapsed -= onTick</c> removes what
	/// <c>+=</c> added, as a C# method group does (.NET interop §2, <i>Events and delegate arithmetic</i>).
	/// </summary>
	public readonly Dictionary<(ProcedureSymbol Procedure, Type Delegate), VariableSymbol> ProcedureDelegates = [];

	/// <summary>The same for the static <c>Regex</c> methods made delegates, whose lambdas give the match timeout (<c>BodyBinder.RegexDelegate</c>).</summary>
	public readonly Dictionary<(System.Reflection.MethodInfo Method, Type Delegate), VariableSymbol> RegexDelegates = [];

	/// <summary>The <c>address</c> environments the program uses, in the order their handlers reach a run (<see cref="BoundProgram.Environments"/>).</summary>
	public readonly List<string> Environments = [];

	/// <summary>The types a <c>use</c> asked for that the host did not grant: RQ0177 reported them, so their uses report nothing more.</summary>
	public readonly HashSet<Type> Requested = [];

	/// <summary>The namespaces a <c>use</c> asked for that the host did not grant as namespaces: RQ0177 reported them, so the uses of their types report nothing more.</summary>
	public readonly HashSet<string> RequestedNamespaces = [];

	/// <summary>Whether the program has an <c>interpret</c> (<see cref="BoundProgram.Interprets"/>).</summary>
	public bool Interprets;

	/// <summary>
	/// The variables each <c>interpret</c> gives its code, which the code may assign, and the file it is in:
	/// <see cref="BoundProgram.InterpretSites"/> once every type is known.
	/// </summary>
	public readonly List<(ImmutableArray<VariableSymbol> Variables, ImmutableArray<bool> Writable, string From, bool IsPause, string FromName)> InterpretSites = [];

	/// <summary>The types the script needs and the host did not grant, each with the place it was first needed at (<see cref="BoundProgram.MissingGrants"/>).</summary>
	readonly Dictionary<Type, int> missingGrants = [];

	/// <summary>Records that the script needs <paramref name="type"/>, not granted, at <paramref name="position"/>.</summary>
	public void NeedGrant(Type type, int position)
	{
		if (!missingGrants.TryGetValue(type, out var first) || position < first)
			missingGrants[type] = position;
	}

	/// <summary>Whether a type <paramref name="type"/> is nested in is a missing grant too, which would bring it.</summary>
	bool ComesWithAnother(Type type)
	{
		for (var outer = type.DeclaringType; outer is not null; outer = outer.DeclaringType)
			if (missingGrants.ContainsKey(outer))
				return true;
		return false;
	}
	/// <summary>The namespaces a <c>use</c> asked for that the host did not grant, each with its place (<see cref="BoundProgram.MissingNamespaces"/>).</summary>
	readonly Dictionary<string, int> missingNamespaces = [];

	/// <summary>Records that the script needs namespace <paramref name="ns"/>, not granted as one, at <paramref name="position"/>.</summary>
	public void NeedNamespace(string ns, int position)
	{
		if (!missingNamespaces.TryGetValue(ns, out var first) || position < first)
			missingNamespaces[ns] = position;
	}

	/// <summary>Statements the top level runs before its own: the assignments of <see cref="ProcedureDelegates"/> and <see cref="RegexDelegates"/>.</summary>
	public readonly List<BoundStatement> Prologue = [];
	readonly List<ProcedureSymbol> order = [];
	readonly Dictionary<ProcedureSymbol, BindState> states = [];

	/// <summary>For each nested procedure, the binder of the body it is declared in, which binds it with the variables it exposes.</summary>
	readonly Dictionary<ProcedureSymbol, BodyBinder> nestedIn = [];

	public BoundProgram Bind()
	{
		if (Tree.IsTooDeep)
			return Nothing([.. Tree.Diagnostics]);
		try
		{
			return BindAll();
		}
		catch (InsufficientExecutionStackException) when (tooDeep is not null)
		{
			// What was bound until here may be half made, and an error in it may be the cut's: this is the one that counts.
			return Nothing([.. Tree.Diagnostics, tooDeep.Value]);
		}
		// Reflection over a type whose signatures name a library that is not there. What the host's own lookup throws is the host's.
		catch (Exception e) when (!IsAskingHost && !Types.Libraries.IsEmpty && e is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException or System.Reflection.ReflectionTypeLoadException)
		{
			return Nothing([.. Tree.Diagnostics, LibraryLacks(e)]);
		}
	}

	/// <summary>Whether the host's <see cref="TypeScope.LibraryLookup"/> is running, or has thrown: its exceptions go to the caller (<see cref="Bind"/>).</summary>
	public bool IsAskingHost;
	/// <summary>What each <c>requires library</c> asked and was answered (<see cref="BoundProgram.LibraryLoads"/>), and the place of its name.</summary>
	public readonly List<(LibraryLoad Load, Syntax.Text.TextSpan Place)> LibraryLoads = [];

	/// <summary>What the <c>requires package</c>s asked and were answered (<see cref="BoundProgram.PackageLoad"/>), and the first one of this code's own, not of a session's earlier entries.</summary>
	public (ImmutableArray<PackageRequest> Packages, PackageAnswer Found)? PackageLoad;
	public (string Id, Syntax.Text.TextSpan Place) FirstPackage;

	/// <summary>
	/// RQ0055 for a library that something it needs is missing of, at the <c>requires library</c> of the one that refers to it, as far as that can be told;
	/// or RQ0057, where only packages can lack it.
	/// </summary>
	Diagnostic LibraryLacks(Exception e)
	{
		var missing = ((e as FileNotFoundException)?.FileName ?? (e as FileLoadException)?.FileName)?.Split(',')[0];
		if (LibraryLoads.Count == 0 && PackageLoad is not null)
			return new(DiagnosticCode.PackageNotFound, FirstPackage.Place, FirstPackage.Id, missing is not null ? $"the library '{missing}' is needed, and no package of the script's has it" : $"something it needs is missing ({e.Message.TrimEnd('.')})");
		var (load, place) = LibraryLoads.Find(l => l.Load.Found?.Assembly?.GetReferencedAssemblies().Any(r => r.Name == missing) == true) is { Load.Name: not null } found
			? found : LibraryLoads.FirstOrDefault();
		return new(DiagnosticCode.LibraryRefused, place, load.Name ?? "", missing is not null ? $"it needs the library '{missing}', which is not beside it" : $"something it needs is missing ({e.Message.TrimEnd('.')})");
	}

	/// <summary>A program that was not bound, for <paramref name="diagnostics"/>, which has the reason; it never runs.</summary>
	BoundProgram Nothing(ImmutableArray<Diagnostic> diagnostics) =>
		new(Tree, new BoundBlock(SyntaxNode.RootOf(Tree), []), [], [], diagnostics, [], []) { Types = Types, LibraryLoads = [.. LibraryLoads.Select(l => l.Load)], PackageLoad = PackageLoad };

	Diagnostic? tooDeep;

	/// <summary>
	/// Checks that there is stack left to bind <paramref name="node"/>, where the binder recurses: RQ0034 without (<see cref="Bind"/>). A tree within
	/// <see cref="Parser.MaxNesting"/> has enough on a script thread; a host may bind on a thread with a small stack of its own.
	/// </summary>
	public void EnsureStack(SyntaxNode node)
	{
		if (System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
			return;
		tooDeep = new(DiagnosticCode.NestedTooDeeply, node.Span);
		throw new InsufficientExecutionStackException();
	}

	BoundProgram BindAll()
	{
		// What an interpret gives its code: top-level variables of the code, before any of its own.
		if (given is not null)
			foreach (var (name, type, writable, declaredReadOnly, mayChangeType) in given.Variables)
			{
				var variable = new VariableSymbol(name, type, VariableKind.TopLevel, null, GlobalSlots.Count)
					{ IsGiven = true, IsCaptured = true, IsHoisted = true, IsReadOnly = !writable || declaredReadOnly, IsDeclaredReadOnly = declaredReadOnly, MayChangeType = mayChangeType };
				Globals.Add(name, variable);
				GlobalSlots.Add(variable);
				DefinedAtTopLevel.Add(variable);
			}

		var root = SyntaxNode.RootOf(Tree);
		var clauses = TopLevelClauses(root.Children);
		// Before any body: a procedure bound before the top level reaches a readonly line still shares it read-only (BindExpose).
		var nodes = Tree.Nodes;
		for (var i = nodes.Length - 1; i >= 0; i--)
			if (nodes[i].Kind is NodeKind.Procedure or NodeKind.Lambda)
				i -= nodes[i].SubtreeSize - 1;
			else if (nodes[i].Kind == NodeKind.ReadOnly)
				ReadOnlyGlobals.Add(new SyntaxNode(Tree, i).Text);
		new BodyBinder(this, null).BindLibraries(clauses);
		new BodyBinder(this, null).BindPackages(clauses);
		new BodyBinder(this, null).BindUses(clauses);
		foreach (var clause in clauses)
			if (clause.Kind == NodeKind.Procedure)
				Declare(clause);
		// The script's constants before the signatures, so a parameter's default can be one.
		new BodyBinder(this, null).BindConstants(clauses);
		foreach (var procedure in order)
			new BodyBinder(this, procedure).BindSignature();

		// A line typed at a pause is an interpret: where the host forbids one, so are pauses. One the script asks for is
		// reported at its trace (BindTrace), one the host asks for at the start, as it has no place of its own.
		if (Pauses)
		{
			Interprets = true;
			if (!Types.AllowsInterpret && !hasPause)
				Diagnostics.Add(new(DiagnosticCode.InterpretNotAllowed, default));
		}

		var main = new BodyBinder(this, null).BindTopLevel(clauses, root);
		foreach (var procedure in order)
			EnsureBound(procedure);
		if (Prologue.Count > 0)
			main = new BoundBlock(main.Syntax, [.. Prologue, .. main.Statements]);

		foreach (var (variable, name) in Exposes)
			if (!DefinedAtTopLevel.Contains(variable))
				Diagnostics.Add(new(DiagnosticCode.ExposeUnknown, name.Span, variable.Name));
		foreach (var (read, body) in ArgumentReads)
			if (body.HidesArguments(read.Text) || !Tree.InModule(read.Span.Start) && Globals.TryGetValue(read.Text, out var named) && DefinedAtTopLevel.Contains(named))
				Diagnostics.Add(new(DiagnosticCode.UndefinedName, read.Span, read.Text));
		foreach (var variable in GlobalSlots)
			variable.Type ??= TypeSymbol.Error;

		// The culture is looked up now, on the machine that compiles the script, so a name it does not know fails before the run.
		System.Globalization.CultureInfo? culture = null;
		if (Tree.Culture is { } cultureName && (culture = Cultures.Find(cultureName)) is null)
			Diagnostics.Add(new(DiagnosticCode.UnknownCulture, Tree.CultureSpan, cultureName, Cultures.InvariantOnly && cultureName.Length > 0 ? "invariant" : null));

		// What a REPL entry defines outlives it, in a cell the session keeps, as an interpret's list is.
		List<VariableSymbol>? kept = null;
		if (IsEntry)
			foreach (var variable in Globals.Values)
				if (variable is { Kind: VariableKind.TopLevel, IsGiven: false })
				{
					variable.IsCaptured = true;
					variable.IsHoisted = true;
					(kept ??= []).Add(variable);
				}

		// What a procedure or a lambda shares with the top level is in a cell, the one storage both tiers can reach (Binder.BindTiered).
		if (MayMove)
			foreach (var variable in GlobalSlots)
				if (variable.IsHoisted)
					variable.IsCaptured = true;

		// Stable: diagnostics at one place stay in the order they were found.
		Diagnostic[] all = [.. Tree.Diagnostics, .. Diagnostics.Where(Tree.Reports)];
		return new BoundProgram(Tree, main, [.. order], [.. GlobalSlots], [.. all.OrderBy(d => d.Span.Start)], [.. Environments],
			[.. missingGrants.Where(m => !ComesWithAnother(m.Key)).OrderBy(m => m.Value).Select(m => m.Key)])
		{
			MissingNamespaces = [.. missingNamespaces.OrderBy(m => m.Value).Select(m => m.Key)],
			Types = Types,
			LibraryLoads = [.. LibraryLoads.Select(l => l.Load)],
			PackageLoad = PackageLoad,
			Interprets = Interprets,
			MayMove = MayMove,
			Loops = MayMove ? MovableLoops.Find(main, [.. order]) : [],
			Traces = Traces,
			CanPause = CanPause,
			IsTypedLine = IsTypedLine,
			MainSetsTrace = MainSetsTrace,
			Culture = culture,
			EntryVariables = kept is null ? [] : [.. kept],
			Constants = [.. TopLevelConstants],
			InterpretSites = [.. InterpretSites.Select(site => new InterpretSite(site.Variables.IsEmpty ? null
				: new GivenVariables([.. site.Variables.Select((v, i) => new GivenVariable(v.Name, v.Type!, site.Writable[i], v.IsDeclaredReadOnly))]), site.From, site.IsPause, site.FromName))],
		};
	}

	/// <summary>
	/// The top-level clauses that bind (language design §7, <i>Modules</i>): all of them, but for a module's clause that
	/// a module may not hold, which is RQ0197 and does not run, and for its <c>main</c>, which is what it does when it is run as
	/// a script, and no part of one that requires it. A <c>requires</c> where none was loaded is RQ0046.
	/// </summary>
	SyntaxNode[] TopLevelClauses(SyntaxNode[] clauses)
	{
		if (!Tree.LoadedModules)
		{
			foreach (var clause in clauses)
				if (clause.Kind == NodeKind.Requires)
					Diagnostics.Add(new(DiagnosticCode.NoModuleResolver, clause.Children[^1].Span));
			return clauses;
		}

		List<SyntaxNode>? kept = null;
		for (var i = 0; i < clauses.Length; i++)
		{
			var clause = clauses[i];
			if (Binder.IsModuleEntryPoint(Tree, clause))
			{
				kept ??= [.. clauses.AsSpan(0, i)];
				continue;
			}

			if (!Tree.InModule(clause.Span.Start) || clause.Kind is NodeKind.Procedure or NodeKind.Constant or NodeKind.Use or NodeKind.Requires or NodeKind.RequiresLibrary or NodeKind.RequiresPackage
				or NodeKind.Directive or NodeKind.Skipped)
			{
				kept?.Add(clause);
				continue;
			}

			Diagnostics.Add(new(DiagnosticCode.ModuleStatement, clause.Span));
			kept ??= [.. clauses.AsSpan(0, i)];
		}

		return kept is null ? clauses : [.. kept];
	}

	/// <summary>The names RQ0198 reported: a module's code then sees the script's, as its own was not kept, so that its uses report nothing more.</summary>
	public readonly HashSet<string> InTwoFiles = [];

	/// <summary>
	/// What a second declaration of <paramref name="name"/> at <paramref name="at"/> is, when the first is at <paramref name="first"/>:
	/// in another file of the program, RQ0198, which names that file; otherwise <paramref name="sameFile"/>.
	/// </summary>
	public Diagnostic Redeclared(string name, SyntaxNode at, SyntaxNode first, DiagnosticCode sameFile)
	{
		var there = Tree.Source.GetPlace(first.Span.Start).Path;
		if (!Tree.LoadedModules || there == Tree.Source.GetPlace(at.Span.Start).Path)
			return new(sameFile, at.Span, name);
		InTwoFiles.Add(name);
		return new(DiagnosticCode.DeclaredInTwoFiles, at.Span, name, there.Length > 0 ? $"'{there}'" : IsEntry ? "the entry" : "the script");
	}

	void Declare(SyntaxNode declaration)
	{
		var name = declaration.Children[0];
		if (name.IsMissing)
			return;
		var procedure = new ProcedureSymbol(name.Text, declaration) { IsAsync = declaration.Has(Syntax.Lexing.Keyword.Async) };
		if (!Procedures.TryAdd(procedure.Name, procedure))
		{
			Diagnostics.Add(Redeclared(procedure.Name, name, Procedures[procedure.Name].Declaration.Children[0], DiagnosticCode.ProcedureAlreadyDeclared));
			return;
		}

		order.Add(procedure);
		states[procedure] = BindState.NotStarted;
	}

	/// <summary>A procedure declared in the body <paramref name="around"/> binds (language design §7, <i>Nested procedures</i>): bound on demand, as the script's are.</summary>
	public void DeclareNested(LambdaSymbol procedure, BodyBinder around)
	{
		nestedIn.Add(procedure, around);
		states[procedure] = BindState.NotStarted;
	}

	/// <summary>The binder of the body <paramref name="procedure"/>, a nested procedure, is declared in.</summary>
	public BodyBinder DeclaringBinder(LambdaSymbol procedure) => nestedIn[procedure];
	/// <summary>How many calls of <see cref="EnsureBoundAtCall"/> are inside each other.</summary>
	int boundAtCall;

	/// <summary>
	/// Binds the body of a called procedure whose type is known already, so that its uses of what it exposes are checked as of the
	/// call. Up to 200 inside each other: each binds within the one that calls it, and a script with a chain of thousands of
	/// procedures must still compile. One further down is bound with the rest, after the top level, unchecked for the order.
	/// </summary>
	public void EnsureBoundAtCall(ProcedureSymbol procedure)
	{
		if (boundAtCall >= 200)
			return;
		boundAtCall++;
		EnsureBound(procedure);
		boundAtCall--;
	}

	/// <summary>Binds a procedure's body if that has not happened yet.</summary>
	public void EnsureBound(ProcedureSymbol procedure)
	{
		if (states[procedure] != BindState.NotStarted)
			return;
		states[procedure] = BindState.InProgress;
		new BodyBinder(this, procedure, nestedIn.GetValueOrDefault(procedure)).BindProcedure();
		states[procedure] = BindState.Done;
	}

	/// <summary>
	/// The return type of <paramref name="procedure"/>, binding its body to infer it when needed.
	/// A call made while the body is being bound, before a <c>return</c> that gives a value has given the type, is
	/// <see cref="DiagnosticCode.ReturnTypeCycle"/>.
	/// </summary>
	public TypeSymbol ReturnTypeOf(ProcedureSymbol procedure, SyntaxNode call)
	{
		// An async nested procedure's 'return's are its body's (LambdaSymbol.AsyncBody).
		var returning = procedure is LambdaSymbol { AsyncBody: { } body } ? body : procedure;
		if (returning.ReturnType is { } known)
			return known;
		EnsureBound(procedure);
		if (returning.ReturnType is { } inferred)
			return inferred;

		// Its body is being bound. Without a 'return value' it returns nothing, which the text says already.
		if (!procedure.Declaration.Children.Any(ReturnsValue))
			return returning.ReturnType = TypeSymbol.Void;
		Diagnostics.Add(new(DiagnosticCode.ReturnTypeCycle, call.Span, procedure.Name));
		return TypeSymbol.Error;

		// The 'return's of a procedure or a lambda written in it are not its own.
		static bool ReturnsValue(SyntaxNode node) =>
			node.Kind == NodeKind.Return ? node.Children.Length > 0
			: node.Kind is not (NodeKind.Procedure or NodeKind.Lambda) && node.Children.Any(ReturnsValue);
	}
}
