using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// Binds one body: the top level, or one procedure. A body is one scope (§7), with loops and
/// label blocks nested in it. This part binds statements; <c>BodyBinder.Expressions.cs</c> the rest.
/// </summary>
sealed partial class BodyBinder
{
	/// <summary>
	/// Whether arithmetic and numeric conversions are checked (numeric model §6): <c>#checked</c>, where
	/// the body starts (a REPL's procedure keeps the mode of the entry that defined it), and a lambda
	/// its body's. Every operator and conversion carries it, and the tiers read it from there, so they
	/// cannot disagree on overflow. A module's top-level constant is folded in its module's mode
	/// (<see cref="BindConstant"/>), the one place it changes.
	/// </summary>
	bool IsChecked;

	readonly ProgramBinder program;
	readonly ProcedureSymbol? owner;

	/// <summary>For a lambda, the binder of the body it is written in, whose variables it can use (captures).</summary>
	readonly BodyBinder? parent;
	readonly Dictionary<string, VariableSymbol> scope;
	readonly List<VariableSymbol> slots;

	/// <summary>The body's constants (<c>BodyBinder.Constants.cs</c>): the script's own at the top level, a procedure's in one.</summary>
	readonly Dictionary<string, ConstantSymbol> constants;

	/// <summary>
	/// The variables of the <c>do using</c> blocks being bound, innermost last: each lives only in its
	/// block, an exception to one scope per procedure, as a catch variable is (language design §7).
	/// </summary>
	readonly List<(string Name, VariableSymbol Variable)> blockVariables = [];
	readonly List<LoopSymbol> loops = [];
	readonly List<Dictionary<string, LabelSymbol>> labelBlocks = [];
	readonly HashSet<string> labelNames = new(StringComparer.Ordinal);

	/// <summary>Bare <c>return</c>s in a procedure whose return type is inferred: errors if a later <c>return value</c> makes it non-void.</summary>
	readonly List<SyntaxNode> bareReturns = [];
	int temporaries;

	/// <summary>
	/// The hidden variables made while binding the statement being bound and the statements inside it, so
	/// a statement can clear them (#11). Only those that can keep an object reachable: clearing the others
	/// would cost a store and free nothing.
	/// </summary>
	readonly HiddenClearing<VariableSymbol> clearing = new();

	public BodyBinder(ProgramBinder program, ProcedureSymbol? owner, BodyBinder? parent = null)
	{
		this.program = program;
		this.owner = owner;
		this.parent = parent;
		IsChecked = parent?.IsChecked ?? (owner is null ? program.Tree.IsChecked : program.Tree.CheckedAt(owner.Declaration.Span.Start));
		if (owner is null)
		{
			scope = program.Globals;
			slots = program.GlobalSlots;
			constants = program.Constants;
		}
		else
		{
			scope = new(StringComparer.Ordinal);
			slots = owner.Variables;
			constants = new(StringComparer.Ordinal);
			foreach (var parameter in owner.Parameters)
				scope.TryAdd(parameter.Name, parameter);
		}
	}

	// ── Bodies ──────────────────────────────────────────────────────────────────────

	/// <summary>The top level: every clause but the procedures, which are bound on their own.</summary>
	public BoundBlock BindTopLevel(SyntaxNode[] clauses, SyntaxNode root)
	{
		var list = new List<SyntaxNode>(clauses.Length);
		foreach (var clause in clauses)
			if (clause.Kind != NodeKind.Procedure)
				list.Add(clause);
		var body = BindStatements(list, root);
		return BindEntryPoint(clauses) is { } start ? new BoundBlock(root, [.. body.Statements, start]) : body;
	}

	/// <summary>Binds the parameters and the declared return type. Runs before any body is bound, so calls see every signature.</summary>
	public void BindSignature()
	{
		var procedure = owner!;
		var parameters = ImmutableArray.CreateBuilder<ParameterSymbol>();
		var sawDefault = false;
		foreach (var node in procedure.Declaration.Children)
		{
			if (node.Kind != NodeKind.Parameter)
				continue;

			var name = node.Text;
			var typeNode = node.After(Keyword.As);
			var defaultNode = node.After(TokenKind.Equals);
			TypeSymbol? type = typeNode is { } t ? BindType(t) : null;
			BoundLiteral? defaultValue = null;
			if (defaultNode is { } d)
			{
				var value = type is null ? BindExpression(d) : BindMember(d);
				if (type is not null)
					value = Convert(value, type, d);
				if (value is BoundLiteral literal)
					defaultValue = literal;
				else if (value.Type.Kind != TypeKind.Error)
					Report(DiagnosticCode.DefaultNotConstant, d);
				if (type is null)
				{
					type = value.Type;
					if (type.Kind == TypeKind.Null)
					{
						Report(DiagnosticCode.CannotInferFromNull, node, name);
						type = TypeSymbol.Error;
					}
				}

				defaultValue ??= new BoundLiteral(d, null, TypeSymbol.Error);
				sawDefault = true;
			}
			else if (sawDefault)
			{
				Report(DiagnosticCode.OptionalBeforeRequired, node, name);
			}

			if (type is null)
			{
				Report(DiagnosticCode.ParameterNeedsType, node, name);
				type = TypeSymbol.Error;
			}

			var parameter = new ParameterSymbol(name, type, procedure, slots.Count, defaultValue);
			if (!DeclaresConstant(name, node) && !scope.TryAdd(name, parameter))
				Report(DiagnosticCode.AlreadyDeclared, node, name);
			slots.Add(parameter);
			Defines(node, parameter);
			parameters.Add(parameter);
		}

		procedure.Parameters = parameters.ToImmutable();
		if (procedure.Declaration.After(Keyword.As) is { } returnType)
		{
			var returning = procedure is LambdaSymbol { AsyncBody: { } asyncBody } ? asyncBody : procedure;
			returning.ReturnType = BindType(returnType);
			returning.HasDeclaredReturnType = true;
		}
	}

	/// <summary>Binds the procedure's <c>expose</c> list and body, and settles its return type.</summary>
	public void BindProcedure()
	{
		var procedure = owner!;
		var children = procedure.Declaration.Children;
		var body = new List<SyntaxNode>();
		var nested = new List<SyntaxNode>();
		Mean(children[0], procedure);
		for (var i = 1; i < children.Length; i++)
		{
			var child = children[i];
			if (child.Is(Keyword.As))
				i++; // and the return type after it
			else if (child.Kind == NodeKind.Procedure)
				nested.Add(child); // declared before the body's statements, so they are hoisted (§7, Nested procedures)
			else if (child.Kind == NodeKind.Expose)
			{
				// A nested procedure exposes the procedure around it, which it knows, in a module too.
				if (IsNestedBody)
					BindNestedExpose(child);
				// A module's procedure does not know which script loads it, so it has no top level to expose.
				else if (program.Tree.InModule(child.Span.Start))
					Report(DiagnosticCode.ModuleExpose, child, procedure.Name);
				else
					BindExpose(child);
			}
			else if (child.Kind == NodeKind.End && program.Word is not null && child.Children is [{ Kind: NodeKind.Name } name, ..])
				Mean(name, procedure);
			else if (child.Kind is not (NodeKind.Token or NodeKind.Parameter or NodeKind.End))
				body.Add(child);
		}

		if (procedure is LambdaSymbol { AsyncBody: { } asyncBody })
			procedure.Body = StartNestedBody(asyncBody, nested, body);
		else
			BindProcedureBody(nested, body);
	}

