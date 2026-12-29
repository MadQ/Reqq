using System.Runtime.CompilerServices;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Interpreter;

sealed partial class ClosureCompiler
{
	Eval<ReqqValue> Expression(BoundExpression expression)
	{
		if (!tracing && expression is BoundTraced traced)
			expression = traced.Value;
		if (IsTypedNumeric(expression))
			return Boxed(expression);
		if (IsTypedBool(expression))
		{
			var value = Bool(expression);
			return m => ReqqValue.From(value(m));
		}

		return Untyped(expression);
	}

	/// <summary>
	/// How deep the node being compiled is in its body. A node's closure calls its parts', so a deep tree takes a lot of stack when it
	/// runs, more than the check at a call leaves free: every <see cref="CheckedLevels"/>th level checks the stack too, and code nested
	/// less deeply, which is all but generated code, pays nothing.
	/// </summary>
	int nesting;

	const int CheckedLevels = 64;

	/// <summary><paramref name="code"/>, the closure of the node at <see cref="nesting"/>, which ends here; with a stack check at every <see cref="CheckedLevels"/>th level.</summary>
	Eval<T> Nested<T>(Eval<T> code) => nesting-- % CheckedLevels != 0 ? code : m =>
	{
		RuntimeHelpers.EnsureSufficientExecutionStack();
		return code(m);
	};

	Eval<ReqqValue> Untyped(BoundExpression expression)
	{
		nesting++;
		return Nested(UntypedCode(expression));
	}

	Eval<ReqqValue> UntypedCode(BoundExpression expression) => expression switch
	{
		BoundVariable variable => Variable(variable.Variable),
		BoundLiteral literal => Literal(literal),
		BoundBinary binary => Binary(binary),
		BoundConversion conversion => Conversion(conversion),
		BoundUnary unary => Unary(unary),
		BoundConcatenation concatenation => Concatenation(concatenation),
		BoundCall call => Call(call),
		BoundInterpolatedString interpolated => Interpolation(interpolated),
		BoundIsNull isNull => IsNull(isNull),
		BoundIsType isType => IsType(isType),
		BoundCoalesce coalesce => Coalesce(coalesce),
		BoundBytes bytes => Bytes(bytes),
		BoundDefault node => Default(node),
		BoundScriptArguments => static m => ReqqValue.FromObject(m.Arguments),
		BoundPulledLine => static m => ReqqValue.FromObject(m.Pull()),
		BoundScriptCulture => static m => ReqqValue.FromObject(m.Culture),
		BoundScriptRun => static m => ReqqValue.FromReference(m.ThisRun),
		BoundEnvironment node => EnvironmentHandler(node.Index),
		BoundFieldAccess access => FieldAccess(access),
		BoundPropertyAccess access => PropertyAccess(access),
		BoundArrayElement element => ArrayElement(element),
		BoundMethodCall call => MethodCall(call),
		BoundLiftedOperator lifted => LiftedOperator(lifted),
		BoundObjectCreation creation => ObjectCreation(creation),
		BoundDynamicOperation operation => DynamicOperation(operation),
		BoundArrayCreation creation => ArrayCreation(creation),
		BoundCollectionCreation creation => CollectionCreation(creation),
		BoundLambda lambda => Lambda(lambda),
		BoundDelegateCreation creation => DelegateCreation(creation),
		BoundByReference reference => ByReference(reference),
		BoundOrNull node => OrNull(node),
		BoundSequence sequence => Sequence(sequence),
		BoundSelectValue select => SelectValue(select),
		BoundTraced traced => Traced(traced),
		BoundTraceSetting => static m => ReqqValue.From(m.Tracer!.Keep()),
		_ => throw new InvalidOperationException($"Not an expression the interpreter knows: {expression.GetType().Name}."),
	};

	/// <summary>The handler of an <c>address</c> environment, from the run's handlers (language design §8).</summary>
	static Eval<ReqqValue> EnvironmentHandler(int index) => m => ReqqValue.FromObject(m.Environments[index]);

	static Eval<ReqqValue> Literal(BoundLiteral literal)
	{
		// Made once: a literal is a constant, and one held as a reference (a string) cannot change.
		var value = LiteralValue(literal);
		return m => value;
	}

