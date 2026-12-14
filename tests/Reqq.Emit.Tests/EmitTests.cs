using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using ILVerify;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Emit.Tests;

/// <summary>
/// What the conformance suite cannot see of the IL tier. A script whose IL is invalid can still
/// print the right output (the JIT accepts much that is not verifiable, and the conformance cases
/// do not reach every path of a method), and a load context that never unloads gives the right
/// output too, while a host that runs scripts for days slowly fills with dead code.
/// </summary>
public partial class EmitTests
{
	static string CasesRoot => Path.Combine(AppContext.BaseDirectory, "cases");

	/// <summary>
	/// Every conformance case that compiles, as its path under <c>cases/</c>. The cases with a
	/// <c>-- invalid:</c> marker have errors and never reach the IL tier, so they are left out here.
	/// </summary>
	public static IEnumerable<string> CompilingCases() =>
		Directory.EnumerateFiles(CasesRoot, "*.reqq", SearchOption.AllDirectories)
			.Where(file => !File.ReadAllText(file).StartsWith("-- invalid:", StringComparison.Ordinal))
			.Select(file => Path.GetRelativePath(CasesRoot, file).Replace('\\', '/'))
			.Order(StringComparer.Ordinal);

	/// <summary>
	/// The assembly every conformance program compiles to passes ILVerify with no errors: every
	/// method's stack is balanced and typed at every instruction, every branch stays inside its
	/// protected region (a <c>return</c> or <c>exit</c> from inside the method's <c>try</c> must be
	/// a <c>leave</c>), and every call gets the argument types it declares.
	/// </summary>
	/// <remarks>
	/// The conformance programs are the inputs because they are written to cover the language's
	/// features: each new case grows this test as well. ILVerify checks every method of the image
	/// whole, including the branches a run did not take, such as the null path of a lifted operator
	/// or the dynamic path of a loop over a collection. An error lists the method and ILVerify's
	/// message, which names the IL offset.
	/// </remarks>
	[Test]
	[MethodDataSource(nameof(CompilingCases))]
	public async Task A_conformance_program_compiles_to_verifiable_IL(string name)
	{
		var source = File.ReadAllText(Path.Combine(CasesRoot, name)).Replace("\r\n", "\n");
		var program = Binder.Bind(Parser.Parse(SourceText.From(source, name)), TypeScope.SafeCore.With(Grants(source)));
		await Assert.That(program.HasErrors).IsFalse().Because("only a program without errors is compiled");

		var image = ScriptCompiler.Compile(program);
		using var reader = new PEReader(new MemoryStream(image.Assembly));
		var metadata = reader.GetMetadataReader();
		var verifier = new Verifier(Assemblies);
		verifier.SetSystemModuleName(new AssemblyNameInfo(typeof(object).Assembly.GetName().Name!));
		var errors = verifier.Verify(reader)
			.Select(result => $"{MethodName(metadata, result.Method)}: {result.Code} {result.Message}")
			.ToArray();
		await Assert.That(errors).IsEmpty();
	}

