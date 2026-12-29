using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Lambdas (.NET interop §2, Lambdas and delegates). A lambda is bound when something gives it a
// delegate type: a conversion to a parameter's, a variable's or a return type, or its natural type,
// Func or Action, when all its parameters have types. Until then it is a BoundUnboundLambda, which
// overload resolution asks whether it converts to each candidate's parameter type by binding it to
// that type on trial, its diagnostics taken back. A lambda's body is bound by a binder of its own,
// whose names fall back to the binder it is written in: a name found there is captured.
sealed partial class BodyBinder
{
	/// <summary>
	/// The parts of a <see cref="NodeKind.Lambda"/>: its parameters, and its body, an expression (<c>to</c>) or clauses (<c>do</c>).
	/// A terse one (<see cref="BindArgument"/>) is its body alone, and its one parameter has no node.
	/// </summary>
	readonly record struct LambdaShape(List<SyntaxNode> Parameters, SyntaxNode? Expression, List<SyntaxNode>? Statements, bool IsTerse = false)
	{
		/// <summary>The number of parameters.</summary>
		public int Count => IsTerse ? 1 : Parameters.Count;
	}

	static LambdaShape ShapeOf(SyntaxNode lambda)
	{
		if (lambda.Kind != NodeKind.Lambda)
			return new([], lambda, null, IsTerse: true);
		var parameters = new List<SyntaxNode>();
		SyntaxNode? expression = null;
		List<SyntaxNode>? statements = null;
		var children = lambda.Children;
		for (var i = 0; i < children.Length; i++)
		{
			var child = children[i];
			if (child.Kind == NodeKind.Parameter)
			{
				parameters.Add(child);
			}
			else if (child.Is(Keyword.To))
			{
				if (i + 1 < children.Length)
					expression = children[i + 1];
				break;
			}
			else if (child.Is(Keyword.Do))
			{
				statements = [];
				for (var j = i + 1; j < children.Length; j++)
					if (children[j].Kind is not (NodeKind.Token or NodeKind.End))
						statements.Add(children[j]);
				break;
			}
		}

		return new(parameters, expression, statements);
	}

	static bool AllParametersTyped(SyntaxNode lambda) =>
		ShapeOf(lambda) is { IsTerse: false } shape && shape.Parameters.TrueForAll(p => p.After(Keyword.As) is not null);

	static SyntaxNode Unparenthesized(SyntaxNode node)
	{
		while (node.Kind == NodeKind.Parenthesized && node.Children is [_, var inner, ..])
			node = inner;
		return node;
	}

	/// <summary>
	/// A value on its way to a conversion: an argument, an assigned value, a returned one. A lambda
	/// or a method group stays unbound, for the conversion to give it its delegate type, and so does the
	/// name of an enum's member (<see cref="BindMember"/>); anything else is <see cref="BindExpression"/>.
	/// </summary>
	BoundExpression BindValue(SyntaxNode node, bool allowVoid = false) => Unparenthesized(node) switch
	{
		{ Kind: NodeKind.Lambda, IsMissing: false } lambda => new BoundUnboundLambda(lambda, this),
		{ Kind: NodeKind.Collection } collection => BindCollection(collection),
		{ Kind: NodeKind.SelectValue } select => BindSelectValue(select),
		{ Kind: NodeKind.IfValue } choice => BindIfValue(choice),
		{ Kind: NodeKind.MemberAccess or NodeKind.Name } inner => BindPossibleGroup(node, inner, allowVoid),
		_ => BindMember(node, allowVoid),
	};

	/// <summary>A value that needs its own type: an unbound lambda or method group gets its natural type, or a diagnostic says why it has none.</summary>
	static BoundExpression Natural(BoundExpression value) =>
		value is BoundUnboundFunction function ? function.Natural() : value;

