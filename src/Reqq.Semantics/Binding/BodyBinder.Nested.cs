using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Nested procedures (language design §7, Nested procedures), lowered here to lambdas, so that neither tier has code of
// its own for them. The procedure around one holds its delegate in a hidden variable, made when that procedure starts,
// which hoists it there; a call of it is a call of that delegate, bound against its own parameters, so defaults, named
// arguments and the messages are a procedure's. It sees only the variables it exposes, which it captures as a lambda
// captures what it uses: shared storage, kept alive as long as the delegate is.
//
// Why a delegate, not a direct call: both tiers already make and call lambdas with captured cells, so lowering costs no
// tier code, and the tiers cannot differ on it. The price is a closure and a delegate per nested procedure each time the
// procedure around it is called, and a delegate call per call of it.
sealed partial class BodyBinder
{
	/// <summary>The procedures declared in this body, by name; <see langword="null"/> while there are none.</summary>
	Dictionary<string, LambdaSymbol>? nestedProcedures;

	/// <summary>
	/// Variables of this body that a nested procedure exposed before anything here assigned them, as a procedure may expose
	/// a top-level variable the top level assigns later: RQ0117 when nothing ever does.
	/// </summary>
	List<(VariableSymbol Variable, SyntaxNode Name)>? exposedEarly;

	/// <summary>Whether this binder binds a nested procedure, which sees none of the variables around it but the ones it exposes.</summary>
	bool IsNestedBody => owner is LambdaSymbol { Holder: not null };

	/// <summary>
	/// The procedure a call of <paramref name="name"/> calls here: one declared in this body or a body around it, nearest
	/// first, else one of the script.
	/// </summary>
	ProcedureSymbol? FindProcedure(string name)
	{
		for (var binder = this; binder is not null; binder = binder.parent)
			if (binder.nestedProcedures is { } nested && nested.TryGetValue(name, out var procedure))
				return procedure;
		return program.Procedures.GetValueOrDefault(name) is { } found && !HiddenHere(found.Declaration) ? found : null;
	}

	/// <summary>
	/// Whether <paramref name="declaration"/>, of a procedure or a constant at the top level of a file, is the script's own, and this
	/// is a module's code, which does not see it (language design §7, <i>Modules</i>): the module would compile with that script
	/// only. When a module requires the script back, the script is loaded wherever that module is, so its names are a module's.
	/// </summary>
	bool HiddenHere(SyntaxNode declaration)
	{
		var tree = program.Tree;
		if (tree.IsScriptRequired || tree.InModule(declaration.Span.Start) || program.InTwoFiles.Contains(declaration.Kind == NodeKind.Constant ? declaration.Text : declaration.Children[0].Text))
			return false;
		// A module's constants are bound with the script's top level, which has no owner.
		return owner is not null ? tree.InModule(owner.Declaration.Span.Start) : constantBeingBound is not null && tree.InModule(constantStart);
	}

	/// <summary>What <paramref name="name"/>, which nothing here is called, is in the script a module's code cannot see, for the error's hint; null when it is nothing there.</summary>
	string? HiddenHint(string name) =>
		program.Procedures.TryGetValue(name, out var procedure) && HiddenHere(procedure.Declaration) || program.Constants.TryGetValue(name, out var constant) && HiddenHere(constant.Declaration)
			? "The script has one, but a module sees only its own names and those of modules." : null;

	/// <summary>
	/// The variables of this body that its own code assigns, as <see cref="ProgramBinder.DefinedAtTopLevel"/> holds the
	/// top level's: a variable a nested procedure exposes must be one of them, whoever assigns it first (RQ0117).
	/// </summary>
	HashSet<VariableSymbol>? assignedHere;

	/// <summary>
	/// Notes that this body's own code assigns <paramref name="variable"/>, the one place every assignment says so: at the
	/// top level in <see cref="ProgramBinder.DefinedAtTopLevel"/> (a procedure's <c>expose</c> needs it), in a procedure
	/// in <see cref="assignedHere"/> when it is one of that procedure's (a nested procedure's <c>expose</c> needs it).
	/// </summary>
	void NoteAssigned(VariableSymbol variable)
	{
		if (owner is null)
			program.DefinedAtTopLevel.Add(variable);
		else if (variable.Owner == owner)
			(assignedHere ??= []).Add(variable);
	}

