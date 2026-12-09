using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Interpreter;

/// <summary>
/// The tree-walking tier: runs a <see cref="BoundProgram"/> by walking its bound tree
/// (language design §11).
/// </summary>
/// <remarks>
/// <para>
/// Every variable lives in a <see cref="ReqqValue"/> slot: the top level's in one array, each call's
/// in an array of its own. A procedure reaches the top-level variables it exposes through the top
/// level's array, so <c>expose</c> shares storage without boxes.
/// </para>
/// <para>
/// A statement returns a <see cref="Flow"/> that says how control leaves it: <c>leave</c>,
/// <c>iterate</c>, <c>jump</c> and <c>return</c> are statuses passed outward until the loop, block or
/// call they target takes them. Only <c>exit</c> inside a procedure call, which ends the script from
/// however deep, is an exception; at the top level it is a <c>return</c>.
/// </para>
/// <para>
/// Whether arithmetic is checked comes from each operator and conversion (<c>IsChecked</c> on the
/// bound node), as the IL tier reads it: <c>#checked</c> is not parsed yet, and the binder makes
/// every one checked (numeric model §6).
/// </para>
/// </remarks>
public sealed class TreeWalker
{
	readonly BoundProgram program;
	readonly TextWriter output;
	readonly CultureInfo culture;
	readonly ReqqValue[] globals;
	ReqqValue[] locals;

	// Where a leave, iterate, jump or return is going, while its Flow travels outward.
	LoopSymbol? flowLoop;
	LabelSymbol? flowLabel;
	ReqqValue returnValue;

	/// <summary>The statement running, for the place of a run-time error.</summary>
	BoundStatement? current;

	/// <summary>How many procedure calls are running, against <see cref="ReqqException.MaxCallDepth"/>.</summary>
	int depth;

	TreeWalker(BoundProgram program, TextWriter output, CultureInfo culture)
	{
		this.program = program;
		this.output = output;
		this.culture = culture;
		globals = new ReqqValue[program.Variables.Length];
		locals = globals;
	}

	/// <summary>
	/// Runs <paramref name="program"/>, writing what it says to <paramref name="output"/> and
	/// formatting with <paramref name="culture"/>. Returns the value of its <c>exit</c> (or top-level
	/// <c>return</c>), null when it has none. A run-time error is thrown: a <see cref="ReqqException"/>
	/// knows where it happened, a .NET exception is what C# would have thrown.
	/// </summary>
	/// <exception cref="InvalidOperationException">The program has compile-time errors.</exception>
	public static ReqqValue Run(BoundProgram program, TextWriter output, CultureInfo culture)
	{
		if (program.HasErrors)
			throw new InvalidOperationException("A program with errors cannot run.");

		var walker = new TreeWalker(program, output, culture);
		try
		{
			var flow = walker.ExecuteBlock(program.Main);
			return flow == Flow.Return ? walker.returnValue : ReqqValue.Null;
		}
		catch (ScriptExit exit)
		{
			return exit.Value;
		}
		catch (ReqqException error) when (walker.current is { } statement)
		{
			var source = program.Syntax.Source;
			var position = source.GetLinePosition(statement.Syntax.Span.Start);
			error.Locate(source.Path, position.Line + 1, position.Character + 1);
			throw;
		}
	}

	// ── Statements ──────────────────────────────────────────────────────────────────

	enum Flow : byte { Normal, Leave, Iterate, Jump, Return }

	Flow Execute(BoundStatement statement)
	{
		if (statement is BoundBlock block)
			return ExecuteBlock(block);

		current = statement;
		switch (statement)
		{
			case BoundAssignment assignment:
				Store(assignment.Variable, Evaluate(assignment.Value));
				return Flow.Normal;
			case BoundExpressionStatement expression:
				Evaluate(expression.Expression);
				return Flow.Normal;
			case BoundSay say:
				output.WriteLine(say.Value is { } value ? ReqqText.Format(Evaluate(value), culture) : "");
				return Flow.Normal;
			case BoundIf branch:
				if (IsTrue(branch.Condition))
					return Execute(branch.Then);
				return branch.Else is { } otherwise ? Execute(otherwise) : Flow.Normal;
			case BoundLoop loop:
				return ExecuteLoop(loop);
			case BoundForEach forEach:
				return ExecuteForEach(forEach);
			case BoundSelect select:
				foreach (var when in select.Cases)
					if (IsTrue(when.Condition))
						return Execute(when.Body);
				if (select.Otherwise is { } fallback)
					return Execute(fallback);
				current = select;
				throw ReqqException.NoMatchingWhen();
			case BoundLeave leave:
				flowLoop = leave.Loop;
				return Flow.Leave;
			case BoundIterate iterate:
				flowLoop = iterate.Loop;
				return Flow.Iterate;
			case BoundLabelStatement:
				return Flow.Normal;
			case BoundJump jump:
				flowLabel = jump.Label;
				return Flow.Jump;
			case BoundReturn ret:
				returnValue = ret.Value is { } result ? Evaluate(result) : ReqqValue.Null;
				return Flow.Return;
			case BoundExit exit:
				var exitValue = exit.Value is { } code ? Evaluate(code) : ReqqValue.Null;
				if (depth > 0)
					throw new ScriptExit(exitValue);
				// At the top level there is no call to unwind: exit is a top-level return, as on the IL tier.
				returnValue = exitValue;
				return Flow.Return;
			default:
				throw new InvalidOperationException($"Not a statement the interpreter knows: {statement.GetType().Name}.");
		}
	}

