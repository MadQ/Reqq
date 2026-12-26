using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;

namespace Reqq.Emit;

/// <summary>
/// The IL tier: compiles a <see cref="BoundProgram"/> to an assembly and runs it (language design
/// §11). <see cref="Load"/> loads it into a collectible <see cref="AssemblyLoadContext"/> of its own
/// for as many runs as the host wants; <see cref="Run"/> loads, runs once and unloads.
/// </summary>
/// <remarks>
/// The assembly is built with <see cref="System.Reflection.Emit.PersistedAssemblyBuilder"/> and loaded
/// from its bytes, so the same bytes can be verified (the tests run ILVerify on them) or written to
/// disk to read in a decompiler. Hosts without dynamic code (Native AOT) cannot use this tier.
/// </remarks>
public static class ScriptCompiler
{
	/// <summary>
	/// The image of each program compiled, for as long as the program lives: a host that runs a bound
	/// program again (<c>ReqqEngine</c> keeps its recent ones) loads the same bytes without emitting them again.
	/// </summary>
	static readonly ConditionalWeakTable<BoundProgram, CompiledImage> Images = new();

	/// <summary>
	/// Compiles and runs <paramref name="program"/> once, writing what it says to <paramref name="output"/>
	/// and formatting with <paramref name="culture"/>, with <paramref name="arguments"/> for <c>parse arg</c>
	/// (none when null), then unloads it. Returns the value of its <c>exit</c>
	/// (or top-level <c>return</c>), null when it has none. A run-time error is thrown with its place: a
	/// <see cref="ReqqException"/>, or the .NET exception C# would have thrown (<see cref="ScriptErrors.TryGetPlace"/>).
	/// A host that runs a program again should <see cref="Load"/> it once instead: every load
	/// JIT-compiles the script again. <paramref name="threads"/> are where the bodies of its <c>async</c> calls run
	/// (<see cref="ScriptRun.Threads"/>), as for <see cref="LoadedScript.Run"/>; with none, each runs on its caller's thread.
	/// </summary>
	/// <exception cref="InvalidOperationException">The program has compile-time errors.</exception>
	/// <exception cref="PlatformNotSupportedException">The process cannot run generated code (Native AOT).</exception>
	/// <exception cref="ReqqCanceledException"><paramref name="cancellationToken"/> cancelled the run (<see cref="LoadedScript.Run"/>).</exception>
	public static ReqqValue Run(BoundProgram program, TextWriter output, CultureInfo culture, string[]? arguments = null, Delegate[]? environments = null, CancellationToken cancellationToken = default, ScriptThreadSource? threads = null)
	{
		using var script = Load(program);
		return script.Run(output, culture, arguments, environments, cancellationToken: cancellationToken, threads: threads);
	}

	/// <summary>
	/// Compiles <paramref name="program"/> (once for as long as the program lives) and loads it, to be
	/// run any number of times. The caller disposes it to unload the code. With <paramref name="debug"/> it is for a debugger, as a program of
	/// <see cref="Build"/> is, and its PDB is loaded with it; it is then compiled at each call.
	/// </summary>
	/// <exception cref="InvalidOperationException">The program has compile-time errors.</exception>
	/// <exception cref="PlatformNotSupportedException">The process cannot run generated code (Native AOT).</exception>
	public static LoadedScript Load(BoundProgram program, bool debug = false)
	{
		if (!RuntimeFeature.IsDynamicCodeSupported)
			throw new PlatformNotSupportedException("The IL tier needs dynamic code, which this process does not support (Native AOT): use the interpreter.");

		return new LoadedScript(debug ? ScriptBuilder.Build(program, debug: true) : Images.GetValue(program, Compile), program.Types.Libraries);
	}

	/// <summary>
	/// Builds <paramref name="program"/>, which was bound for it (<see cref="Binder.Bind"/>), into the program <paramref name="name"/>: the
	/// bytes of an assembly with an entry point, which needs <c>Reqq.Runtime</c> and <c>Reqq.Program</c> beside it, and those of its PDB, by which a
	/// debugger finds the script's clauses and variables; with <paramref name="debug"/> the JIT does not optimize it, as a debugger needs it to stop at each clause. Null when it has something
	/// a program can't have, which <paramref name="problems"/> says, in source order. One that interprets code gets what runs it from
	/// <paramref name="interpreter"/>, a public static method that makes an <see cref="InterpretCode"/> of what <see cref="ProgramCode.Write"/> wrote and a type of the
	/// program's, and then needs that method's library too; <paramref name="loadsModules"/> says whether the code may require modules.
	/// </summary>
	/// <exception cref="InvalidOperationException">The program has compile-time errors.</exception>
	public static (byte[] Program, byte[] Symbols)? Build(BoundProgram program, string name, MethodInfo interpreter, bool loadsModules, bool debug, out IReadOnlyList<Diagnostic> problems)
	{
		var built = ScriptBuilder.BuildProgram(program, name, interpreter, loadsModules, debug, out var found);
		problems = found;
		return found.Count == 0 ? built : null;
	}

	/// <summary>Compiles <paramref name="program"/> without running it.</summary>
	internal static CompiledImage Compile(BoundProgram program) => ScriptBuilder.Build(program, debug: false);
}

/// <summary>
/// A collectible context for one script's assembly. The assembly refers to Reqq.Runtime, which must
/// be the host's own copy (its type tags are compared by reference), so that one is handed back
/// whichever context the host itself runs in. So are the <paramref name="libraries"/> the script requires, and what they need, which
/// a host may have loaded in a context of its own.
/// </summary>
sealed class ScriptLoadContext(ImmutableArray<Assembly> libraries) : AssemblyLoadContext("Reqq script", isCollectible: true)
{
	static readonly Assembly runtime = typeof(ReqqValue).Assembly;

	protected override Assembly? Load(AssemblyName assemblyName)
	{
		if (AssemblyName.ReferenceMatchesDefinition(assemblyName, runtime.GetName()))
			return runtime;
		foreach (var library in libraries)
			if (library.GetName().Name == assemblyName.Name)
				return library;
		// The packages of a script have one context, which knows all that they need.
		foreach (var library in libraries)
			if (GetLoadContext(library) is PackageContext packages && packages.Find(assemblyName) is { } found)
				return found;
		// What a library needs is beside it, in its context; the interpreter found it by the library asking.
		foreach (var library in libraries)
			if (Array.Exists(library.GetReferencedAssemblies(), r => r.Name == assemblyName.Name))
				foreach (var loaded in GetLoadContext(library)?.Assemblies ?? [])
					if (loaded.GetName().Name == assemblyName.Name)
						return loaded;
		return null;
	}
}
