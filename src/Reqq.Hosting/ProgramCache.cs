using System.Globalization;
using Reqq.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>
/// The programs an engine compiled lately, by source and path (and for the code of an <c>interpret</c>,
/// its <c>#abutment</c> and <c>#checked</c> modes and the variables it is given), the most recently used last. A host
/// or a REPL that runs the same script again gets the same <see cref="CachedProgram"/>: the bound
/// program, and on the IL tier the script loaded once, so it is not parsed, bound, emitted, loaded
/// or JIT-compiled again (language design §11, §12).
/// </summary>
/// <remarks>
/// A short list searched in order: with this few entries a scan beats hashing whole sources, and a
/// match compares the (short) path before the source. Thread-safe; two threads that compile the same
/// new script at once both compile it, and both results are correct. A program pushed out of the
/// list has its script unloaded by the collector (see <see cref="CachedProgram"/>).
/// </remarks>
sealed class ProgramCache(int capacity)
{
	readonly List<CachedProgram> entries = [];

	/// <summary>Whether it is a built program's (<see cref="ProgramInterpreter"/>), whose file <c>script</c> is in the code.</summary>
	public bool IsBuilt { get; init; }
	readonly Lock gate = new();

	/// <summary>
	/// The program for <paramref name="source"/> at <paramref name="path"/>, parsed with blank
	/// concatenation on or off as <paramref name="abutment"/> says until an <c>#abutment</c> says
	/// otherwise, and arithmetic checked as <paramref name="isChecked"/> says until a <c>#checked</c>
	/// does, and for the code of an <c>interpret</c> with the variables its lists give it,
	/// <paramref name="given"/>: the cached one, or a new one, cached. <paramref name="trace"/> says what it is bound for as
	/// to tracing, beyond what its own <c>trace</c>s ask (<see cref="TraceBinding"/>); with <paramref name="mayMove"/>, a run of it
	/// can move to the IL tier while it runs (<see cref="BoundProgram.MayMove"/>), and with <paramref name="debug"/> the IL tier compiles it for a debugger.
	/// </summary>
	/// <remarks>
	/// A script's <c>requires</c> are resolved by <paramref name="modules"/> (language design §7, <i>Modules</i>). The code of an
	/// <c>interpret</c> is the program when <paramref name="from"/> is given: the file its <c>requires</c> count from, the one the
	/// <c>interpret</c> is in (§9), whose name as a trace shows a module's is <paramref name="fromName"/>. A cached program that loaded modules is used again only when <paramref name="modules"/>,
	/// asked again, gives the same answers, so an edited module is compiled again; that asking is done outside the lock.
	/// </remarks>
	public CachedProgram Get(string source, string path, TypeScope types, bool abutment = true, GivenVariables? given = null, bool isChecked = true, TraceBinding trace = TraceBinding.Default, bool mayMove = false, ModuleResolver? modules = null,
		string? from = null, string fromName = "", bool debug = false)
	{
		// An interpret's code stays on the interpreter, so it never moves; the key must say what the program was bound as.
		mayMove &= given is null;
		CachedProgram? found = null;
		lock (gate)
		{
			for (var i = entries.Count - 1; i >= 0; i--)
			{
				var entry = entries[i];
				// A program bound before a grant changed its scope is bound again.
				if (entry.Types == types && entry.Abutment == abutment && entry.IsChecked == isChecked && entry.Trace == trace && entry.Program.MayMove == mayMove && entry.Debug == debug && Equals(entry.Given, given) && entry.Modules == modules && entry.Path == path && entry.From == from && entry.FromName == fromName && entry.Source == source)
				{
					found = entry;
					if (entry.Loads.Length == 0 && entry.Program.LibraryLoads.IsEmpty && entry.Program.PackageLoad is null)
					{
						entries.RemoveAt(i);
						entries.Add(entry);
						return entry;
					}

					break;
				}
			}
		}

		if (found is not null)
		{
			var same = StillLoads(found, modules!);
			lock (gate)
				if (entries.Remove(found) && same)
					entries.Add(found);
			if (same)
				return found;
		}

		var tree = Parse(source, path, modules, out var loads, abutment, isChecked, from, fromName);
		var added = new CachedProgram(source, path, types, abutment, isChecked, trace, given,
			mayMove ? Binder.BindTiered(tree, types, trace) : Binder.BindInterpreted(tree, types, given, trace, code: from is not null, built: IsBuilt), modules, loads, from, fromName, debug);
		// It may have been the stack of this thread that had no room (RQ0034), and the next run may have more (#33): not kept. One nested
		// past the limit itself is refused as soon as it is parsed, so finding that again costs little.
		if (added.Program.Diagnostics.Any(static diagnostic => diagnostic.Code == Syntax.Diagnostics.DiagnosticCode.NestedTooDeeply))
			return added;
		lock (gate)
		{
			// A scope is replaced, never restored (a grant or a switch makes a new one), so programs bound with another can
			// never match again: dropped now rather than when newer ones push them out, with what their scope holds
			// (environment handlers) and, on the IL tier, their loaded scripts. A run that began before the change and still
			// interprets code drops the newer ones in turn, for as long as both scopes are in use; each is bound again then.
			entries.RemoveAll(entry => entry.Types != types);
			entries.Add(added);
			if (entries.Count > capacity)
				entries.RemoveAt(0);
		}

		return added;
	}

