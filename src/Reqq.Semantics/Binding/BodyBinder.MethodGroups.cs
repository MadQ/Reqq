using System.Collections.Immutable;
using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Method groups (.NET interop §2, Method groups): a .NET method or a procedure named without
// parentheses, where a value is on its way to a conversion, becomes a delegate of the type it is
// converted to, as in C#. Until then it is a BoundMethodGroup or a BoundProcedureGroup, which
// overload resolution and type inference ask what it converts to, as they ask an unbound lambda.
// Anywhere else a method named without parentheses is RQ0134.
sealed partial class BodyBinder
{
	/// <summary>The member access or name <see cref="BindValue"/> is binding: the one place a method group may stay one.</summary>
	SyntaxNode? groupSite;

	bool IsGroupSite(SyntaxNode node) => groupSite is { } site && site.Equals(node);

	/// <summary><paramref name="node"/>, a member access or a name, bound where a method group may stay one.</summary>
	BoundExpression BindPossibleGroup(SyntaxNode node, SyntaxNode inner, bool allowVoid)
	{
		var saved = groupSite;
		groupSite = inner;
		try
		{
			return BindExpression(node, allowVoid);
		}
		finally
		{
			groupSite = saved;
		}
	}

	/// <summary>
	/// The method of <paramref name="methods"/> a delegate whose <c>Invoke</c> is <paramref name="invoke"/>
	/// is made of, as C# chooses it: overload resolution with arguments of the delegate's parameter
	/// types, among the candidates applicable in their normal form with no default left out (so
	/// <c>string.Join</c> as a <c>Func of (string, string, string)</c> is <c>Join of char</c>, not
	/// the <c>params</c> one); then the method must take each of
	/// those types by identity or a reference conversion, and its result must be the delegate's
	/// the same way. <see langword="null"/> when none does.
	/// </summary>
	internal static MethodInfo? Matching(MethodInfo[] methods, MethodInfo invoke)
	{
		if (Chosen(methods, invoke) is not { } best)
			return null;
		var method = (MethodInfo)best.Method;
		var given = invoke.GetParameters();
		var taken = method.GetParameters();
		for (var i = 0; i < given.Length; i++)
			if (!SameOrReference(given[i].ParameterType, taken[i].ParameterType))
				return null;
		return Returns(method.ReturnType, invoke.ReturnType) ? method : null;
	}

	/// <summary>The method overload resolution chooses for arguments of the parameter types of <paramref name="invoke"/>, ties and all refused.</summary>
	static Candidate? Chosen(MethodInfo[] methods, MethodInfo invoke, TypeSymbol? delegateType = null)
	{
		var parameters = invoke.GetParameters();
		var arguments = new List<BoundExpression>(parameters.Length);
		foreach (var parameter in parameters)
			arguments.Add(new BoundRunTimeValue(DeclaredTypes.OfParameter(parameter, delegateType).Held));
		var resolution = Resolve([.. methods], arguments, normalFormOnly: true);
		return resolution.Tie is null ? resolution.Best : null;
	}

	/// <summary>Whether a value of <paramref name="from"/> passes as a <paramref name="to"/> unchanged: the same type, or a reference conversion (C#'s method group conversion, which a delegate needs).</summary>
	static bool SameOrReference(Type from, Type to) =>
		from == to || !from.IsValueType && !to.IsValueType && to.IsAssignableFrom(from);

	/// <summary>Whether a method returning <paramref name="returns"/> fits a delegate returning <paramref name="expected"/>.</summary>
	static bool Returns(Type returns, Type expected) =>
		expected == typeof(void) ? returns == typeof(void) : returns != typeof(void) && SameOrReference(returns, expected);

	/// <summary>The <c>Invoke</c> of a delegate type, or <see langword="null"/> for any other type.</summary>
	internal static MethodInfo? InvokeOfDelegate(TypeSymbol type) => type.IsDelegate ? type.ClrType.GetMethod("Invoke") : null;