	/// <summary>The rest of <see cref="BindProcedure"/>: the body, of the procedures declared in it and its clauses, with its parameters and what it exposes in scope.</summary>
	void BindProcedureBody(List<SyntaxNode> nested, List<SyntaxNode> body)
	{
		var procedure = owner!;
		DeclareNested(nested);
		BindConstants(body);
		BindNestedSignatures();
		LookAround(procedure.Declaration);
		procedure.Body = BindStatements(body, procedure.Declaration);
		procedure.ReturnType ??= TypeSymbol.Void;
		if (procedure.ReturnType.Kind is not (TypeKind.Void or TypeKind.Error))
		{
			foreach (var bare in bareReturns)
				Report(DiagnosticCode.ReturnNeedsValue, bare, procedure.Name, procedure.ReturnType.Name);
			if (!EndsFlow(procedure.Body))
				Report(DiagnosticCode.NotAllPathsReturn, procedure.Declaration.Children[0], procedure.Name);
		}

		// The nested procedures' delegates, made before the body as written, after its checks, which they do not change.
		procedure.Body = FinishNested(procedure.Body);
		// After the checks of the body as written, which the try that gives the caller's setting back would hide.
		if (Traces)
			procedure.Body = TraceProcedure(procedure, procedure.Body);
		else if (program.KeepsTraceSetting && procedure.SetsTrace)
			procedure.Body = KeepTraceSetting(procedure.Declaration, procedure.Body);
	}

	/// <summary><c>expose a, b</c>: the procedure shares the top-level variables (§7), which are hoisted out of the top level's slots.</summary>
	void BindExpose(SyntaxNode expose)
	{
		foreach (var name in expose.Children)
		{
			if (name.Kind != NodeKind.Name || name.IsMissing)
				continue;
			if (program.Constants.ContainsKey(name.Text))
			{
				Report(DiagnosticCode.ConstantExposed, name, name.Text);
				continue;
			}

			if (FindExposed(name.Text) is not null)
			{
				Report(DiagnosticCode.ExposeUnknown, name, name.Text, "host");
				continue;
			}

			if (!program.Globals.TryGetValue(name.Text, out var variable))
			{
				// Not assigned yet at the top level: it may be later, or by this procedure first.
				variable = new VariableSymbol(name.Text, null, VariableKind.TopLevel, null, program.GlobalSlots.Count);
				program.Globals.Add(variable.Name, variable);
				program.GlobalSlots.Add(variable);
				// Declared readonly by a line the top level has not reached yet: read-only here already.
				if (program.ReadOnlyGlobals.Contains(variable.Name))
					variable.IsReadOnly = variable.IsDeclaredReadOnly = true;
			}

			variable.IsHoisted = true;
			Mean(name, variable);
			if (!scope.TryAdd(variable.Name, variable))
			{
				Report(DiagnosticCode.AlreadyDeclared, name, variable.Name);
				continue;
			}

			owner!.Exposed.Add(variable);
			program.Exposes.Add((variable, name));
		}
	}

	// ── Statement lists, labels ─────────────────────────────────────────────────────

	/// <summary>
	/// A list of clauses: a body, or the clauses of a block. Its labels are collected first, so a
	/// <c>jump</c> can go forward, and they are in reach of every <c>jump</c> inside the list.
	/// </summary>
	BoundBlock BindStatements(IReadOnlyList<SyntaxNode> clauses, SyntaxNode syntax)
	{
		var labels = new Dictionary<string, LabelSymbol>(StringComparer.Ordinal);
		for (var i = 0; i < clauses.Count; i++)
		{
			if (clauses[i].Kind != NodeKind.Label || LabelName(clauses[i]) is not { } name)
				continue;
			if (!labelNames.Add(name.Text))
			{
				Report(DiagnosticCode.LabelAlreadyDeclared, name, name.Text);
				continue;
			}

			var next = i + 1;
			while (next < clauses.Count && clauses[next].Kind == NodeKind.Directive)
				next++;
			labels[name.Text] = new LabelSymbol(name.Text) { NamesBlock = next < clauses.Count && clauses[next].Kind is NodeKind.Do or NodeKind.Try or NodeKind.Select };
			program.Word?.Defines(labels[name.Text], name);
			Mean(name, labels[name.Text]);
		}

		labelBlocks.Add(labels);
		traceDepth++;
		var statements = ImmutableArray.CreateBuilder<BoundStatement>(clauses.Count);
		string? label = null;
		foreach (var clause in clauses)
		{
			if (clause.Kind == NodeKind.Label)
			{
				var name = LabelName(clause);
				if (name is not null && labels.TryGetValue(name.Value.Text, out var symbol))
				{
					statements.Add(new BoundLabelStatement(clause, symbol));
					// After the label, so a jump to it shows it too.
					if (Traces)
						statements.Add(LabelPoint(clause));
				}
				label = name?.Text;
				continue;
			}

			// A '#warn' between a label and its loop leaves the loop its name.
			if (clause.Kind == NodeKind.Directive)
				continue;

			if (BindStatement(clause, label) is { } statement)
				statements.Add(statement);
			if (EndNamed(clause, label) is { } end)
				Mean(end, labels.GetValueOrDefault(end.Text));
			label = null;
		}

		labelBlocks.RemoveAt(labelBlocks.Count - 1);
		traceDepth--;
		return new BoundBlock(syntax, statements.ToImmutable());

		static SyntaxNode? LabelName(SyntaxNode label) =>
			label.Children is [var name] && name.Kind == NodeKind.Name && !name.IsMissing ? name : null;
	}

	/// <summary>One clause, which may be missing (a <c>then</c> with nothing after it): never <see langword="null"/>.</summary>
	BoundStatement BindClause(SyntaxNode? clause) =>
		clause is { } c && BindStatement(c, null) is { } statement ? statement : new BoundBlock(clause ?? default, []);

	/// <summary>
	/// A clause, followed by clearing the hidden variables binding it made (#11): what they refer to would
	/// otherwise stay reachable until the procedure returns, or the run ends at the top level. A loop or a
	/// <c>try</c> also clears those of the statements inside it whose own clearing a <c>leave</c>, an
	/// <c>iterate</c> or a caught error could skip, by the rule of <see cref="HiddenClearing{T}"/>, which
	/// the IL tier's own locals follow too. A statement that ends the flow has nothing after it that could
	/// run. A <c>jump</c>, or an <c>iterate</c> in a loop that never ends, holds what it skips until an
	/// enclosing loop or <c>try</c> is done, or the statement runs again (language design §11).
	/// <see langword="null"/> for a clause that does nothing or could not be bound.
	/// </summary>
	BoundStatement? BindStatement(SyntaxNode clause, string? label)
	{
		program.EnsureStack(clause);
		LookAround(clause);
		var start = clearing.Enter();
		// Before the clause is bound, so a line typed at the pause does not see a variable the clause itself declares.
		var pause = Traces && program.Pauses ? PausePoint(clause) : null;
		var statement = BindStatementKind(clause, label);
		switch (statement)
		{
			case BoundLeave leave:
				clearing.Branch(leave.Loop);
				break;
			case BoundIterate iterate:
				clearing.Branch(iterate.Loop);
				break;
			case BoundJump jump:
				clearing.Branch(jump.Label);
				break;
		}

		// After the branches are seen, as written; a trace point in front changes nothing of the flow.
		if (Traces && statement is not null)
			statement = TraceClause(clause, statement);

		// A loop or try keeps its shape when it ends the flow: a 'do forever' still resolves its own
		// branches, and a try still unsettles what an error inside it may have skipped. Nothing is
		// appended after a statement that ends the flow, which keeps 'returns on every path' as it was.
		var (shape, loop) = statement switch
		{
			BoundLoop l => (ClearingShape.Loop, (object?)l.Loop),
			BoundForEach f => (ClearingShape.Loop, f.Loop),
			_ when clause.Kind == NodeKind.Try => (ClearingShape.Try, null),
			_ => (ClearingShape.Ordinary, null),
		};
		var clear = clearing.Exit(start, shape, statement is null || EndsFlow(statement), loop);
		// In front of everything, a loop's own trace included, so the pause due after the clause before comes before it.
		if (clear.IsEmpty)
			return pause is null || statement is null ? statement : new BoundBlock(clause, [pause, statement]);

		var clears = ImmutableArray.CreateBuilder<BoundStatement>(clear.Length + 2);
		if (pause is not null)
			clears.Add(pause);
		clears.Add(statement!);
		foreach (var variable in clear)
			// What a select tests stays when a lambda has it (Release); a temporary goes even then, as an async call's arguments do.
			if (variable.Kind == VariableKind.Temporary || !variable.IsCaptured && !variable.IsHoisted)
				clears.Add(new BoundAssignment(clause, variable, DefaultValue(clause, variable.Type!)));
		return new BoundBlock(clause, clears.ToImmutable());
	}

