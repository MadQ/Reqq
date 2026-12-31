using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Reqq.Interpreter;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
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
/// assign it. One assigned without a declaration has the type of its value, and a later entry may give it a
/// value of another type (an <c>object</c> says nothing about what it is, so that one is <c>dynamic</c>); one declared with a type (<c>n as int = 1</c>) keeps that type, and a later
/// entry may declare it again with another. A procedure an entry defines can be called by the entries
/// after it, and an entry that defines it again replaces it. A compile-time error in such a procedure,
/// or a run-time error in it, is placed in it: <c>&lt;procedure q&gt;(2,5)</c>.
/// </para>
/// <para>
/// <c>#abutment</c>, <c>#checked</c> and <c>#culture</c>, first in an entry, set the mode for that entry
/// and the ones after it, until another entry sets it again; <c>#warn</c> does too, from its line on. A procedure keeps the <c>#abutment</c>,
/// <c>#checked</c> and <c>#warn</c> settings it was defined under; the culture is the run's, so it formats in the
/// culture of the entry that calls it.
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
/// runs a script. Once an entry has run <c>#culture</c>, the entries after it write in that culture
/// rather than <see cref="ReqqEngine.Culture"/>, until another entry's <c>#culture</c> names another. A session runs one entry at a time: starting another while one runs, from another thread or by not awaiting
/// <see cref="RunAsync(string, CancellationToken)"/>, is <see cref="InvalidOperationException"/>.
/// </para>
/// </remarks>
public sealed partial class ReqqSession
{
	readonly ReqqEngine engine;

	/// <summary>The session's variables, in the order they were first defined: the order of the cells an entry gets.</summary>
	readonly List<GivenVariable> variables = [];
	readonly List<VariableCell> cells = [];

	/// <summary>The text of each procedure the entries defined, in the order they were first defined, with the <c>#abutment</c> and <c>#checked</c> modes of the entry that defined it.</summary>
	// File: the full path of the loaded script it is from, which its 'script.path' stays; null for one typed at the prompt. From: that path as it was given, which the
	// 'requires' of the code it interprets count from; empty for one typed at the prompt. Off: the warnings that were off where it was defined.
	readonly List<(string Name, string Text, bool Abutment, bool Checked, string? File, string From, ImmutableHashSet<DiagnosticCode> Off)> procedures = [];

	/// <summary>The text of each constant the entries defined at their top level, kept as <see cref="procedures"/> are (language design §13).</summary>
	readonly List<(string Name, string Text, bool Abutment, bool Checked, ImmutableHashSet<DiagnosticCode> Off)> constants = [];

	/// <summary>
	/// The <c>requires</c> of the entries so far, by the name and the path they were asked from, in the order they were
	/// first made: asked again with each entry, so the modules stay loaded, and an edited one is read again (language
	/// design §7, <i>Modules</i>). One the resolver does not find is left out of that entry and asked for again with the
	/// next: a file an editor holds while it saves, or one moved away and back, is not lost to the session.
	/// </summary>
	readonly List<(string Name, string RequiredBy)> modules = [];

	/// <summary>What the modules of the last entry declared, none when it loaded none, for completion: each name, whether it is a procedure, and its text.</summary>
	List<(string Name, bool Procedure, string Text)> moduleDeclarations = [];

	/// <summary>
	/// Every name a module of an earlier entry declared. An entry can define one only while the module is not found, as
	/// it is RQ0198 while the module is loaded; when the module is found again and replaces the definition, that is the
	/// warning RQ9004, as nothing in the entry asked for it.
	/// </summary>
	readonly HashSet<string> moduleNames = new(StringComparer.Ordinal);

	/// <summary>The session's <c>#abutment</c> mode: the last an entry that compiled set, on until one does.</summary>
	bool abutment = true;

	/// <summary>The session's <c>#checked</c> mode, kept as <see cref="abutment"/> is.</summary>
	bool isChecked = true;

	/// <summary>The warnings the session has off (<c>#warn</c>), kept as <see cref="abutment"/> is.</summary>
	ImmutableHashSet<DiagnosticCode> warningsOff = WarningSettings.Default;

	/// <summary>The culture the last entry with a <c>#culture</c> named, for it and the entries after it; null, for the engine's, until one does.</summary>
	CultureInfo? culture;

	/// <summary>
	/// What stops the entry that runs, shared by all of them: a lambda an earlier entry made runs in that
	/// entry's run, which has ended, so with an entry's own it could not be stopped from the entry that calls it.
	/// </summary>
	readonly RunCancellation cancellation = new();

	/// <summary>The session's trace setting: the engine's when it starts, then the last an entry left (language design §7, <i>Tracing</i>).</summary>
	TraceSetting trace;

	/// <summary>Whether the session's entries pause (interactive tracing): the engine's <see cref="ReqqEngine.TracePauses"/>, then as the last entry left it, as <see cref="trace"/>.</summary>
	bool pauses;