	/// <summary>What the method of <paramref name="group"/> that overload resolution chooses for <paramref name="delegateType"/> returns, whether or not it matches: what type inference reads a group's result from.</summary>
	internal static TypeSymbol? ChosenReturnType(BoundMethodGroup group, TypeSymbol delegateType) =>
		InvokeOfDelegate(delegateType) is { } invoke && Chosen(group.Methods, invoke, delegateType) is { Method: MethodInfo method, TypeArguments: var typeArguments }
			? DeclaredTypes.OfReturn(method, group.Receiver?.Type, typeArguments)
			: null;

	/// <summary>
	/// <c>Func</c> or <c>Action</c> of <paramref name="parameters"/> and <paramref name="returns"/> (<see cref="TypeSymbol.Void"/>
	/// for <c>Action</c>), <c>dynamic</c> as <c>object</c> to .NET; <see langword="null"/> past 16 parameters.
	/// </summary>
	static TypeSymbol? FuncOrAction(TypeSymbol[] parameters, TypeSymbol returns)
	{
		var count = parameters.Length;
		if (count > 16)
			return null;
		var isAction = returns.Kind == TypeKind.Void;
		if (isAction && count == 0)
			return TypeSymbol.From(typeof(Action));
		TypeSymbol[] arguments = isAction ? parameters : [.. parameters, returns];
		var definition = isAction ? TypeScope.GenericAction(count) : TypeScope.GenericFunc(count);
		return TypeSymbol.Constructed(definition.MakeGenericType([.. arguments.Select(a => a.ClrType)]), arguments);
	}

	/// <summary>A method group converted to <paramref name="type"/>: a delegate of the method that matches it, or its natural type converted, as C# converts one to <c>object</c>.</summary>
	internal BoundExpression ConvertGroup(BoundMethodGroup group, TypeSymbol type, SyntaxNode where)
	{
		if (type.Kind == TypeKind.Error)
			return new BoundError(group.Syntax);
		if (InvokeOfDelegate(type) is not { } invoke)
		{
			var natural = group.Natural();
			return natural is BoundError ? natural : Convert(natural, type, where);
		}

		if (Unusable(invoke) is { } why)
			return Unsupported(group.Syntax, $"a method group as a {type.Name}: {why}");
		if (Matching(group.Methods, invoke) is not { } method)
		{
			Report(DiagnosticCode.MethodGroupMismatch, group.Syntax, group.Name, type.Name);
			return new BoundError(group.Syntax);
		}

		return RegexDelegate(group, method, type, invoke) ?? new BoundDelegateCreation(group.Syntax, group.Receiver, method, type);
	}

	/// <summary>
	/// A static <see cref="System.Text.RegularExpressions.Regex"/> method as a delegate: a lambda that calls it as a call in
	/// the script would (<see cref="RegexTimed"/>), so its matches have the host's timeout too. Null for any other method, and
	/// where a call is left as it is written.
	/// </summary>
	BoundExpression? RegexDelegate(BoundMethodGroup group, MethodInfo method, TypeSymbol type, MethodInfo invoke)
	{
		if (RegexTimedOverload(method, program.Types.RegexTimeout, out _) is null && (program.Types.RegexLimit is null || RegexTimeoutParameter(method) < 0))
			return null;
		if (program.RegexDelegates.TryGetValue((method, type.ClrType), out var made))
			return Retyped(new BoundVariable(group.Syntax, made), type);

		var at = group.Syntax;
		var lambda = new LambdaSymbol(at, null);
		var taken = method.GetParameters();
		var given = invoke.GetParameters();
		var parameters = ImmutableArray.CreateBuilder<ParameterSymbol>(given.Length);
		var arguments = ImmutableArray.CreateBuilder<BoundExpression>(given.Length);
		for (var i = 0; i < given.Length; i++)
		{
			var parameter = new ParameterSymbol(taken[i].Name!, TypeSymbol.From(given[i].ParameterType), lambda, i, null);
			lambda.Variables.Add(parameter);
			parameters.Add(parameter);
			arguments.Add(Convert(new BoundVariable(at, parameter), TypeSymbol.From(taken[i].ParameterType), at));
		}

		lambda.Parameters = parameters.MoveToImmutable();
		lambda.DelegateType = type;
		lambda.HasDeclaredReturnType = true;
		var (timed, all) = RegexTimed(at, method, arguments.MoveToImmutable());
		var call = new BoundMethodCall(at, null, timed, all);
		lambda.ReturnType = invoke.ReturnType == typeof(void) ? TypeSymbol.Void : TypeSymbol.From(invoke.ReturnType);
		lambda.Body = new BoundBlock(at, [invoke.ReturnType == typeof(void) ? new BoundExpressionStatement(at, call) : new BoundReturn(at, Convert(call, lambda.ReturnType, at))]);
		var variable = RunDelegate(at, lambda, type);
		program.RegexDelegates.Add((method, type.ClrType), variable);
		return new BoundVariable(group.Syntax, variable);
	}

