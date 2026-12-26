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
	/// <c>-- invalid:</c> marker have errors and never reach the IL tier, so they are left out here,
	/// as are the modules in <c>lib/</c> folders, which are no cases (cases/README.md): they compile
	/// with the cases that require them.
	/// </summary>
	public static IEnumerable<string> CompilingCases() =>
		Directory.EnumerateFiles(CasesRoot, "*.reqq", SearchOption.AllDirectories)
			.Where(file => !File.ReadAllText(file).StartsWith("-- invalid:", StringComparison.Ordinal))
			.Select(file => Path.GetRelativePath(CasesRoot, file).Replace('\\', '/'))
			.Where(name => !name.StartsWith("lib/", StringComparison.Ordinal) && !name.Contains("/lib/", StringComparison.Ordinal))
			.Order(StringComparer.Ordinal);

	/// <summary>
	/// A case's modules, found as the conformance runner finds them: a file relative to the one that requires it, the
	/// case's path being relative to <c>cases/</c>.
	/// </summary>
	static ModuleText? CaseModule(string name, string requiredBy)
	{
		var path = Path.GetFullPath(name, Path.GetDirectoryName(Path.GetFullPath(requiredBy, CasesRoot))!);
		return File.Exists(path) ? new ModuleText(path, File.ReadAllText(path)) : null;
	}

	/// <summary>A case's libraries, found the same way and loaded.</summary>
	static LibraryAnswer? CaseLibrary(string name, string requiredBy) =>
		new(System.Reflection.Assembly.LoadFrom(Path.GetFullPath(name, Path.GetDirectoryName(Path.GetFullPath(requiredBy, CasesRoot))!)));

	/// <summary>A case's packages (<c>cases/README.md</c>): each has the one library of its name, among those of the cases.</summary>
	static PackageAnswer CasePackages(System.Collections.Immutable.ImmutableArray<PackageRequest> packages) =>
		new(casePackages, [], [.. packages.Select(p => casePackages.Find(new System.Reflection.AssemblyName(p.Id))!)], new Dictionary<string, (string, string)> { ["Acme.Widgets"] = ("Acme.Widgets", "1.2.0"), ["Acme.Gears"] = ("Acme.Gears", "1.0.0") });

	static readonly PackageContext casePackages = new(Directory.EnumerateFiles(Path.Combine(CasesRoot, "libraries", "lib"), "Acme.*.dll"));

	/// <summary>
	/// The assembly every conformance program compiles to passes ILVerify with no errors: every
	/// method's stack is balanced and typed at every instruction, every branch stays inside its
	/// protected region (a <c>return</c> or <c>exit</c> from inside the method's <c>try</c> must be
	/// a <c>leave</c>), and every call gets the argument types it declares.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The conformance programs are the inputs because they are written to cover the language's
	/// features: each new case grows this test as well. ILVerify checks every method of the image
	/// whole, including the branches a run did not take, such as the null path of a lifted operator
	/// or the dynamic path of a loop over a collection. An error lists the method, ILVerify's
	/// message and its arguments, which name the IL offset.
	/// </para>
	/// <para>
	/// One report is left out: ILVerify's false stack underflow at a filter nested in a
	/// <c>finally</c> (<see cref="IsFilterInsideFinally"/>), which it reports for C#'s own IL too.
	/// </para>
	/// </remarks>
	[Test]
	[MethodDataSource(nameof(CompilingCases))]
	public async Task A_conformance_program_compiles_to_verifiable_IL(string name)
	{
		var source = File.ReadAllText(Path.Combine(CasesRoot, name)).Replace("\r\n", "\n");
		var tree = Modules.Parse(SourceText.From(source, name), abutment: true, isChecked: true, CaseModule, out _);
		var program = Binder.Bind(tree, Environments(source, Grants(source)).WithLibraryLookup(CaseLibrary).WithPackageLookup(CasePackages));
		await Assert.That(program.HasErrors).IsFalse().Because("only a program without errors is compiled");

		var image = ScriptCompiler.Compile(program);
		using var reader = new PEReader(new MemoryStream(image.Assembly));
		var metadata = reader.GetMetadataReader();
		var verifier = new Verifier(Assemblies);
		verifier.SetSystemModuleName(new AssemblyNameInfo(typeof(object).Assembly.GetName().Name!));
		var errors = verifier.Verify(reader)
			.Where(result => !IsFilterInsideFinally(reader, metadata, result))
			.Select(result => $"{MethodName(metadata, result.Method)}: {result.Code} {result.Message}"
				+ string.Concat((result.ErrorArguments ?? []).Select(argument => $" {argument.Name}={argument.Value}")))
			.ToArray();
		await Assert.That(errors).IsEmpty();
	}

	/// <summary>
	/// Whether <paramref name="result"/> is ILVerify's false report for a filter nested in a
	/// <c>finally</c> or fault handler: a stack underflow at the filter's first instruction, where
	/// ILVerify does not push the exception the filter starts with. A Reqq <c>try … catch</c> inside
	/// a <c>finally</c> compiles to that shape, which the JIT runs correctly (conformance case
	/// <c>errors/nested</c>).
	/// </summary>
	/// <remarks>
	/// Narrow on purpose: the error code, the offset and the region shape must all match, so a real
	/// underflow anywhere else in the method, or in a filter elsewhere, is still reported.
	/// <see cref="ILVerify_wrongly_rejects_a_filter_inside_a_finally_in_CSharps_own_IL"/> shows it is
	/// ILVerify's, and fails once ILVerify is fixed, when this goes too.
	/// </remarks>
	static bool IsFilterInsideFinally(PEReader reader, MetadataReader metadata, VerificationResult result)
	{
		if (result.Code != VerifierError.StackUnderflow || result.Method.IsNil)
			return false;
		int? offset = null;
		foreach (var argument in result.ErrorArguments ?? [])
			if (argument.Name == "Offset" && argument.Value is int at)
				offset = at;
		if (offset is null)
			return false;

		var regions = reader.GetMethodBody(metadata.GetMethodDefinition(result.Method).RelativeVirtualAddress).ExceptionRegions;
		foreach (var filter in regions)
		{
			if (filter.Kind != ExceptionRegionKind.Filter || filter.FilterOffset != offset)
				continue;
			foreach (var outer in regions)
				if (outer.Kind is ExceptionRegionKind.Finally or ExceptionRegionKind.Fault
					&& filter.TryOffset >= outer.HandlerOffset && filter.TryOffset < outer.HandlerOffset + outer.HandlerLength)
					return true;
		}

		return false;
	}

	/// <summary>
	/// The shape <see cref="IsFilterInsideFinally"/> excuses, as C# compiles it: a <c>catch … when</c>
	/// inside a <c>finally</c>. Never called; it is here to be verified.
	/// </summary>
	static int FilterInsideFinally(int x)
	{
		try
		{
			x++;
		}
		finally
		{
			try
			{
				x--;
			}
			catch (Exception e) when (e.Message.Length > x)
			{
				x = 0;
			}
		}

		return x;
	}

	/// <summary>
	/// ILVerify (Microsoft.ILVerification 11.0.1) reports a stack underflow for C#'s own IL of
	/// <see cref="FilterInsideFinally"/>, at the start of its filter: the report
	/// <see cref="IsFilterInsideFinally"/> excuses in Reqq's IL, which has the same shape. The C#
	/// compiler's IL is the reference here, so the report is ILVerify's mistake, not the IL tier's.
	/// </summary>
	/// <remarks>
	/// This test checks the excuse, not the IL tier: it fails when ILVerify stops making the report
	/// (then delete it and <see cref="IsFilterInsideFinally"/>), or makes it somewhere the excuse
	/// does not cover (then the excuse is wrong).
	/// </remarks>
	[Test]
	public async Task ILVerify_wrongly_rejects_a_filter_inside_a_finally_in_CSharps_own_IL()
	{
		var path = typeof(EmitTests).Assembly.Location;
		using var reader = new PEReader(File.OpenRead(path));
		var metadata = reader.GetMetadataReader();
		var verifier = new Verifier(Assemblies);
		verifier.SetSystemModuleName(new AssemblyNameInfo(typeof(object).Assembly.GetName().Name!));
		var method = metadata.MethodDefinitions.First(handle => metadata.GetString(metadata.GetMethodDefinition(handle).Name) == nameof(FilterInsideFinally));
		var results = verifier.Verify(reader, method).ToArray();
		await Assert.That(results.Length).IsEqualTo(1);
		await Assert.That(IsFilterInsideFinally(reader, metadata, results[0])).IsTrue();
	}

	/// <summary>
	/// The safe core with what a case's <c>-- grant:</c> lines name (a type, or a namespace when the name is no type) granted
	/// and its <c>-- deny:</c> lines' types taken away, as the conformance suite does (<c>cases/README.md</c>).
	/// </summary>
	/// <remarks>The same patterns and split as the conformance runner's, so the two cannot read a case differently.</remarks>
	static TypeScope Grants(string source)
	{
		var scope = TypeScope.SafeCore;
		foreach (var name in Names(GrantLine(), source))
			scope = Type.GetType(name, throwOnError: false) is { } type ? scope.With([type]) : scope.WithNamespace(name);
		return scope.WithDenied(Names(DenyLine(), source).Select(name => Type.GetType(name, throwOnError: true)!));

		static IEnumerable<string> Names(System.Text.RegularExpressions.Regex line, string source) =>
			line.Matches(source).SelectMany(grant => grant.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
	}

	/// <summary>
	/// <paramref name="types"/> with the environments of the case's <c>-- address:</c> lines, of the
	/// delegate types the conformance suite registers them with (<c>echo</c> and <c>fail</c> give a
	/// string, <c>count</c> an <c>int</c>, <c>log</c> nothing): only their types matter to the compiled
	/// code, which loads the handler from the run.
	/// </summary>
	static TypeScope Environments(string source, TypeScope types)
	{
		foreach (System.Text.RegularExpressions.Match address in AddressLine().Matches(source))
			foreach (var name in address.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
				types = types.WithEnvironment(name, name switch
				{
					"count" => new Func<FormattableString, int>(command => command.ArgumentCount),
					"log" => new Action<FormattableString>(_ => { }),
					"feed" or "sort" => new Func<FormattableString, string?, CancellationToken, string>((command, _, _) => command.Format),
					"feedlog" => new Action<FormattableString, string?, CancellationToken>((_, _, _) => { }),
					_ => new Func<FormattableString, string>(command => command.Format),
				});
		// As the conformance runner exposes them: a string in quotes or an int, a property with a setter too.
		foreach (System.Text.RegularExpressions.Match exposed in ExposeLine().Matches(source))
		{
			var text = exposed.Groups[3].Value.Trim();
			var setter = exposed.Groups[1].Value == "property";
			types = text.StartsWith('"')
				? types.WithExposed(exposed.Groups[2].Value, typeof(string), new Func<string>(() => text), setter ? new Action<string>(_ => { }) : null)
				: types.WithExposed(exposed.Groups[2].Value, typeof(int), new Func<int>(() => 0), setter ? new Action<int>(_ => { }) : null);
		}

		return types;
	}

	/// <summary>A line <c>-- expose: name = 3</c> or <c>-- property: name = "text"</c>, as in <c>ConformanceTests</c>.</summary>
	[System.Text.RegularExpressions.GeneratedRegex(@"^-- (expose|property): (\w+) = (.+)$", System.Text.RegularExpressions.RegexOptions.Multiline)]
	private static partial System.Text.RegularExpressions.Regex ExposeLine();

	[System.Text.RegularExpressions.GeneratedRegex(@"^-- address:(.+)$", System.Text.RegularExpressions.RegexOptions.Multiline)]
	private static partial System.Text.RegularExpressions.Regex AddressLine();

	/// <summary>A line <c>-- grant: System.Threading.Tasks.Task …</c>, as in <c>ConformanceTests</c>.</summary>
	[System.Text.RegularExpressions.GeneratedRegex(@"^-- grant:(.+)$", System.Text.RegularExpressions.RegexOptions.Multiline)]
	private static partial System.Text.RegularExpressions.Regex GrantLine();

	/// <summary>A line <c>-- deny: System.IO.File …</c>, as in <c>ConformanceTests</c>.</summary>
	[System.Text.RegularExpressions.GeneratedRegex(@"^-- deny:(.+)$", System.Text.RegularExpressions.RegexOptions.Multiline)]
	private static partial System.Text.RegularExpressions.Regex DenyLine();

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
			// The libraries that cases require (Libraries.targets), which are none of the process's own.
			.Concat(Directory.EnumerateFiles(Path.Combine(CasesRoot, "libraries", "lib"), "*.dll"))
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
