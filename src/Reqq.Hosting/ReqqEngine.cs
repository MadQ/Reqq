using System.Globalization;
using System.Runtime.CompilerServices;
using Reqq.Interpreter;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>Which execution tier runs a script (language design §11).</summary>
public enum ExecutionTier
{
	/// <summary>
	/// The default: a run starts on the interpreter, and a run that gets hot has its program compiled to IL off its
	/// thread. Once that is done, the run's procedure calls go to the compiled code, and the program's later runs start
	/// on the IL tier. A short script never pays for compiling. Where the
	/// process cannot run generated code (Native AOT), or has no thread to compile on (a browser, WASI), every run is
	/// interpreted. The results are the same on every tier.
	/// </summary>
	Tiered,

	/// <summary>
	/// The interpreter, for the whole run, however hot it gets. It needs no <c>Reflection.Emit</c>, so it is also the tier
	/// for Native AOT hosts.
	/// </summary>
	Interpreter,

	/// <summary>
	/// The IL tier: the script compiles to an assembly in a collectible load context, unloaded after
	/// the run. Typed code runs as the IL C# would produce for it. Not available without dynamic code
	/// (Native AOT): <see cref="ReqqEngine.Run"/> throws <see cref="PlatformNotSupportedException"/>.
	/// </summary>
	Compiled,
}

/// <summary>
/// Runs Reqq scripts: the entry point of the embedding API (language design §12).
/// </summary>
/// <remarks>
/// Its properties and methods say what a script may do and where it reads and writes: its output, its culture, its tier, the .NET
/// types it may use (<see cref="Allow"/>), the <c>address</c> environments it may send commands to
/// (<see cref="Address{TResult}(string, Func{FormattableString, TResult})"/>) and the values the host gives it (<see cref="Expose"/>).
/// </remarks>
public sealed class ReqqEngine
{
	/// <summary>Where <c>say</c> writes. <see cref="Console.Out"/> unless set.</summary>
	public TextWriter Output { get; set; } = Console.Out;

	/// <summary>
	/// Where <c>warn</c> writes (language design §7, <i>Warnings</i>): messages for whoever runs the script, apart from what
	/// it says. <see langword="null"/>, the default, is <see cref="Output"/>, so no warning is lost in a host that does not
	/// set it. A script's run-time error is not written here: it is thrown to the host.
	/// </summary>
	public TextWriter? ErrorOutput { get; set; }

	/// <summary>
	/// Given the compiler's warnings and hints about a script, before the script runs; not called for one without any, or for one that
	/// has errors, which does not run. <see langword="null"/>, the default, for none: <see cref="RunResult.Diagnostics"/> has them
	/// once the script has run, but a script that throws gives no result, and one that runs for an hour gives it an hour later.
	/// </summary>
	/// <remarks>
	/// Called for a session's entries too (<see cref="ReqqSession"/>), and not for the code of an <c>interpret</c>. It runs on the thread the script runs
	/// on, so with <see cref="RunAsync"/> not on the caller's. An exception it throws ends the run, which has not started.
	/// </remarks>
	public Action<IReadOnlyList<ScriptDiagnostic>>? Warned { get; set; }

	/// <summary>
	/// Given each error of an <c>async</c> call that nobody awaited and that does not end the run, because the script's own
	/// <c>exit</c> or error does, or an earlier such error (.NET interop §3). <see langword="null"/>, the default, for none: those
	/// errors are then lost. <see cref="ScriptPlace.Of"/> has the place of each.
	/// </summary>
	/// <remarks>
	/// Called once the run is over, before <see cref="Run"/> returns or throws, on the thread the script ran on, and for a session's
	/// entries too (<see cref="ReqqSession"/>). An exception it throws takes the place of the run's result or error.
	/// </remarks>
	public Action<Exception>? AsyncErrorDropped { get; set; }

	/// <summary>
	/// What <c>parse pull</c> reads a line from (language design §7, <i>Parsing text</i>), as <see cref="TextReader.ReadLine"/>
	/// reads it: its line break dropped, and null at the end of the input, which sets every target to null.
	/// <see langword="null"/>, the default, gives scripts no input: <c>parse pull</c> is then RQ1014 when it runs.
	/// </summary>
	/// <remarks>
	/// Not <see cref="Console.In"/> by default, unlike <see cref="Output"/>: a script in a host that has no console, a
	/// service or a window, would wait on a read that never comes, or read nothing without saying so. A read blocks the run
	/// until a line comes or the input ends, and cancellation does not stop it: a cancelled run stops once the read returns.
	/// The code of a script's <c>interpret</c>s reads the same input, and so do a <see cref="ReqqSession"/>'s entries.
	/// </remarks>
	public TextReader? Input { get; set; }

	/// <summary>
	/// The culture scripts format and parse numbers in, unless a script pins its own with
	/// <c>#culture</c> (numeric model §6). <see langword="null"/>, the default, is the current
	/// culture of the thread that runs the script.
	/// </summary>
	public CultureInfo? Culture { get; set; }

	/// <summary>The execution tier that runs scripts. <see cref="ExecutionTier.Tiered"/> unless set.</summary>
	public ExecutionTier Tier { get; set; } = ExecutionTier.Tiered;

	/// <summary>
	/// Whether scripts run on script threads (language design §12): true by default, false in a browser or under WASI, which
	/// have none. With false, a script runs as it does there: on the thread that calls <see cref="Run"/> (or
	/// <see cref="RunAsync"/>, whose task is then done when it returns), a tiered run is interpreted, each <c>async</c> body runs
	/// to its end on its caller's thread, and an <c>await</c> of a task that is not done is RQ1017 (.NET interop §3, slice 5c,
	/// <i>Without script threads</i>). Read when a run starts, as the other properties are; <see cref="ReqqSession"/> entries use it
	/// too.
	/// </summary>
	/// <remarks>
	/// Setting it to true in a browser or under WASI changes nothing: there are still no threads to run on. False elsewhere is
	/// for a host that must keep a script on its own thread, and for trying a script as it will run in a browser; its runs
	/// lose what script threads give (<see cref="Run"/>): a deep recursion may end with
	/// <see cref="InsufficientExecutionStackException"/> on a small stack before it reaches RQ1003.
	/// </remarks>
	public bool ScriptThreads { get; set; } = !NoThreadsHere;

	/// <summary>A browser or WASI: no script threads, whatever <see cref="ScriptThreads"/> says.</summary>
	internal static bool NoThreadsHere => OperatingSystem.IsBrowser() || OperatingSystem.IsWasi();

	/// <summary>
	/// How many <c>async</c> calls of a run may be unfinished at once (.NET interop §3): a call started past it ends with
	/// RQ1016, on every tier, whether the call holds a thread while it waits or not. 10,000 unless set. Read when a run starts, as
	/// the other properties are; <see cref="ReqqSession"/> entries use it too.
	/// </summary>
	/// <remarks>
	/// A host that runs scripts it does not trust may lower it, as a cap on what a run can start; one that runs many calls at once
	/// may raise it. A system whose own limit on threads is lower ends an interpreted call that cannot get one with RQ1016 too.
	/// Without script threads (<see cref="ScriptThreads"/> false, a browser, WASI) a body runs to its end on its caller's thread,
	/// so a run's calls are unfinished only while one calls another; this limit does not apply there, and the default of 10,000
	/// bounds how deep such calls go. A host that lowers it as a cap gets that cap only with script threads.
	/// </remarks>
	/// <exception cref="ArgumentOutOfRangeException">Set to less than 1.</exception>
	public int AsyncCallLimit
	{
		get;
		set
		{
			ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
			field = value;
		}
	} = Runtime.AsyncCalls.Limit;

	/// <summary>
	/// Lets <paramref name="cancellationToken"/> stop the calls this flow of control makes, until the scope is disposed, of
	/// lambdas whose scripts' runs have ended (language design §7, <i>Cancellation</i>): a lambda a script handed its host,
	/// which the host keeps and calls later. Such a lambda stops at its next check once the token is cancelled, a loop pass,
	/// call or <c>jump</c>, or at an <c>await</c>, with <see cref="ReqqCanceledException"/> carrying the token, which no
	/// <c>catch</c> of the lambda catches.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The token is held for the flow of control (an <see cref="AsyncLocal{T}"/>): the calls made on this thread, or after an
	/// <c>await</c> of the method that made the scope, and the <c>async</c> calls those start, until <see cref="KeptCallScope.Dispose"/>,
	/// which puts back the token of the scope outside it, if any. A host holds a script's lambda as a plain delegate, which has
	/// no place for a token per call.
	/// </para>
	/// <para>
	/// A lambda whose run is still going is stopped by that run's token, not this one, and a <see cref="ReqqSession"/>'s
	/// lambdas, while an entry of the session runs, by that entry's. A run that is going never reads the scope, so it costs nothing until its lambdas
	/// outlive it.
	/// </para>
	/// <code>
	/// using (ReqqEngine.CancelKeptCalls(frame.Token))
	///     handler(frame);
	/// </code>
	/// </remarks>
	public static KeptCallScope CancelKeptCalls(CancellationToken cancellationToken) => new(cancellationToken);

	/// <summary>The threads a run's <c>async</c> calls start on, with the run's limit on unfinished calls: the script threads, or none (<see cref="ScriptThreads"/>).</summary>
	internal static Runtime.ScriptThreadSource? AsyncCallThreads(bool here, int limit) => here ? null : Programs.ScriptThreads.ForAsyncCallsWith(limit);

	/// <summary>
	/// How many loop passes, jumps, calls and <c>interpret</c>s make a tiered run hot (language design §11,
	/// <i>Tiering</i>). Not public: a host has no better number than the benchmark that set it. The tests set their own.
	/// </summary>
	internal int TieredHeat { get; set; } = DefaultTieredHeat;