	/// <summary>
	/// An unbound lambda converted to <paramref name="type"/>: bound to it when it is a delegate
	/// type; otherwise its natural type converted, as C# converts a lambda to <c>object</c>.
	/// </summary>
	internal static BoundExpression ConvertLambda(BoundUnboundLambda lambda, TypeSymbol type, SyntaxNode where)
	{
		var binder = lambda.Binder;
		if (type.Kind == TypeKind.Error)
			return new BoundError(lambda.Syntax);
		if (type.IsDelegate)
			return lambda.Bind(type);
		if (!AllParametersTyped(lambda.Syntax))
		{
			binder.Report(DiagnosticCode.LambdaNotDelegate, where, type.Name);
			return new BoundError(lambda.Syntax);
		}

		var natural = lambda.Bind(null);
		return natural is BoundError ? natural : binder.Convert(natural, type, where);
	}

	/// <summary>
	/// Binds the lambda at <paramref name="syntax"/> to the delegate type <paramref name="target"/>,
	/// or to its natural type when that is <see langword="null"/>. With <paramref name="inferReturn"/>
	/// its parameters take the target's types, but its return type is inferred from its body, as for
	/// a natural type: C#'s inferred return type, which the better conversion compares.
	/// </summary>
	internal BoundExpression BindLambda(SyntaxNode syntax, TypeSymbol? target, bool inferReturn = false)
	{
		program.EnsureStack(syntax); // a lambda whose body is a lambda is bound here, not as an expression
		var shape = ShapeOf(syntax);
		if (shape.Expression is null && shape.Statements is null || shape.Parameters.Exists(p => p.IsMissing))
			return new BoundError(syntax); // the parser has reported it

		MethodInfo? invoke = null;
		ParameterInfo[]? given = null;
		if (target is not null)
		{
			invoke = target.ClrType.GetMethod("Invoke")!;
			if (Unusable(invoke) is { } why)
			{
				Report(DiagnosticCode.NotSupportedYet, syntax, $"a lambda as a {target.Name}: {why}");
				return new BoundError(syntax);
			}

			given = invoke.GetParameters();
			if (given.Length != shape.Count)
			{
				Report(DiagnosticCode.LambdaParameterCount, syntax, target.Name, given.Length switch
				{
					0 => "no parameters",
					1 => "1 parameter",
					var n => $"{n} parameters",
				});
				return new BoundError(syntax);
			}
		}

		var lambda = new LambdaSymbol(syntax, owner);
		var binder = new BodyBinder(program, lambda, this);
		var parameters = ImmutableArray.CreateBuilder<ParameterSymbol>(shape.Count);
		var ok = true;
		for (var i = 0; i < shape.Count; i++)
		{
			var node = shape.IsTerse ? syntax : shape.Parameters[i];
			var name = shape.IsTerse ? ItemName : node.Text;
			var declared = !shape.IsTerse && node.After(Keyword.As) is { } typeNode ? BindType(typeNode) : null;
			TypeSymbol type;
			if (given is not null)
			{
				type = DeclaredTypes.OfParameter(given[i], target);
				// dynamic is object to .NET, as in C#: a dynamic parameter takes the object the delegate passes, and a
				// parameter declared with element names of its own has those.
				if (declared is { Kind: TypeKind.Clr or TypeKind.Dynamic } && declared.ClrType == type.ClrType)
				{
					type = declared;
				}
				else if (declared is not null && declared.Kind != TypeKind.Error)
				{
					Report(DiagnosticCode.LambdaParameterType, node, name, type.Name);
					ok = false;
				}
			}
			else if (declared is null)
			{
				Report(DiagnosticCode.LambdaNeedsType, node, name);
				type = TypeSymbol.Error;
				ok = false;
			}
			else
			{
				type = declared;
			}

			// Nothing shadows (language design §7): not a name the lambda can see, nor another parameter. Only a terse lambda's item
			// does: the innermost is the one meant (§10).
			if (!shape.IsTerse && !DeclaresExposed(name, node) && (Sees(name) || FindConstant(name) is not null || binder.scope.ContainsKey(name)))
				Report(DiagnosticCode.AlreadyDeclared, node, name);
			var parameter = new ParameterSymbol(name, type, lambda, lambda.Variables.Count, null);
			binder.scope[name] = parameter;
			lambda.Variables.Add(parameter);
			if (!shape.IsTerse)
				Defines(node, parameter);
			parameters.Add(parameter);
		}

		lambda.Parameters = parameters.MoveToImmutable();
		if (invoke is not null && !inferReturn)
		{
			lambda.DelegateType = target!;
			lambda.ReturnType = DeclaredTypes.OfReturn(invoke, target);
			lambda.HasDeclaredReturnType = true;
		}

		// An async lambda's body is a lambda of its own, which it starts (BindAsyncLambdaBody).
		var bodyStart = program.Diagnostics.Count;
		binder.LookAround(syntax);
		lambda.Body = !shape.IsTerse && syntax.Has(Keyword.Async) ? binder.BindAsyncLambdaBody(shape, syntax) : binder.BindLambdaBody(shape, syntax);
		if (shape.IsTerse && !binder.usesItem && !HasErrorsIn(syntax, bodyStart))
		{
			Report(DiagnosticCode.ItemUnused, syntax);
			return new BoundError(syntax);
		}

		// After the checks of the body as written, as a procedure's (BindProcedure).
		if (program.KeepsTraceSetting && lambda.SetsTrace)
			lambda.Body = binder.KeepTraceSetting(syntax, lambda.Body);
		if (!ok || lambda.ReturnType is not { Kind: not TypeKind.Error })
			return new BoundError(syntax);
		if (target is null)
		{
			if (NaturalType(lambda) is not { } natural)
				return Unsupported(syntax, "a lambda with more than 16 parameters");
			lambda.DelegateType = natural;
		}
		else if (inferReturn)
		{
			lambda.DelegateType = target;
		}

		return new BoundLambda(syntax, lambda);
	}

