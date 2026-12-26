using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Reqq.Programs;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Emit;

// A script built into a program (docs/design/compiler.md): the assembly a run compiles, with an entry point, and with what a
// run hands the script from outside in it: the places of its statements, its files, its culture and its environments' names.
sealed partial class ScriptBuilder
{
	/// <summary>The class of the entry point. No procedure or lambda of a script can have the name.</summary>
	const string ProgramTypeName = "<Program>";

	/// <summary>The name of the program being built; null for a script to run.</summary>
	string? programName;

	/// <summary>What makes the program run code given as text, and whether that code may require modules (<see cref="ScriptCompiler.Build"/>).</summary>
	(MethodInfo Create, bool LoadsModules) interpreter;

	/// <summary>What the script has that a program can't, each once: code can be compiled twice, traced and not.</summary>
	readonly List<Diagnostic> problems = [];

	/// <summary>The bytes of the program's PDB, once it is built.</summary>
	byte[] symbols = [];

	/// <summary>Builds <paramref name="program"/> into the program <paramref name="name"/>, and its PDB, which must not be used when there are <paramref name="problems"/>.</summary>
	public static (byte[] Program, byte[] Symbols) BuildProgram(BoundProgram program, string name, MethodInfo interpreter, bool loadsModules, bool debug, out List<Diagnostic> problems)
	{
		if (program.HasErrors)
			throw new InvalidOperationException("A program with errors cannot be compiled.");
		var builder = new ScriptBuilder(program) { programName = name, interpreter = (interpreter, loadsModules), debug = debug };
		var image = builder.Build().Assembly;
		problems = builder.problems;
		problems.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));
		return (image, builder.symbols);
	}

	/// <summary>Notes that a program can't have what is at <paramref name="node"/>, and <paramref name="why"/>. Nothing for a script to run.</summary>
	public void CannotBuild(SyntaxNode node, string why)
	{
		var problem = new Diagnostic(DiagnosticCode.CannotBeBuilt, node.Span, why);
		if (programName is not null && !problems.Contains(problem))
			problems.Add(problem);
	}

	/// <summary>Notes a problem when <paramref name="node"/> is not one of the environments a program has, <c>shell</c> and <c>capture</c>, as the host's are not there.</summary>
	public void CheckEnvironment(BoundEnvironment node)
	{
		if (programName is null)
			return;
		var name = program.Environments[node.Index];
		if (IsInProgram(name))
			return;
		CannotBuild(node.Syntax, name.StartsWith(TypeScope.GetterKey(""), StringComparison.Ordinal) || name.StartsWith(TypeScope.SetterKey(""), StringComparison.Ordinal)
			? $"'{name[TypeScope.GetterKey("").Length..]}' is a name of the host's, and the program would run without it"
			: $"the environment '{name}' is the host's, and the program would run without it: it has 'shell' and 'capture'");
	}

	/// <summary>Whether the script's environment <paramref name="name"/> is one that a program has too. One of a host's own may have the name, and then be called in another way.</summary>
	bool IsInProgram(string name) => ShellEnvironment.Find(name) is { } known && program.Types.FindEnvironment(name)?.Type == known.GetType();

	/// <summary>The assembly's name. Set, not parsed, as a script's name may have a comma, which would mean something.</summary>
	static AssemblyName ProgramAssemblyName(string name) => new() { Name = name, Version = new Version(1, 0, 0, 0) };

	/// <summary>
	/// Adds the entry point to <paramref name="assembly"/>, whose other types are made, and gives its bytes: <c>Main</c>, which calls
	/// <see cref="BuiltScript.Main"/> on what the method <c>Script</c> makes, which knows the script by the method <c>Create</c>.
	/// </summary>
	byte[] ProgramImage(PersistedAssemblyBuilder assembly, ConstructorInfo script)
	{
		assembly.SetCustomAttribute(new CustomAttributeBuilder(typeof(TargetFrameworkAttribute).GetConstructor([typeof(string)])!, [$".NETCoreApp,Version=v{Environment.Version.ToString(2)}"]));
		assembly.SetCustomAttribute(Debuggable());
		var entry = module.DefineType(ProgramTypeName, TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class);

		var create = entry.DefineMethod("Create", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, typeof(CompiledScript),
			[typeof(TextWriter), typeof(System.Globalization.CultureInfo), typeof(string[]), typeof(Delegate[])]);
		var il = create.GetILGenerator();
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldarg_3);
		EmitStrings(il, paths);
		EmitData(il, entry, "Places", typeof(int), places.Count, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(places)).ToArray());
		if (sites.Count > 0)
		{
			EmitSites(il, entry);
		}
		else
		{
			il.Emit(OpCodes.Ldc_I4_0);
			il.Emit(OpCodes.Newarr, typeof(DynamicSite));
		}

		if (program.Interprets)
			EmitInterpreter(il, entry);
		else
			il.Emit(OpCodes.Ldnull);
		il.Emit(OpCodes.Newobj, script);
		il.Emit(OpCodes.Ret);

		var built = entry.DefineMethod("Script", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, typeof(BuiltScript), Type.EmptyTypes);
		il = built.GetILGenerator();
		il.Emit(OpCodes.Ldnull);
		il.Emit(OpCodes.Ldftn, create);
		il.Emit(OpCodes.Newobj, typeof(ScriptFactory).GetConstructors()[0]);
		il.Emit(OpCodes.Ldstr, program.Syntax.Source.Path);
		if (program.Culture is { } culture)
			il.Emit(OpCodes.Ldstr, culture.Name);
		else
			il.Emit(OpCodes.Ldnull);
		il.Emit(program.NeedsTracer ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
		EmitStrings(il, program.Environments);
		il.Emit(OpCodes.Newobj, typeof(BuiltScript).GetConstructors()[0]);
		il.Emit(OpCodes.Ret);

		var main = entry.DefineMethod("Main", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, typeof(int), [typeof(string[])]);
		il = main.GetILGenerator();
		il.Emit(OpCodes.Call, built);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Call, typeof(BuiltScript).GetMethod(nameof(BuiltScript.Main))!);
		il.Emit(OpCodes.Ret);
		entry.CreateType();

		// PersistedAssemblyBuilder.Save writes no entry point: that takes its metadata, and a writer of our own.
		var metadata = assembly.GenerateMetadata(out var code, out var mapped, out var debugging);
		var start = MetadataTokens.MethodDefinitionHandle(main.MetadataToken & 0xFFFFFF);
		var pdb = new PortablePdbBuilder(debugging, metadata.GetRowCounts(), start,
			content => BlobContentId.FromHash(System.Security.Cryptography.SHA256.HashData(content.SelectMany(blob => blob.GetBytes()).ToArray())));
		var pdbImage = new BlobBuilder();
		var pdbId = pdb.Serialize(pdbImage);
		symbols = pdbImage.ToArray();
		// By its name alone, as a debugger looks for it beside the program too, and which folder that will be is not known here.
		var directory = new DebugDirectoryBuilder();
		directory.AddCodeViewEntry(programName + ".pdb", pdbId, pdb.FormatVersion);
		var pe = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage), new MetadataRootBuilder(metadata), code, mapped,
			debugDirectoryBuilder: directory, entryPoint: start);
		var image = new BlobBuilder();
		pe.Serialize(image);
		return image.ToArray();
	}

	/// <summary>
	/// Makes the script's sites, of what <see cref="ProgramSites"/> wrote of them. Only this refers to <c>Reqq.Semantics</c>, so a program
	/// without a site needs neither it nor what it needs.
	/// </summary>
	void EmitSites(ILGenerator il, TypeBuilder entry)
	{
		var (data, types, methods) = ProgramSites.Write(sites);
		EmitData(il, entry, "Sites", typeof(byte), data.Length, data);
		EmitArray(il, typeof(Type), types, type => EmitType(il, type));
		EmitArray(il, typeof(MethodBase), methods, method =>
		{
			// 'Emit' takes a constructor to call only, so its token is asked for here.
			if (method is ConstructorInfo constructor)
				il.Emit(OpCodes.Ldtoken, ((ModuleBuilder)entry.Module).GetMethodMetadataToken(constructor));
			else
				il.Emit(OpCodes.Ldtoken, (MethodInfo)method);
			// With its type, without which a method of a generic one can't be found.
			il.Emit(OpCodes.Ldtoken, method.DeclaringType!);
			il.Emit(OpCodes.Call, typeof(MethodBase).GetMethod(nameof(MethodBase.GetMethodFromHandle), [typeof(RuntimeMethodHandle), typeof(RuntimeTypeHandle)])!);
		});
		EmitType(il, entry);
		il.Emit(OpCodes.Call, typeof(ProgramSites).GetMethod(nameof(ProgramSites.Read))!);
	}

	/// <summary>
	/// Makes what runs the code of the script's <c>interpret</c>s and pauses, of what <see cref="ProgramCode"/> wrote for it. Only this refers to
	/// the library of <see cref="interpreter"/>, which needs the whole language, so no other program has that.
	/// </summary>
	void EmitInterpreter(ILGenerator il, TypeBuilder entry)
	{
		var (data, types, _) = ProgramCode.Write(program, [.. new[] { ShellEnvironment.Name, ShellEnvironment.CaptureName }.Where(IsInProgram)], interpreter.LoadsModules);
		EmitData(il, entry, "Code", typeof(byte), data.Length, data);
		EmitArray(il, typeof(Type), types, type => EmitType(il, type));
		EmitType(il, entry);
		il.Emit(OpCodes.Call, interpreter.Create);
	}

	static void EmitType(ILGenerator il, Type type)
	{
		il.Emit(OpCodes.Ldtoken, type);
		il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
	}

	/// <summary>Makes an array of <paramref name="count"/> numbers, as C# keeps an array's constants: data in the file, copied at once.</summary>
	static void EmitData(ILGenerator il, TypeBuilder entry, string name, Type element, int count, byte[] bytes)
	{
		var data = entry.DefineInitializedData(name, bytes, FieldAttributes.Assembly | FieldAttributes.Static);
		il.Emit(OpCodes.Ldc_I4, count);
		il.Emit(OpCodes.Newarr, element);
		il.Emit(OpCodes.Dup);
		il.Emit(OpCodes.Ldtoken, data);
		il.Emit(OpCodes.Call, typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.InitializeArray))!);
	}

	static void EmitArray<T>(ILGenerator il, Type element, IReadOnlyList<T> values, Action<T> emit)
	{
		il.Emit(OpCodes.Ldc_I4, values.Count);
		il.Emit(OpCodes.Newarr, element);
		for (var i = 0; i < values.Count; i++)
		{
			il.Emit(OpCodes.Dup);
			il.Emit(OpCodes.Ldc_I4, i);
			emit(values[i]);
			il.Emit(OpCodes.Stelem_Ref);
		}
	}

	static void EmitStrings(ILGenerator il, IReadOnlyList<string> values)
	{
		il.Emit(OpCodes.Ldc_I4, values.Count);
		il.Emit(OpCodes.Newarr, typeof(string));
		for (var i = 0; i < values.Count; i++)
		{
			il.Emit(OpCodes.Dup);
			il.Emit(OpCodes.Ldc_I4, i);
			il.Emit(OpCodes.Ldstr, values[i]);
			il.Emit(OpCodes.Stelem_Ref);
		}
	}
}