	/// <summary>
	/// The heat of a tiered run, measured: about a millisecond of interpreted work on the tier benchmarks, the time a
	/// first compile of a small program takes in a warm process.
	/// </summary>
	const int DefaultTieredHeat = 50_000;

	/// <summary>
	/// What a tiered run that may move asks instead of its program (<see cref="TierUp"/>), given its program's: for the
	/// hosting tests, which run the conformance cases moved at the safe points they pick, compiling synchronously. Null, the
	/// program's own.
	/// </summary>
	internal Func<TierUp, TierUp>? TierUpProbe { get; set; }

	/// <summary>
	/// Where trace lines go: the clauses a script's <c>trace</c>, or <see cref="Trace"/>, shows as they run
	/// (language design §7, <i>Tracing</i>). <see langword="null"/>, the default, is <see cref="Output"/>, so trace
	/// lines and what the script says come in the order they happened.
	/// </summary>
	public TextWriter? TraceOutput { get; set; }

	/// <summary>
	/// Finds the modules a script's <c>requires</c> names (language design §7, <i>Modules</i>, and §12).
	/// <see langword="null"/>, the default, loads none: every <c>requires</c> is then the error RQ0046, as reading files is
	/// the host's to allow, as granting types is. <see cref="ModuleResolvers.Files"/> reads them from disk.
	/// </summary>
	/// <remarks>
	/// The script and its modules compile and run as one program, on every tier. The code of an <c>interpret</c> loads its own,
	/// counted from the file the <c>interpret</c> is in, and an entry of a <see cref="ReqqSession"/> loads them from no file
	/// (<c>requiredBy</c> empty), with the property as it is when the code or the entry runs. A script run again
	/// is compiled again when the resolver's answers changed.
	/// </remarks>
	public ModuleResolver? Modules { get; set; }

	/// <summary>
	/// Finds the modules the code of an <c>interpret</c> requires, in place of <see cref="Modules"/>;
	/// <see langword="null"/>, the default, leaves them to <see cref="Modules"/>.
	/// </summary>
	/// <remarks>
	/// A script writes the names in its own <c>requires</c> down, where its reader sees them. An <c>interpret</c>'s code can
	/// be made as it runs, so its names can be anything, one with the script's data in it included. A host that loads modules
	/// from disk for scripts it does not trust sets this to <see cref="ModuleResolvers.FilesWithin"/> the script's folder, as
	/// the <c>reqq</c> command does.
	/// </remarks>
	public ModuleResolver? InterpretModules { get; set; }

	/// <summary>
	/// Loads the .NET libraries a script's <c>requires library</c> names (.NET interop §1, <i>Libraries of a script's own</i>).
	/// <see langword="null"/>, the default, loads none: every one is then the error RQ0053. <see cref="LibraryResolvers.Files"/>
	/// loads them from disk.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A library's code is not in the sandbox: to load one is to grant all it can do. A script that requires one names its
	/// types, or their namespaces, in a <c>use</c>, and needs no other grant for them; <see cref="Deny"/> still takes one away.
	/// </para>
	/// <para>
	/// The code of an <c>interpret</c> and the entries of a <see cref="ReqqSession"/> are answered by it too. So is a
	/// <see cref="Check"/>, which then loads the library but runs nothing of the script. .NET may run some of the library's own
	/// code even so, such as its module initializer.
	/// </para>
	/// </remarks>
	public LibraryResolver? Libraries
	{
		get => Volatile.Read(ref libraries);
		set
		{
			lock (grants)
			{
				libraries = value;
				types = types.WithLibraryLookup(value is null ? null
					: (name, requiredBy) => value(name, requiredBy) is { } found ? new LibraryAnswer(found.Assembly, found.Refused) : null);
			}
		}
	}

	LibraryResolver? libraries;

	/// <summary>
	/// Finds the NuGet packages a script's <c>requires package</c> clauses name. <see langword="null"/>, the default, loads none: every one is
	/// then the error RQ0056. The library <c>Reqq.Packages</c> has a resolver that fetches them.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A package's code is not in the sandbox, as that of <see cref="Libraries"/> is not. A script names a package's types, or their namespaces, in a
	/// <c>use</c>, and needs no other grant for them; <see cref="Deny"/> still takes one away.
	/// </para>
	/// <para>
	/// The code of an <c>interpret</c> has the packages its script requires, and may require no others, so nothing is asked for while a script runs. An entry of a
	/// <see cref="ReqqSession"/> can add to those of the entries before it: the resolver is then asked for all of them, the new ones last. What is loaded stays.
	/// </para>
	/// </remarks>
	public PackageResolver? Packages
	{
		get => Volatile.Read(ref packages);
		set
		{
			lock (grants)
			{
				packages = value;
				types = types.WithPackageLookup(value is null ? null : asked => Resolve(value, asked).Answer(asked));
			}
		}
	}

	PackageResolver? packages;

	/// <summary>Finds the packages of an entry of a session that has <paramref name="loaded"/>, null for nothing yet; null where there is no resolver.</summary>
	internal PackageLookup? PackagesAfter(SessionPackages? loaded) => Packages is { } resolver ? asked => Resolve(resolver, asked).Answer(asked, loaded) : null;

	static ScriptPackages Resolve(PackageResolver resolver, System.Collections.Immutable.ImmutableArray<PackageRequest> packages) =>
		resolver([.. packages.Select(package => new RequiredPackage(package))]) ?? throw new InvalidOperationException("The package resolver answered null.");

	/// <summary>
	/// The trace setting a script's run starts with, as if its first clause were a <c>trace</c> (language design §7,
	/// <i>Tracing</i>): <see cref="ScriptTrace.Off"/> unless set. The script's own <c>trace</c> changes it for the rest
	/// of its run. A <see cref="ReqqSession"/> starts with the setting as it is when the session is made.
	/// </summary>
	/// <remarks>
	/// Tracing costs nothing while the setting is off: a script with no <c>trace</c> that can turn tracing on is
	/// compiled with no tracing at all while this is <see cref="ScriptTrace.Off"/>, and one with such a <c>trace</c>
	/// runs untraced code until tracing is on. With another setting every script can trace. A script compiled before a
	/// change is compiled again on its next run.
	/// </remarks>
	/// <exception cref="ArgumentOutOfRangeException">The value is not a trace setting.</exception>
	public ScriptTrace Trace
	{
		get;
		set => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Not a trace setting.");
	}

	/// <summary>
	/// Whether a script's run starts pausing after each clause it shows, as if its first clause were <c>trace ?results</c>,
	/// with <see cref="Trace"/> the setting (language design §7, <i>Tracing</i>, interactive tracing). <see langword="false"/> unless
	/// set. A <see cref="ReqqSession"/> starts with it as it is when the session is made.
	/// </summary>
	/// <remarks>
	/// <para>
	/// At each pause the run reads lines from <see cref="Input"/>: an empty one runs on to the next pause, and any other runs
	/// there as the code of an <c>interpret</c> that lists every variable in reach, which it may read and assign; an error in
	/// it is written to the trace output, and the run pauses again. At the end of the input the run goes on without pausing.
	/// With <see cref="Trace"/> at <see cref="ScriptTrace.Off"/>, the run starts at <see cref="ScriptTrace.All"/>.
	/// </para>
	/// <para>
	/// The script is compiled ready to pause, its variables in cells a typed line can reach, and so compiled again on its next
	/// run after a change. A run with no <see cref="Input"/> is RQ1015, thrown before the script starts; one where
	/// <see cref="AllowInterpret"/> is off does not compile (RQ0178), as each typed line is an <c>interpret</c>.
	/// </para>
	/// </remarks>
	public bool TracePauses { get; set; }

	/// <summary>
	/// Whether <see cref="Run"/> and <see cref="RunAsync"/> compile a script for a .NET debugger that is attached to the process: it can then stop at each
	/// clause and show each variable. <see langword="false"/> unless set.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script is compiled whatever <see cref="Tier"/> says, with its debug information in memory, and .NET does not optimize its code, so it runs slower. The
	/// debugger finds a script, and a module, by the path that the host gives it. A stack trace of .NET then names their lines too.
	/// </para>
	/// <para>
	/// The debugger can't step into the code of an <c>interpret</c>, nor into the entries of a <see cref="ReqqSession"/>, which run on the interpreter. What the
	/// script may use stays as it is, but whoever debugs it can run any code in the process. A script compiled before a change is compiled again on its next run.
	/// </para>
	/// </remarks>
	public bool Debug { get; set; }
	readonly ProgramCache programs = new(16);

	/// <summary>The code of <c>interpret</c>s compiled lately: more than scripts, as one script may interpret several strings in a loop.</summary>
	readonly ProgramCache interpreted = new(64);

	readonly Lock grants = new();
	TypeScope types = TypeScope.SafeCore;

	/// <summary>The grants, environments and switches as they are now: what a run, or a session's entry, starts with.</summary>
	internal TypeScope Scope => Volatile.Read(ref types);

	/// <summary>The cache of interpreted code, which a session's entries share with the engine's scripts.</summary>
	internal ProgramCache Interpreted => interpreted;