	/// <summary>
	/// The body of the lambda this binder binds. An expression is returned, or, for a delegate that
	/// returns nothing, run as a call; clauses run as a procedure's do, <c>return</c> leaving the lambda.
	/// </summary>
	BoundBlock BindLambdaBody(LambdaShape shape, SyntaxNode syntax)
	{
		var lambda = (LambdaSymbol)owner!;
		if (shape.Expression is { } expression)
		{
			if (lambda.HasDeclaredReturnType && lambda.ReturnType!.Kind == TypeKind.Void)
			{
				var call = BindExpression(expression, allowVoid: true);
				// An await is a call's wait, as in an async lambda for a Func of Task: 'lam async to await t'.
				if (Unparenthesized(expression).Kind is not (NodeKind.Call or NodeKind.Await) && call.Type.Kind != TypeKind.Error)
					Report(DiagnosticCode.LambdaBodyNotCall, expression, lambda.DelegateType.Name);
				return new BoundBlock(expression, [new BoundExpressionStatement(expression, call)]);
			}

			if (lambda.HasDeclaredReturnType)
				return new BoundBlock(expression, [new BoundReturn(expression, Convert(BindValue(expression), lambda.ReturnType!, expression))]);

			var value = Natural(BindValue(expression, allowVoid: true));
			if (value.Type.Kind == TypeKind.Void)
			{
				lambda.ReturnType = TypeSymbol.Void;
				return new BoundBlock(expression, [new BoundExpressionStatement(expression, value)]);
			}

			if (value.Type.Kind == TypeKind.Null)
			{
				Report(DiagnosticCode.CannotInferFromNull, expression, "the lambda's result");
				lambda.ReturnType = TypeSymbol.Error;
			}
			else
			{
				lambda.ReturnType = value.Type;
			}

			return new BoundBlock(expression, [new BoundReturn(expression, value)]);
		}

		// A block lambda is a body of its own, with its constants (language design §7).
		BindConstants(shape.Statements!);
		var body = BindStatements(shape.Statements!, syntax);
		lambda.ReturnType ??= TypeSymbol.Void;
		if (lambda.ReturnType.Kind is TypeKind.Void or TypeKind.Error)
			return body;

		foreach (var bare in bareReturns)
			Report(DiagnosticCode.ReturnNeedsValue, bare, lambda.Name, lambda.ReturnType.Name);
		if (!EndsFlow(body))
			Report(DiagnosticCode.NotAllPathsReturn, syntax, lambda.Name);
		return body;
	}