	/// <summary>
	/// Declares the procedures of this body, before its constants, so a constant that calls one is told a call gives no
	/// constant (RQ0191), and before any statement, so a call anywhere in it sees them. Each gets the hidden variable that
	/// will hold its delegate. Their signatures are bound after the constants (<see cref="BindNestedSignatures"/>), so a
	/// default may be one.
	/// </summary>
	void DeclareNested(List<SyntaxNode> declarations)
	{
		foreach (var declaration in declarations)
		{
			var name = declaration.Children[0];
			if (name.IsMissing)
				continue;
			// Nothing shadows (§7): not a procedure it can see, nor one beside it.
			if (FindProcedure(name.Text) is { } seen)
			{
				program.Diagnostics.Add(program.Redeclared(name.Text, name, seen.Declaration.Children[0], DiagnosticCode.ProcedureAlreadyDeclared));
				continue;
			}

			var holder = new VariableSymbol($"<{name.Text}>", null, VariableKind.Local, owner, slots.Count);
			slots.Add(holder);
			var isAsync = declaration.Has(Keyword.Async);
			var procedure = new LambdaSymbol(declaration, owner, name.Text)
			{
				Holder = holder,
				IsAsync = isAsync,
				// With the holder too: its binder is a nested procedure's (IsNestedBody), which sees only what it exposes.
				AsyncBody = isAsync ? new LambdaSymbol(declaration, owner, name.Text) { Holder = holder } : null,
			};
			(nestedProcedures ??= new(StringComparer.Ordinal)).Add(name.Text, procedure);
			program.DeclareNested(procedure, this);
		}
	}

	/// <summary>The signatures of this body's nested procedures, after its constants and before its statements.</summary>
	void BindNestedSignatures()
	{
		if (nestedProcedures is null)
			return;
		foreach (var procedure in nestedProcedures.Values)
			new BodyBinder(program, procedure, this).BindSignature();
	}

	/// <summary>
	/// After this body's statements: every nested procedure bound, its delegate made at the start of
	/// <paramref name="body"/>, and the variables a nested procedure exposed that nothing assigned reported.
	/// </summary>
	BoundBlock FinishNested(BoundBlock body)
	{
		if (nestedProcedures is null)
			return body;

		var made = new List<BoundStatement>(nestedProcedures.Count);
		foreach (var procedure in nestedProcedures.Values)
		{
			program.EnsureBound(procedure);
			var holder = procedure.Holder!;
			if ((procedure.AsyncBody ?? procedure).ReturnType is { Kind: not TypeKind.Error } && !procedure.Parameters.Any(p => p.Type!.Kind == TypeKind.Error)
				&& DelegateOf(procedure, procedure.Declaration.Children[0]) is not null)
				made.Add(new BoundAssignment(procedure.Declaration, holder, new BoundLambda(procedure.Declaration, procedure)));
			else
				holder.Type ??= TypeSymbol.Error;
		}

		// Not assigned here: the nested procedure's own assignment does not count, as a procedure's does not for the top level.
		foreach (var (variable, name) in exposedEarly ?? [])
			if (assignedHere is null || !assignedHere.Contains(variable))
			{
				Report(DiagnosticCode.ExposeUnknown, name, variable.Name, $"'{owner!.Name}'");
				variable.Type ??= TypeSymbol.Error;
			}

		return made.Count == 0 ? body : new BoundBlock(body.Syntax, [.. made, .. body.Statements]);
	}