	/// <summary>The statements in order. A <c>jump</c> to a label of this block continues after the label; one to a label further out leaves.</summary>
	Flow ExecuteBlock(BoundBlock block)
	{
		var statements = block.Statements;
		for (var i = 0; i < statements.Length; i++)
		{
			var flow = Execute(statements[i]);
			if (flow == Flow.Normal)
				continue;
			if (flow == Flow.Jump && IndexOfLabel(statements, flowLabel!) is var at and >= 0)
			{
				i = at; // the loop's i++ moves past the label
				continue;
			}

			return flow;
		}

		return Flow.Normal;
	}

	static int IndexOfLabel(ImmutableArray<BoundStatement> statements, LabelSymbol label)
	{
		for (var i = 0; i < statements.Length; i++)
			if (statements[i] is BoundLabelStatement l && l.Label == label)
				return i;
		return -1;
	}

	/// <summary>The shape <see cref="BoundLoop"/> describes: test, body, (iterate lands here) increment, bottom test.</summary>
	Flow ExecuteLoop(BoundLoop loop)
	{
		if (loop.Initializer is { } initializer)
			Execute(initializer);

		while (loop.Condition is null || IsTrue(loop.Condition, loop))
		{
			var flow = Execute(loop.Body);
			if (flow is Flow.Leave && flowLoop == loop.Loop)
				break;
			if (flow is not (Flow.Normal or Flow.Iterate) || (flow == Flow.Iterate && flowLoop != loop.Loop))
				return flow;

			if (loop.Increment is { } increment)
				Execute(increment);
			if (loop.BottomCondition is { } bottom && !IsTrue(bottom, loop))
				break;
		}

		return Flow.Normal;
	}

	/// <summary><c>do x over items</c>: an array's elements or a string's characters; a null collection runs no passes (§5).</summary>
	Flow ExecuteForEach(BoundForEach loop)
	{
		var collection = Evaluate(loop.Collection);
		var element = loop.Element;
		var elementIsReference = IsReference(element.Type!);
		switch (collection.ToObject())
		{
			case null:
				return Flow.Normal;
			case string text:
				foreach (var c in text)
					if (Pass(ReqqValue.From(c)) is { } flow)
						return flow;
				return Flow.Normal;
			case byte[] bytes:
				foreach (var b in bytes)
					if (Pass(ReqqValue.From(b)) is { } flow)
						return flow;
				return Flow.Normal;
			case Array array:
				foreach (var item in array)
					if (Pass(elementIsReference ? ReqqValue.FromReference(item) : ReqqValue.FromObject(item)) is { } flow)
						return flow;
				return Flow.Normal;
			case var other:
				// Only a dynamic collection gets here: the binder accepts arrays and strings alone.
				throw DynamicOperations.NotACollection(other);
		}

		// One pass: null to go on, or the flow that ends the loop (Normal for a leave of this loop).
		Flow? Pass(ReqqValue value)
		{
			Store(element, value);
			var flow = Execute(loop.Body);
			if (flow == Flow.Leave && flowLoop == loop.Loop)
				return Flow.Normal;
			if (flow is not (Flow.Normal or Flow.Iterate) || (flow == Flow.Iterate && flowLoop != loop.Loop))
				return flow;
			if (loop.BottomCondition is { } bottom && !IsTrue(bottom, loop))
				return Flow.Normal;
			return null;
		}
	}

	// ── Variables ───────────────────────────────────────────────────────────────────

	// A variable without an owner is the top level's, also when a procedure reads it through 'expose'.
	ReqqValue Load(VariableSymbol variable) => (variable.Owner is null ? globals : locals)[variable.Slot];

	void Store(VariableSymbol variable, ReqqValue value) => (variable.Owner is null ? globals : locals)[variable.Slot] = value;

	// ── Expressions ─────────────────────────────────────────────────────────────────

	bool IsTrue(BoundExpression condition)
	{
		var value = Evaluate(condition);
		// A loop's condition on a dynamic control variable is itself dynamic: it must be a bool when it runs.
		return condition.Type.Kind == TypeKind.Dynamic ? DynamicOperations.IsTrue(value) : value.AsBoolean;
	}