	/// <summary>
	/// The match timeout of a <see cref="System.Text.RegularExpressions.Regex"/> a script makes, and of the static
	/// <c>Regex</c> methods it calls, when the call names none: one second unless set (.NET interop §1).
	/// </summary>
	/// <remarks>
	/// <para>
	/// A pattern that backtracks without end would otherwise hold the run for ever: past the timeout, the call throws
	/// <see cref="System.Text.RegularExpressions.RegexMatchTimeoutException"/>, which a script can catch. A call that
	/// names a longer timeout gets this one, and a <c>Regex</c> keeps the timeout it was made with. Set
	/// <see cref="Timeout.InfiniteTimeSpan"/> for none. The timeout is read when a script compiles: a script compiled
	/// before a change is compiled again on its next run.
	/// </para>
	/// <para>
	/// A call chosen when it runs, on a <c>dynamic</c> argument, gets it too, and so does a static method made a delegate. Not covered: a <c>Regex</c> the host passes
	/// in, which has the timeout the host made it with. A script that may use everything (<see cref="AllowEverything"/>)
	/// may name a longer timeout, and keeps it.
	/// </para>
	/// </remarks>
	/// <exception cref="ArgumentOutOfRangeException">The value is not positive, or more than about 24 days, and not <see cref="Timeout.InfiniteTimeSpan"/>.</exception>
	public TimeSpan RegexTimeout
	{
		get => Volatile.Read(ref types).RegexTimeout;
		set
		{
			// Regex's own bounds, checked here so a wrong value fails where it is set, not in a script's run.
			if (value != Timeout.InfiniteTimeSpan && (value <= TimeSpan.Zero || value.TotalMilliseconds > int.MaxValue - 1))
				throw new ArgumentOutOfRangeException(nameof(value), value, "A regex timeout is positive and at most about 24 days, or Timeout.InfiniteTimeSpan.");
			lock (grants)
				types = types.WithRegexTimeout(value);
		}
	}

	/// <summary>
	/// Whether scripts may run code given as text with <c>interpret</c> (language design §9).
	/// <see langword="true"/> unless set: the code has the grants and the <c>address</c> environments of
	/// the script that interprets it, so it can do nothing the script itself could not.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Turn it off for a host that runs scripts it does not trust to build code safely, such as one that
	/// could interpret text a user typed: an <c>interpret</c> is then RQ0178 and the script does not
	/// compile. A script compiled before a change is compiled again on its next run.
	/// </para>
	/// <para>
	/// The code runs on <see cref="ExecutionTier.Interpreter"/>, whatever <see cref="Tier"/> runs the
	/// script, in the script's run: an <c>exit</c> in it ends the script. Code that does not compile is
	/// the run-time error RQ1009, which lists its errors. The engine keeps the last 64 pieces of code it
	/// compiled, apart from its scripts, so code interpreted again is not compiled again.
	/// </para>
	/// </remarks>
	public bool AllowInterpret
	{
		get => Volatile.Read(ref types).AllowsInterpret;
		set
		{
			lock (grants)
				types = types.WithInterpret(value);
		}
	}

	/// <summary>
	/// Grants scripts the use of <paramref name="types"/>, on top of the safe core every script has
	/// (.NET interop §1): their members become usable, and each is in scope by its simple name, as
	/// if by a C# global using, as well as by its qualified name.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The safe core is C#'s keyword types, <see cref="Math"/>, <see cref="MathF"/>,
	/// <see cref="Convert"/>, <see cref="BitConverter"/>, <see cref="System.Text.StringBuilder"/>,
	/// <see cref="System.Text.Encoding"/>, <see cref="System.Text.Rune"/>, <see cref="StringComparer"/>,
	/// the generic collections, <see cref="Enumerable"/>, <see cref="Array"/>, value tuples, the date
	/// and time types, <see cref="Guid"/> and <see cref="System.Text.RegularExpressions.Regex"/>, with
	/// the enums and interfaces they use. Nothing in it reaches outside the script: no file system,
	/// processes, network, environment, reflection or threads.
	/// </para>
	/// <para>
	/// A generic type is granted by its definition, <c>typeof(List&lt;&gt;)</c>; the types nested in a
	/// granted type come with it. A value of a type that is not granted can be held and passed on, but
	/// its members cannot be used. A script compiled before a grant is compiled again on its next run.
	/// </para>
	/// </remarks>
	/// <param name="types">The types to grant.</param>
	/// <exception cref="ArgumentException">
	/// A type is null, a constructed generic type, an array, a pointer or a by-ref type: grant a generic
	/// type by its definition and an array by its element type.
	/// </exception>
	public void Allow(params ReadOnlySpan<Type> types)
	{
		var granted = types.ToArray();
		lock (grants)
			this.types = this.types.With(granted);
	}

	/// <summary>
	/// Grants scripts the public types of namespace <paramref name="ns"/> as they are now (.NET interop §1, <i>Granting a
	/// namespace</i>): as if each had been passed to <see cref="Allow"/>, found in <paramref name="assembly"/>, or in every
	/// loaded assembly when it is <see langword="null"/>. A script's <c>use</c> of the namespace needs this grant.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Exactly that namespace: <c>System.IO</c> grants none of <c>System.IO.Compression</c>. A snapshot, so a script binds the same
	/// whenever it compiles: a type in an assembly loaded after the call is not granted. Name the assembly of types that may
	/// not be loaded yet, or that are in a collectible load context, which the search without one passes over.
	/// </para>
	/// <para>
	/// Without an assembly, it reads the public types of every loaded assembly, a few milliseconds. A type taken away with
	/// <see cref="Deny"/>, before or after, stays denied.
	/// </para>
	/// </remarks>
	/// <param name="ns">The namespace, as <c>System.IO</c>.</param>
	/// <param name="assembly">The assembly to look in; <see langword="null"/> for every loaded one.</param>
	/// <exception cref="ArgumentException">
	/// <paramref name="ns"/> is empty, or no public type is in it where the grant looks: a misspelt name, or an assembly not
	/// loaded yet.
	/// </exception>
	public void AllowNamespace(string ns, System.Reflection.Assembly? assembly = null)
	{
		lock (grants)
			types = types.WithNamespace(ns, assembly);
	}

	/// <summary>
	/// Grants scripts every public type of <paramref name="assembly"/> (.NET interop §1, <i>Granting an assembly</i>), as if
	/// each had been passed to <see cref="Allow"/>: for a library of the host's own, written for scripts. Each namespace
	/// those types are in counts as granted for a script's <c>use</c>, as <see cref="AllowNamespace"/> with the assembly
	/// would.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The types nested in a granted type come with it, and a generic type is granted by its definition. An assembly's types
	/// are fixed once it is loaded, so a script binds the same whenever it compiles. A type taken away with
	/// <see cref="Deny"/>, before or after, stays denied. A script compiled before the grant is compiled again on its next
	/// run.
	/// </para>
	/// <para>
	/// An assembly that ships with .NET is refused: the core library alone holds <see cref="System.IO.File"/>,
	/// <see cref="Environment"/>, threads and reflection, which the safe core keeps out. Grant such types by type or by
	/// namespace instead, where what a script gets is visible in the call. The check is the assembly's strong-name key
	/// (the runtime's two), a guard against an accident, not an attack.
	/// </para>
	/// </remarks>
	/// <param name="assembly">The assembly whose public types to grant.</param>
	/// <exception cref="ArgumentNullException"><paramref name="assembly"/> is null.</exception>
	/// <exception cref="ArgumentException">
	/// <paramref name="assembly"/> ships with .NET, is dynamic (made with <see cref="System.Reflection.Emit.AssemblyBuilder"/>),
	/// or has no public type.
	/// </exception>
	public void AllowAssembly(System.Reflection.Assembly assembly)
	{
		lock (grants)
			types = types.WithAssembly(assembly);
	}

	/// <summary>
	/// Switches the sandbox off (.NET interop §1, <i>Granting everything</i>): scripts may use every public .NET type, files,
	/// programs, reflection and native code included, so a script can do whatever this process can. For scripts as
	/// trusted as the host's own code, and no others.
	/// </summary>
	/// <remarks>
	/// <para>
	/// It answers only what would be a missing grant, as if each had been given when it was asked for, so a script that
	/// runs with exact grants means the same with this. A simple name with no granted type is one of .NET's own, the core
	/// library's first; another library's type needs its full name, or a <c>use</c>. Here a <c>use</c> does what granting
	/// what it names would: it settles which of two types a name means, and brings the extension methods of a static class.
	/// </para>
	/// <para>
	/// A type is found in the loaded assemblies and in those the process was started with. A type taken away with
	/// <see cref="Deny"/>, before or after, stays denied, but that stops nobody here: reflection reaches it. It registers no
	/// <c>address</c> environment, and leaves <see cref="AllowInterpret"/> and <see cref="RegexTimeout"/> as they are. It cannot
	/// be taken back: make another engine. A check with <c>grantUses</c> (<see cref="Check"/>) does not look in a collectible assembly, a plug-in's say,
	/// but for the script's own libraries.
	/// </para>
	/// </remarks>
	public void AllowEverything()
	{
		lock (grants)
			types = types.WithEverything();
	}

	/// <summary>
	/// Takes <paramref name="types"/> away from scripts (.NET interop §1, <i>Taking a type away</i>): a denied type is never
	/// granted, whatever grants it (<see cref="Allow"/>, <see cref="AllowNamespace"/> or the safe core), before or after.
	/// </summary>
	/// <remarks>
	/// A denied type is then a type that is not granted: a value of it can be held and passed on, but its members cannot be
	/// used, and a <c>dynamic</c> value of it is seen as its nearest granted base class. The types nested in it go with it.
	/// It is not listed in <see cref="RunResult.MissingGrants"/>. Types only: to keep a type without one of its members,
	/// grant a wrapper of your own. A script compiled before a denial is compiled again on its next run.
	/// </remarks>
	/// <param name="types">The types to take away, a generic type as its definition.</param>
	/// <exception cref="ArgumentException">
	/// A type is null, one of C#'s keyword types (<c>int</c>, <c>string</c>, <c>object</c>, …), which every script has, or a
	/// constructed generic type, an array, a pointer or a by-ref type.
	/// </exception>
	public void Deny(params ReadOnlySpan<Type> types)
	{
		var denied = types.ToArray();
		lock (grants)
			this.types = this.types.WithDenied(denied);
	}