	/// <summary>
	/// Whether a value of <paramref name="type"/> can keep an object reachable, so that clearing a hidden
	/// variable of it matters: a loop's <c>int</c> or <c>double</c> limit or step cannot, a <c>BigInteger</c> one can.
	/// </summary>
	static bool HoldsReference(TypeSymbol type) =>
		type.Kind != TypeKind.Error && (type.Kind != TypeKind.Clr || TypeSymbol.HoldsReference(type.ClrType));

	/// <summary>A clause; <see langword="null"/> for one that does nothing (<c>nop</c>, a directive) or could not be bound.</summary>
	BoundStatement? BindStatementKind(SyntaxNode clause, string? label)
	{
		if (clause.IsMissing)
			return null;

		switch (clause.Kind)
		{
			case NodeKind.Declaration:
				return BindDeclaration(clause);
			case NodeKind.Constant:
				return null; // bound before the body (BindConstants): nothing runs
			case NodeKind.ReadOnly:
				return BindReadOnly(clause);
			case NodeKind.Assignment:
				return BindAssignment(clause);
			case NodeKind.CallClause:
				return new BoundExpressionStatement(clause, BindCall(clause.Children[0]));
			case NodeKind.Echo:
				return BindEcho(clause);
			case NodeKind.AwaitClause:
				return new BoundExpressionStatement(clause, BindAwait(clause.Children[0]));
			case NodeKind.CallInstruction:
				return BindCallInstruction(clause);
			case NodeKind.Say or NodeKind.Warn:
				return new BoundSay(clause, clause.Children is [var value, ..] ? BindExpression(value) : null) { IsWarning = clause.Kind == NodeKind.Warn };
			case NodeKind.If:
				return new BoundIf(clause, BindCondition(clause.Children[0]), BindClause(clause.After(Keyword.Then)),
					clause.After(Keyword.Else) is { } otherwise ? BindClause(otherwise) : null);
			case NodeKind.Do:
				return BindDo(clause, label);
			case NodeKind.Try:
				return BindTry(clause);
			case NodeKind.Raise:
				return BindRaise(clause);
			case NodeKind.Select:
				return BindSelect(clause);
			case NodeKind.Change:
				return BindChange(clause);
			case NodeKind.Leave or NodeKind.Iterate:
				return BindLeaveOrIterate(clause);
			case NodeKind.Jump:
				return BindJump(clause);
			case NodeKind.Return:
				return BindReturn(clause);
			case NodeKind.Parse:
				return BindParse(clause);
			case NodeKind.Exit:
				return new BoundExit(clause, clause.Children is [var result, ..] ? BindExpression(result) : null);
			case NodeKind.InvalidClause when program.Caret is { } caret && caret.IsIn(clause):
				// 's.', which will be a call: the parser has reported it, and the binder only looks.
				foreach (var child in clause.Children)
					if (child.Kind != NodeKind.Token)
						BindExpression(child);
				return null;
			case NodeKind.Nop or NodeKind.Directive or NodeKind.InvalidClause or NodeKind.Skipped or NodeKind.Token or NodeKind.Label:
				return null;
			case NodeKind.Command:
				return BindBlockCommand(clause);
			case NodeKind.Use:
				return null; // Bound before everything else (BindUses); nothing to run.
			case NodeKind.RequiresLibrary or NodeKind.RequiresPackage:
				return null; // Loaded before everything else (BindLibraries, BindPackages).
			case NodeKind.Requires:
				return null; // Loaded before the parse (Modules.Parse): the module's procedures and constants are the program's.
			case NodeKind.Address:
				return new BoundExpressionStatement(clause, BindAddress(clause));
			case NodeKind.Procedure:
				return NotSupported(clause.Children[0], "a procedure inside a block");
			case NodeKind.Interpret:
				return BindInterpret(clause);
			case NodeKind.Trace:
				return BindTrace(clause);
			case NodeKind.Name or NodeKind.Tuple or NodeKind.Parenthesized:
				return null; // 'do times': a loop's header with neither '=' nor 'over', which the parser has reported
			default:
				return NotSupported(clause, clause.Kind.ToString());
		}
	}

	// ── Declarations and assignments ───────────────────────────────────────────────

	/// <summary><c>name as Type [= value]</c>. Running the clause sets the value: the one given, or the type's default (<c>""</c> for a string).</summary>
	BoundStatement BindDeclaration(SyntaxNode clause)
	{
		var typeNode = clause.After(Keyword.As);
		var type = typeNode switch
		{
			null => TypeSymbol.Error,
			{ Kind: NodeKind.DefaultValue } => DefaultDictionaryType(typeNode.Value) ?? TypeSymbol.Error,
			_ => BindType(typeNode.Value),
		};
		BoundExpression value;
		if (clause.After(TokenKind.Equals) is not { } valueNode)
			value = StartingValue(clause, typeNode, type);
		else if (typeNode is { Kind: NodeKind.DefaultValue })
		{
			// Bound for its own diagnostics only: converting it would add a second error about the same mistake.
			Report(DiagnosticCode.DefaultWithValue, valueNode, clause.Text);
			BindValue(valueNode);
			value = StartingValue(clause, typeNode, type);
		}
		else
			value = Convert(BindValue(valueNode), type, valueNode);
		var variable = Declare(clause.Text, type, clause);
		Defines(clause, variable);
		return new BoundAssignment(clause, variable, value);
	}

	/// <summary>
	/// <c>readonly Name [as Type] = value</c> (language design §4, <i>Read-only variables</i>): a variable declared as
	/// <c>Name as Type = value</c> is, its type inferred from the value without <c>as</c>, which nothing but this clause
	/// sets (RQ0203, <see cref="Writable"/>). Run again, in a loop, it sets the variable again: it is the declaration.
	/// Without a value (RQ0042, the parser's) it is still declared, so its uses report nothing more, as a constant's do.
	/// </summary>
	BoundStatement? BindReadOnly(SyntaxNode clause)
	{
		var name = clause.Text;
		var valueNode = clause.After(TokenKind.Equals);
		BoundExpression? value = null;
		TypeSymbol type;
		if (clause.After(Keyword.As) is { } typeNode)
		{
			type = BindType(typeNode);
			if (valueNode is { } node)
				value = Convert(BindValue(node), type, node);
		}
		else if (valueNode is { } node)
		{
			value = Natural(BindValue(node));
			type = value.Type;
			if (type.Kind == TypeKind.Null)
			{
				Report(DiagnosticCode.CannotInferFromNull, clause, name);
				type = TypeSymbol.Error;
			}
		}
		else
			type = TypeSymbol.Error;

		// Marked only when this clause made it: a name declared before stays what it was, and RQ0104 says so.
		var before = Lookup(name);
		var fresh = before is null || before.Type is null || program.IsEntry && before.IsGiven && owner is null;
		var variable = Declare(name, type, clause);
		Defines(clause, variable);
		if (fresh)
			variable.IsReadOnly = variable.IsDeclaredReadOnly = true;
		return value is null ? null : new BoundAssignment(clause, variable, value);
	}