	/// <summary>Whether a pause of an entry has said what the keys do (<see cref="ScriptTracer.Introduced"/>): once a session.</summary>
	bool introduced;

	/// <summary>
	/// Held while <see cref="Keep"/> changes what the session holds and while <see cref="Complete"/> reads it: with
	/// <see cref="RunAsync(string, CancellationToken)"/>, a host's thread is free to ask for completions while an entry runs,
	/// and the entry keeps what it defined on the script thread when it ends. Entries need no more, one running at a time.
	/// </summary>
	readonly Lock state = new();

	/// <summary>
	/// What the last entry with a <c>use</c> could use, when the engine allows everything (<see cref="ReqqEngine.AllowEverything"/>)
	/// or the entry named a type of a library; null before one. What a <c>use</c> settles is the session's, as the grant it stands for would be.
	/// </summary>
	TypeScope? used;

	/// <summary>The engine's grants, environments and switches as they are now, with the types the entries so far named in a <c>use</c>.</summary>
	TypeScope Scope
	{
		get
		{
			var scope = engine.Scope;
			var folder = Folder;
			if (Volatile.Read(ref used) is { } more)
				return (scope.AllowsEverything ? scope.With(more.Granted) : scope).WithLibrariesOf(more).WithPackageLookup(engine.PackagesAfter(Volatile.Read(ref packages))).WithLibraryLookup(From(folder, scope.LibraryLookup));
			if (Volatile.Read(ref first) is var (of, at, known) && of == scope && at == folder)
				return known;
			var own = scope.WithPackageLookup(engine.PackagesAfter(null)).WithLibraryLookup(From(folder, scope.LibraryLookup));
			Volatile.Write(ref first, Tuple.Create(scope, folder, own));
			return own;
		}
	}

	/// <summary><paramref name="lookup"/>, asked from <paramref name="folder"/> where an entry asks, which has no file.</summary>
	static LibraryLookup? From(string folder, LibraryLookup? lookup) =>
		lookup is null || folder.Length == 0 ? lookup : (name, requiredBy) => lookup(name, requiredBy.Length == 0 ? folder : requiredBy);

	/// <summary><paramref name="resolver"/>, asked in the same way.</summary>
	static ModuleResolver? From(string folder, ModuleResolver? resolver) =>
		resolver is null || folder.Length == 0 ? resolver : (name, requiredBy) => resolver(name, requiredBy.Length == 0 ? folder : requiredBy);

	/// <summary>The engine's scope, the <see cref="Folder"/> and the session's scope of them, while <see cref="used"/> is null: one object for all entries, as it keeps what they look up in it.</summary>
	Tuple<TypeScope, string, TypeScope>? first;

	/// <summary>The packages the entries so far required; null for none.</summary>
	SessionPackages? packages;

	/// <summary>1 while an entry runs (<see cref="Enter"/>).</summary>
	int running;

	/// <summary>Starts a session that runs its entries with <paramref name="engine"/>'s settings.</summary>
	/// <param name="engine">The engine whose output, culture, grants and environments the entries have.</param>
	/// <exception cref="ArgumentNullException"><paramref name="engine"/> is null.</exception>
	public ReqqSession(ReqqEngine engine)
	{
		ArgumentNullException.ThrowIfNull(engine);
		this.engine = engine;
		trace = engine.Trace.ToSetting();
		pauses = engine.TracePauses;
	}