	/// <summary>
	/// Registers the <c>address</c> environment <paramref name="name"/> (language design §8), in place
	/// of one of that name: a script's <c>address name "…"</c> calls <paramref name="handler"/> with
	/// the command, and its value is what the handler returns, a <typeparamref name="TResult"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A command is a string literal or an interpolated string. The handler gets it as a
	/// <see cref="FormattableString"/>: an interpolated string's values are its arguments, not text,
	/// so a handler can pass them on as parameters (EF Core's <c>ExecuteSql</c> and <c>FromSql</c>
	/// take a <see cref="FormattableString"/> for that). A literal command has no arguments. The format
	/// keeps each hole's alignment and format; formatting the arguments, and in which culture, is the
	/// handler's choice.
	/// </para>
	/// <para>
	/// A command fails when the handler throws: the exception reaches the script as any .NET
	/// exception does, with the command's place, and a <c>catch</c> may handle it. The handler runs on
	/// the script's thread. A script that names an environment not registered does not compile; one
	/// compiled before a registration is compiled again on its next run.
	/// </para>
	/// <para>
	/// A <typeparamref name="TResult"/> the script may not use (not granted with <see cref="Allow"/>,
	/// or not public) is seen as its nearest granted base class, <see cref="object"/> at the last, as a
	/// <c>dynamic</c> value is: the script can pass the value on, not use its members.
	/// </para>
	/// <para>
	/// A <typeparamref name="TResult"/> that a script's <c>await</c> takes (<see cref="Task{TResult}"/>,
	/// <see cref="ValueTask{TResult}"/>, <see cref="Task"/>, <see cref="ValueTask"/>, or any type with a <c>GetAwaiter</c>,
	/// its own or a granted extension method's) is waited for: a command is done
	/// when its clause ends, and its value is the task's result, nothing for a task that has none. The wait is an
	/// <c>await</c>'s: cancelling the run ends it, and a run with <see cref="ScriptThreads"/> off cannot wait for a task
	/// that is not done yet. The overload whose handler takes a <see cref="CancellationToken"/> lets a cancelled run
	/// stop the work the command started too.
	/// </para>
	/// <para>
	/// So granting an extension <c>GetAwaiter</c> (an "await a <see cref="TimeSpan"/>" helper, say) makes every command
	/// whose result it takes wait, as <c>await</c> would, and give what the awaiter gives. What the grants are when a
	/// script is bound decides it, not this registration.
	/// </para>
	/// </remarks>
	/// <typeparam name="TResult">The type of a command's value, as the script sees it, or a task of it.</typeparam>
	/// <param name="name">The environment's name, as a script writes it after <c>address</c>: a Reqq name.</param>
	/// <param name="handler">What runs a command.</param>
	/// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="handler"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not a name a script can write, or <typeparamref name="TResult"/>
	/// is a value type with a <c>GetAwaiter</c> that is not public or whose awaiter is not (a <see cref="ValueTask{TResult}"/> of a
	/// type that is not public), which a script could not wait for.</exception>
	public void Address<TResult>(string name, Func<FormattableString, TResult> handler)
	{
		ArgumentNullException.ThrowIfNull(handler);
		// A script sees a result of a type it may not use as its nearest granted base class, which Func's covariance gives
		// a reference type for free; a value type the compiled code cannot even name is boxed here, once, instead.
		if (Boxed<TResult>())
			Register(name, new Func<FormattableString, object?>(command => handler(command)), typeof(Func<FormattableString, object?>));
		else
			Register(name, handler, typeof(Func<FormattableString, TResult>));
	}

	/// <summary>
	/// Registers the <c>address</c> environment <paramref name="name"/>, whose handler also gets the token that stops the run
	/// (language design §8): the host's token for the run, or, in a lambda kept past its run, the token of the scope
	/// <see cref="CancelKeptCalls"/> made for the call. So a cancelled run stops the query or process a command started, not
	/// only the script's wait for it. An <c>exit</c> on another thread that ends the script while it waits does not cancel it.
	/// Otherwise as <see cref="Address{TResult}(string, Func{FormattableString, TResult})"/>.
	/// </summary>
	/// <typeparam name="TResult">The type of a command's value, as the script sees it, or a task of it.</typeparam>
	/// <param name="name">The environment's name, as a script writes it after <c>address</c>: a Reqq name.</param>
	/// <param name="handler">What runs a command, with the token that stops the run.</param>
	/// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="handler"/> is null.</exception>
	/// <exception cref="ArgumentException">As for <see cref="Address{TResult}(string, Func{FormattableString, TResult})"/>.</exception>
	public void Address<TResult>(string name, Func<FormattableString, CancellationToken, TResult> handler)
	{
		ArgumentNullException.ThrowIfNull(handler);
		if (Boxed<TResult>())
			Register(name, new Func<FormattableString, CancellationToken, object?>((command, token) => handler(command, token)), typeof(Func<FormattableString, CancellationToken, object?>));
		else
			Register(name, handler, typeof(Func<FormattableString, CancellationToken, TResult>));
	}

	/// <summary>
	/// Whether a handler's <typeparamref name="TResult"/> is a value type compiled code cannot name, so the handler is wrapped
	/// to give it boxed. A task-like value type that compiled code cannot name, or whose awaiter it cannot name, is refused:
	/// the script would wait for it as for a <c>dynamic</c> value, through a handler seen as one that gives an
	/// <see cref="object"/>, which covariance does not make of a handler that gives a struct; and boxed here, it would be no
	/// task to the script, never waited for.
	/// </summary>
	static bool Boxed<TResult>()
	{
		var type = typeof(TResult);
		if (!type.IsValueType)
			return false;
		// A public instance GetAwaiter(), as the binder looks for one (Awaitable.Find). Any such one counts, even one whose
		// awaiter lacks the rest of the pattern, which the binder would then not wait for: the binder's check is in Semantics,
		// which Hosting may not reference, and a private struct with a GetAwaiter that is no awaiter is not worth a copy of it.
		if (type.GetMethod("GetAwaiter", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, Type.EmptyTypes) is { ReturnType: var awaiter } && !(type.IsVisible && awaiter.IsVisible))
			throw new ArgumentException($"A handler's result, '{type}', is a task-like value type that is not public, or whose awaiter is not: a script could not wait for it. Return a Task instead.", "handler");
		return !type.IsVisible;
	}

	/// <summary>
	/// Registers the <c>address</c> environment <paramref name="name"/>, whose commands give no value
	/// (language design §8): a script's <c>address name "…"</c> calls <paramref name="handler"/>, and
	/// using it as a value does not compile. Otherwise as <see cref="Address{TResult}(string, Func{FormattableString, TResult})"/>.
	/// </summary>
	/// <param name="name">The environment's name, as a script writes it after <c>address</c>: a Reqq name.</param>
	/// <param name="handler">What runs a command.</param>
	/// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="handler"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not a name a script can write.</exception>
	public void Address(string name, Action<FormattableString> handler) => Register(name, handler, typeof(Action<FormattableString>));

	/// <summary>
	/// Registers the <c>address</c> environment <paramref name="name"/>, whose commands give no value and whose handler also
	/// gets the token that stops the run, as <see cref="Address{TResult}(string, Func{FormattableString, CancellationToken, TResult})"/>'s does.
	/// </summary>
	/// <param name="name">The environment's name, as a script writes it after <c>address</c>: a Reqq name.</param>
	/// <param name="handler">What runs a command, with the token that stops the run.</param>
	/// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="handler"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not a name a script can write.</exception>
	public void Address(string name, Action<FormattableString, CancellationToken> handler) => Register(name, handler, typeof(Action<FormattableString, CancellationToken>));

	/// <summary>
	/// Registers the <c>address</c> environment <paramref name="name"/>, whose handler also gets the text a command gives it
	/// with <c>with input</c> (language design §8), such as what a program reads from its standard input, and the token that
	/// stops the run. Only an environment registered so takes an input: for any other, <c>with input</c> does not compile
	/// (RQ0209). Otherwise as <see cref="Address{TResult}(string, Func{FormattableString, CancellationToken, TResult})"/>.
	/// </summary>
	/// <remarks>
	/// The input is <see langword="null"/> for a command without one, and never for a command with one: a null string is
	/// <c>""</c>. A string comes as the script has it; a sequence comes as a line for each value, each ended by <c>\n</c>, on
	/// every platform, with the values written as <c>say</c> writes them.
	/// </remarks>
	/// <typeparam name="TResult">The type of a command's value, as the script sees it, or a task of it.</typeparam>
	/// <param name="name">The environment's name, as a script writes it after <c>address</c>: a Reqq name.</param>
	/// <param name="handler">What runs a command, with its input and the token that stops the run.</param>
	/// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="handler"/> is null.</exception>
	/// <exception cref="ArgumentException">As for <see cref="Address{TResult}(string, Func{FormattableString, TResult})"/>.</exception>
	public void Address<TResult>(string name, Func<FormattableString, string?, CancellationToken, TResult> handler)
	{
		ArgumentNullException.ThrowIfNull(handler);
		if (Boxed<TResult>())
			Register(name, new Func<FormattableString, string?, CancellationToken, object?>((command, input, token) => handler(command, input, token)), typeof(Func<FormattableString, string?, CancellationToken, object?>));
		else
			Register(name, handler, typeof(Func<FormattableString, string?, CancellationToken, TResult>));
	}

	/// <summary>
	/// Registers the <c>address</c> environment <paramref name="name"/>, whose commands give no value and may have an input, as
	/// <see cref="Address{TResult}(string, Func{FormattableString, string, CancellationToken, TResult})"/>'s may.
	/// </summary>
	/// <param name="name">The environment's name, as a script writes it after <c>address</c>: a Reqq name.</param>
	/// <param name="handler">What runs a command, with its input, null when it has none, and the token that stops the run.</param>
	/// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="handler"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not a name a script can write.</exception>
	public void Address(string name, Action<FormattableString, string?, CancellationToken> handler) => Register(name, handler, typeof(Action<FormattableString, string?, CancellationToken>));