	/// <summary><c>x = value</c> (declaring <c>x</c> with the value's type the first time) or a compound assignment.</summary>
	BoundStatement? BindAssignment(SyntaxNode clause)
	{
		var children = clause.Children;
		if (children.Length < 2)
			return null;
		var target = children[0];
		var valueNode = children[1];
		if (target.Kind is NodeKind.MemberAccess or NodeKind.Index)
			return BindMemberAssignment(clause, target, valueNode);
		if (target.Kind == NodeKind.Tuple && clause.TokenKind == TokenKind.Equals)
			return BindDeconstruction(clause, target, valueNode);
		if (target.Kind != NodeKind.Name || target.IsMissing)
		{
			BindExpression(valueNode);
			return null; // the parser has reported it
		}

		var name = target.Text;
		if (FindExposed(name) is { } exposed)
			return BindExposedAssignment(clause, target, valueNode, name, exposed);
		var variable = Lookup(name);
		MeanVariable(target);
		if (AssignsConstant(name, target) || variable is not null && !Writable(variable, target))
		{
			BindExpression(valueNode);
			return null;
		}

		if (clause.TokenKind == TokenKind.Equals)
		{
			var value = BindValue(valueNode);
			// Again: an 'out' argument in the value may have defined the name, or given it another type (Taking).
			variable = Lookup(name) ?? variable;
			if (variable?.Type is null)
			{
				// The variable takes the value's type, so nothing expects an enum of it: no RQ0208 (ConvertPlain).
				value = Natural(value);
				var type = value.Type;
				if (type.Kind == TypeKind.Null)
				{
					Report(DiagnosticCode.CannotInferFromNull, target, name);
					type = TypeSymbol.Error;
				}

				variable = Define(name, type, variable);
				Defines(target, variable);
				return new BoundAssignment(clause, variable, ConvertPlain(value, variable.Type!, valueNode));
			}

			value = ForSessionVariable(variable, value, target, valueNode);
			var assigned = Taking(variable, value.Type, target);
			if (assigned != variable)
				Defines(target, assigned);
			return new BoundAssignment(clause, assigned, Convert(value, assigned.Type!, valueNode));
		}

		// A lambda or a method group added to a delegate takes the delegate's type (BindDelegateBinary).
		var operand = clause.TokenKind is TokenKind.PlusEquals or TokenKind.MinusEquals ? BindValue(valueNode) : BindExpression(valueNode);
		if (variable?.Type is null)
		{
			Report(DiagnosticCode.UndefinedName, target, name);
			return null;
		}

		var current = new BoundVariable(target, variable);
		var result = clause.TokenKind == TokenKind.BarBarEquals
			? Concatenate(clause, current, operand, "")
			: BindBinary(clause, CompoundOperator(clause.TokenKind), current, operand);
		return new BoundAssignment(clause, variable, ConvertCompound(result, variable.Type, operand, clause));
	}

	static BinaryOperator CompoundOperator(TokenKind kind) => kind switch
	{
		TokenKind.PlusEquals => BinaryOperator.Add,
		TokenKind.MinusEquals => BinaryOperator.Subtract,
		TokenKind.StarEquals => BinaryOperator.Multiply,
		TokenKind.SlashEquals => BinaryOperator.Divide,
		TokenKind.PercentEquals => BinaryOperator.Remainder,
		_ => BinaryOperator.Power,
	};

	/// <summary>
	/// The value of a compound assignment converted back to the variable's type, with C#'s rule:
	/// where only an explicit conversion exists (<c>b += 1</c> on a <c>byte</c> gives an
	/// <c>int</c>), it is applied when the right operand converts to the variable's type implicitly.
	/// </summary>
	BoundExpression ConvertCompound(BoundExpression result, TypeSymbol type, BoundExpression operand, SyntaxNode where)
	{
		if (Conversions.ClassifyImplicit(result.Type, type, result as BoundLiteral) != ConversionKind.None)
			return Convert(result, type, where);

		var kind = Conversions.ClassifyExplicit(result.Type, type);
		if (kind == ConversionKind.ExplicitNumeric && result is BoundBinary
			&& Conversions.ClassifyImplicit(operand.Type, type, operand as BoundLiteral) != ConversionKind.None)
			return new BoundConversion(result.Syntax, result, type, kind, IsChecked);

		return Convert(result, type, where); // reports
	}

	// ── Blocks and loops ────────────────────────────────────────────────────────────

	/// <summary>
	/// <c>do … end</c>: a plain block, or a loop when it has a header or ends with <c>while</c> or
	/// <c>until</c>. A loop is named by <paramref name="label"/> and by its control variable.
	/// </summary>
	BoundStatement BindDo(SyntaxNode clause, string? label)
	{
		var children = clause.Children;
		var header = children.Length > 0 && children[0].Kind is NodeKind.Forever or NodeKind.While or NodeKind.Until
			or NodeKind.Iteration or NodeKind.Over or NodeKind.Address or NodeKind.UsingResource ? children[0] : (SyntaxNode?)null;
		var end = children.Length > 0 && children[^1].Kind == NodeKind.End ? children[^1] : (SyntaxNode?)null;

		var body = new List<SyntaxNode>();
		// The resources of a 'do using' after its first, each a header of its own (.NET interop §2).
		var resources = new List<SyntaxNode>();
		var first = header is null ? 0 : 1;
		if (header?.Kind == NodeKind.UsingResource)
			while (first < children.Length && children[first].Kind == NodeKind.UsingResource)
				resources.Add(children[first++]);
		// 'do i = 1 to 10 while x': the test, after the header it goes with.
		var whileNode = header?.Kind is NodeKind.Iteration or NodeKind.Over && first < children.Length && children[first].Kind == NodeKind.While ? children[first++] : (SyntaxNode?)null;
		for (var i = first; i < children.Length - (end is null ? 0 : 1); i++)
		{
			// A catch or finally on a 'do' is RQ0028, which the parser reported; only 'try' takes them.
			var child = children[i];
			if (child.Kind is not (NodeKind.Catch or NodeKind.Finally))
				body.Add(child);
		}

		var bottomNode = end?.First(NodeKind.While) ?? end?.First(NodeKind.Until);
		if (header is null && bottomNode is null)
			return BindStatements(body, clause);

		if (header?.Kind == NodeKind.UsingResource)
			return BindUsing(header.Value, body, clause, resources, 0);

		if (header?.Kind == NodeKind.Address)
			return BindAddressBlock(header.Value, body, clause);

		var statements = ImmutableArray.CreateBuilder<BoundStatement>();
		BoundExpression? condition = null;
		BoundStatement? increment = null;
		BoundExpression? fits = null;
		VariableSymbol? element = null;
		BoundExpression? collection = null;
		EnumeratorInfo? enumerator = null;
		VariableSymbol? items = null, index = null;
		string? control = null;
		switch (header?.Kind)
		{
			case NodeKind.While:
				condition = BindCondition(header.Value.Children[0]);
				if (Traces)
					condition = TraceTest(condition, clause.Span.Start, header.Value.Children[0]);
				break;
			case NodeKind.Until:
				// Already reported by the parser (RQ0033); bound as written so its names are checked.
				condition = Not(BindCondition(header.Value.Children[0]));
				break;
			case NodeKind.Iteration:
				(control, condition, increment, fits) = BindIteration(header.Value, statements);
				break;
			case NodeKind.Over:
				(control, element, collection, enumerator) = BindOver(header.Value, statements);
				// Where both tiers keep the walk over an array or a string, so a run can move at a pass (language design §11,
				// Tiering, slice 3b).
				if (program.MayMove && enumerator is null && collection is { Type: var walked }
					&& (walked == TypeSymbol.String || walked.Kind == TypeKind.Clr && walked.ClrType.IsSZArray))
				{
					items = Temporary(walked, 'o');
					index = Temporary(TypeSymbol.Int, 'o');
				}
				break;
		}

		var loop = new LoopSymbol(label, control);
		loops.Add(loop);
		// Before the body is bound, as it may not name what only the body assigns.
		BoundExpression? pass = whileNode is { } w ? BindCondition(w.Children[0]) : null;
		var loopBody = BindStatements(body, clause);
		var conversions = 0;
		if (statements.Count > 0 && element is not null)
		{
			// do x over items where x is not of the element type: convert at the top of each pass.
			loopBody = new BoundBlock(clause, [.. statements, .. loopBody.Statements]);
			conversions = statements.Count;
			statements.Clear();
		}

		// Lowered to 'if not x then leave' at the top of each pass, after the variable has its value: neither tier has code of its own for it.
		if (pass is not null)
		{
			if (Traces)
				pass = new BoundTraced(pass.Syntax, pass, null);
			var passed = loopBody.Statements;
			loopBody = new BoundBlock(clause, [.. passed[..conversions], new BoundIf(whileNode!.Value, Not(pass), new BoundLeave(whileNode.Value, loop), null), .. passed[conversions..]]);
		}

		if (Traces)
			loopBody = TraceLoop(clause, header, control, loopBody, conversions);

		BoundExpression? bottom = null;
		if (bottomNode is { } b && b.Children is [var test, ..])
		{
			bottom = BindCondition(test);
			if (Traces)
				bottom = TraceTest(bottom, end!.Value.Span.Start, test);
			if (b.Kind == NodeKind.Until)
				bottom = Not(bottom);
		}

		// After the bottom test, which sees every pass, and before the step.
		if (fits is not null)
			bottom = bottom is null ? fits : BindBinary(header!.Value, BinaryOperator.BitwiseAnd, bottom, fits);

		if (EndNamed(clause, control) is { } endName)
			MeanVariable(endName);
		loops.RemoveAt(loops.Count - 1);
		if (collection is not null)
			return new BoundForEach(clause, loop, element!, collection, loopBody, bottom, enumerator, items, index);

		var initializer = statements.Count > 0 ? new BoundBlock(clause, statements.ToImmutable()) : null;
		return new BoundLoop(clause, loop, initializer, condition, loopBody, increment, bottom);
	}

