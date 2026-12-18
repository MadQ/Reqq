using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;

namespace Reqq.Emit;

/// <summary>A compiled script: the bytes of its assembly, the place of each statement number, and the dynamic sites its code calls by index.</summary>
sealed record CompiledImage(byte[] Assembly, int[] Places, string[] Paths, DynamicSite[] Sites, int Environments, System.Globalization.CultureInfo? Culture, bool NeedsTracer);

/// <summary>
/// A lambda's closure class (its constructor, its field for the script, its fields for the boxes of
/// the captured variables, in <see cref="LambdaSymbol.Captures"/> order, and the <c>Invoke</c> its
/// delegate calls), the script's method that is its body, the delegate type's constructor, and the body's parameter
/// types (the closure first), which its traced twin is defined with (<see cref="ScriptBuilder.TracedTwin"/>).
/// </summary>
sealed record LambdaBuilder(TypeBuilder Closure, ConstructorBuilder Constructor, FieldBuilder Script, FieldBuilder[] Captures,
	MethodBuilder Body, MethodBuilder Invoke, ConstructorInfo DelegateConstructor, Type[] BodyParameters);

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
	/// <summary>The parameter types each procedure's method was defined with, which its traced twin is defined with too.</summary>
	readonly Dictionary<ProcedureSymbol, Type[]> parameterTypes = [];
	readonly List<int> places = [];

	/// <summary>The files the places are in: the script's first, then each module's that has one (language design §7, <i>Modules</i>).</summary>
	readonly List<string> paths = [];
	readonly Dictionary<DynamicSite, int> siteIndexes = [];
	readonly List<DynamicSite> sites = [];
	readonly Dictionary<LambdaSymbol, LambdaBuilder> lambdas = [];
	readonly Dictionary<(MethodInfo Method, Type Type), FieldBuilder> delegateCaches = [];

	/// <summary>Lambdas defined but not compiled yet: compiling one body can define more.</summary>
	readonly Queue<LambdaSymbol> pendingLambdas = [];
	ModuleBuilder module = null!;
	TypeBuilder type = null!;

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
		module = assembly.DefineDynamicModule(TypeName);
		type = module.DefineType(TypeName, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class, typeof(CompiledScript));

		var constructor = type.DefineConstructor(MethodAttributes.Public | MethodAttributes.HideBySig, CallingConventions.Standard, Members.ScriptConstructorParameters);
		var il = constructor.GetILGenerator();
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldarg_3);
		il.Emit(OpCodes.Ldarg_S, (byte)4);
		il.Emit(OpCodes.Ldarg_S, (byte)5);
		il.Emit(OpCodes.Ldarg_S, (byte)6);
		il.Emit(OpCodes.Ldarg_S, (byte)7);
		il.Emit(OpCodes.Ldarg_S, (byte)8);
		il.Emit(OpCodes.Call, Members.ScriptConstructor);
		il.Emit(OpCodes.Ret);

		// Two 'do using' blocks may each have a variable of one name; ECMA-335 forbids two fields
		// with the same name and signature, so a repeated name gets its slot appended.
		var fieldNames = new HashSet<string>(StringComparer.Ordinal);
		foreach (var variable in program.Variables)
			if (variable.IsHoisted)
			{
				var fieldName = fieldNames.Add(variable.Name) ? variable.Name : $"{variable.Name}'{variable.Slot}";
				// One an interpret lists holds its box (MethodCompiler.MakeBoxes).
				var fieldType = variable.IsCaptured ? MethodCompiler.BoxOf(variable) : MethodCompiler.ClrTypeOf(variable.Type!);
				fields[variable] = type.DefineField(fieldName, fieldType, FieldAttributes.Private);
			}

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
			this.parameterTypes[procedure] = parameterTypes;
		}

		var run = type.DefineMethod(nameof(CompiledScript.Run), MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, typeof(ReqqValue), Type.EmptyTypes);
		type.DefineMethodOverride(run, Members.Run);
		if (TracedTwin(run, program.MainSetsTrace, typeof(ReqqValue), Type.EmptyTypes) is { } tracedRun)
			MethodCompiler.CompileTopLevel(this, tracedRun.GetILGenerator(), program.Main);
		MethodCompiler.CompileTopLevel(this, run.GetILGenerator(), program.Main, tracing: !Twinned(program.MainSetsTrace));
		foreach (var procedure in program.Procedures)
			CompileProcedure(methods[procedure], procedure, parameterTypes[procedure]);
		foreach (var loop in program.Loops)
			CompileLoopEntry(loop);
		while (pendingLambdas.TryDequeue(out var lambda))
			CompileProcedure(lambdas[lambda].Body, lambda, lambdas[lambda].BodyParameters);
		if (program.MayMove)
			BuildMove();
		// The last place is the main body's end, where the run waits for its async calls (CompiledScript.Execute), as the
		// interpreter places it; none, line 0, for a main body with no statement.
		if (program.MainEnd is { } end)
		{
			AddPlace(end);
		}
		else
		{
			places.Add(0);
			places.Add(0);
			places.Add(0);
		}

		type.CreateType();
		foreach (var lambda in lambdas.Values)
			lambda.Closure.CreateType();
		using var stream = new MemoryStream();
		assembly.Save(stream);
		var image = stream.ToArray();
		ExceptionTables.Sort(image);
		return new CompiledImage(image, [.. places], paths.Count == 0 ? [program.Syntax.Source.Path] : [.. paths], [.. sites], program.Environments.Length, program.Culture, program.NeedsTracer);
	}

	/// <summary>
	/// What an interpreted run of a program that may move needs to move here (language design §11, <i>Tiering</i>):
	/// <see cref="CompiledScript.AdoptGlobals"/>, which takes over the cells of the top-level variables that procedures share,
	/// each from its slot (in such a program every one is in a cell, <see cref="BoundProgram.MayMove"/>); and
	/// <see cref="CompiledScript.Call"/>, which calls a procedure by its number with the arguments an interpreted call put in
	/// its frame, at their slots.
	/// </summary>
	void BuildMove()
	{
		var adopt = type.DefineMethod("AdoptGlobals", MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.HideBySig, typeof(void), [typeof(ReqqValue[])]);
		type.DefineMethodOverride(adopt, Members.AdoptGlobals);
		var il = adopt.GetILGenerator();
		foreach (var (variable, field) in fields)
		{
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldarg_1);
			il.Emit(OpCodes.Ldc_I4, variable.Slot);
			il.Emit(OpCodes.Ldelema, typeof(ReqqValue));
			il.Emit(OpCodes.Call, Members.AsReference);
			il.Emit(OpCodes.Castclass, field.FieldType);
			il.Emit(OpCodes.Stfld, field);
		}
		il.Emit(OpCodes.Ret);

		if (program.Procedures.Length > 0)
			BuildCall();
		// No loops to move at, no switch: an empty one is no IL. The base's Resume says so.
		if (loopEntries.Count > 0)
			BuildResume();
	}

	/// <summary><see cref="CompiledScript.Call"/>: a switch on the procedure's number, each case its method with the arguments from their slots.</summary>
	void BuildCall()
	{
		var call = type.DefineMethod(nameof(CompiledScript.Call), MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, typeof(ReqqValue), [typeof(int), typeof(ReqqValue[]), typeof(int)]);
		type.DefineMethodOverride(call, Members.CallProcedure);
		var il = call.GetILGenerator();
		var cases = new Label[program.Procedures.Length];
		for (var i = 0; i < cases.Length; i++)
			cases[i] = il.DefineLabel();
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Switch, cases);
		// No such procedure: the base's error.
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldarg_3);
		il.Emit(OpCodes.Call, Members.CallProcedure);
		il.Emit(OpCodes.Ret);
		for (var i = 0; i < cases.Length; i++)
		{
			il.MarkLabel(cases[i]);
			var procedure = program.Procedures[i];
			il.Emit(OpCodes.Ldarg_0);
			for (var p = 0; p < procedure.Parameters.Length; p++)
			{
				il.Emit(OpCodes.Ldarg_2);
				il.Emit(OpCodes.Ldarg_3);
				il.Emit(OpCodes.Ldc_I4, procedure.Parameters[p].Slot);
				il.Emit(OpCodes.Add);
				il.Emit(OpCodes.Ldelem, typeof(ReqqValue));
				il.Emit(OpCodes.Call, Members.Argument.MakeGenericMethod(parameterTypes[procedure][p]));
			}
			il.Emit(OpCodes.Call, methods[procedure]);
			var returns = ReturnTypeOf(procedure);
			if (returns == typeof(void))
			{
				var none = il.DeclareLocal(typeof(ReqqValue));
				il.Emit(OpCodes.Ldloca, none);
				il.Emit(OpCodes.Initobj, typeof(ReqqValue));
				il.Emit(OpCodes.Ldloc, none);
			}
			else
				il.Emit(OpCodes.Call, Members.Result.MakeGenericMethod(returns));
			il.Emit(OpCodes.Ret);
		}
	}

	/// <summary>The parameters of a loop's entry (<see cref="MethodCompiler.CompileLoopEntry"/>): the slots, the frame, and where a <c>return</c>'s value goes.</summary>
	static readonly Type[] LoopEntryParameters = [typeof(ReqqValue[]), typeof(int), typeof(ReqqValue).MakeByRefType()];

	/// <summary>The entries of the loops a run can move at, by their number (<see cref="BoundProgram.Loops"/>).</summary>
	readonly List<MethodBuilder> loopEntries = [];

	/// <summary>
	/// The entry of a loop a run can move at, a method of its own, as its owner's body is compiled: twice when that is, with
	/// tracing and without (<see cref="TracedTwin"/>).
	/// </summary>
	void CompileLoopEntry(MovableLoop loop)
	{
		var method = type.DefineMethod($"<loop>{loop.Index}", MethodAttributes.Private | MethodAttributes.HideBySig, typeof(int), LoopEntryParameters);
		loopEntries.Add(method);
		var setsTrace = loop.Owner?.SetsTrace ?? program.MainSetsTrace;
		if (TracedTwin(method, setsTrace, typeof(int), LoopEntryParameters) is { } traced)
			MethodCompiler.CompileLoopEntry(this, traced.GetILGenerator(), loop);
		MethodCompiler.CompileLoopEntry(this, method.GetILGenerator(), loop, tracing: !Twinned(setsTrace));
	}

	/// <summary><see cref="CompiledScript.Resume"/>: a switch on the loop's number, each case its entry.</summary>
	void BuildResume()
	{
		var resume = type.DefineMethod(nameof(CompiledScript.Resume), MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, typeof(int),
			[typeof(int), .. LoopEntryParameters]);
		resume.DefineParameter(4, ParameterAttributes.Out, "returned");
		type.DefineMethodOverride(resume, Members.Resume);
		var il = resume.GetILGenerator();
		var cases = new Label[loopEntries.Count];
		for (var i = 0; i < cases.Length; i++)
			cases[i] = il.DefineLabel();
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Switch, cases);
		// No such loop: the base's error.
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldarg_3);
		il.Emit(OpCodes.Ldarg_S, (byte)4);
		il.Emit(OpCodes.Call, Members.Resume);
		il.Emit(OpCodes.Ret);
		for (var i = 0; i < cases.Length; i++)
		{
			il.MarkLabel(cases[i]);
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldarg_2);
			il.Emit(OpCodes.Ldarg_3);
			il.Emit(OpCodes.Ldarg_S, (byte)4);
			il.Emit(OpCodes.Call, loopEntries[i]);
			il.Emit(OpCodes.Ret);
		}
	}

	/// <summary>A procedure's or a lambda's body, into <paramref name="method"/>, of <paramref name="parameters"/>; and its copy with tracing beside it when it has two (<see cref="TracedTwin"/>).</summary>
	void CompileProcedure(MethodBuilder method, ProcedureSymbol procedure, Type[] parameters)
	{
		if (TracedTwin(method, procedure.SetsTrace, ReturnTypeOf(procedure), parameters) is { } traced)
			MethodCompiler.CompileProcedure(this, traced.GetILGenerator(), procedure);
		MethodCompiler.CompileProcedure(this, method.GetILGenerator(), procedure, tracing: !Twinned(procedure.SetsTrace));
	}

	/// <summary>
	/// Whether a body is compiled twice (language design §7, <i>Tracing</i>): in a program that can trace, one that cannot
	/// change the setting (<see cref="ProcedureSymbol.SetsTrace"/>). Nothing in it can turn tracing on, so while the setting
	/// is off its copy without tracing does what the traced one would, and tracing that is off costs a test per call.
	/// </summary>
	bool Twinned(bool setsTrace) => program.Traces && !setsTrace;

	/// <summary>
	/// For a body compiled twice (<see cref="Twinned"/>), the method its copy with tracing goes into, beside
	/// <paramref name="method"/>, which gets the copy without; null for a body compiled once. <paramref name="method"/>,
	/// which its callers call, starts by passing its arguments on to the twin while the setting is not off, as a tail call,
	/// so a traced call takes one frame of the stack, not two. Two methods, not two copies in one: in one method the
	/// JIT's code for the copy without tracing ran some 30% slower than alone (TraceBenchmarks).
	/// </summary>
	MethodBuilder? TracedTwin(MethodBuilder method, bool setsTrace, Type returnType, Type[] parameters)
	{
		if (!Twinned(setsTrace))
			return null;

		var twin = type.DefineMethod(method.Name + "'traced", MethodAttributes.Private | MethodAttributes.HideBySig, returnType, parameters);
		var il = method.GetILGenerator();
		var untraced = il.DefineLabel();
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldfld, Members.Tracer);
		il.Emit(OpCodes.Ldfld, Members.TraceSettingField);
		il.Emit(OpCodes.Brfalse, untraced);
		for (var i = 0; i <= parameters.Length; i++)
			il.Emit(OpCodes.Ldarg, (short)i);
		il.Emit(OpCodes.Tailcall);
		il.Emit(OpCodes.Call, twin);
		il.Emit(OpCodes.Ret);
		il.MarkLabel(untraced);
		return twin;
	}

	/// <summary>The field that holds a top-level variable a procedure exposes, or the box of one an <c>interpret</c> lists; null for any other variable.</summary>
	public FieldBuilder? FieldOf(VariableSymbol variable) => fields.GetValueOrDefault(variable);

	/// <summary>The program being compiled.</summary>
	public BoundProgram Program => program;

	/// <summary>
	/// Whether a run can move at a pass of <paramref name="walk"/> (<see cref="BoundProgram.Loops"/>), so the walk keeps its place in its
	/// own variables (<see cref="BoundForEach.Items"/>), where the move hands it over. The binder gives them to every walk over an array
	/// or a string in a program that may move, before it knows which walks can; any other walk keeps its place in locals.
	/// </summary>
	public bool Moves(BoundForEach walk) =>
		(movableWalks ??= [.. program.Loops.Select(loop => loop.Loop).OfType<BoundForEach>()]).Contains(walk);

	/// <summary>The walks <see cref="Moves"/> answers for, found when it is first asked.</summary>
	HashSet<BoundForEach>? movableWalks;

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

	/// <summary>
	/// The static field of the script that keeps the delegate of the static method
	/// <paramref name="method"/> as <paramref name="delegateType"/>, one per pair and shared by every
	/// site that makes it, as C# 11 caches a static method group's delegate; the interpreter does the
	/// same, so <c>=</c> on two of them agrees between the tiers.
	/// </summary>
	public FieldBuilder DelegateCacheOf(MethodInfo method, Type delegateType)
	{
		if (!delegateCaches.TryGetValue((method, delegateType), out var field))
			delegateCaches[(method, delegateType)] = field = type.DefineField($"<delegate>{delegateCaches.Count}", delegateType, FieldAttributes.Assembly | FieldAttributes.Static);
		return field;
	}

	/// <summary>
	/// What a lambda compiles to, defined the first time it is asked for, its body compiled after the
	/// procedures (.NET interop §2, <i>Lambdas and delegates</i>). As C# compiles one: a closure
	/// class with a field for the script and one for each captured variable's box
	/// (<see cref="VariableCell{T}"/>), whose <c>Invoke</c>, of the delegate's signature, is what the
	/// delegate calls. <c>Invoke</c> calls the body, a method of the script, so the body has the
	/// script as <c>this</c> as a procedure has, and the closure as its first argument.
	/// </summary>
	public LambdaBuilder LambdaOf(LambdaSymbol lambda)
	{
		if (lambdas.TryGetValue(lambda, out var built))
			return built;

		var name = $"<lambda>{lambdas.Count}";
		var closure = module.DefineType(name, TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.Class);
		var scriptField = closure.DefineField("script", type, FieldAttributes.Assembly);
		var captures = new FieldBuilder[lambda.Captures.Count];
		for (var i = 0; i < captures.Length; i++)
			captures[i] = closure.DefineField(lambda.Captures[i].Name, MethodCompiler.BoxOf(lambda.Captures[i]), FieldAttributes.Assembly);
		var constructor = closure.DefineDefaultConstructor(MethodAttributes.Public);

		var parameters = lambda.Parameters;
		var bodyParameters = new Type[parameters.Length + 1];
		bodyParameters[0] = closure;
		for (var i = 0; i < parameters.Length; i++)
			bodyParameters[i + 1] = MethodCompiler.ClrTypeOf(parameters[i].Type!);
		var returnType = ReturnTypeOf(lambda);
		var body = type.DefineMethod(name, MethodAttributes.Assembly | MethodAttributes.HideBySig, returnType, bodyParameters);
		for (var i = 0; i < parameters.Length; i++)
			body.DefineParameter(i + 2, ParameterAttributes.None, parameters[i].Name);

		// Invoke: the delegate's signature, where a dynamic parameter or result is an object.
		var signature = lambda.DelegateType.ClrType.GetMethod("Invoke")!;
		var delegateParameters = Array.ConvertAll(signature.GetParameters(), p => p.ParameterType);
		var invoke = closure.DefineMethod("Invoke", MethodAttributes.Public | MethodAttributes.HideBySig, signature.ReturnType, delegateParameters);
		var il = invoke.GetILGenerator();
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldfld, scriptField);
		il.Emit(OpCodes.Ldarg_0);
		for (var i = 0; i < parameters.Length; i++)
		{
			il.Emit(OpCodes.Ldarg, (short)(i + 1));
			if (bodyParameters[i + 1] != delegateParameters[i])
				il.Emit(OpCodes.Call, Members.FromObject);
		}

		il.Emit(OpCodes.Call, body);
		if (returnType != signature.ReturnType)
		{
			var value = il.DeclareLocal(returnType);
			il.Emit(OpCodes.Stloc, value);
			il.Emit(OpCodes.Ldloca, value);
			il.Emit(OpCodes.Call, Members.ToObject);
		}

		il.Emit(OpCodes.Ret);

		built = new LambdaBuilder(closure, constructor, scriptField, captures, body, invoke,
			lambda.DelegateType.ClrType.GetConstructor([typeof(object), typeof(IntPtr)])!, bodyParameters);
		lambdas[lambda] = built;
		pendingLambdas.Enqueue(lambda);
		return built;
	}

	/// <summary>Gives the statement at <paramref name="node"/> a number, for the place of a run-time error.</summary>
	public int AddPlace(SyntaxNode node)
	{
		if (paths.Count == 0)
			paths.Add(program.Syntax.Source.Path);
		var (path, position) = program.Syntax.Source.GetPlace(node.Span.Start);
		var file = paths.IndexOf(path);
		if (file < 0)
		{
			file = paths.Count;
			paths.Add(path);
		}

		places.Add(position.Line + 1);
		places.Add(position.Character + 1);
		places.Add(file);
		return places.Count / 3 - 1;
	}

	/// <summary>The return type of the method a procedure compiles to.</summary>
	public static Type ReturnTypeOf(ProcedureSymbol procedure) =>
		procedure.ReturnType is { } type ? MethodCompiler.ClrTypeOf(type) : typeof(void);
}