	void Register(string name, Delegate handler, Type type)
	{
		ArgumentNullException.ThrowIfNull(name);
		ArgumentNullException.ThrowIfNull(handler);
		lock (grants)
			types = types.WithEnvironment(name, handler, type);
	}

	/// <summary>
	/// Exposes <paramref name="value"/> to scripts as <paramref name="name"/> (language design §12), in place of what was
	/// exposed by that name: a script reads it as it reads a variable, in its top level, its procedures (without
	/// <c>expose</c>), its lambdas, its modules and the code it interprets, and cannot assign it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Exposing is not a grant. The name has the type <typeparamref name="T"/>, and a script uses its members only when
	/// <typeparamref name="T"/> is granted (<see cref="Allow"/>): so a host may grant an interface and expose an object that
	/// implements it, and scripts cannot make more objects of the type or reach its static members. Until then a script can
	/// hold the value and pass it on, and a use of a member is an error that lists the type in
	/// <see cref="RunResult.MissingGrants"/>. A <typeparamref name="T"/> that is not public is seen as its nearest public
	/// granted base class, <see cref="object"/> at the last.
	/// </para>
	/// <para>
	/// A script that declares the name, as a variable, a parameter or a constant, does not compile (RQ0104), nor does one
	/// that assigns it (RQ0202). A run uses what was exposed when it started; a script compiled before this call is compiled
	/// again on its next run, so a value that changes from run to run, as a request's, belongs in a getter
	/// (<see cref="ExposeProperty{T}(string, Func{T}, Action{T}?)"/>), not in an <c>Expose</c> before each run. A value of a struct is copied when the script reads it, as a read-only variable's is.
	/// </para>
	/// </remarks>
	/// <typeparam name="T">The type scripts see the value as.</typeparam>
	/// <param name="name">The name scripts read it by: a Reqq name.</param>
	/// <param name="value">The value, null too.</param>
	/// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not a name a script can write.</exception>
	public void Expose<T>(string name, T value) => ExposeProperty(name, () => value);

	/// <summary>
	/// Exposes a property to scripts as <paramref name="name"/> (language design §12), in place of what was exposed by that
	/// name: a script's read of it calls <paramref name="get"/>, and its assignment calls <paramref name="set"/>, or does not
	/// compile without one (RQ0202). Otherwise as <see cref="Expose{T}(string, T)"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Each read calls the getter again, so a property may change between two reads, or give each thread or request a value
	/// of its own, which the getter finds. A script assigns it with <c>=</c>, a compound assignment (which calls the getter,
	/// then the setter), a deconstruction or a <c>parse</c> template; not as a loop's variable, nor by <c>ref</c> or
	/// <c>out</c>, as a property is not a variable. Both run on the script's thread, and an exception either throws reaches
	/// the script as any .NET exception does, at the place of the clause that read or assigned. A getter that returns a task gives
	/// the task: it is not waited for, as an <c>address</c> handler's is.
	/// </para>
	/// </remarks>
	/// <typeparam name="T">The type scripts see the property as.</typeparam>
	/// <param name="name">The name scripts use it by: a Reqq name.</param>
	/// <param name="get">What a read calls.</param>
	/// <param name="set">What an assignment calls; null for a property scripts only read.</param>
	/// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="get"/> is null.</exception>
	/// <exception cref="ArgumentException">
	/// <paramref name="name"/> is not a name a script can write, or <paramref name="set"/> is given for a
	/// <typeparamref name="T"/> that is not public, which no script could name a value of.
	/// </exception>
	public void ExposeProperty<T>(string name, Func<T> get, Action<T>? set = null)
	{
		ArgumentNullException.ThrowIfNull(name);
		ArgumentNullException.ThrowIfNull(get);
		var type = typeof(T);
		if (!type.IsVisible && set is not null)
			throw new ArgumentException($"'{type}' is not public, so no script could name a value of it to assign: expose a public type, or give no setter.", nameof(set));
		// A struct the compiled code cannot name is boxed here, once, as an address handler's result is; a class is seen as its base by Func's covariance.
		Delegate getter = type.IsValueType && !type.IsVisible ? new Func<object?>(() => get()) : get;
		lock (grants)
			types = types.WithExposed(name, getter is Func<T> ? type : typeof(object), getter, set);
	}


	/// <summary>
	/// Compiles and runs <paramref name="source"/>. A script with compile-time errors does not run:
	/// the result has its diagnostics. A run-time error is thrown to the caller as it is (language
	/// design §7): a <see cref="Runtime.ReqqException"/> for Reqq's own errors, or the .NET exception
	/// C# would have thrown. Either says where it happened: <see cref="ScriptPlace.Of"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script runs on a script thread with a 16 MB stack, and this method waits for it: both tiers
	/// then reach <see cref="Runtime.ReqqException.MaxCallDepth"/> nested calls whatever thread the host
	/// calls from, and the next call is RQ1003 on both (language design §7). The run has the caller's
	/// cultures and execution context (so its <see cref="AsyncLocal{T}"/> values), and its thread is a
	/// background thread: a script still running does not keep the process alive by itself. Script
	/// threads are reused from run to run, by every engine in the process, and one idle for 30 seconds
	/// ends; a run that finds none idle starts one, so runs from several threads at once never wait
	/// for one another.
	/// </para>
	/// <para>
	/// In a browser or under WASI, where a thread may not be available, or with <see cref="ScriptThreads"/> false, the script
	/// runs on the caller's thread instead, and a deep recursion may end with
	/// <see cref="InsufficientExecutionStackException"/> before it reaches RQ1003.
	/// </para>
	/// <para>
	/// The same holds for a lambda of the script that .NET or the host calls on a thread of its own: it
	/// runs on that thread's stack, and the calls it makes there count from 0, apart from the run's
	/// (.NET interop §2, <i>Lambdas and delegates</i>). On a small stack a deep recursion in it may end
	/// with <see cref="InsufficientExecutionStackException"/> before it reaches RQ1003; a thread with a
	/// large stack reaches RQ1003, on both tiers alike.
	/// </para>
	/// <para>
	/// A script's <c>await</c> blocks its thread until the task is done (.NET interop §2,
	/// <i>Awaiting</i>). A script thread has no <see cref="SynchronizationContext"/>, so the tasks the
	/// script starts, or the host methods it calls start, continue on the thread pool. A task that
	/// needs the thread calling this method, such as one started on a UI thread that posts its
	/// continuation back to it, never finishes while this method waits for the script: call it from
	/// a thread no awaited task needs, or await <see cref="RunAsync"/> instead, which leaves the thread free. A
	/// run cancelled while its <c>await</c> waits stops there, without waiting for the task. In a browser or under WASI, or with <see cref="ScriptThreads"/>
	/// false, where the script runs on the caller's thread, a task that is not done yet cannot be waited for: its <c>await</c> is
	/// RQ1017.
	/// </para>
	/// <para>
	/// The engine keeps the last 16 programs it compiled, by source and path, so a script run again
	/// is not parsed, bound or (once it runs on the IL tier) compiled to IL again.
	/// </para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="path">The script's file name, for diagnostics and run-time errors; empty for none.</param>
	/// <param name="arguments">
	/// The script's arguments, which <c>parse arg</c> reads (language design §7, <i>Parsing text</i>):
	/// joined with single blanks for one template, or one per template when the templates are
	/// separated by commas. They are copied when the run starts; null is none, and a null argument
	/// reads as <c>""</c>.
	/// </param>
	/// <param name="cancellationToken">
	/// Stops the run (language design §7, <i>Cancellation</i>): the script stops at its next loop pass,
	/// <c>jump</c>, procedure or lambda call, <c>interpret</c> or <c>exit</c>, and throws
	/// <see cref="ReqqCanceledException"/> with the place it had got to; a token already cancelled stops
	/// it before it starts. No <c>catch</c> of the script catches it, and its <c>finally</c> blocks run.
	/// A .NET call the script is waiting in, such as <c>Thread.Sleep</c>, is not interrupted: the run
	/// stops once it returns.
	/// </param>
	/// <returns>The diagnostics, and the value the script passed to <c>exit</c>.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><see cref="Tier"/> is not an execution tier.</exception>
	/// <exception cref="PlatformNotSupportedException">
	/// <see cref="Tier"/> is <see cref="ExecutionTier.Compiled"/> and the process cannot run generated code (Native AOT).
	/// </exception>
	/// <exception cref="ReqqCanceledException"><paramref name="cancellationToken"/> stopped the run (RQ1010).</exception>
	public RunResult Run(string source, string path = "", IReadOnlyList<string>? arguments = null, CancellationToken cancellationToken = default)
	{
		var run = Prepare(source, path, arguments, cancellationToken, out var here);
		if (here)
			return run();

		// The script's own exception comes back with its stack trace, as if it had run on this thread.
		RunResult? result = null;
		Programs.ScriptThreads.Run(() => result = run());
		return result!;
	}

	/// <summary>
	/// Compiles <paramref name="source"/> as <see cref="Run"/> does, and does not run it: for an editor, or a build that checks
	/// its scripts. The errors and warnings are those <see cref="Run"/> would give, and <see cref="RunResult.Ran"/> is false.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Nothing of the script runs, but its modules are asked for (<see cref="Modules"/>), and the assemblies it names types of
	/// may be loaded. <see cref="Warned"/> is not called: the warnings are in the result. What was checked is not kept for a
	/// later <see cref="Run"/>, so an editor may check at every change.
	/// </para>
	/// <para>
	/// With <paramref name="grantUses"/>, a script's <c>use</c> grants what it asks for, for this check alone: who writes a
	/// script sees its real errors, and what it uses without saying so, before anyone grants anything. What the
	/// host denied (<see cref="Deny"/>) stays denied. The engine's own grants do not change.
	/// </para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="path">The script's file name, for the diagnostics and to find its modules; empty for none.</param>
	/// <param name="grantUses">Whether a <c>use</c> counts as a grant of what it names.</param>
	/// <param name="references">Libraries that the script has without a <c>requires library</c>, as for <see cref="Build"/>.</param>
	/// <returns>The diagnostics, and what the script needs that was not granted.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentException">One of the <paramref name="references"/> is no library, but a <see cref="ScriptLibrary.Refuse"/>.</exception>
	public RunResult Check(string source, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null) => Compile(source, path, grantUses, references, names: null, out _);