	/// <summary>A loop's test, which runs again after the body's statements: an error in it happens in the loop's statement, not the body's last one.</summary>
	bool IsTrue(BoundExpression condition, BoundStatement loop)
	{
		current = loop;
		return IsTrue(condition);
	}

	ReqqValue Evaluate(BoundExpression expression)
	{
		switch (expression)
		{
			case BoundVariable variable:
				return Load(variable.Variable);
			case BoundLiteral literal:
				return Literal(literal);
			case BoundBinary binary:
				return EvaluateBinary(binary);
			case BoundConversion conversion:
				return Convert(conversion);
			case BoundUnary unary:
				return EvaluateUnary(unary);
			case BoundConcatenation concatenation:
				return ReqqValue.FromReference(string.Concat(
					ReqqText.Format(Evaluate(concatenation.Left), culture),
					concatenation.Separator,
					ReqqText.Format(Evaluate(concatenation.Right), culture)));
			case BoundCall call:
				return Call(call);
			case BoundInterpolatedString interpolated:
				return Interpolate(interpolated);
			case BoundIsNull isNull:
				return ReqqValue.From(Evaluate(isNull.Operand).IsNull != isNull.Negated);
			case BoundIsType isType:
				return ReqqValue.From(ReqqValue.IsOfType(Evaluate(isType.Operand), isType.TestType.WithoutNullable.ClrType) != isType.Negated);
			case BoundCoalesce coalesce:
				var left = Evaluate(coalesce.Left);
				return left.IsNull ? Evaluate(coalesce.Right) : left;
			case BoundBytes bytes:
				return ReqqValue.FromReference(bytes.Value.ToArray()); // a fresh copy each time, so the literal never changes
			default:
				throw new InvalidOperationException($"Not an expression the interpreter knows: {expression.GetType().Name}.");
		}
	}

	static ReqqValue Literal(BoundLiteral literal) =>
		IsReference(literal.Type) ? ReqqValue.FromReference(literal.Value) : ReqqValue.FromObject(literal.Value);

	/// <summary>Whether values of the type are held as references (see <see cref="ReqqValue"/>): reference types, <c>object</c> included.</summary>
	static bool IsReference(TypeSymbol type) => type.Kind == TypeKind.Clr && !type.ClrType.IsValueType;

	ReqqValue EvaluateUnary(BoundUnary unary)
	{
		var operand = Evaluate(unary.Operand);
		var type = unary.Operand.Type;
		if (type.Kind == TypeKind.Dynamic)
			return DynamicOperations.Unary(unary.Operator, operand, unary.IsChecked);
		if (operand.IsNull)
			return ReqqValue.Null; // a lifted operator on a T? that is null
		if (unary.Operator == UnaryOperator.LogicalNot)
			return ReqqValue.From(!operand.AsBoolean);
		return Arithmetic.Unary(unary.Operator, operand, type.WithoutNullable.Numeric, unary.IsChecked);
	}

	ReqqValue EvaluateBinary(BoundBinary binary)
	{
		var type = binary.OperandType;
		var op = binary.Operator;
		if (op is BinaryOperator.LogicalAnd or BinaryOperator.LogicalOr)
			return EvaluateLogical(binary);

		var left = Evaluate(binary.Left);
		var right = Evaluate(binary.Right);
		if (type.Kind == TypeKind.Dynamic)
			return DynamicOperations.Binary(op, left, right, binary.IsChecked);

		if (type.IsNullableValue && (left.IsNull || right.IsNull))
		{
			// C#'s lifted operators: = and <> compare the nulls, other comparisons are false, the rest null.
			return op switch
			{
				BinaryOperator.Equal => ReqqValue.From(left.IsNull && right.IsNull),
				BinaryOperator.NotEqual => ReqqValue.From(left.IsNull != right.IsNull),
				BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual => ReqqValue.From(false),
				_ => ReqqValue.Null,
			};
		}

		var underlying = type.WithoutNullable;
		if (underlying.IsNumeric)
			return Arithmetic.Binary(op, left, right, underlying.Numeric, binary.IsChecked);

		if (underlying == TypeSymbol.Bool)
		{
			return ReqqValue.From(op switch
			{
				BinaryOperator.Equal => left.AsBoolean == right.AsBoolean,
				_ => left.AsBoolean != right.AsBoolean, // <> and xor
			});
		}

		if (underlying == TypeSymbol.String)
		{
			var order = string.CompareOrdinal((string?)left.AsReference, (string?)right.AsReference);
			return ReqqValue.From(op switch
			{
				BinaryOperator.Equal => order == 0,
				BinaryOperator.NotEqual => order != 0,
				BinaryOperator.Less => order < 0,
				BinaryOperator.LessOrEqual => order <= 0,
				BinaryOperator.Greater => order > 0,
				_ => order >= 0,
			});
		}

		// Reference equality on two reference types, as C# allows it.
		var same = ReferenceEquals(left.AsReference, right.AsReference);
		return ReqqValue.From(op == BinaryOperator.Equal ? same : !same);
	}