	/// <summary><c>Func</c> or <c>Action</c> of the lambda's parameter types and return type, <c>dynamic</c> as <c>object</c>; null past 16 parameters.</summary>
	static TypeSymbol? NaturalType(LambdaSymbol lambda) => FuncOrAction([.. lambda.Parameters.Select(p => p.Type!)], lambda.ReturnType!);

	/// <summary>
	/// Whether the lambda at <paramref name="syntax"/> converts to <paramref name="type"/>, and, for a
	/// delegate type, the return type its body infers with that type's parameters. Bound on trial:
	/// what it reports is taken back, and what it binds is dropped.
	/// </summary>
	internal (bool Converts, TypeSymbol? Returns) ProbeLambda(SyntaxNode syntax, TypeSymbol type)
	{
		var start = program.Diagnostics.Count;
		try
		{
			if (type.IsDelegate)
			{
				var converts = BindLambda(syntax, type) is BoundLambda && !HasErrorsIn(syntax, start);
				// The body's own return type, whether or not it converts to the delegate's: type inference asks with a delegate
				// whose unfixed result is object, and a lambda giving a string still says TResult is IEnumerable of char (C#'s
				// output type inference uses the inferred return type, not the conversion).
				var bodyStart = program.Diagnostics.Count;
				var inferred = BindLambda(syntax, type, inferReturn: true) is BoundLambda { Lambda.ReturnType: { } returns } && !HasErrorsIn(syntax, bodyStart)
					? returns
					: null;
				return (converts, inferred);
			}

			if (type.Kind != TypeKind.Clr || !AllParametersTyped(syntax))
				return (false, null);
			var natural = BindLambda(syntax, null);
			return (natural is BoundLambda && !HasErrorsIn(syntax, start) && Conversions.ClassifyImplicit(natural.Type, type) != ConversionKind.None, null);
		}
		finally
		{
			// Only what lies in the lambda: a procedure bound early on the way (for its return type) keeps its diagnostics.
			var diagnostics = program.Diagnostics;
			for (var i = diagnostics.Count - 1; i >= start; i--)
				if (Within(diagnostics[i], syntax))
					diagnostics.RemoveAt(i);
		}
	}

	/// <summary>
	/// <see cref="ProbeLambda"/>, once per lambda, type and parameter types of the lambdas it is
	/// written in. Those are all a trial depends on besides the lambda and the type: the variables it
	/// can see have the types they had where it is written, which its own text and those parameters
	/// decide. Without this, a lambda nested <c>d</c> deep under overloads of <c>k</c> candidates each
	/// would be bound some <c>(2k + 1)^d</c> times, as each bind of the one around it makes it anew.
	/// </summary>
	internal (bool Converts, TypeSymbol? Returns) CachedProbe(SyntaxNode syntax, TypeSymbol type)
	{
		var context = new List<TypeSymbol>();
		for (var binder = this; binder is not null; binder = binder.parent)
			if (binder.owner is LambdaSymbol lambda)
				foreach (var parameter in lambda.Parameters)
					context.Add(parameter.Type!);

		var key = new LambdaProbe(syntax, type, [.. context]);
		if (!program.LambdaProbes.TryGetValue(key, out var probe))
			program.LambdaProbes[key] = probe = ProbeLambda(syntax, type);
		return probe;
	}

	/// <summary>
	/// The types the lambda at <paramref name="syntax"/> declares for its parameters, for C#'s
	/// explicit parameter type inference; null when one has no type, or a type that is not known.
	/// Bound on trial: what it reports is taken back, as the lambda's own binding reports it again.
	/// </summary>
	internal TypeSymbol[]? DeclaredParameterTypes(SyntaxNode syntax)
	{
		if (syntax.Kind != NodeKind.Lambda)
			return null;
		var parameters = ShapeOf(syntax).Parameters;
		var types = new TypeSymbol[parameters.Count];
		var start = program.Diagnostics.Count;
		try
		{
			for (var i = 0; i < types.Length; i++)
			{
				if (parameters[i].IsMissing || parameters[i].After(Keyword.As) is not { } typeNode)
					return null;
				if (BindType(typeNode) is not { Kind: TypeKind.Clr or TypeKind.Dynamic } type)
					return null;
				types[i] = type;
			}

			return types;
		}
		finally
		{
			program.Diagnostics.RemoveRange(start, program.Diagnostics.Count - start);
		}
	}

