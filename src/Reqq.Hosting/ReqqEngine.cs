using System.Globalization;
using System.Runtime.ExceptionServices;
using Reqq.Interpreter;
using Reqq.Semantics.Binding;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>Which execution tier runs a script (language design §11).</summary>
public enum ExecutionTier
{
	/// <summary>
	/// The tree-walking interpreter. It needs no <c>Reflection.Emit</c>, so it is also the tier for
	/// Native AOT hosts.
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
/// This is the first slice of the API: a script's output, its culture and its tier. Exposing host
/// objects, <c>address</c> environments and the sandbox policy come with the language features
/// that need them.
/// </remarks>
public sealed class ReqqEngine
{
	/// <summary>Where <c>say</c> writes. <see cref="Console.Out"/> unless set.</summary>
	public TextWriter Output { get; set; } = Console.Out;

	/// <summary>
	/// The culture scripts format and parse numbers in, unless a script pins its own with
	/// <c>#culture</c> (numeric model §6). <see langword="null"/>, the default, is the current
	/// culture of the thread that runs the script.
	/// </summary>
	public CultureInfo? Culture { get; set; }

	/// <summary>The execution tier that runs scripts. <see cref="ExecutionTier.Interpreter"/> unless set.</summary>
	public ExecutionTier Tier { get; set; } = ExecutionTier.Interpreter;

	/// <summary>
	/// The stack of the thread a script runs on: room for <see cref="Runtime.ReqqException.MaxCallDepth"/>
	/// calls on either tier, several times over (the interpreter takes some 2.4 KB of stack a call), so
	/// a deep recursion ends with RQ1003 on both rather than with the host thread's stack.
	/// </summary>
	const int ScriptStackSize = 16 * 1024 * 1024;

	readonly ProgramCache programs = new();

	/// <summary>
	/// Compiles and runs <paramref name="source"/>. A script with compile-time errors does not run:
	/// the result has its diagnostics. A run-time error is thrown to the caller as it is (language
	/// design §7): a <see cref="Runtime.ReqqException"/> for Reqq's own errors, which says where it
	/// happened, or the .NET exception C# would have thrown.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The script runs on a thread of its own with a 16 MB stack, and this method waits for it: both
	/// tiers then reach <see cref="Runtime.ReqqException.MaxCallDepth"/> nested calls whatever thread
	/// the host calls from, and the next call is RQ1003 on both (language design §7). The thread has
	/// the caller's culture, and is a background thread: a script still running does not keep the
	/// process alive by itself.
	/// </para>
	/// <para>
	/// In a browser or under WASI, where a thread may not be available, the script runs on the
	/// caller's thread instead, and a deep recursion may end with
	/// <see cref="InsufficientExecutionStackException"/> before it reaches RQ1003.
	/// </para>
	/// <para>
	/// The engine keeps the last 16 programs it compiled, by source and path, so a script run again
	/// is not parsed, bound or (on <see cref="ExecutionTier.Compiled"/>) compiled to IL again.
	/// </para>
	/// </remarks>
	/// <param name="source">The script.</param>
	/// <param name="path">The script's file name, for diagnostics and run-time errors; empty for none.</param>
	/// <returns>The diagnostics, and the value the script passed to <c>exit</c>.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="path"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><see cref="Tier"/> is not an execution tier.</exception>
	/// <exception cref="PlatformNotSupportedException">
	/// <see cref="Tier"/> is <see cref="ExecutionTier.Compiled"/> and the process cannot run generated code (Native AOT).
	/// </exception>
	public RunResult Run(string source, string path = "")
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);

		// Read on the caller's thread: its cultures, and the properties as they are when the run starts.
		var callerCulture = CultureInfo.CurrentCulture;
		var callerUICulture = CultureInfo.CurrentUICulture;
		var culture = Culture ?? callerCulture;
		var output = Output;
		var tier = Tier;

		if (OperatingSystem.IsBrowser() || OperatingSystem.IsWasi())
			return RunHere(source, path, output, culture, tier);

		RunResult? result = null;
		ExceptionDispatchInfo? error = null;
		var thread = new Thread(() =>
		{
			CultureInfo.CurrentCulture = callerCulture;
			CultureInfo.CurrentUICulture = callerUICulture;
			try
			{
				result = RunHere(source, path, output, culture, tier);
			}
			catch (Exception e)
			{
				error = ExceptionDispatchInfo.Capture(e);
			}
		}, ScriptStackSize) { Name = "Reqq script", IsBackground = true };
		thread.Start();
		thread.Join();

		// The script's own exception, with its stack trace, as if it had run on this thread.
		error?.Throw();
		return result!;
	}

	RunResult RunHere(string source, string path, TextWriter output, CultureInfo culture, ExecutionTier tier)
	{
		var cached = programs.Get(source, path);
		var program = cached.Program;
		if (program.HasErrors)
			return new RunResult(program.Diagnostics, ran: false, exitValue: null);

		var exit = tier switch
		{
			ExecutionTier.Interpreter => TreeWalker.Run(program, output, culture),
			ExecutionTier.Compiled => cached.RunCompiled(output, culture),
			_ => throw new ArgumentOutOfRangeException(nameof(Tier), tier, "Not an execution tier."),
		};
		return new RunResult(program.Diagnostics, ran: true, exit.ToObject());
	}
}

/// <summary>What <see cref="ReqqEngine.Run"/> made of a script.</summary>
public sealed class RunResult
{
	internal RunResult(IReadOnlyList<Diagnostic> diagnostics, bool ran, object? exitValue)
	{
		Diagnostics = diagnostics;
		Ran = ran;
		ExitValue = exitValue;
	}

	/// <summary>Every diagnostic the compiler reported, in source order.</summary>
	public IReadOnlyList<Diagnostic> Diagnostics { get; }

	/// <summary>Whether the script ran: <see langword="false"/> when it had compile-time errors.</summary>
	public bool Ran { get; }

	/// <summary>The value the script passed to <c>exit</c> (or a top-level <c>return</c>); <see langword="null"/> for none.</summary>
	public object? ExitValue { get; }
}