	/// <summary>
	/// <c>and</c> and <c>or</c> on <c>bool</c>, short-circuit. On <c>bool?</c> they are three-valued
	/// like C#'s <c>&amp;</c> and <c>|</c> (<c>false and null</c> is false, <c>true and null</c> null),
	/// still skipping the right side when the left one settles the result. On <c>dynamic</c> a
	/// <c>bool</c> left side short-circuits; anything else is the operator of both run-time types.
	/// </summary>
	ReqqValue EvaluateLogical(BoundBinary binary)
	{
		var and = binary.Operator == BinaryOperator.LogicalAnd;
		var left = Evaluate(binary.Left);
		var type = binary.OperandType;
		if (type.Kind == TypeKind.Dynamic)
		{
			if (DynamicOperations.Settles(left, and))
				return left;
			return DynamicOperations.Binary(binary.Operator, left, Evaluate(binary.Right), binary.IsChecked);
		}

		if (!left.IsNull && left.AsBoolean != and)
			return left; // false and …, true or …
		var right = Evaluate(binary.Right);
		if (left.IsNull)
		{
			// null and false = false, null or true = true; otherwise null.
			return !right.IsNull && right.AsBoolean != and ? right : ReqqValue.Null;
		}

		return right;
	}

	ReqqValue Convert(BoundConversion conversion)
	{
		var value = Evaluate(conversion.Operand);
		var from = conversion.Operand.Type;
		var to = conversion.Type;
		switch (conversion.Kind)
		{
			case ConversionKind.Identity:
				return value;
			case ConversionKind.ImplicitNumeric or ConversionKind.ImplicitConstant or ConversionKind.ExplicitNumeric:
				return NumericConversions.Convert(value, from.Numeric, to.Numeric, conversion.IsChecked);
			case ConversionKind.ImplicitNullable:
				if (value.IsNull)
					return value;
				return NumericConversions.Convert(value, from.WithoutNullable.Numeric, to.WithoutNullable.Numeric, conversion.IsChecked);
			case ConversionKind.ExplicitNullable:
				if (value.IsNull)
					throw new InvalidOperationException("Nullable object must have a value.");
				return value;
			case ConversionKind.NullLiteral:
				return ReqqValue.Null;
			case ConversionKind.ToObject:
				return ReqqValue.FromReference(value.ToObject());
			case ConversionKind.ToDynamic:
				// A box held as an object becomes the inline primitive a dynamic value holds.
				return IsReference(from) ? ReqqValue.FromObject(value.AsReference) : value;
			case ConversionKind.FromDynamic:
				return DynamicOperations.ConvertTo(value, to.ClrType);
			default:
				throw new InvalidOperationException($"Not a conversion the interpreter knows: {conversion.Kind}.");
		}
	}

	ReqqValue Interpolate(BoundInterpolatedString interpolated)
	{
		var parts = interpolated.Parts;
		var handler = new DefaultInterpolatedStringHandler(0, parts.Length, culture);
		foreach (var part in parts)
		{
			if (part.Value is { } value)
				ReqqText.AppendFormatted(ref handler, Evaluate(value), part.Alignment ?? 0, part.Format);
			else
				handler.AppendLiteral(part.Text!);
		}

		return ReqqValue.FromReference(handler.ToStringAndClear());
	}

	/// <summary>A call: the arguments, evaluated in the caller's frame, become the first slots of a new frame.</summary>
	ReqqValue Call(BoundCall call)
	{
		var procedure = call.Procedure;
		var frame = new ReqqValue[procedure.Variables.Count];
		var parameters = procedure.Parameters;
		for (var i = 0; i < parameters.Length; i++)
			frame[parameters[i].Slot] = Evaluate(call.Arguments[i]);

		// Past the limit is RQ1003 on both tiers, after the arguments as in C# (and in compiled code, where the callee counts the
		// call): an argument that fails at the limit fails the same way on both. The stack check is a net for a host that runs a
		// script on a small stack of its own: a stack overflow would end the process, InsufficientExecutionStackException can be caught.
		if (depth == ReqqException.MaxCallDepth)
			throw ReqqException.CallTooDeep();
		RuntimeHelpers.EnsureSufficientExecutionStack();

		var caller = locals;
		var statement = current;
		locals = frame;
		depth++;
		try
		{
			var flow = ExecuteBlock(procedure.Body);
			var result = flow == Flow.Return ? returnValue : ReqqValue.Null;
			returnValue = default;
			current = statement;
			return result;
		}
		finally
		{
			locals = caller;
			depth--;
		}
	}
}