	// A string literal is interned, as the IL tier's ldstr interns it (numeric model §3, String literals are interned): a .NET
	// call that compares references must see one object on both tiers.
	static ReqqValue LiteralValue(BoundLiteral literal)
	{
		var value = literal.Value is string text ? string.Intern(text) : literal.Value;
		return IsReference(literal.Type) ? ReqqValue.FromReference(value) : ReqqValue.FromObject(value);
	}

	static Eval<ReqqValue> Bytes(BoundBytes bytes)
	{
		var value = bytes.Value;
		return m => ReqqValue.FromReference(value.ToArray()); // a fresh copy each time, so the literal never changes
	}

	Eval<ReqqValue> Unary(BoundUnary unary)
	{
		var operand = Expression(unary.Operand);
		var type = unary.Operand.Type;
		var op = unary.Operator;
		var isChecked = unary.IsChecked;
		if (unary.Site is { } site)
			return m => site.Unary(operand(m));

		// A lifted operator on a T? that is null is null.
		if (op == UnaryOperator.LogicalNot)
		{
			return m =>
			{
				var value = operand(m);
				return value.IsNull ? ReqqValue.Null : ReqqValue.From(!value.AsBoolean);
			};
		}

		var kind = type.WithoutNullable.Numeric;
		return m =>
		{
			var value = operand(m);
			return value.IsNull ? ReqqValue.Null : Arithmetic.Unary(op, value, kind, isChecked);
		};
	}

	Eval<ReqqValue> Binary(BoundBinary binary)
	{
		var op = binary.Operator;
		if (op is BinaryOperator.LogicalAnd or BinaryOperator.LogicalOr)
			return Logical(binary);

		var left = Expression(binary.Left);
		var right = Expression(binary.Right);
		var type = binary.OperandType;
		var isChecked = binary.IsChecked;
		if (binary.Site is { } site)
			return m => site.Binary(left(m), right(m));

		var underlying = type.WithoutNullable;
		if (!type.IsNullableValue && underlying.IsNumeric)
		{
			var kind = underlying.Numeric;
			return m => Arithmetic.Binary(op, left(m), right(m), kind, isChecked);
		}

		var apply = Operator(op, underlying, isChecked);
		if (!type.IsNullableValue)
			return m => apply(left(m), right(m));

		// C#'s lifted operators: = and <> compare the nulls, other comparisons are false, the rest null.
		Func<ReqqValue, ReqqValue, ReqqValue> lifted = op switch
		{
			BinaryOperator.Equal => static (a, b) => ReqqValue.From(a.IsNull && b.IsNull),
			BinaryOperator.NotEqual => static (a, b) => ReqqValue.From(a.IsNull != b.IsNull),
			BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual => static (a, b) => ReqqValue.From(false),
			_ => static (a, b) => ReqqValue.Null,
		};
		return m =>
		{
			var a = left(m);
			var b = right(m);
			return a.IsNull || b.IsNull ? lifted(a, b) : apply(a, b);
		};
	}

	/// <summary>The operator on two values of <paramref name="type"/>, neither of them a null <c>T?</c>.</summary>
	static Func<ReqqValue, ReqqValue, ReqqValue> Operator(BinaryOperator op, TypeSymbol type, bool isChecked)
	{
		if (type.IsNumeric)
		{
			var kind = type.Numeric;
			return (a, b) => Arithmetic.Binary(op, a, b, kind, isChecked);
		}

		if (type == TypeSymbol.Bool)
		{
			if (op == BinaryOperator.Equal)
				return static (a, b) => ReqqValue.From(a.AsBoolean == b.AsBoolean);
			return static (a, b) => ReqqValue.From(a.AsBoolean != b.AsBoolean); // <> and xor
		}

		if (type == TypeSymbol.String)
		{
			return op switch
			{
				BinaryOperator.Equal => static (a, b) => ReqqValue.From(string.Equals((string?)a.AsReference, (string?)b.AsReference)),
				BinaryOperator.NotEqual => static (a, b) => ReqqValue.From(!string.Equals((string?)a.AsReference, (string?)b.AsReference)),
				BinaryOperator.Less => static (a, b) => ReqqValue.From(Order(a, b) < 0),
				BinaryOperator.LessOrEqual => static (a, b) => ReqqValue.From(Order(a, b) <= 0),
				BinaryOperator.Greater => static (a, b) => ReqqValue.From(Order(a, b) > 0),
				_ => static (a, b) => ReqqValue.From(Order(a, b) >= 0),
			};
		}

		// Reference equality on two reference types, as C# allows it.
		if (op == BinaryOperator.Equal)
			return static (a, b) => ReqqValue.From(ReferenceEquals(a.AsReference, b.AsReference));
		return static (a, b) => ReqqValue.From(!ReferenceEquals(a.AsReference, b.AsReference));

		static int Order(ReqqValue a, ReqqValue b) => string.CompareOrdinal((string?)a.AsReference, (string?)b.AsReference);
	}