	bool HasErrorsIn(SyntaxNode syntax, int start)
	{
		var diagnostics = program.Diagnostics;
		// Errors only: a warning (RQ0205) leaves the lambda as good as it was.
		for (var i = start; i < diagnostics.Count; i++)
			if (diagnostics[i].Severity == DiagnosticSeverity.Error && Within(diagnostics[i], syntax))
				return true;
		return false;
	}

	static bool Within(Diagnostic diagnostic, SyntaxNode syntax) =>
		diagnostic.Span.Start >= syntax.Span.Start && diagnostic.Span.End <= syntax.Span.End;

	// ── Terse lambdas ───────────────────────────────────────────────────────────────

	/// <summary>What the scope calls the item of a terse lambda: no name of a script.</summary>
	const string ItemName = ".";

	/// <summary>Whether a <c>.name</c> has been found to be of the item of the terse lambda this binder binds.</summary>
	bool usesItem;

	/// <summary>
	/// The value of argument <paramref name="i"/>. One with a <c>.name</c> in it (language design §10) is a lambda of one parameter,
	/// the item, where <paramref name="takesLambda"/> says the call may take one: <c>.Where(.age &gt; 3)</c>. The whole argument is its
	/// body, bound like any lambda's. Elsewhere the argument is a value, and its dots are those of a lambda around the call:
	/// <c>.Select(Path.GetFileName(.path))</c>.
	/// </summary>
	BoundExpression BindArgument(List<SyntaxNode> nodes, int i, Func<int, bool> takesLambda)
	{
		var value = ArgumentValue(nodes[i]);
		return program.HasItem(value) && Unparenthesized(value).Kind != NodeKind.Lambda && takesLambda(i)
			? new BoundUnboundLambda(value, this)
			: BindValue(value);
	}

	/// <summary>
	/// Whether argument <paramref name="i"/> of a call goes to a delegate of one parameter in any of the methods it may be of: those that
	/// take as many arguments, by position and name, or all of them when none does, so that the error is the call's. One is
	/// enough, whatever the others take: <c>.Max(.price)</c>, where another <c>Max</c> takes a comparer.
	/// </summary>
	static bool TakesLambda(int i, List<SyntaxNode> nodes, IReadOnlyList<MethodBase> methods, MethodInfo[] extensions) => Taken(i, nodes, methods, extensions, TakesOneValue).Any;

	/// <summary>Whether argument <paramref name="i"/> goes to a type that is <paramref name="wanted"/> in any, and in all, of the methods <see cref="TakesLambda"/> looks at.</summary>
	static (bool Any, bool All) Taken(int i, List<SyntaxNode> nodes, IReadOnlyList<MethodBase> methods, MethodInfo[] extensions, Func<Type, bool> wanted)
	{
		var names = ArgumentNames(nodes);
		var receiverNames = names.IsDefault ? default : names.Insert(0, null);
		foreach (var all in (ReadOnlySpan<bool>)[true, false])
		{
			var fits = false;
			var (any, every) = (false, true);
			foreach (var method in methods)
				Ask(method, nodes.Count, i, names, false);
			foreach (var method in extensions)
				Ask(method, nodes.Count + 1, i + 1, receiverNames, true);
			if (fits)
				return (any, every);

			void Ask(MethodBase method, int count, int at, ImmutableArray<string?> given, bool extension)
			{
				var parameters = method.GetParameters();
				foreach (var expanded in (ReadOnlySpan<bool>)[false, true])
				{
					// Without the count: the arguments up to this one alone.
					var taken = all ? count : at + 1;
					if (Positions(parameters, taken, all || given.IsDefault ? given : given[..taken], expanded, extension, out _, out _) is not { } map
						|| all && !TakesAll(parameters, count, expanded, map))
						continue;
					fits = true;
					var takes = wanted(ParameterTypes(method, taken, expanded, map)![at]);
					any |= takes;
					every &= takes;
				}
			}
		}

		return (false, false);
	}