	/// <summary>The engine's scope with <paramref name="references"/>, those of one call, among its libraries.</summary>
	TypeScope ScopeWith(IEnumerable<ScriptLibrary>? references) =>
		(references ?? []).Aggregate(Volatile.Read(ref types), (scope, reference) => scope.WithLibrary(AssemblyOf(reference)));

	static System.Reflection.Assembly AssemblyOf(ScriptLibrary? reference) =>
		reference?.Assembly ?? throw new ArgumentException("One of them is not a library.", "references");

	/// <summary>
	/// Compiles <paramref name="source"/>, with its modules, into a program that .NET starts without the script and without this engine
	/// (docs/design/compiler.md), and does not run it. <see cref="BuildResult.WriteTo"/> writes its files.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The program has no sandbox: what the script may use is decided now, by the engine's grants, and nothing asks when it runs. It
	/// has the <c>address</c> environments <c>shell</c> and <c>capture</c> of the <c>reqq</c> command where the engine has those, and
	/// no others: a script that uses another one of the host's, or a name it exposed (<see cref="Expose"/>), can't be built (RQ0227).
	/// </para>
	/// <para>
	/// The code of its <c>interpret</c>s has what the engine grants the script, with the same two environments. It may require modules and libraries
	/// when the engine has a resolver for them, but the program can't have that one: it reads files, relative to its own folder, and with an engine that
	/// does not allow everything (<see cref="AllowEverything"/>), only modules in that folder and the libraries that the script requires itself.
	/// </para>
	/// <para>
	/// The program runs on the .NET this process runs on, or a later patch of it. The rest is as for <see cref="Check"/>.
	/// </para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="path">The script's file name, for the diagnostics, the program's run-time errors and to find its modules; empty for none.</param>
	/// <param name="name">The program's name, which its files start with: <c>main</c> for <c>main.dll</c>.</param>
	/// <param name="debug">
	/// Whether the program is to run in a debugger: .NET then runs its code as it was compiled, slower, so the debugger can stop at each clause and show
	/// each variable. Without it the program has its debug information too, but a debugger may pass over its code as not the user's own.
	/// </param>
	/// <param name="references">
	/// Libraries that the script has without a <c>requires library</c>, as what a project references: a <c>use</c> brings their types into scope,
	/// and the program gets a copy of each. Where one needs another of them, it gets that one, and not a copy that lies beside it.
	/// </param>
	/// <returns>The diagnostics, and the program when there is no error among them.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/>, <paramref name="path"/> or <paramref name="name"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> can't be a file's name, or one of the <paramref name="references"/> is no library, but a <see cref="ScriptLibrary.Refuse"/>.</exception>
	public BuildResult Build(string source, string path, string name, bool debug = false, IEnumerable<ScriptLibrary>? references = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		if (name.AsSpan().ContainsAny(Path.GetInvalidFileNameChars()))
			throw new ArgumentException($"'{name}' can't be the name of a file.", nameof(name));

		var scope = Volatile.Read(ref types);
		var modules = Modules;
		var interpretModules = InterpretModules ?? modules;
		// Where each library's file is, which the program needs a copy of.
		var files = new Dictionary<System.Reflection.Assembly, string>();
		if (Libraries is { } resolver)
			scope = scope.WithLibraryLookup((library, requiredBy) =>
			{
				if (resolver(library, requiredBy) is not { } found)
					return null;
				if (found.Assembly is { } assembly)
					files[assembly] = found.File ?? assembly.Location;
				return new LibraryAnswer(found.Assembly, found.Refused);
			});
		var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		ScriptPackages? found = null;
		if (Packages is { } packageResolver)
			scope = scope.WithPackageLookup(asked => (found = Resolve(packageResolver, asked)).Answer(asked));
		foreach (var reference in references ?? [])
		{
			var assembly = AssemblyOf(reference);
			files[assembly] = reference.File ?? assembly.Location;
			referenced.Add(assembly.GetName().Name!);
			scope = scope.WithLibrary(assembly);
		}

		return OnScriptThread(() =>
		{
			var program = Binder.Bind(ProgramCache.Parse(source, path, modules, out _), scope, built: true);
			if (program.HasErrors)
				return new BuildResult(ScriptDiagnostic.From(program), name, built: null, libraries: null);
			var built = Emit.ScriptCompiler.Build(program, name, typeof(ProgramInterpreter).GetMethod(nameof(ProgramInterpreter.Create))!, interpretModules is not null, debug, out var problems);
			// The packages' libraries lie in a folder each, so they are named, those they need too, and none is looked for beside another. What .NET has is not.
			string[] packaged = [.. found?.Files ?? []];
			referenced.UnionWith(packaged.Select(file => Path.GetFileNameWithoutExtension(file)));
			var libraries = ProgramLibraries.Find(name, built?.Program, program.Types.Libraries.Where(files.ContainsKey).Select(library => files[library]).Concat(packaged), referenced, out var clash);
			// Beside the program, where .NET looks for them by itself.
			string[] natives = [.. found?.NativeFiles ?? []];
			foreach (var native in natives)
			{
				var file = Path.GetFileName(native);
				if (file.Equals(name + ".dll", StringComparison.OrdinalIgnoreCase))
					clash ??= $"the program and the native library '{native}' would have one name";
				// Of two packages' files of one name the script had the first too.
				else if (!libraries.TryAdd(file, native) && !natives.Contains(libraries[file]))
					clash ??= $"the libraries '{libraries[file]}' and '{native}' have one name";
			}

			if (clash is not null)
				problems = [.. problems, new Diagnostic(DiagnosticCode.CannotBeBuilt, default, clash)];
			return new BuildResult([.. ScriptDiagnostic.From(program), .. ScriptDiagnostic.From(problems, program.Syntax.Source)], name, problems.Count == 0 ? built : null, libraries);
		});
	}

	/// <summary>
	/// What each piece of <paramref name="source"/> is, for an editor to color it, and what <see cref="Check"/> would give, as
	/// both take compiling it once.
	/// </summary>
	/// <remarks>
	/// It tells more apart than <see cref="ReqqSession.Classify"/>, which only parses: a constant, a procedure, a type, a namespace
	/// and a member each have a <see cref="ScriptTextKind"/> of their own wherever they are named. A script with errors has its
	/// pieces too. The text of its modules is not among them.
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="check">The diagnostics, and what the script needs that was not granted.</param>
	/// <param name="path">The script's file name, for the diagnostics and to find its modules; empty for none.</param>
	/// <param name="grantUses">Whether a <c>use</c> counts as a grant of what it names.</param>
	/// <param name="references">Libraries that the script has without a <c>requires library</c>, as for <see cref="Build"/>.</param>
	/// <returns>The pieces of <paramref name="source"/>, in order; blanks and punctuation are left out.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentException">One of the <paramref name="references"/> is no library, but a <see cref="ScriptLibrary.Refuse"/>.</exception>
	public IReadOnlyList<ScriptTextSpan> Classify(string source, out RunResult check, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
	{
		check = Compile(source, path, grantUses, references, [], out var pieces);
		return pieces;
	}

	RunResult Compile(string source, string path, bool grantUses, IEnumerable<ScriptLibrary>? references, Dictionary<int, TextKind>? names, out IReadOnlyList<ScriptTextSpan> pieces)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);

		var scope = ScopeWith(references);
		var modules = Modules;
		var trace = ScriptTraces.Binding(Trace.ToSetting(), TracePauses);
		IReadOnlyList<ScriptTextSpan> found = [];
		var result = OnScriptThread(Bind);
		pieces = found;
		return result;