	/// <summary>Parses a script with its modules, or, with <paramref name="from"/>, the code of an <c>interpret</c> (<see cref="Get"/>).</summary>
	public static ParseResult Parse(string source, string path, ModuleResolver? modules, out ModuleLoad[] loads, bool abutment = true, bool isChecked = true, string? from = null, string fromName = "")
	{
		var text = SourceText.From(source, path);
		ModuleLookup? lookup = modules is null ? null : (name, requiredBy) => modules(name, requiredBy) is { } module ? new ModuleText(module.Path, module.Source, module.Refused) : null;
		return from is not null ? Modules.ParseCode(text, abutment, isChecked, from, lookup, out loads, fromName) : Modules.Parse(text, abutment, isChecked, lookup, out loads);
	}

	/// <summary>Whether <paramref name="modules"/>, and the scope's libraries, answer every question <paramref name="entry"/> asked when it was compiled as they did then.</summary>
	static bool StillLoads(CachedProgram entry, ModuleResolver modules)
	{
		foreach (var (name, requiredBy, found) in entry.Loads)
		{
			var now = modules(name, requiredBy);
			if (now?.Path != found?.Path || now?.Source != found?.Text || now?.Refused != found?.Refused)
				return false;
		}

		foreach (var (name, requiredBy, found) in entry.Program.LibraryLoads)
			if (entry.Types.LibraryLookup!(name, requiredBy) != found)
				return false;

		return entry.Program.PackageLoad is not var (packages, answer) || entry.Types.Packages.Lookup!(packages).Source == answer.Source;
	}
}

