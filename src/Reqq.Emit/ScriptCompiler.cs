using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Reqq.Runtime;
using Reqq.Semantics.Binding;

namespace Reqq.Emit;

/// <summary>
/// The IL tier: compiles a <see cref="BoundProgram"/> to an assembly and runs it (language design
/// §11). Each run loads its assembly into a collectible <see cref="AssemblyLoadContext"/> of its own
/// and unloads it afterwards, so a host that runs many scripts does not keep their code.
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
	/// Compiles and runs <paramref name="program"/>, writing what it says to <paramref name="output"/>
	/// and formatting with <paramref name="culture"/>. Returns the value of its <c>exit</c> (or top-level
	/// <c>return</c>), null when it has none. A run-time error is thrown: a <see cref="ReqqException"/>
	/// knows where it happened, a .NET exception is what C# would have thrown.
	/// </summary>
	/// <exception cref="InvalidOperationException">The program has compile-time errors.</exception>
	/// <exception cref="PlatformNotSupportedException">The process cannot run generated code (Native AOT).</exception>
	public static ReqqValue Run(BoundProgram program, TextWriter output, CultureInfo culture)
	{
		if (!RuntimeFeature.IsDynamicCodeSupported)
			throw new PlatformNotSupportedException("The IL tier needs dynamic code, which this process does not support (Native AOT): use the interpreter.");

		var image = Images.GetValue(program, ScriptBuilder.Build);
		var context = new ScriptLoadContext();
		try
		{
			return Load(image, context, output, culture).Run();
		}
		finally
		{
			context.Unload();
		}
	}

	/// <summary>Compiles <paramref name="program"/> without running it.</summary>
	internal static CompiledImage Compile(BoundProgram program) => ScriptBuilder.Build(program);

	/// <summary>Loads a compiled script into <paramref name="context"/> and makes the object that runs it.</summary>
	internal static CompiledScript Load(CompiledImage image, AssemblyLoadContext context, TextWriter output, CultureInfo culture)
	{
		var assembly = context.LoadFromStream(new MemoryStream(image.Assembly));
		var type = assembly.GetType(ScriptBuilder.TypeName, throwOnError: true)!;
		return (CompiledScript)Activator.CreateInstance(type, output, culture, image.Path, image.Places)!;
	}
}

/// <summary>
/// A collectible context for one script's assembly. The assembly refers to Reqq.Runtime, which must
/// be the host's own copy (its type tags are compared by reference), so that one is handed back
/// whichever context the host itself runs in.
/// </summary>
sealed class ScriptLoadContext() : AssemblyLoadContext("Reqq script", isCollectible: true)
{
	static readonly Assembly runtime = typeof(ReqqValue).Assembly;

	protected override Assembly? Load(AssemblyName assemblyName) =>
		AssemblyName.ReferenceMatchesDefinition(assemblyName, runtime.GetName()) ? runtime : null;
}