	/// <summary>Whether <paramref name="type"/> is a delegate type of one parameter.</summary>
	static bool TakesOneValue(Type type) =>
		type.IsSubclassOf(typeof(MulticastDelegate)) && type.GetMethod("Invoke")!.GetParameters().Length == 1;

	/// <summary>The item a <c>.name</c> is of: that of the innermost terse lambda around it, or the value the innermost <c>change</c> or <c>select</c> tests, or RQ0216.</summary>
	BoundExpression BindItem(SyntaxNode node)
	{
		if (Lookup(ItemName) is not { } item)
		{
			// The name and the member access come right after it (Parser.ParsePrimary).
			Report(DiagnosticCode.NoItem, new SyntaxNode(node.Tree, node.Index + 2), node.Tree.GetText(node.Index + 1));
			return new BoundError(node);
		}

		// The value of a 'change' is found first, which is no lambda's.
		for (var binder = this; binder is not null && binder.BlockVariable(ItemName) is null; binder = binder.parent)
			if (binder.scope.ContainsKey(ItemName))
			{
				binder.usesItem = true;
				break;
			}

		return new BoundVariable(node, item);
	}

	// ── Names a lambda uses ─────────────────────────────────────────────────────────

	/// <summary>Whether a variable of that name is in reach here, in this body or one it is written in, without capturing it.</summary>
	bool Sees(string name) =>
		BlockVariable(name) is not null
		|| scope.TryGetValue(name, out var variable) && variable.Type is not null || !IsNestedBody && parent is not null && parent.Sees(name);

	/// <summary>
	/// A variable of a body around this lambda, used in it: a top-level one is hoisted, so every
	/// method of the script reaches it; any other lives in a cell, which this lambda carries.
	/// </summary>
	void Capture(VariableSymbol variable)
	{
		if (variable.Kind == VariableKind.TopLevel)
		{
			variable.IsHoisted = true;
			return;
		}

		variable.IsCaptured = true;
		var lambda = (LambdaSymbol)owner!;
		if (!lambda.Captures.Contains(variable))
			lambda.Captures.Add(variable);
	}

	// ── Calling a delegate ──────────────────────────────────────────────────────────

	/// <summary>
	/// <paramref name="target"/> called: a delegate's <c>Invoke</c>, its overload resolution like any
	/// method's; a <c>dynamic</c> value's <c>Invoke</c>, found when the line runs.
	/// </summary>
	BoundExpression BindDelegateCall(SyntaxNode call, SyntaxNode callee, BoundExpression target, List<SyntaxNode> argumentNodes)
	{
		var type = target.Type;
		if (type.Kind == TypeKind.Error)
			return BindArgumentsOnly(call, argumentNodes);
		if (type.Kind == TypeKind.Dynamic)
			return BindDynamic(call, DynamicKind.Call, "Invoke", null, target, BindArguments(argumentNodes), "call it", argumentNodes: argumentNodes);
		if (!type.IsDelegate)
		{
			Report(DiagnosticCode.NotCallable, callee, type.Name);
			return BindArgumentsOnly(call, argumentNodes);
		}

		if (!CheckGranted(type, callee))
			return BindArgumentsOnly(call, argumentNodes);
		return BindMethodCall(call, callee, target, "Invoke", [type.ClrType.GetMethod("Invoke")!], argumentNodes);
	}
}

/// <summary>
/// A lambda or a method group before something gives it a delegate type (.NET interop §2,
/// <i>Lambdas and delegates</i>, <i>Method groups</i>): an argument, or a value on its way to a
/// conversion. Overload resolution and type inference ask it what it converts to; the conversion
/// binds it. Never in a bound program.
/// </summary>
abstract class BoundUnboundFunction(SyntaxNode syntax, TypeSymbol type) : BoundExpression(syntax, type)
{
	/// <summary>Whether it converts to <paramref name="type"/>: a delegate type it binds to without errors, or a type its natural type converts to.</summary>
	public abstract bool ConvertsTo(TypeSymbol type);