		RunResult Bind()
		{
			var program = Binder.BindInterpreted(ProgramCache.Parse(source, path, modules, out _), scope, given: null, trace, grantUses: grantUses, names: names);
			if (names is not null)
			{
				// The modules' text comes after the script's own.
				var all = TextClassifier.Classify(program.Syntax, names);
				var own = all.FindIndex(piece => piece.Start >= source.Length);
				found = ScriptTextSpan.From(all, own < 0 ? all.Count : own);
			}

			return new(ScriptDiagnostic.From(program), program.MissingGrants, ran: false, exitValue: null) { MissingNamespaces = program.MissingNamespaces };
		}
	}

	/// <summary>Compiles on a script thread, as a run does, as its stack decides how deeply a script may nest (RQ0034); here where there are none.</summary>
	T OnScriptThread<T>(Func<T> compile)
	{
		if (!ScriptThreads || NoThreadsHere)
			return compile();
		var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
		T? result = default;
		Programs.ScriptThreads.Run(() =>
		{
			(CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
			result = compile();
		});
		return result!;
	}

	/// <summary>
	/// What the word before <paramref name="caret"/> in <paramref name="source"/>, a script, may be completed with, for an editor's
	/// completion list (language design §13, <i>Editors</i>). <see cref="ReqqSession.Complete"/> does the same for an entry of a session.
	/// </summary>
	/// <remarks>
	/// <para>
	/// After a dot, the members of what is left of it, extension methods included. Where a type must stand, after an <c>as</c>
	/// or an <c>of</c>, types and namespaces. In an <c>expose</c>, the script's variables. Elsewhere, the variables that have a value or a type by then, with the
	/// parameters and what the procedure exposes, the constants, the procedures, the keywords, and the types and namespaces the
	/// script may use. Nothing where a new name is written, such as a procedure's or a parameter's, nor in a string, a comment or a number.
	/// </para>
	/// <para>
	/// The whole script is compiled for it, as <see cref="Check"/> does, with a name in the word's place, and nothing runs. It may
	/// have errors elsewhere. A <c>dynamic</c> value has no members to offer, as they are known only when the script runs.
	/// </para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="caret">Where the caret is, in UTF-16 characters from the start of <paramref name="source"/>.</param>
	/// <param name="path">The script's file name, to find its modules; empty for none.</param>
	/// <param name="grantUses">Whether a <c>use</c> counts as a grant of what it names, as for <see cref="Check"/>. A <c>use</c> is then offered every type there is.</param>
	/// <param name="references">Libraries that the script has without a <c>requires library</c>, as for <see cref="Build"/>.</param>
	/// <returns>The word before the caret, which may be empty, and what may replace it.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="caret"/> is not in <paramref name="source"/>.</exception>
	/// <exception cref="ArgumentException">One of the <paramref name="references"/> is no library, but a <see cref="ScriptLibrary.Refuse"/>.</exception>
	public ScriptCompletions Complete(string source, int caret, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);
		ArgumentOutOfRangeException.ThrowIfNegative(caret);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, source.Length);
		var start = ReqqSession.WordStart(source, caret);
		var scope = ScopeWith(references);
		var modules = Modules;
		return new(start, caret - start, OnScriptThread(() => FileCompleter.Complete(source, start, caret, path, modules, scope, grantUses)));
	}

	/// <summary>
	/// What the word at <paramref name="position"/> in <paramref name="source"/>, a script, means, and where it is declared, for an
	/// editor that shows it under the mouse and goes there (language design §13, <i>Editors</i>).
	/// </summary>
	/// <remarks>
	/// The whole script is compiled for it, as <see cref="Check"/> does, and nothing runs. It may have errors. A
	/// member of a <c>dynamic</c> value is found only when the script runs, so little is said of one.
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="position">A place in the word, or right after it, in UTF-16 characters from the start of <paramref name="source"/>.</param>
	/// <param name="path">The script's file name, to find its modules; empty for none.</param>
	/// <param name="grantUses">Whether a <c>use</c> counts as a grant of what it names, as for <see cref="Check"/>.</param>
	/// <param name="references">Libraries that the script has without a <c>requires library</c>, as for <see cref="Build"/>.</param>
	/// <returns>What the word means; <see langword="null"/> for a keyword, for text that is no word, and for a name that means nothing there.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is not in <paramref name="source"/>.</exception>
	/// <exception cref="ArgumentException">One of the <paramref name="references"/> is no library, but a <see cref="ScriptLibrary.Refuse"/>.</exception>
	public ScriptWord? Describe(string source, int position, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);
		ArgumentOutOfRangeException.ThrowIfNegative(position);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(position, source.Length);
		var scope = ScopeWith(references);
		var modules = Modules;
		return OnScriptThread(() => Describer.Describe(source, position, path, modules, scope, grantUses));
	}

	/// <summary>
	/// What the call around <paramref name="position"/> in <paramref name="source"/>, a script, takes, and which of its arguments is there, for an editor that
	/// helps with them as they are typed (language design §13, <i>Editors</i>).
	/// </summary>
	/// <remarks>
	/// <para>
	/// The call is the innermost one whose brackets the place is in, of a procedure, a method, a constructor or a delegate, or a <c>call</c> without brackets.
	/// It may lack its closing bracket and its arguments, and there may be errors elsewhere.
	/// </para>
	/// <para>The whole script is compiled for it, as <see cref="Check"/> does, and nothing runs.</para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="position">Where the caret is, in UTF-16 characters from the start of <paramref name="source"/>.</param>
	/// <param name="path">The script's file name, to find its modules; empty for none.</param>
	/// <param name="grantUses">Whether a <c>use</c> counts as a grant of what it names, as for <see cref="Check"/>.</param>
	/// <param name="references">Libraries that the script has without a <c>requires library</c>, as for <see cref="Build"/>.</param>
	/// <returns>What may be called there; <see langword="null"/> outside a call, for a cast such as <c>int(x)</c>, and for what is found only when the script runs, as a member of a <c>dynamic</c> value is.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is not in <paramref name="source"/>.</exception>
	/// <exception cref="ArgumentException">One of the <paramref name="references"/> is no library, but a <see cref="ScriptLibrary.Refuse"/>.</exception>
	public ScriptCall? DescribeCall(string source, int position, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);
		ArgumentOutOfRangeException.ThrowIfNegative(position);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(position, source.Length);
		var scope = ScopeWith(references);
		var modules = Modules;
		return OnScriptThread(() => CallDescriber.Describe(source, position, path, modules, scope, grantUses));
	}
	/// <summary>
	/// Every place that names what the word at <paramref name="position"/> in <paramref name="source"/>, a script, names: the same variable, constant,
	/// procedure, parameter or label, not another one that is called the same (language design §13, <i>Editors</i>).
	/// </summary>
	/// <remarks>
	/// <para>
	/// The places are in the script and in the modules it loads, and with <paramref name="others"/> in each of those that loads the file that declares the name.
	/// The text an <c>interpret</c> runs is not looked at, as it is not known before it does.
	/// </para>
	/// <para>The whole script is compiled for it, once, as <see cref="Check"/> does, and nothing runs. It may have errors, and a clause that has one may lack a place.</para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="position">A place in the word, or right after it, in UTF-16 characters from the start of <paramref name="source"/>.</param>
	/// <param name="path">The script's file name, to find its modules; empty for none.</param>
	/// <param name="grantUses">Whether a <c>use</c> counts as a grant of what it names, as for <see cref="Check"/>.</param>
	/// <param name="references">Libraries that the script has without a <c>requires library</c>, as for <see cref="Build"/>.</param>
	/// <param name="others">Other scripts to look in, its modules among them; null for none. They are read only for a name that they can use, and compiled only when they load its file.</param>
	/// <returns>The places; <see langword="null"/> for what no script declares, such as a type, a member or a name the host exposes, and for text that is no name.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is not in <paramref name="source"/>.</exception>
	/// <exception cref="ArgumentException">One of the <paramref name="references"/> is no library, but a <see cref="ScriptLibrary.Refuse"/>.</exception>
	public ScriptReferences? FindReferences(string source, int position, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null,
		IEnumerable<ScriptFile>? others = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);
		ArgumentOutOfRangeException.ThrowIfNegative(position);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(position, source.Length);
		var group = new ScriptGroup(Modules, ScopeWith, grantUses, source, path, references, others);
		return OnScriptThread(() => Describer.References(group, source, position));
	}

	/// <summary>
	/// Gives what the word at <paramref name="position"/> in <paramref name="source"/>, a script, names another name, wherever the script names it
	/// (<see cref="FindReferences"/>; language design §13, <i>Editors</i>), or says why it can't.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script it makes is compiled and compared with the one it was. Where a word would mean something else, or there would be an error that was not
	/// there, nothing is changed. The script may have errors already, but a clause that can't be read for one keeps the old name.
	/// </para>
	/// <para>
	/// What other files may name, a procedure or a constant of a module, or a parameter of such a procedure, is renamed only with <paramref name="others"/>, in all of
	/// them: every script that loads a file that changes is compared as the script itself is. It stays when a module that has it is not among them. So does a variable that an
	/// <c>interpret</c> gives its code, as that is text. An element of a tuple that has its name from a variable keeps it: <c>(total, 2)</c> becomes
	/// <c>(total: sum, 2)</c>.
	/// </para>
	/// <para>Nothing runs, and no file is written: the changes are the answer.</para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="position">A place in the word, or right after it, in UTF-16 characters from the start of <paramref name="source"/>.</param>
	/// <param name="newName">The new name; <see langword="null"/> to ask only whether the word can be renamed, before somebody types one.</param>
	/// <param name="path">The script's file name, to find its modules; empty for none.</param>
	/// <param name="grantUses">Whether a <c>use</c> counts as a grant of what it names, as for <see cref="Check"/>.</param>
	/// <param name="references">Libraries that the script has without a <c>requires library</c>, as for <see cref="Build"/>.</param>
	/// <param name="others">
	/// Every other file that may be changed, or may use what is: the script's modules, and the scripts that require them or this one. Null, the default, when they are not
	/// known. They are read only for a name that they can use.
	/// </param>
	/// <returns>The changes, or the reason there are none (<see cref="ScriptRename.Refusal"/>).</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is not in <paramref name="source"/>.</exception>
	/// <exception cref="ArgumentException">One of the <paramref name="references"/> is no library, but a <see cref="ScriptLibrary.Refuse"/>.</exception>
	public ScriptRename Rename(string source, int position, string? newName, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null,
		IEnumerable<ScriptFile>? others = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);
		ArgumentOutOfRangeException.ThrowIfNegative(position);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(position, source.Length);
		var group = new ScriptGroup(Modules, ScopeWith, grantUses, source, path, references, others);
		return OnScriptThread(() => Renamer.Rename(group, source, position, newName));
	}

	/// <summary>The procedures and the constants that <paramref name="source"/>, a script, declares, for an editor's outline of it (language design §13, <i>Editors</i>).</summary>
	/// <remarks>The script is only parsed, so this is fast, and one with errors has an outline too. What its modules declare is not in it.</remarks>
	/// <param name="source">The script.</param>
	/// <param name="path">The script's file name, for the places; empty for none.</param>
	/// <returns>Those at the top level, in the order they are written, each with those in it.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	public IReadOnlyList<ScriptOutlineItem> Outline(string source, string path = "")
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);
		return OnScriptThread(() => Describer.Outline(source, path));
	}

	/// <summary>
	/// Compiles and runs <paramref name="source"/> as <see cref="Run"/> does, without blocking the calling thread: the
	/// task completes when the script has run (language design §12). What <see cref="Run"/> would throw, the task holds
	/// instead, the script's own exceptions with their places (<see cref="ScriptPlace.Of"/>).
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script runs on a script thread, as for <see cref="Run"/>, and the engine's properties are read when this
	/// method is called. Its own <c>await</c> still blocks its script thread (.NET interop §2, <i>Awaiting</i>): this
	/// method frees the host's thread, not the script's. So a host on a UI thread can await it there, and a task the
	/// script awaits that needs the UI thread is not kept waiting for it, as it is while <see cref="Run"/> blocks that
	/// thread. What awaits the task goes on where it chose to, never on the script thread.
	/// </para>
	/// <para>
	/// A run that <paramref name="cancellationToken"/> stops gives a cancelled task, as a C# <c>async</c> method does: awaiting
	/// it throws the run's <see cref="ReqqCanceledException"/>, with its place. So does any other
	/// <see cref="OperationCanceledException"/> the script lets out, such as that of a task it awaited that was cancelled.
	/// </para>
	/// <para>
	/// In a browser or under WASI, or with <see cref="ScriptThreads"/> false, the script runs on the caller's thread, as
	/// <see cref="Run"/> runs it there, and the task is complete when this method returns.
	/// </para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="path">The script's file name, for diagnostics and run-time errors; empty for none.</param>
	/// <param name="arguments">The script's arguments, as for <see cref="Run"/>; copied when this method is called.</param>
	/// <param name="cancellationToken">Stops the run, as for <see cref="Run"/>.</param>
	/// <returns>The diagnostics, and the value the script passed to <c>exit</c>.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	public Task<RunResult> RunAsync(string source, string path = "", IReadOnlyList<string>? arguments = null, CancellationToken cancellationToken = default)
	{
		var run = Prepare(source, path, arguments, cancellationToken, out var here);
		return Awaited(run, here);
	}

	/// <summary>
	/// <paramref name="run"/>, run on a script thread without blocking, or at once when <paramref name="here"/>: an
	/// <c>async</c> method, so that a cancellation makes the task cancelled and keeps its exception, place and all.
	/// </summary>
	internal static async Task<RunResult> Awaited(Func<RunResult> run, bool here)
	{
		if (here)
			return run();

		RunResult? result = null;
		// Not back to the caller's context: nothing here needs it, and a UI thread may be busy.
		await Programs.ScriptThreads.RunAsync(() => result = run()).ConfigureAwait(false);
		return result!;
	}

	/// <summary>
	/// Checks and reads what a run needs on the caller's thread, and gives the work that runs the script: on a script thread,
	/// with the caller's cultures, or, when <paramref name="here"/> is set (a browser, WASI, or <see cref="ScriptThreads"/> false), on
	/// the caller's own.
	/// </summary>
	Func<RunResult> Prepare(string source, string path, IReadOnlyList<string>? arguments, CancellationToken cancellationToken, out bool here)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);

		// A copy: a lambda the host keeps may read them after the run, and the host's list may change by then.
		var copied = arguments is null || arguments.Count == 0 ? [] : new string[arguments.Count];
		for (var i = 0; i < copied.Length; i++)
			copied[i] = arguments![i] ?? "";

		// Read on the caller's thread: its cultures, and the properties as they are when the run starts.
		var callerCulture = CultureInfo.CurrentCulture;
		var callerUICulture = CultureInfo.CurrentUICulture;
		var culture = Culture ?? callerCulture;
		var output = Output;
		var errors = ErrorOutput;
		var input = Input;
		var debug = Debug;
		var tier = debug ? ExecutionTier.Compiled : Tier;
		var heat = (TieredHeat, TierUpProbe);
		var scope = Volatile.Read(ref types);
		var trace = (Trace.ToSetting(), TracePauses, TraceOutput ?? output);
		var modules = Modules;
		var interpretModules = InterpretModules ?? modules;
		var limit = AsyncCallLimit;
		var warned = Warned;
		var dropped = AsyncErrorDropped;

		here = !ScriptThreads || NoThreadsHere;
		if (here)
			return () => RunHere(source, path, copied, output, errors, input, culture, tier == ExecutionTier.Tiered ? ExecutionTier.Interpreter : tier, heat, scope, modules, interpretModules, trace, null, warned, dropped, debug, cancellationToken);

		return () =>
		{
			CultureInfo.CurrentCulture = callerCulture;
			CultureInfo.CurrentUICulture = callerUICulture;
			return RunHere(source, path, copied, output, errors, input, culture, tier, heat, scope, modules, interpretModules, trace, AsyncCallThreads(here: false, limit), warned, dropped, debug, cancellationToken);
		};
	}

	RunResult RunHere(string source, string path, string[] arguments, TextWriter output, TextWriter? errors, TextReader? input, CultureInfo culture, ExecutionTier tier, (int Budget, Func<TierUp, TierUp>? Probe) heat, TypeScope scope, ModuleResolver? modules, ModuleResolver? interpretModules, (TraceSetting Setting, bool Pauses, TextWriter Output) trace, Runtime.ScriptThreadSource? threads, Action<IReadOnlyList<ScriptDiagnostic>>? warned, Action<Exception>? dropped, bool debug, CancellationToken cancellationToken)
	{
		// A tiered run may move to the IL tier while it runs, where the process can run what a compile makes.
		var tiered = tier == ExecutionTier.Tiered && RuntimeFeature.IsDynamicCodeSupported;
		var cached = programs.Get(source, path, scope, trace: ScriptTraces.Binding(trace.Setting, trace.Pauses), mayMove: tiered, modules: modules, debug: debug);
		var program = cached.Program;
		if (program.HasErrors)
			return new RunResult(cached.Diagnostics, program.MissingGrants, ran: false, exitValue: null) { MissingNamespaces = program.MissingNamespaces };
		if (cached.Diagnostics.Count > 0)
			warned?.Invoke(cached.Diagnostics);

		// The code of its interprets is compiled with the scope the script was, so it has the script's grants and environments.
		var interpret = program.Interprets ? new CodeInterpreter(interpreted, program.Types, program.InterpretSites, program.CanPause, program.IsTypedLine, interpretModules, path, "").Run : (InterpretCode?)null;
		// The run's tracer, which the code of its interprets shares, so their trace goes to the host's writer too;
		// none for a program that can neither trace nor interpret.
		var tracer = ScriptTraces.Tracer(program, trace.Output, culture, trace.Setting, trace.Pauses, input);
		var exit = Programs.AsyncErrors.Telling(dropped, drop => tier switch
		{
			// Compiled once an earlier run got hot; until then interpreted, with heat, unless the process cannot run what a compile makes.
			ExecutionTier.Tiered when cached.Loaded => cached.RunCompiled(output, errors, input, culture, arguments, interpret, cancellationToken, tracer, threads, drop),
			ExecutionTier.Tiered when tiered => ScriptInterpreter.Run(program, output, culture, arguments, cached.Environments, interpret, cancellationToken, tracer, heat.Budget, heat.Probe is { } probe ? probe(cached) : cached, input, threads, errors, drop),
			ExecutionTier.Tiered or ExecutionTier.Interpreter => ScriptInterpreter.Run(program, output, culture, arguments, cached.Environments, interpret, cancellationToken, tracer, input: input, threads: threads, errors: errors, dropped: drop),
			ExecutionTier.Compiled => cached.RunCompiled(output, errors, input, culture, arguments, interpret, cancellationToken, tracer, threads, drop),
			_ => throw new ArgumentOutOfRangeException(nameof(Tier), tier, "Not an execution tier."),
		});
		return new RunResult(cached.Diagnostics, program.MissingGrants, ran: true, exit.ToObject()) { MissingNamespaces = program.MissingNamespaces };
	}
}

