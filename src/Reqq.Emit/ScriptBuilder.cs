using System.Reflection;
using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;

namespace Reqq.Emit;

/// <summary>A compiled script: the bytes of its assembly, the place of each statement number, and the dynamic sites its code calls by index.</summary>
sealed record CompiledImage(byte[] Assembly, int[] Places, string Path, DynamicSite[] Sites);

/// <summary>
/// Builds the assembly a script compiles to: one sealed class, <see cref="TypeName"/>, derived from
/// <see cref="CompiledScript"/>. The top level is its <see cref="CompiledScript.Run"/>, each procedure
/// a method of its own name, and each top-level variable a procedure exposes a field (§7: shared
/// storage, not a copy). Every other variable is a local of its method.
/// </summary>
sealed class ScriptBuilder
{
	/// <summary>The name of the class a script compiles to.</summary>
	public const string TypeName = "ReqqScript";

	readonly BoundProgram program;
	readonly Dictionary<VariableSymbol, FieldBuilder> fields = [];
	readonly Dictionary<ProcedureSymbol, MethodBuilder> methods = [];
	readonly List<int> places = [];
	readonly Dictionary<DynamicSite, int> siteIndexes = [];
	readonly List<DynamicSite> sites = [];

	ScriptBuilder(BoundProgram program) => this.program = program;

	/// <summary>Compiles <paramref name="program"/>, which has no errors, to an assembly.</summary>
	public static CompiledImage Build(BoundProgram program)
	{
		if (program.HasErrors)
			throw new InvalidOperationException("A program with errors cannot be compiled.");
		return new ScriptBuilder(program).Build();
	}

	CompiledImage Build()
	{
		var name = new AssemblyName(TypeName);
		var assembly = new PersistedAssemblyBuilder(name, typeof(object).Assembly);
		var module = assembly.DefineDynamicModule(TypeName);
		var type = module.DefineType(TypeName, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class, typeof(CompiledScript));

		var constructor = type.DefineConstructor(MethodAttributes.Public | MethodAttributes.HideBySig, CallingConventions.Standard, Members.ScriptConstructorParameters);
		var il = constructor.GetILGenerator();
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldarg_3);
		il.Emit(OpCodes.Ldarg_S, (byte)4);
		il.Emit(OpCodes.Ldarg_S, (byte)5);
		il.Emit(OpCodes.Call, Members.ScriptConstructor);
		il.Emit(OpCodes.Ret);

		foreach (var variable in program.Variables)
			if (variable.IsHoisted)
				fields[variable] = type.DefineField(variable.Name, MethodCompiler.ClrTypeOf(variable.Type!), FieldAttributes.Private);

		foreach (var procedure in program.Procedures)
		{
			var parameters = procedure.Parameters;
			var parameterTypes = new Type[parameters.Length];
			for (var i = 0; i < parameters.Length; i++)
				parameterTypes[i] = MethodCompiler.ClrTypeOf(parameters[i].Type!);

			// A procedure named Run with Run's signature would clash with the top level's method.
			var methodName = procedure.Name == nameof(CompiledScript.Run) ? procedure.Name + "'" : procedure.Name;
			var method = type.DefineMethod(methodName, MethodAttributes.Private | MethodAttributes.HideBySig, ReturnTypeOf(procedure), parameterTypes);
			for (var i = 0; i < parameters.Length; i++)
				method.DefineParameter(i + 1, ParameterAttributes.None, parameters[i].Name);
			methods[procedure] = method;
		}

		var run = type.DefineMethod(nameof(CompiledScript.Run), MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, typeof(ReqqValue), Type.EmptyTypes);
		type.DefineMethodOverride(run, Members.Run);
		MethodCompiler.CompileTopLevel(this, run.GetILGenerator(), program.Main);
		foreach (var procedure in program.Procedures)
			MethodCompiler.CompileProcedure(this, methods[procedure].GetILGenerator(), procedure);

		type.CreateType();
		using var stream = new MemoryStream();
		assembly.Save(stream);
		return new CompiledImage(stream.ToArray(), [.. places], program.Syntax.Source.Path, [.. sites]);
	}

	/// <summary>The field that holds a top-level variable a procedure exposes; null for any other variable.</summary>
	public FieldBuilder? FieldOf(VariableSymbol variable) => fields.GetValueOrDefault(variable);

	/// <summary>The index of <paramref name="site"/> in the script's <see cref="CompiledScript"/> sites, given it the first time it is asked for.</summary>
	public int SiteOf(DynamicSite site)
	{
		if (!siteIndexes.TryGetValue(site, out var index))
		{
			siteIndexes[site] = index = sites.Count;
			sites.Add(site);
		}

		return index;
	}

	/// <summary>The method a procedure compiles to.</summary>
	public MethodBuilder MethodOf(ProcedureSymbol procedure) => methods[procedure];

	/// <summary>Gives the statement at <paramref name="node"/> a number, for the place of a run-time error.</summary>
	public int AddPlace(SyntaxNode node)
	{
		var position = program.Syntax.Source.GetLinePosition(node.Span.Start);
		places.Add(position.Line + 1);
		places.Add(position.Character + 1);
		return places.Count / 2 - 1;
	}

	/// <summary>The return type of the method a procedure compiles to.</summary>
	public static Type ReturnTypeOf(ProcedureSymbol procedure) =>
		procedure.ReturnType is { } type ? MethodCompiler.ClrTypeOf(type) : typeof(void);
}