	/// <summary>
	/// <c>and</c> and <c>or</c> on <c>bool</c>, short-circuit. On <c>bool?</c> they are three-valued
	/// like C#'s <c>&amp;</c> and <c>|</c> (<c>false and null</c> is false, <c>true and null</c> null),
	/// still skipping the right side when the left one settles the result. On <c>dynamic</c> a
	/// <c>bool</c> left side short-circuits; anything else is the operator of both run-time types.
	/// </summary>
	Eval<ReqqValue> Logical(BoundBinary binary)
	{
		var and = binary.Operator == BinaryOperator.LogicalAnd;
		var left = Expression(binary.Left);
		var right = Expression(binary.Right);
		if (binary.Site is { } site)
		{
			return m =>
			{
				var l = left(m);
				if (DynamicOperations.Settles(l, and))
					return l;
				return site.Binary(l, right(m));
			};
		}

		return m =>
		{
			var l = left(m);
			if (!l.IsNull && l.AsBoolean != and)
				return l; // false and …, true or …
			var r = right(m);
			if (l.IsNull)
			{
				// null and false = false, null or true = true; otherwise null.
				return !r.IsNull && r.AsBoolean != and ? r : ReqqValue.Null;
			}

			return r;
		};
	}

	/// <summary>The numeric kind of a number, or of an enum's underlying number.</summary>
	static NumericKind NumericOf(TypeSymbol type) =>
		Conversions.IsEnum(type) ? Conversions.UnderlyingOf(type).Numeric : type.Numeric;