	/// <summary>The return type it gives with the parameter types of <paramref name="delegateType"/>: what C#'s type inference and better conversion use. Null when it has none.</summary>
	public abstract TypeSymbol? InferredReturnType(TypeSymbol delegateType);

	/// <summary>The parameter types it declares, for C#'s explicit parameter type inference; null when it declares none, or not all.</summary>
	public abstract TypeSymbol[]? ExplicitParameterTypes { get; }

	/// <summary>It converted to <paramref name="type"/>, or a diagnostic at <paramref name="where"/> says why it does not.</summary>
	public abstract BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where);

	/// <summary>It as a value of its natural type, or a diagnostic says why it has none.</summary>
	public abstract BoundExpression Natural();
}

/// <summary>A lambda before something gives it a delegate type: an argument, or a value on its way to a conversion.</summary>
sealed class BoundUnboundLambda(SyntaxNode syntax, BodyBinder binder) : BoundUnboundFunction(syntax, TypeSymbol.Lambda)
{
	// By the type and its element names, which the body may read ('lam p to p.x').
	readonly Dictionary<TypeSymbol, (bool Converts, TypeSymbol? Returns)> probes = new(TypeSymbol.Exactly);
	// The value of a select is converted, and a lambda in it bound, only once the select is done with what it tests.
	readonly VariableSymbol? held = binder.HeldValue;
	TypeSymbol[]? explicitTypes;
	bool explicitTypesKnown;

	/// <summary>The binder of the body the lambda is written in, which binds it.</summary>
	public BodyBinder Binder { get; } = binder;

	/// <inheritdoc/>
	public override bool ConvertsTo(TypeSymbol type) => Probe(type).Converts;

	/// <inheritdoc/>
	public override TypeSymbol? InferredReturnType(TypeSymbol delegateType) => Probe(delegateType).Returns;

	/// <inheritdoc/>
	public override TypeSymbol[]? ExplicitParameterTypes
	{
		get
		{
			if (!explicitTypesKnown)
			{
				explicitTypes = Binder.DeclaredParameterTypes(Syntax);
				explicitTypesKnown = true;
			}

			return explicitTypes;
		}
	}

	/// <inheritdoc/>
	public override BoundExpression ConvertTo(TypeSymbol type, SyntaxNode where) => BodyBinder.ConvertLambda(this, type, where);

	/// <inheritdoc/>
	public override BoundExpression Natural() => Bind(null);

	/// <summary>The lambda bound (<see cref="BodyBinder.BindLambda"/>), with its dots of what they were where it is written.</summary>
	internal BoundExpression Bind(TypeSymbol? target, bool inferReturn = false) => Binder.WithHeld(held, () => Binder.BindLambda(Syntax, target, inferReturn));

	(bool Converts, TypeSymbol? Returns) Probe(TypeSymbol type)
	{
		if (!probes.TryGetValue(type, out var probe))
			probes[type] = probe = Binder.WithHeld(held, () => Binder.CachedProbe(Syntax, type));
		return probe;
	}
}

/// <summary>
/// A trial of a lambda: its syntax, the type it is tried as, and the parameter types of the lambdas
/// it is written in, innermost first (<see cref="BodyBinder.CachedProbe"/>).
/// </summary>
sealed class LambdaProbe(SyntaxNode syntax, TypeSymbol type, TypeSymbol[] context) : IEquatable<LambdaProbe>
{
	readonly SyntaxNode syntax = syntax;
	readonly TypeSymbol type = type;
	readonly TypeSymbol[] context = context;

	public bool Equals(LambdaProbe? other) =>
		other is not null && syntax.Equals(other.syntax) && TypeSymbol.Exactly.Equals(type, other.type)
		&& context.AsSpan().SequenceEqual(other.context, TypeSymbol.Exactly);

	public override bool Equals(object? obj) => Equals(obj as LambdaProbe);

	public override int GetHashCode()
	{
		var hash = new HashCode();
		hash.Add(syntax);
		hash.Add(type);
		foreach (var t in context)
			hash.Add(t);
		return hash.ToHashCode();
	}
}