	/// <summary>
	/// <c>expose a, b</c> in a nested procedure: variables of the procedure around it, its own or the ones it exposes in turn,
	/// captured. One that procedure has not assigned yet is made now, with its type to come, as a procedure's <c>expose</c>
	/// of the top level makes one (<see cref="BindExpose"/>).
	/// </summary>
	void BindNestedExpose(SyntaxNode expose)
	{
		var around = parent!;
		if (program.Caret is { } caret && caret.IsIn(expose))
			caret.Exposable = [.. around.scope.Values.Where(v => v.Type is not null)];
		foreach (var name in expose.Children)
		{
			if (name.Kind != NodeKind.Name || name.IsMissing)
				continue;
			if (FindConstant(name.Text) is not null)
			{
				Report(DiagnosticCode.ConstantExposed, name, name.Text);
				continue;
			}

			if (FindExposed(name.Text) is not null)
			{
				Report(DiagnosticCode.ExposeUnknown, name, name.Text, "host");
				continue;
			}

			// Its own name first (a parameter, or the list naming it twice), so a mistake here makes nothing in the procedure around.
			if (scope.ContainsKey(name.Text))
			{
				Report(DiagnosticCode.AlreadyDeclared, name, name.Text);
				continue;
			}

			// The scope alone, not Lookup: the procedure around may be in a block with a variable of its own (do using), which
			// is not one of its variables.
			if (!around.scope.TryGetValue(name.Text, out var variable))
			{
				variable = new VariableSymbol(name.Text, null, VariableKind.Local, around.owner, around.slots.Count);
				around.slots.Add(variable);
				around.scope.Add(name.Text, variable);
				(around.exposedEarly ??= []).Add((variable, name));
			}

			scope.Add(name.Text, variable);
			Mean(name, variable);
			Capture(variable);
		}
	}

	/// <summary>
	/// The delegate type of <paramref name="procedure"/>, a nested procedure, once its result is known: Func or Action of its
	/// parameters and result, which its hidden variable then has. <see langword="null"/> past 16 parameters.
	/// </summary>
	TypeSymbol? DelegateOf(LambdaSymbol procedure, SyntaxNode at)
	{
		var holder = procedure.Holder!;
		if (holder.Type is { } known)
			return known.Kind == TypeKind.Error ? null : known;
		// What a call of an async one gives: its body's result as a Task.
		if (procedure.AsyncBody is { } body)
			procedure.ReturnType = TaskOf(body.ReturnType!);
		if (NaturalType(procedure) is not { } natural)
		{
			Report(DiagnosticCode.NotSupportedYet, at, "a nested procedure with more than 16 parameters");
			holder.Type = TypeSymbol.Error;
			return null;
		}

		procedure.DelegateType = natural;
		holder.Type = natural;
		return natural;
	}

	/// <summary>
	/// The hidden variable that holds <paramref name="procedure"/>'s delegate, read here: captured by every lambda and nested
	/// procedure between here and the body that declares it, as <see cref="Lookup"/> captures a variable it finds around.
	/// </summary>
	BoundVariable HolderOf(LambdaSymbol procedure, SyntaxNode at)
	{
		var declaring = program.DeclaringBinder(procedure);
		for (var binder = this; binder != declaring; binder = binder.parent!)
			binder.Capture(procedure.Holder!);
		return new BoundVariable(at, procedure.Holder!);
	}

	/// <summary>
	/// The <c>Invoke</c> of <paramref name="holder"/>, a nested procedure's delegate of type <paramref name="type"/>, with
	/// <paramref name="arguments"/> of the procedure's parameter types. The delegate's are their .NET types: a dynamic one is
	/// object there, which the IL tier holds differently, so the argument is converted.
	/// </summary>
	BoundMethodCall InvokeNested(SyntaxNode at, BoundVariable holder, TypeSymbol type, ImmutableArray<BoundExpression> arguments)
	{
		var invoke = type.ClrType.GetMethod("Invoke")!;
		var parameters = invoke.GetParameters();
		var given = ImmutableArray.CreateBuilder<BoundExpression>(arguments.Length);
		for (var i = 0; i < arguments.Length; i++)
			given.Add(Convert(arguments[i], TypeSymbol.From(parameters[i].ParameterType), arguments[i].Syntax));
		return new BoundMethodCall(at, holder, invoke, given.MoveToImmutable());
	}

