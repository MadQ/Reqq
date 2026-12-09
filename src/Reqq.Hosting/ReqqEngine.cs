using System.Globalization;
using Reqq.Emit;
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
	/// Compiles and runs <paramref name="source"/>. A script with compile-time errors does not run:
	/// the result has its diagnostics. A run-time error is thrown to the caller as it is (language
	/// design §7): a <see cref="Runtime.ReqqException"/> for Reqq's own errors, which says where it
	/// happened, or the .NET exception C# would have thrown.
	/// </summary>
	/// <param name="source">The script.</param>
	/// <param name="path">The script's file name, for diagnostics and run-time errors; empty for none.</param>
	/// <returns>The diagnostics, and the value the script passed to <c>exit</c>.</returns>
	public RunResult Run(string source, string path = "")
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(path);

		var program = Binder.Bind(Parser.Parse(SourceText.From(source, path)));
		if (program.HasErrors)
			return new RunResult(program.Diagnostics, ran: false, exitValue: null);

		var culture = Culture ?? CultureInfo.CurrentCulture;
		var exit = Tier switch
		{
			ExecutionTier.Interpreter => TreeWalker.Run(program, Output, culture),
			ExecutionTier.Compiled => ScriptCompiler.Run(program, Output, culture),
			_ => throw new ArgumentOutOfRangeException(nameof(Tier), Tier, "Not an execution tier."),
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