	/// <summary>The types a case's <c>-- grant:</c> lines name, as the conformance suite grants them (<c>cases/README.md</c>).</summary>
	/// <remarks>The same pattern and split as the conformance runner's, so the two cannot read a case differently.</remarks>
	static IEnumerable<Type> Grants(string source) =>
		GrantLine().Matches(source)
			.SelectMany(grant => grant.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
			.Select(name => Type.GetType(name, throwOnError: true)!);

	/// <summary>A line <c>-- grant: System.Threading.Tasks.Task …</c>, as in <c>ConformanceTests</c>.</summary>
	[System.Text.RegularExpressions.GeneratedRegex(@"^-- grant:(.+)$", System.Text.RegularExpressions.RegexOptions.Multiline)]
	private static partial System.Text.RegularExpressions.Regex GrantLine();

	static string MethodName(MetadataReader metadata, MethodDefinitionHandle handle) =>
		handle.IsNil ? "(type)" : metadata.GetString(metadata.GetMethodDefinition(handle).Name);

	/// <summary>
	/// After <see cref="ScriptCompiler.Run"/> returns, the script's assembly is unloaded once the
	/// garbage collector has run: nothing the run leaves behind (in Reqq.Runtime, in the compiler,
	/// in the output) refers to the script's objects or types. This holds after a run that ends
	/// normally and after one that ends with a run-time error, whose exception has a stack trace
	/// into the script's code; once that exception is dropped too, nothing keeps the code alive.
	/// </summary>
	/// <remarks>
	/// <para>
	/// What fails it is a reference that outlives the run, such as a cache of the script's
	/// <c>CompiledScript</c> (tried by hand: the test then finds both assemblies still loaded). It
	/// cannot tell an explicit <see cref="AssemblyLoadContext.Unload"/> from none: a collectible
	/// context nobody refers to is finalized, and its finalizer starts the unload itself. The
	/// explicit call only lets the unload start sooner.
	/// </para>
	/// <para>
	/// The runs happen in a method that is not inlined, so no reference to the script's objects
	/// survives on this method's stack. Unloading finishes after the context's loader is
	/// finalized, so the test collects and waits for finalizers a few times before it looks, as
	/// the .NET documentation on unloadability does. It runs alone, so that no other test's script
	/// is counted while it is loaded.
	/// </para>
	/// </remarks>
	[Test]
	[NotInParallel]
	public async Task A_run_unloads_the_scripts_code()
	{
		RunScripts();
		for (var i = 0; i < 10 && LoadedScripts() > 0; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}

		await Assert.That(LoadedScripts()).IsEqualTo(0);
	}

	/// <summary>One script that says something and exits with a value, one that overflows an int inside a procedure.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	static void RunScripts()
	{
		var output = new StringWriter(CultureInfo.InvariantCulture);
		ScriptCompiler.Run(Bind("say \"hello\"\nexit 3"), output, CultureInfo.InvariantCulture);
		try
		{
			ScriptCompiler.Run(Bind("say twice(2147483647)\nprocedure twice(n as int)\n\treturn n * 2\nend"), output, CultureInfo.InvariantCulture);
		}
		catch (OverflowException)
		{
		}
	}

	/// <summary>The scripts' assemblies still loaded in this process.</summary>
	static int LoadedScripts() => AppDomain.CurrentDomain.GetAssemblies().Count(assembly => assembly.GetName().Name == "ReqqScript");

	static BoundProgram Bind(string source) => Binder.Bind(Parser.Parse(SourceText.From(source, "")));

	/// <summary>
	/// The verifier's resolver, shared by every test (a <see cref="Verifier"/> itself is not thread-safe,
	/// so each test makes its own). It resolves an assembly reference by its simple name to the file
	/// this process loaded it from: the scripts refer only to the core library and Reqq.Runtime, and
	/// both are among the trusted platform assemblies of the test host.
	/// </summary>
	static readonly TrustedAssemblies Assemblies = new();

	/// <summary>An <see cref="IResolver"/> over the trusted platform assemblies, each opened once and kept for the run.</summary>
	sealed class TrustedAssemblies : IResolver
	{
		readonly Dictionary<string, string> paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
			.ToDictionary(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, PEReader> readers = new(StringComparer.OrdinalIgnoreCase);
		readonly Lock gate = new();

		public PEReader? ResolveAssembly(AssemblyNameInfo assemblyName)
		{
			lock (gate)
			{
				if (readers.TryGetValue(assemblyName.Name, out var reader))
					return reader;
				if (!paths.TryGetValue(assemblyName.Name, out var path))
					return null;
				return readers[assemblyName.Name] = new PEReader(File.OpenRead(path));
			}
		}

		public PEReader? ResolveModule(AssemblyNameInfo referencingAssembly, string fileName) => null;
	}
}