/// <summary>A program in a <see cref="ProgramCache"/>, with its script for the IL tier once a run needs it.</summary>
/// <remarks>
/// Nothing unloads the script explicitly: once the program has left the cache and the last run using
/// it has ended, nothing refers to the script's load context any more, and a collectible context that
/// nothing refers to is finalized, which unloads it. An explicit <see cref="LoadedScript.Dispose"/>
/// would only start that one collection sooner, and would need the runs counted, so that a run that
/// took the program just before it left the cache is not left holding unloaded code.
/// </remarks>
sealed class CachedProgram(string source, string path, TypeScope types, bool abutment, bool isChecked, TraceBinding trace, GivenVariables? given, BoundProgram program,
	ModuleResolver? modules = null, ModuleLoad[]? loads = null, string? from = null, string fromName = "", bool debug = false) : TierUp
{
	/// <summary>Whether the IL tier compiles it for a debugger (<see cref="ReqqEngine.Debug"/>).</summary>
	public readonly bool Debug = debug;

	/// <summary>For the code of an <c>interpret</c>, the file its <c>requires</c> count from; null for a script (<see cref="ProgramCache.Get"/>).</summary>
	public readonly string? From = from;

	/// <summary>That file's name as a trace shows a module's, empty for the script's own (<see cref="InterpretSite.FromName"/>).</summary>
	public readonly string FromName = fromName;

	/// <summary>The resolver the program's <c>requires</c> were resolved by, and what it was asked and answered (<see cref="ProgramCache.Get"/>).</summary>
	public readonly ModuleResolver? Modules = modules;
	public readonly ModuleLoad[] Loads = loads ?? [];

	public readonly string Source = source;
	public readonly string Path = path;
	public readonly TypeScope Types = types;
	public readonly bool Abutment = abutment;
	public readonly bool IsChecked = isChecked;
	public readonly TraceBinding Trace = trace;
	public readonly GivenVariables? Given = given;
	public readonly BoundProgram Program = program;

	/// <summary>The program's diagnostics with their places, made once for every run of it.</summary>
	public readonly IReadOnlyList<ScriptDiagnostic> Diagnostics = ScriptDiagnostic.From(program);

	/// <summary>
	/// The handlers of the <c>address</c> environments the program uses, in its order: found once, as
	/// the scope it was bound with is the one its runs have (the cache binds again when it changes).
	/// </summary>
	public readonly Delegate[] Environments = [.. program.Environments.Select(name => types.FindEnvironment(name)!.Value.Handler)];

	LoadedScript? script;
	InterpretCode? hook;

	/// <summary>
	/// The hook for the program's own <c>interpret</c>s, made the first time it runs, not on every run: it depends only on
	/// the cache, the scope and the program, which are this entry's. Two first runs may both make one; either does.
	/// Null for a program with no <c>interpret</c>.
	/// </summary>
	public InterpretCode? Hook(ProgramCache cache) => !Program.Interprets ? null : hook ??= new CodeInterpreter(cache, Program.Types, Program.InterpretSites, Program.CanPause, Program.IsTypedLine, Modules, From ?? Path, FromName).Run;

	/// <summary>Whether the program has been compiled and loaded for the IL tier, so a run of it can start there.</summary>
	public bool Loaded => Volatile.Read(ref script) is not null;

	/// <summary>
	/// Compiles and loads the program for the IL tier on a thread-pool thread, once, for a tiered run that got hot
	/// (language design §11, <i>Tiering</i>); the run goes on meanwhile. What it compiled is the hot run's, which moves
	/// to it (<see cref="Script"/>), and the next run's (<see cref="Loaded"/>). Null once a compile has started: the task
	/// of the one that started it.
	/// </summary>
	/// <remarks>
	/// A compile that fails is left failed, and the program's runs stay on the interpreter, which gives the same results:
	/// a failure here is a bug of the IL tier, which the conformance suite finds on <see cref="ExecutionTier.Compiled"/>,
	/// where it is thrown. The task carries it, for the tests.
	/// </remarks>
	public Task? CompileInBackground()
	{
		if (Interlocked.Exchange(ref compiling, 1) != 0)
			return null;
		// Not the host's work: the compile does not carry the run's execution context (its AsyncLocal values) along.
		using var _ = ExecutionContext.SuppressFlow();
		return Task.Run(() =>
		{
			var fresh = ScriptCompiler.Load(Program);
			Interlocked.CompareExchange(ref script, fresh, null);
		});
	}

	int compiling;

	/// <summary>
	/// A run of the program got hot: compiles it, off the run's thread (<see cref="CompileInBackground"/>). A compile that fails
	/// is observed here, so it never reaches a host as <see cref="TaskScheduler.UnobservedTaskException"/>: the runs stay on
	/// the interpreter, as the remarks there say, and nothing else is to be done about it.
	/// </summary>
	public override void Start() =>
		CompileInBackground()?.ContinueWith(static failed => _ = failed.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

	/// <summary>A new instance of the compiled program for a run that moves to it, once it is compiled; null until then, and for a program that cannot move.</summary>
	public override CompiledScript? Script(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, InterpretCode? interpret) =>
		Program.MayMove && Volatile.Read(ref script) is { } loaded ? loaded.Create(output, culture, arguments, environments, interpret) : null;

	/// <summary>Runs the program on the IL tier, loading it the first time, with <paramref name="interpret"/> for its <c>interpret</c>s.</summary>
	/// <exception cref="PlatformNotSupportedException">The process cannot run generated code (Native AOT).</exception>
	public ReqqValue RunCompiled(TextWriter output, TextWriter? errors, TextReader? input, CultureInfo culture, string[] arguments, InterpretCode? interpret, CancellationToken cancellationToken, ScriptTracer? tracer, Runtime.ScriptThreadSource? threads, Action<Exception>? dropped)
	{
		// Two first runs at once may both load it; the copy that loses the race is collected.
		var loaded = Volatile.Read(ref script);
		if (loaded is null)
		{
			var fresh = ScriptCompiler.Load(Program, Debug);
			loaded = Interlocked.CompareExchange(ref script, fresh, null) ?? fresh;
		}

		return loaded.Run(output, culture, arguments, Environments, interpret, cancellationToken, tracer, input, threads, errors, dropped);
	}
}