/// <summary>What <see cref="ReqqEngine.Run"/> made of a script.</summary>
public sealed class RunResult
{
	internal RunResult(IReadOnlyList<ScriptDiagnostic> diagnostics, IReadOnlyList<Type> missingGrants, bool ran, object? exitValue)
	{
		Diagnostics = diagnostics;
		MissingGrants = missingGrants;
		Ran = ran;
		ExitValue = exitValue;
	}

	/// <summary>Every diagnostic the compiler reported, in source order, each with its place.</summary>
	public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; }

	/// <summary>
	/// The .NET types the script needs that the engine did not grant (<see cref="ReqqEngine.Allow"/>),
	/// in source order, each once: the ones a <c>use</c> asks for (RQ0177) and the ones it uses
	/// without one (RQ0133). Each is what <see cref="ReqqEngine.Allow"/> takes, a generic type as its
	/// definition, so a host can show them or grant them and run the script again. It is what this
	/// compile found: the members of a value whose type is not granted are not looked at, so a type
	/// reached only through one (<c>File.OpenText(f).ReadLine()</c> needs <c>StreamReader</c> once
	/// <c>File</c> is granted) is listed by the next run. Empty when the compile found nothing missing.
	/// </summary>
	public IReadOnlyList<Type> MissingGrants { get; }

	/// <summary>
	/// The namespaces a <c>use</c> asks for (RQ0177) that the engine did not grant as namespaces
	/// (<see cref="ReqqEngine.AllowNamespace"/>), in source order, each once: what that method takes. A namespace whose types
	/// were granted one by one is listed too, as the script asked for the whole namespace. Empty when nothing is missing.
	/// </summary>
	public IReadOnlyList<string> MissingNamespaces { get; internal init; } = [];

	/// <summary>Whether the script ran: <see langword="false"/> when it had compile-time errors.</summary>
	public bool Ran { get; }

	/// <summary>The value the script passed to <c>exit</c> (or a top-level <c>return</c>); <see langword="null"/> for none.</summary>
	public object? ExitValue { get; }
}