	Eval<ReqqValue> Conversion(BoundConversion conversion)
	{
		var operand = Expression(conversion.Operand);
		var from = conversion.Operand.Type;
		var to = conversion.Type;
		var isChecked = conversion.IsChecked;
		switch (conversion.Kind)
		{
			case ConversionKind.Identity:
				return operand;
			case ConversionKind.ImplicitNumeric or ConversionKind.ImplicitConstant or ConversionKind.ExplicitNumeric:
			{
				if (from.Numeric == to.Numeric)
					return operand;
				var (source, target) = (from.Numeric, to.Numeric);
				return m => NumericConversions.Convert(operand(m), source, target, isChecked);
			}
			case ConversionKind.ImplicitNullable:
			{
				var (source, target) = (from.WithoutNullable.Numeric, to.WithoutNullable.Numeric);
				return m =>
				{
					var value = operand(m);
					return value.IsNull ? value : NumericConversions.Convert(value, source, target, isChecked);
				};
			}
			case ConversionKind.ExplicitEnum:
			{
				// An enum is held as its box; its number is the underlying value, converted as numbers convert.
				var (source, target) = (NumericOf(from.WithoutNullable), NumericOf(to.WithoutNullable));
				var enumType = Conversions.IsEnum(to.WithoutNullable) ? to.WithoutNullable.ClrType : null;
				return m =>
				{
					var value = operand(m);
					if (value.IsNull)
						return value;
					if (value.Numeric == NumericKind.None && value.AsReference is Enum e)
						value = ReqqValue.FromObject(System.Convert.ChangeType(e, Enum.GetUnderlyingType(e.GetType())));
					if (source != target)
						value = NumericConversions.Convert(value, source, target, isChecked);
					return enumType is null ? value : ReqqValue.FromObject(Enum.ToObject(enumType, value.ToObject()!));
				};
			}
			case ConversionKind.Unboxing:
			{
				// What unbox.any does: the box must hold the type, an enum and its underlying number standing in for each other.
				var target = to.WithoutNullable.ClrType;
				var nullable = to.IsNullableValue;
				var copy = NeedsCopy(to);
				return m =>
				{
					var box = operand(m).ToObject();
					if (box is null)
						return nullable ? ReqqValue.Null : throw new NullReferenceException();
					var held = box.GetType();
					if (held != target && !(UnderlyingOrSelf(held) == UnderlyingOrSelf(target) && (held.IsEnum || target.IsEnum)))
						throw new InvalidCastException($"Unable to cast object of type '{held}' to type '{target}'.");
					if (held != target)
						box = target.IsEnum ? Enum.ToObject(target, box) : System.Convert.ChangeType(box, target);
					return ReqqValue.FromObject(copy ? CloneBox(box) : box);
				};

				static Type UnderlyingOrSelf(Type type) => type.IsEnum ? Enum.GetUnderlyingType(type) : type;
			}
			case ConversionKind.ExplicitReference:
			{
				var target = to.ClrType;
				return m =>
				{
					var value = operand(m);
					var reference = value.ToObject();
					if (reference is not null && !target.IsInstanceOfType(reference))
						throw new InvalidCastException($"Unable to cast object of type '{reference.GetType()}' to type '{target}'.");
					return value;
				};
			}
			case ConversionKind.ExplicitNullable:
				return m =>
				{
					var value = operand(m);
					if (value.IsNull)
						_ = default(int?)!.Value; // throws .NET's own exception, as the IL tier's read of Value does, in this .NET's words
					return value;
				};
			case ConversionKind.NullLiteral:
				return m =>
				{
					operand(m);
					return ReqqValue.Null;
				};
			case ConversionKind.ToObject or ConversionKind.Boxing:
				return m => ReqqValue.FromReference(operand(m).ToObject());
			case ConversionKind.ImplicitReference:
				return operand;
			case ConversionKind.ToDynamic:
				// A box held as an object becomes the inline primitive a dynamic value holds.
				if (IsReference(from))
					return m => ReqqValue.FromObject(operand(m).AsReference);
				return operand;
			case ConversionKind.FromDynamic:
			{
				var site = conversion.Site!;
				// Of a type with a keyword or an enum, whose value nothing changes in place: no copy.
				if (conversion.ReadsText)
					return m => site.Cast(operand(m), m.Culture);
				if (!NeedsCopy(to))
					return m => site.Convert(operand(m));

				// The struct a dynamic value holds is its box: the typed value gets its own, as unboxing does in IL.
				return m =>
				{
					var value = site.Convert(operand(m));
					return value.IsNull ? value : ReqqValue.FromObject(CloneBox(value.AsReference!));
				};
			}
			default:
				throw new InvalidOperationException($"Not a conversion the interpreter knows: {conversion.Kind}.");
		}
	}

	Eval<ReqqValue> Concatenation(BoundConcatenation concatenation)
	{
		var left = Expression(concatenation.Left);
		var right = Expression(concatenation.Right);
		var separator = concatenation.Separator;
		return m => ReqqValue.FromReference(string.Concat(
			ReqqText.Format(left(m), m.Culture),
			separator,
			ReqqText.Format(right(m), m.Culture)));
	}

	/// <summary>One part of an interpolated string: <see cref="Text"/>, or a hole whose <see cref="Value"/> is set.</summary>
	readonly record struct Part(string? Text, Eval<ReqqValue>? Value, int Alignment, string? Format);

	Eval<ReqqValue> Interpolation(BoundInterpolatedString interpolated)
	{
		var parts = new Part[interpolated.Parts.Length];
		for (var i = 0; i < parts.Length; i++)
		{
			var part = interpolated.Parts[i];
			parts[i] = new Part(part.Text, part.Value is { } value ? Expression(value) : null, part.Alignment ?? 0, part.Format);
		}

		return m =>
		{
			var handler = new DefaultInterpolatedStringHandler(0, parts.Length, m.Culture);
			foreach (var part in parts)
			{
				if (part.Value is { } value)
					ReqqText.AppendFormatted(ref handler, value(m), part.Alignment, part.Format);
				else
					handler.AppendLiteral(part.Text!);
			}

			return ReqqValue.FromReference(handler.ToStringAndClear());
		};
	}

	Eval<ReqqValue> IsNull(BoundIsNull isNull)
	{
		var operand = Expression(isNull.Operand);
		if (isNull.Negated)
			return m => ReqqValue.From(!operand(m).IsNull);
		return m => ReqqValue.From(operand(m).IsNull);
	}