	/// <summary>A variable that holds the delegate of <paramref name="lambda"/>, which captures nothing: made once, in the program's prologue, and hoisted so every procedure reaches it.</summary>
	VariableSymbol RunDelegate(SyntaxNode at, LambdaSymbol lambda, TypeSymbol type)
	{
		var variable = new VariableSymbol($"<d{program.GlobalSlots.Count}>", type, VariableKind.Temporary, null, program.GlobalSlots.Count) { IsHoisted = true };
		program.GlobalSlots.Add(variable);
		program.Prologue.Add(new BoundAssignment(at, variable, new BoundLambda(at, lambda)));
		return variable;
	}

	/// <summary>
	/// A procedure's group converted to <paramref name="type"/>: a lambda that calls the procedure
	/// with its parameters and returns what it returns. A delegate type must match the procedure's
	/// parameters and result as a .NET method's must.
	/// </summary>
	internal BoundExpression ConvertProcedureGroup(BoundProcedureGroup group, TypeSymbol type, SyntaxNode where)
	{
		if (type.Kind == TypeKind.Error)
			return new BoundError(group.Syntax);
		if (EnumOf(type) is { } e && EnumMember(e, group.Name) is not null)
			return ReportClash(group.Syntax, e);
		if (InvokeOfDelegate(type) is not { } invoke)
		{
			var natural = group.Natural();
			return natural is BoundError ? natural : Convert(natural, type, where);
		}

		if (Unusable(invoke) is { } why)
			return Unsupported(group.Syntax, $"a procedure as a {type.Name}: {why}");
		if (group.Signature() is not var (parameters, returns))
			return new BoundError(group.Syntax);
		// C#'s async void: nothing could await it (.NET interop §3, 5b).
		if (group.Procedure.IsAsync && TaskResult(DeclaredTypes.OfReturn(invoke, type)) is null)
		{
			Report(DiagnosticCode.AsyncNotTask, group.Syntax, $"'{group.Name}'", type.Name);
			return new BoundError(group.Syntax);
		}

		if (!ProcedureFits(parameters, returns, invoke))
		{
			Report(DiagnosticCode.MethodGroupMismatch, group.Syntax, group.Name, type.Name);
			return new BoundError(group.Syntax);
		}

		var procedure = group.Procedure;
		if (procedure is LambdaSymbol { Holder: not null } nested)
			return ConvertNestedGroup(group, nested, type, invoke);
		if (program.ProcedureDelegates.TryGetValue((procedure, type.ClrType), out var made))
			return Retyped(new BoundVariable(group.Syntax, made), type);

		// Written at the top level, in the program's prologue: it uses no variable, only its parameters.
		// Made once for every conversion of the procedure, it is placed at the procedure, not at the
		// first conversion, which may be anywhere: a run-time error in it points there.
		var at = procedure.Declaration;
		var lambda = new LambdaSymbol(at, null);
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
		var call = procedure.IsAsync ? StartFromDelegate(at, lambda, procedure, arguments.MoveToImmutable()) : new BoundCall(at, procedure, arguments.MoveToImmutable(), returns);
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

		// One delegate per procedure and type for the whole run (ProgramBinder.ProcedureDelegates), hoisted so every procedure reaches it.
		var delegateVariable = RunDelegate(at, lambda, type);
		program.ProcedureDelegates.Add((procedure, type.ClrType), delegateVariable);
		return new BoundVariable(group.Syntax, delegateVariable);
	}