	/// <summary>
	/// <c>i = start [to limit] [by step]</c>: the limit and step are evaluated once, before the first
	/// pass. A constant step decides the direction of the test; otherwise its sign does each time.
	/// <c>Fits</c>, tested after each pass of a loop with a limit, is false when the step would take the variable past the end
	/// of its type, and so past any limit: the loop then ends without it (language design §7), the variable keeping its value.
	/// </summary>
	(string? Control, BoundExpression? Condition, BoundStatement? Increment, BoundExpression? Fits) BindIteration(SyntaxNode header, ImmutableArray<BoundStatement>.Builder initializer)
	{
		var children = header.Children;
		var start = BindExpression(children[1]);
		var variable = BindControlVariable(children[0], start.Type);
		if (variable is null)
			return (null, null, null, null);

		var type = variable.Type!;
		if (!type.IsNumeric && !type.IsDynamicOrError)
		{
			Report(DiagnosticCode.OperatorNotDefined, header, "+", type.Name);
			return (variable.Name, null, null, null);
		}

		initializer.Add(new BoundAssignment(header, variable, Convert(start, type, children[1])));
		var limit = header.After(Keyword.To) is { } limitNode ? Once(Convert(BindExpression(limitNode), type, limitNode), initializer) : null;
		var step = header.After(Keyword.By) is { } stepNode
			? Once(Convert(BindExpression(stepNode), type, stepNode), initializer)
			// The default step stays an int, as in C#'s 'c += 1': converting it would reject a char loop.
			: new BoundLiteral(header, 1, TypeSymbol.Int);

		// After an error the step may be no number. A dynamic one may be none either (a TimeSpan): it is compared only where the test below compares it with 0 anyway.
		if (header.After(Keyword.By) is { } written && (step.Type.IsNumeric || step.Type.Kind == TypeKind.Dynamic) && (limit is not null || !type.IsDynamicOrError))
		{
			var isZero = BindBinary(written, BinaryOperator.Equal, step, new BoundLiteral(written, 0, TypeSymbol.Int));
			if (isZero.Type.Kind == TypeKind.Dynamic)
				isZero = FromDynamic(isZero, TypeSymbol.Bool);
			if (isZero is BoundLiteral { Value: true })
				Report(DiagnosticCode.StepIsZero, written);
			else if (isZero is not BoundLiteral)
				initializer.Add(new BoundIf(written, isZero, new BoundRaise(written, new BoundMethodCall(written, null, StepIsZero, []), null), null));
		}

		var current = new BoundVariable(header, variable);
		BoundExpression? condition = null, fits = null;
		if (limit is not null)
		{
			var ends = type.IsNumeric && step.Type.IsNumeric ? EndsOf(type.Numeric) : null;
			BoundLiteral End(object value) => new(header, value, type);
			if (step is BoundLiteral { Value: { } value })
			{
				// A folded nint or nuint step is an IntPtr or UIntPtr, which is not IConvertible (issue 9),
				// and Convert.ToDouble refuses a char. Neither nuint nor char can be negative. After an
				// error the step is left as written, which may be no number at all.
				var up = value switch
				{
					_ when type.IsDynamicOrError => true,
					nint n => n >= 0,
					nuint or char => true,
					_ => System.Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) >= 0,
				};
				condition = BindBinary(header, up ? BinaryOperator.LessOrEqual : BinaryOperator.GreaterOrEqual, current, limit);
				// The last value a step can be made from: 254 for a byte's step of 1.
				if (ends is var (least, most))
					fits = BindBinary(header, up ? BinaryOperator.LessOrEqual : BinaryOperator.GreaterOrEqual, current,
						Once(BindBinary(header, BinaryOperator.Subtract, End(up ? most : least), step), initializer));
			}
			else
			{
				var zero = new BoundLiteral(header, 0, TypeSymbol.Int);
				BoundExpression Within(BoundExpression bound) => BindBinary(header, BinaryOperator.BitwiseOr,
					BindBinary(header, BinaryOperator.BitwiseAnd, BindBinary(header, BinaryOperator.GreaterOrEqual, step, zero), BindBinary(header, BinaryOperator.LessOrEqual, current, bound)),
					BindBinary(header, BinaryOperator.BitwiseAnd, BindBinary(header, BinaryOperator.Less, step, zero), BindBinary(header, BinaryOperator.GreaterOrEqual, current, bound)));
				condition = Within(limit);
				if (ends is var (least, most))
				{
					// By the step's sign, as the other end's subtraction would overflow.
					var fromMost = BindBinary(header, BinaryOperator.Subtract, End(most), step);
					var last = Temporary(fromMost.Type);
					initializer.Add(new BoundIf(header, BindBinary(header, BinaryOperator.GreaterOrEqual, step, zero),
						new BoundAssignment(header, last, fromMost),
						new BoundAssignment(header, last, BindBinary(header, BinaryOperator.Subtract, End(least), step))));
					fits = Within(new BoundVariable(header, last));
				}
			}
		}

		// On a dynamic control variable the test is dynamic: converted to bool by a site, like any
		// other condition, so a type's comparison that gives something with an implicit bool works.
		if (condition is { Type.Kind: TypeKind.Dynamic })
			condition = FromDynamic(condition, TypeSymbol.Bool);