	/// <summary>
	/// The body of an async nested procedure, whose signature and <c>expose</c> this binder has bound: its clauses become
	/// <paramref name="body"/>, a lambda of no parameters that captures the parameters and what is exposed, and the procedure
	/// returns that body started, as a <c>lam async</c> does (<see cref="BindAsyncLambdaBody"/>). So the IL tier makes it a state
	/// machine, which a call the caller wraps, as one of a script's async procedure, could not be: a delegate's body is not known there.
	/// </summary>
	BoundBlock StartNestedBody(LambdaSymbol body, List<SyntaxNode> nested, List<SyntaxNode> clauses)
	{
		var binder = new BodyBinder(program, body, this);
		// In its own scope, as in any nested procedure's: a procedure nested in it exposes them from there.
		foreach (var (name, variable) in scope)
		{
			binder.scope.Add(name, variable);
			binder.Capture(variable);
		}

		binder.BindProcedureBody(nested, clauses);
		var syntax = body.Declaration;
		return body.ReturnType!.Kind == TypeKind.Error ? BoundBlock.Empty : new BoundBlock(syntax, [new BoundReturn(syntax, StartLambda(syntax, body))]);
	}

	/// <summary>
	/// A call of <paramref name="procedure"/>, a nested procedure whose <c>return</c> gives <paramref name="returns"/>: its
	/// delegate's <c>Invoke</c>, with the arguments in the order of its parameters. An async one's gives the task.
	/// </summary>
	BoundExpression CallNested(SyntaxNode syntax, LambdaSymbol procedure, ImmutableArray<BoundExpression> arguments, TypeSymbol returns, SyntaxNode callee)
	{
		if (returns.Kind == TypeKind.Error || DelegateOf(procedure, callee) is not { } type)
			return new BoundError(syntax);
		var call = InvokeNested(syntax, HolderOf(procedure, callee), type, arguments);
		// The same Task to .NET, whatever its result's element names, or dynamic, are to Reqq.
		if (procedure.IsAsync)
			return Retyped(call, TaskOf(returns));
		// The delegate's result is its .NET type: a dynamic one is object, which the call gives back as the procedure's.
		return call.Type == returns ? Retyped(call, returns) : Convert(call, returns, syntax);
	}

	/// <summary>
	/// A nested procedure named as a value, converted to <paramref name="type"/>, a delegate type it fits: its own delegate,
	/// or, for another delegate type, a lambda here that calls it.
	/// </summary>
	BoundExpression ConvertNestedGroup(BoundProcedureGroup group, LambdaSymbol procedure, TypeSymbol type, System.Reflection.MethodInfo invoke)
	{
		var at = group.Syntax;
		if (DelegateOf(procedure, at) is not { } natural)
			return new BoundError(at);
		var holder = HolderOf(procedure, at);
		if (natural == type)
			return Retyped(holder, type);

		var lambda = new LambdaSymbol(at, owner);
		procedure.Holder!.IsCaptured = true;
		lambda.Captures.Add(procedure.Holder!);
		var given = invoke.GetParameters();
		var lambdaParameters = ImmutableArray.CreateBuilder<ParameterSymbol>(given.Length);
		var arguments = ImmutableArray.CreateBuilder<BoundExpression>(procedure.Parameters.Length);
		for (var i = 0; i < given.Length; i++)
		{
			var parameter = new ParameterSymbol(procedure.Parameters[i].Name, TypeSymbol.From(given[i].ParameterType), lambda, i, null);
			lambda.Variables.Add(parameter);
			lambdaParameters.Add(parameter);
			arguments.Add(Convert(new BoundVariable(at, parameter), procedure.Parameters[i].Type!, at));
		}

		// Those the delegate does not take (BoundProcedureGroup.Taking), as a call that leaves them out fills them in.
		for (var i = given.Length; i < procedure.Parameters.Length; i++)
			arguments.Add(procedure.Parameters[i].Default!);

		lambda.Parameters = lambdaParameters.MoveToImmutable();
		lambda.DelegateType = type;
		lambda.HasDeclaredReturnType = true;
		var call = InvokeNested(at, new BoundVariable(at, procedure.Holder!), natural, arguments.MoveToImmutable());
		if (invoke.ReturnType == typeof(void))
		{
			lambda.ReturnType = TypeSymbol.Void;
			lambda.Body = new BoundBlock(at, [new BoundExpressionStatement(at, call)]);
		}
		else
		{
			lambda.ReturnType = TypeSymbol.From(invoke.ReturnType);
			lambda.Body = new BoundBlock(at, [new BoundReturn(at, Convert(call, lambda.ReturnType, at))]);
		}

		return new BoundLambda(at, lambda);
	}
}