	/// <summary>Whether a delegate whose <c>Invoke</c> is <paramref name="invoke"/> can be made of a procedure that takes <paramref name="parameters"/> and returns <paramref name="returns"/>.</summary>
	internal static bool ProcedureFits(TypeSymbol[] parameters, TypeSymbol returns, MethodInfo invoke)
	{
		var given = invoke.GetParameters();
		if (given.Length != parameters.Length)
			return false;
		for (var i = 0; i < given.Length; i++)
			if (!SameOrReference(given[i].ParameterType, parameters[i].ClrType))
				return false;
		return Returns(returns.Kind == TypeKind.Void ? typeof(void) : returns.ClrType, invoke.ReturnType);
	}

	/// <summary>
	/// C# 10's natural type of a method group: Func or Action of its own parameters and result, when
	/// the group is one method that is not generic and that this slice can call, with at most 16
	/// parameters; otherwise <see langword="null"/>. One answer for the conversion and for the
	/// question overload resolution asks before it.
	/// </summary>
	internal static TypeSymbol? NaturalTypeOf(BoundMethodGroup group) =>
		group.Methods is [{ IsGenericMethodDefinition: false } only] && Unusable(only) is null
			? FuncOrAction([.. only.GetParameters().Select(p => DeclaredTypes.OfParameter(p, group.Receiver?.Type))], DeclaredTypes.OfReturn(only, group.Receiver?.Type))
			: null;

	/// <summary>A method group with no delegate type to go to: the delegate of its natural type, when it has one method, or RQ0134.</summary>
	internal BoundExpression NaturalGroup(BoundMethodGroup group)
	{
		if (NaturalTypeOf(group) is { } natural)
			return ConvertGroup(group, natural, group.Syntax);
		ReportNotCalled(group.Syntax, group.Name, group.Methods);
		return new BoundError(group.Syntax);
	}

	/// <summary>
	/// RQ0134 for a method that is not called. 'Math.Max (1, 2)' has its parentheses, but a blank before them, which
	/// joins two values; the message then says that and not to write what is there. The second argument also says whether <c>()</c> alone would do, for an editor's fix.
	/// </summary>
	void ReportNotCalled(SyntaxNode at, string name, IEnumerable<MethodInfo> methods, bool areExtensions = false)
	{
		var rest = program.Tree.Source.Utf8.Span[at.Span.End..].TrimStart(" \t"u8);
		Report(DiagnosticCode.MethodNotCalled, at, name, rest is [(byte)'(', ..] ? "before a blank" : methods.Any(NeedsNoArguments) ? "without arguments" : "");

		bool NeedsNoArguments(MethodInfo method)
		{
			var parameters = method.GetParameters();
			return method.ReturnType != typeof(void)
				&& parameters.Skip(areExtensions ? 1 : 0).All(p => p.IsOptional)
				// What it is called on says what an extension's type arguments are, or nothing does.
				&& (!method.IsGenericMethodDefinition || areExtensions && method.GetGenericArguments().All(argument => Names(parameters[0].ParameterType, argument)));
		}

		static bool Names(Type type, Type argument) =>
			type == argument || type.GetElementType() is { } element && Names(element, argument) || type.GetGenericArguments().Any(inner => Names(inner, argument));
	}

	/// <summary>A procedure's group with no delegate type to go to: Func or Action of its parameters and result, which every procedure has.</summary>
	internal BoundExpression NaturalProcedureGroup(BoundProcedureGroup group)
	{
		if (group.Signature() is not var (parameters, returns))
			return new BoundError(group.Syntax);
		if (FuncOrAction(parameters, returns) is not { } natural)
			return Unsupported(group.Syntax, "a procedure with more than 16 parameters as a delegate");
		return ConvertProcedureGroup(group, natural, group.Syntax);
	}

	/// <summary>The parameter types and result of a procedure, its result inferred if it must be; <see langword="null"/> when that fails (a diagnostic says why).</summary>
	internal (TypeSymbol[] Parameters, TypeSymbol Returns)? ProcedureSignature(ProcedureSymbol procedure, SyntaxNode at)
	{
		var returns = program.ReturnTypeOf(procedure, at);
		// What a call of it gives, which an async procedure's callers see as a Task.
		if (procedure.IsAsync)
			returns = TaskOf(returns);
		var parameters = new TypeSymbol[procedure.Parameters.Length];
		for (var i = 0; i < parameters.Length; i++)
			parameters[i] = procedure.Parameters[i].Type ?? TypeSymbol.Error;
		if (returns.Kind == TypeKind.Error || Array.Exists(parameters, p => p.Kind == TypeKind.Error))
			return null;
		return (parameters, returns);
	}
}