	/// <summary>
	/// The folder the <c>requires</c> of the entries that follow count from, and those of the code they <c>interpret</c>, for a REPL whose user
	/// can go to another: a full path. Empty, the default, for the one the engine's resolvers were made for.
	/// </summary>
	/// <remarks>
	/// An entry has no file, so a <see cref="ModuleResolver"/> and a <see cref="LibraryResolver"/> are given an empty <c>requiredBy</c> for it. With a folder set they are given
	/// that, with a separator at its end, which those of <see cref="ModuleResolvers"/> and <see cref="LibraryResolvers"/> take as a file in it. A module that an entry required
	/// before is asked for again from the folder that entry had. The packages are the engine's to find, wherever this is, and a script that
	/// <see cref="RunScript"/> runs has its path: give a full one.
	/// </remarks>
	/// <exception cref="ArgumentNullException">The value is null.</exception>
	/// <exception cref="ArgumentException">The value is neither empty nor a full path.</exception>
	public string Folder
	{
		get;
		set
		{
			ArgumentNullException.ThrowIfNull(value);
			if (value.Length > 0 && !Path.IsPathFullyQualified(value))
				throw new ArgumentException($"'{value}' is not the full path of a folder.", nameof(value));
			field = value.Length == 0 || Path.EndsInDirectorySeparator(value) ? value : value + Path.DirectorySeparatorChar;
		}
	} = "";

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
		var entry = Parser.ParseEntry(SourceText.From(text), abutment);
		if (entry.IsIncomplete)
			return false;
		// 'x = select': its 'when's come on the next lines. The parser takes the word alone for a name, which it is only where a variable has it.
		var tokens = entry.Lex.Tokens;
		var last = tokens.Length - 1;
		while (last > 0 && tokens[last].Kind is TokenKind.EndOfFile or TokenKind.EndOfClause)
			last--;
		if (last < 1 || tokens[last].Keyword != Keyword.Select || (tokens[last].Flags & TokenFlags.KeywordCaseMismatch) != 0)
			return true;
		// Not where it can only be a name: 'end select', 'leave select', 'parse pull select'.
		if (tokens[last - 1] is { Kind: TokenKind.Dot } or { Keyword: Keyword.End or Keyword.Leave or Keyword.Iterate or Keyword.Jump or Keyword.Call or Keyword.As })
			return true;
		for (var i = last - 1; i >= 0 && tokens[i].Kind != TokenKind.EndOfClause; i--)
			if (tokens[i].Keyword is Keyword.Parse or Keyword.Expose or Keyword.Using)
				return true;
		// Nor where the entry itself makes the variable.
		for (var i = 0; i < last; i++)
			if (tokens[i].Keyword == Keyword.Select && tokens[i + 1].Kind == TokenKind.Equals)
				return true;
		return variables.Exists(v => v.Name == "select");
	}

	/// <summary>
	/// The pieces of <paramref name="text"/> and what each is, in order, for a REPL to color the entry as it is
	/// typed (language design §13): keywords, names, types, numbers, strings, comments, directives and operators.
	/// Blanks and punctuation are left out.
	/// </summary>
	/// <remarks>
	/// From the parser, as the entry would be read now: a word is a <see cref="ScriptTextKind.Keyword"/> only where
	/// the parser reads it as one, as Reqq's keywords are not reserved, and a name is a
	/// <see cref="ScriptTextKind.Type"/> only in a type's place. The text need not be a whole entry, nor one without
	/// errors. Nothing is bound or run, so it is cheap enough for every key.
	/// </remarks>
	/// <param name="text">The lines of the entry so far.</param>
	/// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
	public IReadOnlyList<ScriptTextSpan> Classify(string text)
	{
		ArgumentNullException.ThrowIfNull(text);
		var pieces = TextClassifier.Classify(Parser.ParseEntry(SourceText.From(text), abutment));
		return ScriptTextSpan.From(pieces, pieces.Count);
	}

	/// <summary>
	/// The groups of <paramref name="text"/>'s conditions that nothing but the rule that <c>and</c> binds tighter than <c>or</c>
	/// shows, in order, for a REPL to mark as the entry is typed (language design §13): each <c>and</c> that is a side of an
	/// <c>or</c> without brackets. <c>a is &gt;= 2 and &lt; 10 or &gt; 22 and &lt; 30</c> has two, <c>a and b</c> and
	/// <c>(a and b) or c</c> none.
	/// </summary>
	/// <remarks>From the parser alone, as <see cref="Classify"/>. A group inside another comes after it.</remarks>
	/// <param name="text">The lines of the entry so far.</param>
	/// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
	public IReadOnlyList<ScriptTextGroup> Groups(string text)
	{
		ArgumentNullException.ThrowIfNull(text);
		return [.. TextClassifier.Groups(Parser.ParseEntry(SourceText.From(text), abutment)).Select(group => new ScriptTextGroup(group.Start, group.Length, group.Depth))];
	}

	/// <summary>
	/// Compiles and runs <paramref name="entry"/> in the session. With compile-time errors it does not
	/// run, and the result has its diagnostics, placed in the entry. A run-time error is thrown to the
	/// caller as <see cref="ReqqEngine.Run"/> throws it.
	/// </summary>
	/// <param name="entry">The entry: one or more clauses, as a script's.</param>
	/// <param name="cancellationToken">
	/// Stops the entry as <see cref="ReqqEngine.Run"/>'s token stops a script, a lambda an earlier entry
	/// made included when this entry calls it. What it assigned and defined before it stopped is kept, as
	/// after a run-time error, and the session goes on.
	/// </param>
	/// <returns>The diagnostics, and the value of <c>exit</c> when the entry ran it.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
	/// <exception cref="InvalidOperationException">The session has ended (<see cref="Ended"/>), or an entry is still running.</exception>
	/// <exception cref="ReqqCanceledException"><paramref name="cancellationToken"/> stopped the entry (RQ1010).</exception>
	public RunResult Run(string entry, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entry);
		return Run(Parser.ParseEntry(SourceText.From(entry), abutment, isChecked: isChecked, warnings: [(0, warningsOff)]), script: false, cancellationToken);
	}

	/// <summary>
	/// Compiles and runs the script <paramref name="text"/> in the session, as a REPL's <c>#load</c> does:
	/// as an entry, so that its variables and procedures are the session's afterwards. Otherwise it is a script: an
	/// expression alone is an error (RQ0022) rather than an echo, its places name
	/// <paramref name="path"/>, its directives are its own and do not change the session's, and its
	/// <c>exit</c> ends the script, not the session.
	/// </summary>
	/// <param name="text">The script's text.</param>
	/// <param name="path">The script's path, for its places.</param>
	/// <param name="cancellationToken">Stops the script as <see cref="Run(string, CancellationToken)"/>'s token stops an entry.</param>
	/// <returns>The diagnostics, and the value of the script's <c>exit</c> when it ran one.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="InvalidOperationException">The session has ended (<see cref="Ended"/>), or an entry is still running.</exception>
	/// <exception cref="ReqqCanceledException"><paramref name="cancellationToken"/> stopped the script (RQ1010).</exception>
	public RunResult RunScript(string text, string path, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(text);
		ArgumentNullException.ThrowIfNull(path);
		return Run(Parser.ParseEntry(SourceText.From(text, path), abutment: true, echo: false), script: true, cancellationToken);
	}

	/// <summary>
	/// Compiles and runs <paramref name="entry"/> as <see cref="Run(string, CancellationToken)"/> does, without blocking the
	/// calling thread, as <see cref="ReqqEngine.RunAsync"/> runs a script: the task completes when the entry has run, and holds
	/// what <see cref="Run(string, CancellationToken)"/> would throw. The entry is bound before this method returns, with the
	/// engine's properties as they are then.
	/// </summary>
	/// <remarks>
	/// Await it before the next entry: a session runs one entry at a time, and starting another while one runs is
	/// <see cref="InvalidOperationException"/>. A cancelled entry gives a cancelled task, whose <see cref="ReqqCanceledException"/>
	/// awaiting it throws.
	/// </remarks>
	/// <param name="entry">The entry: one or more clauses, as a script's.</param>
	/// <param name="cancellationToken">Stops the entry, as for <see cref="Run(string, CancellationToken)"/>.</param>
	/// <returns>The diagnostics, and the value of <c>exit</c> when the entry ran it.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
	/// <exception cref="InvalidOperationException">The session has ended (<see cref="Ended"/>), or an entry is still running.</exception>
	public Task<RunResult> RunAsync(string entry, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entry);
		return RunAsync(Parser.ParseEntry(SourceText.From(entry), abutment, isChecked: isChecked, warnings: [(0, warningsOff)]), script: false, cancellationToken);
	}

	/// <summary>
	/// Compiles and runs the script <paramref name="text"/> in the session as <see cref="RunScript"/> does, without blocking the
	/// calling thread, as <see cref="RunAsync(string, CancellationToken)"/> runs an entry.
	/// </summary>
	/// <param name="text">The script's text.</param>
	/// <param name="path">The script's path, for its places.</param>
	/// <param name="cancellationToken">Stops the script, as for <see cref="RunScript"/>.</param>
	/// <returns>The diagnostics, and the value of the script's <c>exit</c> when it ran one.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="InvalidOperationException">The session has ended (<see cref="Ended"/>), or an entry is still running.</exception>
	public Task<RunResult> RunScriptAsync(string text, string path, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(text);
		ArgumentNullException.ThrowIfNull(path);
		return RunAsync(Parser.ParseEntry(SourceText.From(text, path), abutment: true, echo: false), script: true, cancellationToken);
	}

	/// <summary>Runs <paramref name="own"/>, an entry, or a script when <paramref name="script"/> is set (<see cref="RunScript"/>).</summary>
	RunResult Run(ParseResult own, bool script, CancellationToken cancellationToken)
	{
		Enter();
		try
		{
			var run = Prepare(own, script, cancellationToken, out var here);
			if (here)
				return run();

			RunResult? result = null;
			Programs.ScriptThreads.Run(() => result = run());
			return result!;
		}
		finally
		{
			Leave();
		}
	}

	/// <summary>Runs <paramref name="own"/> as <see cref="Run(ParseResult, bool, CancellationToken)"/> does, without blocking the calling thread.</summary>
	Task<RunResult> RunAsync(ParseResult own, bool script, CancellationToken cancellationToken)
	{
		Enter();
		Func<RunResult> run;
		bool here;
		try
		{
			run = Prepare(own, script, cancellationToken, out here);
		}
		catch (Exception e) when (!Ended)
		{
			// Binding failed, as when the host's module resolver throws: held in the task, as RunAsync of the engine holds
			// it, which binds on the script thread. Only an ended session (or a running entry, above) is thrown at once.
			// Rethrown through Awaited, so its builder gives the task the engine's state too: cancelled for an
			// OperationCanceledException, with the exception kept; and Leaving releases the entry.
			var failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
			run = () =>
			{
				failure.Throw();
				return null!;
			};
			here = true;
		}
		catch
		{
			Leave();
			throw;
		}

		return Leaving(ReqqEngine.Awaited(run, here));

		async Task<RunResult> Leaving(Task<RunResult> running)
		{
			try
			{
				return await running.ConfigureAwait(false);
			}
			finally
			{
				Leave();
			}
		}
	}

	/// <summary>
	/// Marks an entry as running: a second while one runs is <see cref="InvalidOperationException"/>, as the entries share
	/// their variables and what stops them, which one entry at a time can use. <see cref="RunAsync(string, CancellationToken)"/>
	/// makes a second easy to start by mistake, by not awaiting the first.
	/// </summary>
	void Enter()
	{
		if (Interlocked.Exchange(ref running, 1) != 0)
			throw new InvalidOperationException("An entry of the session is still running: a session runs one entry at a time.");
	}

	/// <summary>Marks the entry as done (<see cref="Enter"/>).</summary>
	void Leave() => Volatile.Write(ref running, 0);

	/// <summary>
	/// Binds <paramref name="own"/> on the caller's thread, with the engine's properties as they are now, and gives the work
	/// that runs it: on a script thread, with the caller's cultures; or, when <paramref name="here"/> is set, on the caller's
	/// own, as in a browser or under WASI (or with <see cref="ReqqEngine.ScriptThreads"/> false), and for an entry that does not
	/// run, whose work gives its diagnostics.
	/// </summary>
	Func<RunResult> Prepare(ParseResult own, bool script, CancellationToken cancellationToken, out bool here)
	{
		here = true;
		if (Ended)
			throw new InvalidOperationException("The session has ended: an entry ran 'exit'.");

		// Read on the caller's thread: the properties as they are when the entry starts.
		var scope = Scope;
		var folder = Folder;
		var output = engine.Output;
		var errors = engine.ErrorOutput;
		var input = engine.Input;
		var traceOutput = engine.TraceOutput ?? output;
		var warned = engine.Warned;
		var dropped = engine.AsyncErrorDropped;
		// An entry's own #culture is applied by the run, over the session's.
		var culture = this.culture ?? engine.Culture ?? CultureInfo.CurrentCulture;

		if (own.IsIncomplete)
		{
			// Input that ended inside the entry: what it leaves open is the error. Binding it would add errors for
			// the procedures of earlier entries it calls, which cannot be appended inside an open block.
			var incomplete = new RunResult(ScriptDiagnostic.From(own.Diagnostics, own.Source, own), [], ran: false, exitValue: null);
			return () => incomplete;
		}

		var program = Bind(own, scope, echo: !script, trace: ScriptTraces.Binding(trace, pauses), engine.Modules, out var loads, out var replaced);
		var length = own.Source.Length;
		// A script's #abutment, #checked and #warn are its own: the session's modes stay.
		var mode = (own.Abutment, own.IsChecked);
		var sessionMode = script ? (abutment, isChecked) : mode;
		var sessionOff = script ? warningsOff : own.WarningsOffAt(length);
		var diagnostics = replaced.Length == 0 ? ScriptDiagnostic.From(program) : [.. ScriptDiagnostic.From(program), .. replaced];
		if (program.HasErrors)
		{
			var refused = new RunResult(diagnostics, program.MissingGrants, ran: false, exitValue: null) { MissingNamespaces = program.MissingNamespaces };
			return () => refused;
		}

		Delegate[] environments = [.. program.Environments.Select(name => scope.FindEnvironment(name)!.Value.Handler)];
		// From no file where an interpret has none: a procedure typed at the prompt that a loaded script calls, which is not in that script.
		var interpret = program.Interprets ? new CodeInterpreter(engine.Interpreted, program.Types, program.InterpretSites, program.CanPause, program.IsTypedLine, From(folder, engine.InterpretModules ?? engine.Modules), "", "").Run : (InterpretCode?)null;
		var given = cells.ToArray();
		// One for an entry that interprets too, so the setting its code makes carries on, as the entry's own would.
		var tracer = ScriptTraces.Tracer(program, traceOutput, culture, trace, pauses, input);
		if (tracer is not null)
			tracer.Introduced = introduced;
		var made = new VariableCell?[program.Variables.Length];
		var callerCulture = CultureInfo.CurrentCulture;
		var callerUICulture = CultureInfo.CurrentUICulture;
		here = !engine.ScriptThreads || ReqqEngine.NoThreadsHere;
		var onScriptThread = !here;
		var threads = ReqqEngine.AsyncCallThreads(here, engine.AsyncCallLimit);
		return () =>
		{
			if (onScriptThread)
			{
				CultureInfo.CurrentCulture = callerCulture;
				CultureInfo.CurrentUICulture = callerUICulture;
			}

			if (diagnostics.Count > 0)
				warned?.Invoke(diagnostics);

			var required = (SessionPackages?)program.PackageLoad?.Found.Source;
			required?.Context.Join();
			var exited = false;
			var exitValue = ReqqValue.Null;
			try
			{
				exited = Programs.AsyncErrors.Telling(dropped, drop => ScriptInterpreter.RunEntry(program, output, culture, environments, given, made, interpret, cancellation, tracer, cancellationToken, input, errors, threads, drop, out exitValue));
			}
			finally
			{
				// Kept after a run-time error too: what the entry assigned and defined before it stays, as in Python's REPL.
				lock (state)
					Keep(program, made, length, mode, sessionMode, sessionOff, loads, folder);
				if (required is not null)
					Volatile.Write(ref packages, required);
				if (program.Types != scope)
					used = program.Types;
				if (!script && program.Culture is { } entryCulture)
					this.culture = entryCulture;
				// An entry's setting carries on to the entries after it; a script's is its own, as its directives are.
				if (!script && tracer is not null)
					(trace, pauses) = (tracer.Setting, tracer.Pauses);
				if (tracer is not null)
					introduced |= tracer.Introduced;
			}

			// A script's exit ends the script.
			Ended = exited && !script;
			return new RunResult(diagnostics, program.MissingGrants, ran: true, exited ? exitValue.ToObject() : null) { MissingNamespaces = program.MissingNamespaces };
		};
	}

	/// <summary>
	/// Binds the entry <paramref name="own"/>, which is whole, with the session's variables and, after its own text, the
	/// procedures of earlier entries that it does not define again: bound again with each entry, so a
	/// procedure sees the session's variables as they are now. Each is parsed in the <c>#abutment</c>
	/// and <c>#checked</c> modes it was defined in, and its places are its own (<c>&lt;procedure q&gt;(2,5)</c>), so the entry's
	/// lines keep their numbers and a procedure's are counted in it. An expression alone is an echo unless
	/// <paramref name="echo"/> is false, for a script. The modules of earlier entries and the entry's own <c>requires</c> are
	/// loaded by <paramref name="resolver"/> after all that, each whole, with its own path (language design §7, <i>Modules</i>);
	/// <paramref name="loads"/> is what it was asked; <paramref name="replaced"/> the warnings RQ9004, for what an entry
	/// defined while a module was not found and the module, found again, replaces.
	/// </summary>
	BoundProgram Bind(ParseResult own, TypeScope scope, bool echo, TraceBinding trace, ModuleResolver? resolver, out ModuleLoad[] loads, out ScriptDiagnostic[] replaced, CaretView? caret = null, CallView? call = null)
	{
		replaced = [];
		var entry = own.Source.ToString();
		var entryPath = own.Source.Path;
		var folder = Folder;
		var length = own.Source.Length;
		var mode = own.Abutment;

		HashSet<string>? defined = null;
		var requires = false;
		foreach (var clause in SyntaxNode.RootOf(own).Children)
			if (clause.Kind == NodeKind.Procedure && clause.Children is [{ IsMissing: false } name, ..])
				(defined ??= new(StringComparer.Ordinal)).Add(name.Text);
			else if (clause.Kind == NodeKind.Requires)
				requires = true;

		var tree = own;
		ModuleLoad[] asked = [];
		if (procedures.Count > 0 || constants.Count > 0 || modules.Count > 0 || requires
			// A file loaded may read its own path, which the loader knows.
			|| entryPath.Length > 0)
		{
			ModuleLookup? lookup = resolver is null ? null : (name, requiredBy) => resolver(name, requiredBy) is { } module ? new ModuleText(module.Path, module.Source, module.Refused) : null;
			// One the entry declares again, as a constant or a variable, is replaced (§13), so not appended.
			var declared = constants.Count > 0 ? Declared(own) : null;
			tree = Parse(null);
			// A module replaces what earlier entries defined of its names (§7): bound again without them. Only the entry that
			// loads it, or the first after an edit that gave it a name, parses twice; Keep then forgets them.
			if (tree.LoadedModules && ModuleNames(tree) is { } names
				&& (procedures.Exists(p => names.Contains(p.Name)) || constants.Exists(c => names.Contains(c.Name))))
			{
				tree = Parse(names);
				// The modules the entry's own requires found: asked for, so what they replace is no surprise. The loader asks
				// the kept ones first, then the entry's.
				HashSet<string>? required = null;
				foreach (var (_, requiredBy, found) in asked.AsSpan(Math.Min(modules.Count, asked.Length)))
					if (found is { } module && requiredBy == (entryPath.Length > 0 ? entryPath : folder))
						(required ??= new(StringComparer.Ordinal)).Add(module.Path);
				replaced = Replaced(tree, names, defined, declared, required);
			}

			ParseResult Parse(HashSet<string>? replaced)
			{
				var text = new StringBuilder(entry);
				var bytes = length;
				var parts = new List<(int Start, string Path)>();
				var modes = new List<(int Start, bool Abutment, bool Checked)>();
				var warnings = new List<(int Start, ImmutableHashSet<DiagnosticCode> Off)> { (0, own.WarningsOffAt(0)) };
				// The kept constants before the procedures, in the order they were defined. Each is a part of its own, so a
				// constant of the entry or a later one can use it though it is placed below (BodyBinder.KeptConstantBelow).
				foreach (var (name, constant, constantMode, constantChecked, off) in constants)
					if ((declared is null || !declared.Contains(name)) && (replaced is null || !replaced.Contains(name)))
						Append($"<constant {name}>", constant, constantMode, constantChecked, off);
				foreach (var (name, procedure, procedureMode, procedureChecked, _, _, off) in procedures)
					if ((defined is null || !defined.Contains(name)) && (replaced is null || !replaced.Contains(name)))
						Append($"<procedure {name}>", procedure, procedureMode, procedureChecked, off);

				void Append(string path, string kept, bool keptAbutment, bool keptChecked, ImmutableHashSet<DiagnosticCode> keptOff)
				{
					text.Append('\n');
					bytes++;
					parts.Add((bytes, path));
					modes.Add((bytes, keptAbutment, keptChecked));
					warnings.Add((bytes, keptOff));
					text.Append(kept);
					bytes += Encoding.UTF8.GetByteCount(kept);
				}

				var parsed = Modules.ParseEntry(SourceText.From(text.ToString(), own.Source.Path, parts), mode, modes, echo, own.IsChecked, lookup, modules, out asked, folder, warnings);
				if (procedures.Count > 0)
					parsed.PartFiles = procedures.ToDictionary(p => $"<procedure {p.Name}>", p => (p.File, p.From), StringComparer.Ordinal);
				return parsed;
			}
		}

		loads = asked;
		return Binder.BindEntry(tree, scope, variables.Count == 0 ? null : new GivenVariables([.. variables]), trace, caret, call);
	}

	/// <summary>
	/// RQ9004 for each procedure or constant an earlier entry defined that a module of <paramref name="tree"/> replaces,
	/// when a module declared its name before (<see cref="moduleNames"/>): the entry defined it while the module was not
	/// found, or after an edit of the module dropped the name. Placed at the module's declaration. One the entry defines
	/// itself, <paramref name="defined"/> or <paramref name="declared"/>, is RQ0198 instead; none for a module the
	/// entry's own <c>requires</c> loaded, the paths in <paramref name="required"/>, as the entry asked for it.
	/// </summary>
	ScriptDiagnostic[] Replaced(ParseResult tree, HashSet<string> names, HashSet<string>? defined, HashSet<string>? declared, HashSet<string>? required)
	{
		List<ScriptDiagnostic>? warnings = null;
		foreach (var clause in SyntaxNode.RootOf(tree).Children)
		{
			if (!tree.InModule(clause.Span.Start))
				continue;
			var (name, at, kind) = clause.Kind switch
			{
				NodeKind.Procedure when clause.Children is [{ IsMissing: false } n, ..] => (n.Text, n.Span.Start, "procedure"),
				NodeKind.Constant => (clause.Text, clause.Span.Start, "constant"),
				_ => (null, 0, null),
			};
			if (name is null || !names.Contains(name) || !moduleNames.Contains(name) || defined?.Contains(name) == true || declared?.Contains(name) == true)
				continue;
			if (kind == "procedure" ? !procedures.Exists(p => p.Name == name) : !constants.Exists(c => c.Name == name))
				continue;
			var path = tree.Source.GetPlace(at).Path;
			if (required?.Contains(path) == true)
				continue;
			(warnings ??= []).Add(ScriptDiagnostic.Warning("RQ9004",
				$"The {kind} '{name}' of the module '{path}' replaces the one an earlier entry defined, while the module did not hold it.", tree.Source, at));
		}

		return warnings is null ? [] : [.. warnings];
	}

	/// <summary>The names the modules of <paramref name="tree"/> declare, as procedures or constants, but for a <c>main</c>, which is not shared; null for none.</summary>
	static HashSet<string>? ModuleNames(ParseResult tree)
	{
		HashSet<string>? names = null;
		foreach (var clause in SyntaxNode.RootOf(tree).Children)
			if (tree.InModule(clause.Span.Start) && !Binder.IsModuleEntryPoint(tree, clause))
				if (clause.Kind == NodeKind.Procedure && clause.Children is [{ IsMissing: false } name, ..])
					(names ??= new(StringComparer.Ordinal)).Add(name.Text);
				else if (clause.Kind == NodeKind.Constant)
					(names ??= new(StringComparer.Ordinal)).Add(clause.Text);
		return names;
	}

	/// <summary>
	/// Keeps what an entry defined: its variables' cells, from <paramref name="made"/>, and its procedures'
	/// text, each with the entry's <c>#abutment</c> and <c>#checked</c> <paramref name="mode"/>; and
	/// <paramref name="sessionMode"/> and the warnings <paramref name="sessionOff"/> as the session's from now on; and the <c>requires</c> it made, of <paramref name="loads"/>,
	/// with what earlier entries defined of a name a module holds forgotten. An entry's own were asked from <paramref name="folder"/>, and are
	/// asked from there again, whatever <see cref="Folder"/> is then.
	/// </summary>
	void Keep(BoundProgram program, VariableCell?[] made, int length, (bool Abutment, bool Checked) mode, (bool Abutment, bool Checked) sessionMode, ImmutableHashSet<DiagnosticCode> sessionOff, ModuleLoad[] loads, string folder)
	{
		(abutment, isChecked) = sessionMode;
		warningsOff = sessionOff;
		// The entry's own requires, which it found, as it compiled; those of its modules are asked again through them.
		var from = program.Syntax.Source.Path is { Length: > 0 } path ? path : folder;
		foreach (var (name, requiredBy, found) in loads)
			if (found is not null && requiredBy == from && !modules.Contains((name, requiredBy)))
				modules.Add((name, requiredBy));

		var tree = program.Syntax;
		moduleDeclarations = !tree.LoadedModules ? []
			: [.. program.Procedures.Where(p => tree.InModule(p.Declaration.Span.Start)).Select(p => (p.Name, true, tree.Source.ToString(p.Declaration.Span))),
				.. program.Constants.Where(c => tree.InModule(c.Declaration.Span.Start)).Select(c => (c.Name, false, tree.Source.ToString(c.Declaration.Span)))];
		if (tree.LoadedModules && ModuleNames(tree) is { } names)
		{
			moduleNames.UnionWith(names);
			procedures.RemoveAll(p => names.Contains(p.Name));
			constants.RemoveAll(c => names.Contains(c.Name));
			for (var i = variables.Count - 1; i >= 0; i--)
				if (names.Contains(variables[i].Name) && program.Constants.Any(c => c.Name == variables[i].Name))
				{
					variables.RemoveAt(i);
					cells.RemoveAt(i);
				}
		}
		foreach (var variable in program.EntryVariables)
			if (made[variable.Slot] is { } cell)
			{
				// A readonly one stays read-only in later entries (§4), which may declare its name again to replace it.
				var kept = new GivenVariable(variable.Name, variable.Type!, Writable: !variable.IsDeclaredReadOnly, variable.IsDeclaredReadOnly, variable.MayChangeType);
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

		// A constant the entry defines replaces a session variable of its name, and a variable it defines a constant (§13).
		foreach (var constant in program.Constants)
		{
			var span = constant.Declaration.Span;
			if (span.Start >= length)
				continue; // one an earlier entry defined, bound again
			var variable = variables.FindIndex(v => v.Name == constant.Name);
			if (variable >= 0)
			{
				variables.RemoveAt(variable);
				cells.RemoveAt(variable);
			}

			var text = program.Syntax.Source.ToString(span);
			var at = constants.FindIndex(c => c.Name == constant.Name);
			if (at < 0)
				constants.Add((constant.Name, text, mode.Abutment, mode.Checked, tree.WarningsOffAt(span.Start)));
			else
				constants[at] = (constant.Name, text, mode.Abutment, mode.Checked, tree.WarningsOffAt(span.Start));
		}

		foreach (var variable in program.EntryVariables)
			constants.RemoveAll(c => c.Name == variable.Name);

		foreach (var procedure in program.Procedures)
		{
			var span = procedure.Declaration.Span;
			if (span.Start >= length)
				continue; // one an earlier entry defined, bound again
			var text = program.Syntax.Source.ToString(span);
			var at = procedures.FindIndex(p => p.Name == procedure.Name);
			if (at < 0)
				procedures.Add((procedure.Name, text, mode.Abutment, mode.Checked, tree.FileOf(span.Start), tree.InterpretedFrom(span.Start), tree.WarningsOffAt(span.Start)));
			else
				procedures[at] = (procedure.Name, text, mode.Abutment, mode.Checked, tree.FileOf(span.Start), tree.InterpretedFrom(span.Start), tree.WarningsOffAt(span.Start));
		}
	}

	/// <summary>
	/// The names an entry declares outside its procedures and lambdas, as constants or as variables with
	/// <c>as</c>: a kept constant of one of them is replaced, so the entry is bound without it.
	/// </summary>
	static HashSet<string>? Declared(ParseResult tree)
	{
		HashSet<string>? names = null;
		var nodes = tree.Nodes;
		// A subtree is contiguous in Nodes, its root last: walked backwards, a procedure or a lambda is skipped whole.
		for (var i = nodes.Length - 1; i >= 0; i--)
		{
			var kind = nodes[i].Kind;
			if (kind is NodeKind.Procedure or NodeKind.Lambda)
				i -= nodes[i].SubtreeSize - 1;
			else if (kind is NodeKind.Constant or NodeKind.ReadOnly || kind is NodeKind.Declaration && (nodes[i].Flags & NodeFlags.TupleElement) == 0)
				(names ??= new(StringComparer.Ordinal)).Add(new SyntaxNode(tree, i).Text);
		}

		return names;
	}
}