	Eval<ReqqValue> IsType(BoundIsType isType)
	{
		var operand = Expression(isType.Operand);
		var type = isType.TestType.WithoutNullable.ClrType;
		var negated = isType.Negated;
		return m => ReqqValue.From(ReqqValue.IsOfType(operand(m), type) != negated);
	}

	Eval<ReqqValue> SelectValue(BoundSelectValue select)
	{
		var held = select.Held is { } h ? (Store: Store(h.Variable), Value: Expression(h.Value)) : default;
		var conditions = new Eval<bool>[select.Cases.Length];
		var values = new Eval<ReqqValue>[select.Cases.Length];
		for (var i = 0; i < conditions.Length; i++)
		{
			conditions[i] = Condition(select.Cases[i].Condition);
			values[i] = Expression(select.Cases[i].Value);
		}

		var otherwise = select.Otherwise is { } o ? Expression(o) : static _ => throw ReqqErrors.NoMatchingWhen();
		return m =>
		{
			if (held.Store is not null)
				held.Store(m, held.Value(m));
			for (var i = 0; i < conditions.Length; i++)
				if (conditions[i](m))
					return values[i](m);
			return otherwise(m);
		};
	}
	Eval<ReqqValue> Coalesce(BoundCoalesce coalesce)
	{
		var left = Expression(coalesce.Left);
		var right = Expression(coalesce.Right);
		return m =>
		{
			var value = left(m);
			return value.IsNull ? right(m) : value;
		};
	}

	/// <summary>A call: the arguments, evaluated in the caller's frame, become the first slots of a new frame.</summary>
	Eval<ReqqValue> Call(BoundCall call)
	{
		var procedure = procedures[call.Procedure];
		var arguments = new Eval<ReqqValue>[call.Arguments.Length];
		for (var i = 0; i < arguments.Length; i++)
			arguments[i] = Expression(call.Arguments[i]);

		return m =>
		{
			// The frame is taken before the arguments run, so a call among them gets a frame above it.
			var size = procedure.FrameSize;
			var frame = m.Push(size);
			var caller = m.Base;
			var depth = m.Depth;
			var statement = m.Current;
			try
			{
				var slots = procedure.ParameterSlots;
				for (var i = 0; i < arguments.Length; i++)
				{
					var value = arguments[i](m); // before m.Stack is read: the argument can grow it
					m.Stack[frame + slots[i]] = value;
				}

				// A run that has moved to the IL tier calls the compiled procedure, with the arguments in their slots (language design
				// §11, Tiering). Its limit and its check come first, as below, so RQ1003 is placed at this call on both; the compiled
				// procedure counts the call itself, in the count the tiers share, and makes its own variables.
				if (m.Compiled() is { } compiled)
				{
					if (depth == ReqqException.MaxCallDepth)
						throw ReqqErrors.CallTooDeep();
					m.Check();
					return compiled.Call(procedure.Index, m.Stack, frame);
				}

				foreach (var (slot, value) in procedure.Defaults)
					m.Stack[frame + slot] = value(m);
				var captured = procedure.CapturedSlots;
				for (var i = 0; i < captured.Length; i++)
				{
					var held = m.Stack[frame + captured[i]];
					m.Stack[frame + captured[i]] = ReqqValue.FromReference(procedure.CellMakers[i] is { } make ? make(held) : new Cell(held));
				}

				// Past the limit is RQ1003 on both tiers, after the arguments as in C# (and in compiled code, where the callee counts the
				// call): an argument that fails at the limit fails the same way on both. The stack check is a net for a host that runs a
				// script on a small stack of its own: a stack overflow would end the process, InsufficientExecutionStackException can be caught.
				if (depth == ReqqException.MaxCallDepth)
					throw ReqqErrors.CallTooDeep();
				m.Check();
				RuntimeHelpers.EnsureSufficientExecutionStack();

				m.Base = frame;
				m.Depth = depth + 1;
				var result = BodyFor(m, procedure.Body, procedure.Untraced)(m) == Flow.Return ? m.ReturnValue : ReqqValue.Null;
				m.ReturnValue = default;
				return result;
			}
			finally
			{
				// The caller's statement again, however the call ended; an error that ended it was placed before this runs, by the
				// filters, which run before any finally.
				m.Current = statement;
				m.Base = caller;
				m.Depth = depth;
				m.Pop(frame, size);
			}
		};
	}
}