/// <summary>
/// .NET methods named without parentheses (.NET interop §2, <i>Method groups</i>): <c>s.ToUpper</c>,
/// <c>int.Parse</c>. It becomes a delegate when it is converted to a delegate type, and has a type
/// of its own, <c>Func</c> or <c>Action</c>, only when the group is one method that is not generic.
/// </summary>
sealed class BoundMethodGroup(SyntaxNode syntax, BodyBinder binder, BoundExpression? receiver, string name, MethodInfo[] methods)
	: BoundUnboundFunction(syntax, TypeSymbol.Lambda)
{
	/// <summary>The value the methods are called on; <see langword="null"/> for static methods.</summary>
	public BoundExpression? Receiver { get; } = receiver;

	/// <summary>The methods' name.</summary>
	public string Name { get; } = name;

	/// <summary>The methods, of one staticness, generic ones as their definitions.</summary>
	public MethodInfo[] Methods { get; } = methods;

	/// <inheritdoc/>
	public override TypeSymbol[]? ExplicitParameterTypes => null;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type)
	{
		if (BodyBinder.InvokeOfDelegate(type) is { } invoke)
			return BodyBinder.Matching(Methods, invoke) is not null;
		// To object, Delegate and the like: through the natural type, when there is one, as Natural converts it.
		return type.Kind == TypeKind.Clr && BodyBinder.NaturalTypeOf(this) is { } natural && type.ClrType.IsAssignableFrom(natural.ClrType);
	}

	/// <inheritdoc/>
	public override TypeSymbol? InferredReturnType(TypeSymbol delegateType) => BodyBinder.ChosenReturnType(this, delegateType);

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => binder.ConvertGroup(this, type, where);

	/// <inheritdoc/>
	public override BoundExpression Natural() => binder.NaturalGroup(this);
}

/// <summary>
/// A procedure named without parentheses: a delegate when it is converted to a delegate type, and
/// otherwise Func or Action of its parameters and result.
/// </summary>
sealed class BoundProcedureGroup(SyntaxNode syntax, BodyBinder binder, ProcedureSymbol procedure)
	: BoundUnboundFunction(syntax, TypeSymbol.Lambda)
{
	/// <summary>The procedure.</summary>
	public ProcedureSymbol Procedure { get; } = procedure;

	/// <summary>The procedure's name.</summary>
	public string Name => Procedure.Name;

	/// <summary>How many of the procedure's parameters its delegate takes, the first of them, each of the others left to its default; null for all.</summary>
	public int? Taking { get; init; }

	(TypeSymbol[] Parameters, TypeSymbol Returns)? signature;
	bool signatureKnown;

	/// <summary>
	/// The procedure's parameter types and result; <see langword="null"/> when its result cannot be
	/// inferred. Found once: overload resolution asks for it once per candidate and per try, and
	/// inferring the result may report a diagnostic (RQ0114), which must be reported only once.
	/// </summary>
	public (TypeSymbol[] Parameters, TypeSymbol Returns)? Signature()
	{
		if (!signatureKnown)
		{
			signature = binder.ProcedureSignature(Procedure, Syntax);
			if (Taking is { } taking && signature is var (parameters, returns))
				signature = (parameters[..taking], returns);
			signatureKnown = true;
		}

		return signature;
	}

	/// <inheritdoc/>
	public override TypeSymbol[]? ExplicitParameterTypes => null;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type)
	{
		if (BodyBinder.InvokeOfDelegate(type) is { } invoke)
			return Signature() is var (parameters, returns) && BodyBinder.ProcedureFits(parameters, returns, invoke);
		return type.Kind == TypeKind.Clr && type.ClrType.IsAssignableFrom(typeof(Delegate));
	}

	/// <inheritdoc/>
	public override TypeSymbol? InferredReturnType(TypeSymbol delegateType) => Signature()?.Returns;

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => binder.ConvertProcedureGroup(this, type, where);

	/// <inheritdoc/>
	public override BoundExpression Natural() => binder.NaturalProcedureGroup(this);
}