		var next = BindBinary(header, BinaryOperator.Add, current, step);
		// The implicit step narrows back without ConvertCompound's operand check, which an int 1 fails for char.
		var narrowed = header.After(Keyword.By) is null && next.Type != type && next.Type.IsNumeric && type.IsNumeric
			? new BoundConversion(header, next, type, ConversionKind.ExplicitNumeric, IsChecked)
			: ConvertCompound(next, type, step, header);
		var increment = new BoundAssignment(header, variable, narrowed);
		return (variable.Name, condition, increment, fits);
	}

	/// <summary>The least and the most value of a numeric type whose arithmetic can overflow; null for the floating-point types, which reach infinity instead.</summary>
	static (object Least, object Most)? EndsOf(NumericKind kind) => kind switch
	{
		NumericKind.SByte => (sbyte.MinValue, sbyte.MaxValue),
		NumericKind.Byte => (byte.MinValue, byte.MaxValue),
		NumericKind.Int16 => (short.MinValue, short.MaxValue),
		NumericKind.UInt16 => (ushort.MinValue, ushort.MaxValue),
		NumericKind.Char => (char.MinValue, char.MaxValue),
		NumericKind.Int32 => (int.MinValue, int.MaxValue),
		NumericKind.UInt32 => (uint.MinValue, uint.MaxValue),
		NumericKind.NInt => (nint.MinValue, nint.MaxValue),
		NumericKind.NUInt => (nuint.MinValue, nuint.MaxValue),
		NumericKind.Int64 => (long.MinValue, long.MaxValue),
		NumericKind.UInt64 => (ulong.MinValue, ulong.MaxValue),
		NumericKind.Decimal => (decimal.MinValue, decimal.MaxValue),
		_ => null,
	};

	static readonly System.Reflection.MethodInfo StepIsZero = typeof(ReqqErrors).GetMethod(nameof(ReqqErrors.StepIsZero))!;

	/// <summary>A value evaluated once: a constant as it is, anything else into a temporary assigned in <paramref name="initializer"/>.</summary>
	BoundExpression Once(BoundExpression value, ImmutableArray<BoundStatement>.Builder initializer)
	{
		if (value is BoundLiteral or BoundError)
			return value;
		var temporary = Temporary(value.Type);
		initializer.Add(new BoundAssignment(value.Syntax, temporary, value));
		return new BoundVariable(value.Syntax, temporary);
	}

	/// <summary>A hidden variable of <paramref name="type"/> in a slot of its own, named <c>&lt;t0&gt;</c>, <c>&lt;t1&gt;</c>… (<paramref name="prefix"/> says what holds it).</summary>
	VariableSymbol Temporary(TypeSymbol type, char prefix = 't')
	{
		var temporary = new VariableSymbol($"<{prefix}{temporaries++}>", type, VariableKind.Temporary, owner, slots.Count);
		slots.Add(temporary);
		// Only one that can keep an object reachable needs clearing, which is known once, here.
		if (HoldsReference(type))
			clearing.Use(temporary);
		return temporary;
	}

	/// <summary><c>item over items</c>: an array (its element type) or a string (<c>char</c>); <c>dynamic</c> gives <c>dynamic</c> items.</summary>
	(string? Control, VariableSymbol? Element, BoundExpression? Collection, EnumeratorInfo? Enumerator) BindOver(SyntaxNode header, ImmutableArray<BoundStatement>.Builder conversion)
	{
		var children = header.Children;
		var collection = BindExpression(children[1]);
		var (elementType, yielded, enumerator) = WalkOf(collection, children[1]);
		if (children[0].Kind is NodeKind.Tuple or NodeKind.Parenthesized)
		{
			// 'do (key, value) over items': each item deconstructed at the top of the pass (language design §4).
			var item = Temporary(yielded);
			BoundExpression read = new BoundVariable(children[0], item);
			if (yielded != elementType)
				read = ConvertExplicitly(read, elementType, children[0]);
			DeconstructItem(children[0], read is BoundVariable ? read : Once(read, conversion), conversion);
			return (null, item, collection, enumerator);
		}

		var variable = BindControlVariable(children[0], elementType);
		if (variable is null)
			return (null, null, collection, enumerator);
		if (variable.Type == yielded)
			return (variable.Name, variable, collection, enumerator);

		var element = Temporary(yielded);
		BoundExpression value = new BoundVariable(children[0], element);
		if (yielded != elementType)
			value = ConvertExplicitly(value, elementType, children[0]);
		conversion.Add(new BoundAssignment(children[0], variable, Convert(value, variable.Type!, children[0])));
		return (variable.Name, element, collection, enumerator);
	}

	/// <summary>
	/// How <paramref name="collection"/> is walked, by a loop or by a literal's spread: the type of its elements, the type a
	/// pass gives them as, and its enumerator, <see langword="null"/> for an array, a string and a <c>dynamic</c> value. RQ0146
	/// at <paramref name="at"/> and the error type when it cannot be.
	/// </summary>
	(TypeSymbol Element, TypeSymbol Yielded, EnumeratorInfo? Enumerator) WalkOf(BoundExpression collection, SyntaxNode at)
	{
		var type = collection.Type;
		TypeSymbol elementType;
		EnumeratorInfo? enumerator = null;
		TypeSymbol? enumeratorType = null;
		string? why = null;
		if (type.Kind == TypeKind.Clr && type.ClrType.IsSZArray)
			elementType = type.ElementType!;
		else if (type == TypeSymbol.String)
			elementType = TypeSymbol.From(typeof(char));
		else if (type.IsDynamicOrError)
			elementType = type;
		else if (type.Kind == TypeKind.Clr && (Enumerators.Find(type.ClrType, out why) ?? ExtensionEnumerator(collection, ref why, out enumeratorType)) is { } found)
		{
			enumerator = found;
			// A multi-dimensional array's enumerator gives objects; C#'s foreach converts each to the element type.
			elementType = type.ElementType ?? DeclaredTypes.OfReturn(found.Current, enumeratorType ?? DeclaredTypes.OfReturn(found.GetEnumerator, type));
		}
		else
		{
			Report(DiagnosticCode.NotACollection, at, type.Name, why ?? "it is not a .NET type");
			elementType = TypeSymbol.Error;
		}

		// What the loop gives each pass: the element as .NET holds it, a 'dynamic' one as an object, which is then converted.
		var yielded = type.IsDynamicOrError ? type
			: enumerator is null || elementType.ClrType == enumerator.Current.ReturnType ? elementType.Held
			: TypeSymbol.From(enumerator.Current.ReturnType);
		return (elementType, yielded, enumerator);
	}

	/// <summary>
	/// The enumerator of an extension <c>GetEnumerator()</c> that takes <paramref name="collection"/>, for a type C#'s
	/// <c>foreach</c> cannot walk otherwise (C# 9; .NET interop §2), and what that method returns, <paramref name="type"/>;
	/// <paramref name="why"/> unchanged when there is none.
	/// </summary>
	EnumeratorInfo? ExtensionEnumerator(BoundExpression collection, ref string? why, out TypeSymbol? type)
	{
		type = null;
		if (why != Enumerators.NoPattern)
			return null;
		if (PatternExtension("GetEnumerator", collection, out var ambiguous) is not { Method: System.Reflection.MethodInfo extension, TypeArguments: var typeArguments })
		{
			why = ambiguous ?? why;
			return null;
		}
		type = DeclaredTypes.OfReturn(extension, null, typeArguments);
		var found = Enumerators.Of(extension, out var refused);
		why = found is null ? refused ?? $"its extension GetEnumerator(), {extension.DeclaringType!.Name}'s, gives no enumerator with MoveNext() and Current" : null;
		return found;
	}

	/// <summary>A loop's control variable: declared (<c>i as long</c>), existing, or new with <paramref name="inferred"/> as its type.</summary>
	VariableSymbol? BindControlVariable(SyntaxNode node, TypeSymbol inferred)
	{
		var variable = BindControlVariableCore(node, inferred);
		if (variable is not null)
			Defines(node, variable);
		else if (!node.IsMissing)
			MeanVariable(node);
		return variable;
	}

	VariableSymbol? BindControlVariableCore(SyntaxNode node, TypeSymbol inferred)
	{
		if (node.IsMissing)
			return null;
		if (node.Kind == NodeKind.Declaration)
			return Declare(node.Text, node.After(Keyword.As) is { } t ? BindType(t) : TypeSymbol.Error, node);
		if (AssignsConstant(node.Text, node, "a loop's variable"))
			return null;

		var variable = Lookup(node.Text);
		if (variable?.Type is not null)
		{
			// Treated as a missing control variable: its type would only give a second error.
			if (!Writable(variable, node))
				return null;
			return Taking(variable, inferred, node);
		}

		if (inferred.Kind == TypeKind.Null)
		{
			Report(DiagnosticCode.CannotInferFromNull, node, node.Text);
			inferred = TypeSymbol.Error;
		}

		return Define(node.Text, inferred, variable);
	}

	BoundStatement BindSelect(SyntaxNode clause)
	{
		var cases = ImmutableArray.CreateBuilder<BoundWhen>();
		BoundStatement? otherwise = null;
		var held = SubjectOf(clause) is { } subject ? Hold(subject) : null;
		// Its whens and otherwise are traced inside it, as a block's clauses are, and the clauses of an otherwise inside that.
		traceDepth++;
		foreach (var child in clause.Children)
		{
			if (child.Kind == NodeKind.When && child.Children is [var condition, ..])
			{
				var test = BindCondition(condition);
				if (Traces)
					test = TraceTest(test, child.Span.Start, condition);
				cases.Add(new BoundWhen(test, BindClause(child.After(Keyword.Then))));
			}
			else if (child.Kind == NodeKind.Default)
			{
				otherwise = BindStatements(child.Children, child);
				if (Traces)
					otherwise = new BoundBlock(child, [Point(TraceSetting.All, child, HeaderEnd(child)), .. ((BoundBlock)otherwise).Statements]);
			}
		}

		traceDepth--;
		var select = new BoundSelect(clause, cases.ToImmutable(), otherwise);
		if (held is null)
			return select;
		Release(held.Variable);
		return new BoundBlock(clause, [held, select]);
	}

	BoundStatement? BindLeaveOrIterate(SyntaxNode clause)
	{
		var verb = clause.Kind == NodeKind.Leave ? "leave" : "iterate";
		if (loops.Count == 0)
		{
			Report(DiagnosticCode.NotInLoop, clause, verb);
			return null;
		}

		var index = loops.Count - 1;
		if (clause.Children is [var name, ..] && !name.IsMissing)
		{
			while (index >= 0 && !loops[index].IsNamed(name.Text))
				index--;
			if (index < 0)
			{
				Report(DiagnosticCode.UnknownLoop, name, name.Text);
				return null;
			}

			MeanLoop(name, loops[index]);
		}

		if (LeavesFinally(index, clause, verb))
			return null;
		var loop = loops[index];
		return clause.Kind == NodeKind.Leave ? new BoundLeave(clause, loop) : new BoundIterate(clause, loop);
	}

	BoundStatement? BindJump(SyntaxNode clause)
	{
		var name = clause.Children[^1];
		if (name.IsMissing)
			return null;
		for (var i = labelBlocks.Count - 1; i >= 0; i--)
		{
			if (!labelBlocks[i].TryGetValue(name.Text, out var label))
				continue;
			Mean(name, label);
			if (label.NamesBlock)
			{
				Report(DiagnosticCode.JumpToBlockLabel, name, name.Text);
				return null;
			}

			if (finallyBlocks.Count > 0 && i < finallyBlocks[^1].LabelBlocks)
			{
				Report(DiagnosticCode.LeavesFinally, clause, "jump");
				return null;
			}

			return new BoundJump(clause, label);
		}

		Report(DiagnosticCode.UnknownLabel, name, name.Text);
		return null;
	}

	// ── Calls and returns ───────────────────────────────────────────────────────────

	/// <summary><c>call name a, b</c> or <c>call name(a, b)</c>: the same call as <c>name(a, b)</c>, its result discarded.</summary>
	BoundStatement? BindCallInstruction(SyntaxNode clause)
	{
		var children = clause.Children;
		var callee = children[0];
		var arguments = new List<SyntaxNode>();
		for (var i = 1; i < children.Length; i++)
			if (children[i].Kind != NodeKind.Token)
				arguments.Add(children[i]);

		return new BoundExpressionStatement(clause, BindCall(clause, callee, arguments));
	}

	/// <summary>
	/// <c>return [value]</c>. In a procedure with an inferred return type the first <c>return
	/// value</c> gives the type, and later ones convert to it. <c>return f()</c> of a call that
	/// returns nothing is a bare <c>return</c> after the call (§7).
	/// </summary>
	BoundStatement BindReturn(SyntaxNode clause)
	{
		var valueNode = clause.Children is [var v, ..] ? v : (SyntaxNode?)null;
		if (finallyBlocks.Count > 0)
			Report(DiagnosticCode.LeavesFinally, clause, "return");
		if (owner is null)
			return new BoundReturn(clause, valueNode is { } top ? BindExpression(top) : null);

		var declared = owner.HasDeclaredReturnType;
		if (valueNode is null)
		{
			BareReturn(clause);
			return new BoundReturn(clause, null);
		}

		var value = BindValue(valueNode.Value, allowVoid: true);
		if (!declared)
			value = Natural(value);
		if (value.Type.Kind == TypeKind.Void)
		{
			BareReturn(clause);
			return new BoundBlock(clause, [new BoundExpressionStatement(valueNode.Value, value), new BoundReturn(clause, null)]);
		}

		// A procedure's declared return type is never void, as there is no 'as void'; a lambda's is when its delegate returns nothing.
		if (declared && owner.ReturnType!.Kind == TypeKind.Void)
		{
			if (value is BoundUnboundEnum)
				value = Natural(value);
			if (value.Type.Kind != TypeKind.Error || value is BoundUnboundFunction)
				Report(DiagnosticCode.LambdaReturnsValue, valueNode.Value, ((LambdaSymbol)owner).DelegateType.Name);
			return new BoundReturn(clause, null);
		}

		if (declared)
			return new BoundReturn(clause, Convert(value, owner.ReturnType!, valueNode.Value));

		if (owner.ReturnType is null)
		{
			if (value.Type.Kind == TypeKind.Null)
			{
				Report(DiagnosticCode.CannotInferFromNull, valueNode.Value, owner.Name);
				owner.ReturnType = TypeSymbol.Error;
			}
			else
			{
				owner.ReturnType = value.Type;
			}

			return new BoundReturn(clause, value);
		}

		return new BoundReturn(clause, ConvertPlain(value, owner.ReturnType, valueNode.Value));

		void BareReturn(SyntaxNode at)
		{
			if (owner.ReturnType is { Kind: not (TypeKind.Void or TypeKind.Error) } type)
				Report(DiagnosticCode.ReturnNeedsValue, at, owner.Name, type.Name);
			else if (!declared)
				bareReturns.Add(at);
		}
	}

	/// <summary>
	/// Whether control never gets past <paramref name="statement"/>: it returns, exits or jumps on
	/// every path, or loops forever. Conservative: a label makes what follows reachable again.
	/// </summary>
	static bool EndsFlow(BoundStatement statement) => statement switch
	{
		BoundReturn or BoundExit or BoundJump or BoundLeave or BoundIterate or BoundRaise => true,
		BoundBlock block => EndsFlow(block),
		BoundIf { Else: { } otherwise } branch => EndsFlow(branch.Then) && EndsFlow(otherwise),
		BoundSelect { Otherwise: { } otherwise } select => EndsFlow(otherwise) && select.Cases.All(c => EndsFlow(c.Body)),
		BoundLoop { Condition: null, BottomCondition: null } loop => !Leaves(loop.Body, loop.Loop),
		BoundTryFinally protectedBlock => EndsFlow(protectedBlock.Body) || EndsFlow(protectedBlock.Finally),
		BoundTryCatch tried => EndsFlow(tried.Body) && tried.Catches.All(c => EndsFlow(c.Body)),
		_ => false,
	};

	static bool EndsFlow(BoundBlock block)
	{
		var ended = false;
		foreach (var statement in block.Statements)
		{
			if (statement is BoundLabelStatement)
				ended = false;
			else if (!ended)
				ended = EndsFlow(statement);
		}

		return ended;
	}

	/// <summary>Whether anything in <paramref name="statement"/> leaves <paramref name="loop"/>: a <c>leave</c> of it, or a <c>jump</c>, which may land outside.</summary>
	static bool Leaves(BoundStatement statement, LoopSymbol loop) => statement switch
	{
		BoundLeave leave => leave.Loop == loop,
		BoundJump => true,
		BoundBlock block => block.Statements.Any(s => Leaves(s, loop)),
		BoundIf branch => Leaves(branch.Then, loop) || (branch.Else is { } e && Leaves(e, loop)),
		BoundSelect select => select.Cases.Any(c => Leaves(c.Body, loop)) || (select.Otherwise is { } o && Leaves(o, loop)),
		BoundLoop inner => Leaves(inner.Body, loop),
		BoundForEach inner => Leaves(inner.Body, loop),
		BoundTryFinally protectedBlock => Leaves(protectedBlock.Body, loop) || Leaves(protectedBlock.Finally, loop),
		BoundTryCatch tried => Leaves(tried.Body, loop) || tried.Catches.Any(c => Leaves(c.Body, loop)),
		_ => false,
	};

	// ── Names ───────────────────────────────────────────────────────────────────────

	/// <summary>
	/// The variable a name stands for: one of this body, or, in a lambda, one of a body it is written
	/// in that has a type by now, which the lambda then captures.
	/// </summary>
	VariableSymbol? Lookup(string name)
	{
		if (BlockVariable(name) is { } block)
			return block;
		if (scope.TryGetValue(name, out var variable))
			return variable;
		// A nested procedure sees only what it exposes, which is in its scope (§7).
		if (IsNestedBody || parent?.Lookup(name) is not { Type: not null } outer)
			return null;
		Capture(outer);
		return outer;
	}

	/// <summary>The variable <see cref="Lookup"/> would find for a name, without capturing it: for a name that may turn out to be something else.</summary>
	VariableSymbol? Peek(string name) =>
		BlockVariable(name) is { } block ? block
		: scope.TryGetValue(name, out var variable) ? variable
		: !IsNestedBody && parent?.Peek(name) is { Type: not null } outer ? outer
		: null;

	/// <summary>The variable of a <c>do using</c> block around the code being bound, called <paramref name="name"/>.</summary>
	VariableSymbol? BlockVariable(string name)
	{
		for (var i = blockVariables.Count - 1; i >= 0; i--)
			if (blockVariables[i].Name == name)
				return blockVariables[i].Variable;
		return null;
	}

	/// <summary>
	/// Whether <paramref name="variable"/> may be assigned at <paramref name="at"/>: not one declared <c>readonly</c>
	/// (RQ0203), nor the variable of a <c>do using</c> header (RQ0162), which holds what its block disposes, nor one an
	/// <c>interpret</c> gives its code with <c>using</c> (RQ0179).
	/// </summary>
	bool Writable(VariableSymbol variable, SyntaxNode at)
	{
		if (!variable.IsReadOnly)
			return true;
		Report(variable.IsDeclaredReadOnly ? DiagnosticCode.ReadOnlyAssigned : variable.IsGiven ? DiagnosticCode.GivenReadOnly : DiagnosticCode.UsingReadOnly, at, variable.Name);
		return false;
	}

	/// <summary>
	/// Gives a variable its type the first time something assigns it: a new variable, or one a
	/// procedure exposed before the top level assigned it (<paramref name="existing"/>).
	/// </summary>
	VariableSymbol Define(string name, TypeSymbol type, VariableSymbol? existing, bool declared = false)
	{
		// A REPL entry's top-level variable may take a value of another type later, unless it is declared with a type (language design §4, §13).
		var changes = program.IsEntry && !declared && (existing?.Kind ?? (owner is null ? VariableKind.TopLevel : VariableKind.Local)) == VariableKind.TopLevel;
		if (changes)
			type = SessionType(type);
		if (existing is not null)
		{
			existing.Type = type;
			existing.MayChangeType = changes;
			NoteAssigned(existing);
			return existing;
		}

		var variable = new VariableSymbol(name, type, owner is null ? VariableKind.TopLevel : VariableKind.Local, owner, slots.Count) { MayChangeType = changes };
		slots.Add(variable);
		scope.Add(name, variable);
		if (owner is null)
			program.DefinedAtTopLevel.Add(variable);
		return variable;
	}

	/// <summary>
	/// An expression or a call on its own at the top level of a REPL entry (language design §13): said as
	/// <c>say</c> says it, except a null value (<see cref="BoundSay.IsEcho"/>). A call with no value is only called.
	/// </summary>
	BoundStatement BindEcho(SyntaxNode clause)
	{
		var node = clause.Children[0];
		var value = node.Kind == NodeKind.Call ? BindCall(node) : BindExpression(node);
		return value.Type.Kind == TypeKind.Void ? new BoundExpressionStatement(clause, value) : new BoundSay(clause, value) { IsEcho = true };
	}

	/// <summary><c>name as Type</c>: a new variable; declaring a name the scope already has is an error.</summary>
	VariableSymbol Declare(string name, TypeSymbol type, SyntaxNode at)
	{
		// A constant's name (RQ0104): a variable of its own, which no name reaches, so the clause still binds.
		if (DeclaresConstant(name, at))
		{
			var unreachable = new VariableSymbol(name, type, owner is null ? VariableKind.TopLevel : VariableKind.Local, owner, slots.Count);
			slots.Add(unreachable);
			return unreachable;
		}

		var existing = Lookup(name);
		if (existing is null || existing.Type is null)
			return Define(name, type, existing, declared: true);

		// A REPL entry may declare a session variable again, with another type: a new variable, which the session keeps instead.
		// Not after the entry called a procedure that shares it, whose body was checked with the old type only: every later entry
		// would fail in it.
		if (program.IsEntry && existing is { IsGiven: true } && owner is null && !program.Exposes.Exists(e => e.Variable == existing))
		{
			scope.Remove(name);
			var variable = Define(name, type, null, declared: true);
			variable.Replaces = true;
			return variable;
		}

		Report(DiagnosticCode.AlreadyDeclared, at, name);
		return existing;
	}

	/// <summary>
	/// The value a declaration without one starts with: <c>""</c> for a string, otherwise the type's
	/// default. A constant for the predefined types; for other value types a
	/// <see cref="BoundDefault"/>, so a struct's default is never one shared box.
	/// </summary>
	static BoundExpression DefaultValue(SyntaxNode syntax, TypeSymbol type)
	{
		if (type == TypeSymbol.String)
			return new BoundLiteral(syntax, "", type);
		if (type.Kind != TypeKind.Clr || !type.ClrType.IsValueType || type.IsNullableValue)
			return new BoundLiteral(syntax, null, type);
		if (type.IsNumeric || type == TypeSymbol.Bool)
			return new BoundLiteral(syntax, Activator.CreateInstance(type.ClrType), type);
		return new BoundDefault(syntax, type);
	}

	// ── Reporting ───────────────────────────────────────────────────────────────────

	void Report(DiagnosticCode code, SyntaxNode at, string? argument = null, string? argument2 = null) =>
		program.Diagnostics.Add(new Diagnostic(code, at.Span, argument, argument2));

	BoundStatement? NotSupported(SyntaxNode at, string what)
	{
		Report(DiagnosticCode.NotSupportedYet, at, what);
		return null;
	}
}
