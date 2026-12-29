using System.Reflection;
using System.Runtime.ExceptionServices;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>
/// The run-time binder for operators and conversions (.NET interop §2, <i>Operators and
/// conversions on <c>dynamic</c> values</i>): a <see cref="DynamicSite"/> for <c>x op y</c> or
/// <c>op x</c> with a <c>dynamic</c> operand, or for a <c>dynamic</c> value converted implicitly to
/// a static type. It resolves the operator by the binder's own rules applied to the run-time types,
/// as C#'s run-time binder does, so an operator means the same whether its types are known when the
/// script is compiled or only when it runs.
/// </summary>
/// <remarks>
/// <para>
/// Operands that are null, numbers, <c>bool</c> or strings have only C#'s predefined operators, which
/// <see cref="DynamicOperations"/> applies from the values' tags with no lookup: dynamic arithmetic
/// costs what it did before the site existed. Any other run-time type is resolved in the binder's
/// order: an enum operator (<see cref="BodyBinder.FindEnumBinary"/>), then the operators the types
/// define (<see cref="BodyBinder.FindUserBinary"/>), and when none takes the operands, the predefined
/// operators on the values after all, which compare references or throw RQ1002.
/// </para>
/// <para>
/// A static operand keeps its static type, and a constant its value, while the operator is chosen,
/// as in C#: the site holds it as the binder bound it. A site with a static operand whose type
/// defines operators never takes the shortcut, so that operand's operators count even when both
/// values are null. What the site found is kept per pair of
/// run-time types, in a cache replaced whole, as <see cref="DynamicBinder"/> keeps its plans.
/// </para>
/// </remarks>
sealed class DynamicOperatorBinder : DynamicSite
{
	/// <summary>How many pairs of run-time types a site remembers; past that, the oldest is forgotten.</summary>
	const int CacheSize = 16;

	/// <summary>The operator, or the conversion, found for one pair of run-time types. A unary operator and a conversion ignore <c>right</c>.</summary>
	delegate ReqqValue Plan(ReqqValue left, ReqqValue right);

	/// <summary>A <see cref="Plan"/> and the run-time types it was found for: a <c>dynamic</c> operand's, null for a null value and for an operand whose type is static.</summary>
	sealed record Entry(Type? Left, Type? Right, Plan Plan);

	enum Shape : byte { Binary, Unary, Conversion, ExplicitConversion }

	readonly TypeScope scope;
	readonly Shape shape;
	readonly BinaryOperator binary;
	readonly UnaryOperator unary;
	readonly bool isChecked;
	readonly BoundExpression? left;
	readonly BoundExpression? right;
	readonly TypeSymbol? target;
	readonly bool predefinedFirst;
	Entry[] cache = [];
	Func<string, System.Globalization.CultureInfo, ReqqValue>? reader;

	DynamicOperatorBinder(TypeScope scope, Shape shape, BinaryOperator binary, UnaryOperator unary, bool isChecked, BoundExpression? left, BoundExpression? right, TypeSymbol? target)
	{
		this.scope = scope;
		this.shape = shape;
		this.binary = binary;
		this.unary = unary;
		this.isChecked = isChecked;
		this.left = left;
		this.right = right;
		this.target = target;
		// A static operand whose type has operators of its own, or is an enum, keeps them even when
		// both values are null: a null DateTime? takes DateTime's lifted '-', which the values alone
		// would not find.
		predefinedFirst = !DefinesOperators(left) && !DefinesOperators(right);

		static bool DefinesOperators(BoundExpression? operand) =>
			operand is not null && (BodyBinder.HasUserOperators(operand.Type) || Conversions.IsEnum(operand.Type.WithoutNullable));
	}

	/// <summary>
	/// The site for <c>left op right</c>, one of them or both <c>dynamic</c>. A static operand is kept
	/// as bound, before its conversion to <c>dynamic</c>. <c>and</c> and <c>or</c> come here only when
	/// their left side did not settle the result, and are the operator of both run-time types.
	/// </summary>
	public static DynamicOperatorBinder ForBinary(TypeScope scope, BinaryOperator op, BoundExpression left, BoundExpression right, bool isChecked)
	{
		op = op switch
		{
			BinaryOperator.LogicalAnd => BinaryOperator.BitwiseAnd,
			BinaryOperator.LogicalOr => BinaryOperator.BitwiseOr,
			_ => op,
		};
		return new(scope, Shape.Binary, op, default, isChecked, StaticOrNull(left), StaticOrNull(right), null);
	}

	/// <summary>The site for <c>op x</c> on a <c>dynamic</c> operand.</summary>
	public static DynamicOperatorBinder ForUnary(TypeScope scope, UnaryOperator op, bool isChecked) =>
		new(scope, Shape.Unary, default, op, isChecked, null, null, null);

	/// <summary>The site for a <c>dynamic</c> value converted implicitly to <paramref name="type"/>.</summary>
	public static DynamicOperatorBinder ForConversion(TypeScope scope, TypeSymbol type) =>
		new(scope, Shape.Conversion, default, default, false, null, null, type);

	/// <summary>
	/// The site for a <c>dynamic</c> value converted explicitly to <paramref name="type"/>, a number or an
	/// enum (or a nullable one): <c>byte(d)</c>, as C#'s <c>(byte)d</c>. An implicit conversion first, else
	/// the explicit numeric or enumeration conversion of the value's run-time type, checked as
	/// <paramref name="isChecked"/> says (<c>#checked</c>). An explicit operator a type defines is not
	/// looked for: such a value is an <see cref="InvalidCastException"/>, as a value of no number type is.
	/// </summary>
	public static DynamicOperatorBinder ForExplicitConversion(TypeScope scope, TypeSymbol type, bool isChecked) =>
		new(scope, Shape.ExplicitConversion, default, default, isChecked, null, null, type);

	/// <summary>Writes the site down for a built program (<see cref="ProgramSites"/>).</summary>
	internal void Write(SiteWriter writer)
	{
		writer.Scope(scope);
		writer.Number((int)shape);
		writer.Number((int)binary);
		writer.Number((int)unary);
		writer.Flag(isChecked);
		writer.Value(left);
		writer.Value(right);
		writer.List<TypeSymbol>(target is null ? null : [target], writer.Type);
	}

	/// <summary>Makes the site that <see cref="Write"/> wrote down.</summary>
	internal static DynamicOperatorBinder Read(SiteReader reader) =>
		new(reader.Scope(), (Shape)reader.Number(), (BinaryOperator)reader.Number(), (UnaryOperator)reader.Number(), reader.Flag(), reader.Value(), reader.Value(), reader.List(reader.Type)?[0]);

	static BoundExpression? StaticOrNull(BoundExpression operand) => operand.Type.Kind == TypeKind.Dynamic ? null : operand;

	/// <inheritdoc/>
	public override ReqqValue Binary(ReqqValue l, ReqqValue r)
	{
		if (predefinedFirst && DynamicOperations.IsPredefined(l) && DynamicOperations.IsPredefined(r))
			return DynamicOperations.Binary(binary, l, r, isChecked);
		return Find(KeyOf(l, left), KeyOf(r, right))(l, r);
	}

	/// <inheritdoc/>
	public override ReqqValue Unary(ReqqValue operand)
	{
		if (DynamicOperations.IsPredefined(operand))
			return DynamicOperations.Unary(unary, operand, isChecked);
		return Find(operand.RuntimeType, null)(operand, default);
	}

	/// <inheritdoc/>
	public override ReqqValue Convert(ReqqValue value)
	{
		if (DynamicOperations.TryConvertTo(value, target!.ClrType, out var converted))
			return converted;
		if (shape == Shape.ExplicitConversion && DynamicOperations.TryConvertExplicitly(value, target.ClrType, isChecked, out converted))
			return converted;
		return Find(value.RuntimeType, null)(value, default);
	}

	/// <inheritdoc/>
	public override ReqqValue Cast(ReqqValue value, System.Globalization.CultureInfo culture) =>
		value.Tag is null && value.AsReference is string text ? (reader ??= TextReading.ReaderOf(target!.ClrType))(text, culture) : Convert(value);

	/// <summary>What the cache is keyed by for an operand: its run-time type when it is <c>dynamic</c>.</summary>
	static Type? KeyOf(ReqqValue value, BoundExpression? bound) => bound is null && !value.IsNull ? value.RuntimeType : null;

	/// <summary>The plan for these run-time types, from the cache or resolved and added to it. An error that resolving finds (RQ1006) is thrown, not kept.</summary>
	Plan Find(Type? l, Type? r)
	{
		foreach (var entry in Volatile.Read(ref cache))
			if (entry.Left == l && entry.Right == r)
				return entry.Plan;

		var plan = shape switch
		{
			Shape.Binary => ResolveBinary(View(l, left), View(r, right)),
			Shape.Unary => ResolveUnary(View(l, null)),
			_ => ResolveConversion(l!),
		};

		var old = Volatile.Read(ref cache);
		var updated = new Entry[Math.Min(old.Length + 1, CacheSize)];
		updated[0] = new Entry(l, r, plan);
		Array.Copy(old, 0, updated, 1, updated.Length - 1);
		Volatile.Write(ref cache, updated);
		return plan;
	}

	/// <summary>An operand as the binder's rules see it: a static one as bound, a <c>dynamic</c> one as its run-time type (as the sandbox shows it), a null one as the null type.</summary>
	BoundExpression View(Type? runtime, BoundExpression? bound) =>
		bound ?? new BoundRunTimeValue(runtime is null ? TypeSymbol.Null : TypeSymbol.From(DynamicBinder.Visible(scope, runtime)));

	// ── Operators ───────────────────────────────────────────────────────────────────

	Plan ResolveBinary(BoundExpression l, BoundExpression r)
	{
		if (DelegatePlan(l, r) is { } delegates)
			return delegates;
		if (BodyBinder.FindEnumBinary(binary, l, r) is { } enumOperator)
			return EnumPlan(enumOperator, l, r);

		List<BoundExpression> operands = [l, r];
		if (BodyBinder.FindUserBinary(binary, operands, this.isChecked) is { } chosen)
		{
			if (chosen.Tie is { } tie)
				throw Ambiguous(OperatorSpelling.Of(binary), chosen.Candidate, tie, $"{l.Type.Name} and {r.Type.Name}");
			return OperatorPlan(chosen, operands, BodyBinder.WhenNull(binary));
		}

		var (op, isChecked) = (binary, this.isChecked);
		return (a, b) => DynamicOperations.Binary(op, a, b, isChecked);
	}

	Plan ResolveUnary(BoundExpression operand)
	{
		if (unary == UnaryOperator.LogicalNot && Conversions.IsEnum(operand.Type))
			return EnumNotPlan(operand.Type.ClrType);

		if (BodyBinder.FindUserUnary(unary, operand, this.isChecked) is { } chosen)
		{
			if (chosen.Tie is { } tie)
				throw Ambiguous(OperatorSpelling.Of(unary), chosen.Candidate, tie, operand.Type.Name);
			return OperatorPlan(chosen, [operand], LiftedNull.Null);
		}

		var (op, isChecked) = (unary, this.isChecked);
		return (a, _) => DynamicOperations.Unary(op, a, isChecked);
	}

	static ReqqException Ambiguous(string spelling, BodyBinder.Candidate best, BodyBinder.Candidate other, string types) =>
		ReqqErrors.NoSingleOverload($"Operator '{spelling}' is ambiguous for {types}: {BodyBinder.Signature(best.Method)} and {BodyBinder.Signature(other.Method)} take them equally well.");

	/// <summary>
	/// A type's operator called on the operands, each converted to its parameter as overload
	/// resolution found; in its lifted form, a null operand gives what C# gives without the call.
	/// </summary>
	static Plan OperatorPlan(BodyBinder.OperatorChoice chosen, List<BoundExpression> operands, LiftedNull whenNull)
	{
		var invoker = MethodInvoker.Create((MethodInfo)chosen.Candidate.Method);
		var lifted = chosen.Lifted;
		var first = DynamicBinder.Converter(operands[0], chosen.Candidate.Targets[0]);
		if (operands.Count == 1)
		{
			return (a, _) =>
			{
				var x = first(a.ToObject());
				return lifted && x is null ? ReqqValue.Null : ReqqValue.FromObject(Call(invoker, x));
			};
		}

		var second = DynamicBinder.Converter(operands[1], chosen.Candidate.Targets[1]);
		return (a, b) =>
		{
			var x = first(a.ToObject());
			var y = second(b.ToObject());
			if (lifted && (x is null || y is null))
				return WhenNull(whenNull, x is null, y is null);
			return ReqqValue.FromObject(Call(invoker, x, y));
		};
	}

	/// <summary>
	/// An enum operator, as the binder binds it: each operand converted to its parameter type and
	/// to its number, the predefined operator on the numbers, and the result converted back to the
	/// enum or to its underlying type, checked for <c>+</c> and <c>-</c> in a checked context.
	/// </summary>
	Plan EnumPlan((TypeSymbol Enum, TypeSymbol Left, TypeSymbol Right, TypeSymbol Result, bool Lifted) found, BoundExpression l, BoundExpression r)
	{
		var (e, lt, rt, result, lifted) = found;
		var underlying = Enum.GetUnderlyingType(e.ClrType);
		var kind = NumericKinds.Of(underlying);
		var toLeft = DynamicBinder.Converter(l, lifted ? TypeSymbol.NullableOf(lt) : lt);
		var toRight = DynamicBinder.Converter(r, lifted ? TypeSymbol.NullableOf(rt) : rt);
		var (op, isChecked) = (binary, this.isChecked);
		var checksResult = isChecked && op is BinaryOperator.Add or BinaryOperator.Subtract;
		var whenNull = BodyBinder.WhenNull(op);
		var enumType = ReferenceEquals(result, e) ? e.ClrType : null;
		var isComparison = ReferenceEquals(result, TypeSymbol.Bool);
		return (a, b) =>
		{
			var x = toLeft(a.ToObject());
			var y = toRight(b.ToObject());
			if (x is null || y is null)
				return WhenNull(whenNull, x is null, y is null);

			var value = DynamicOperations.Binary(op, Number(x), Number(y), isChecked);
			if (isComparison)
				return value;
			value = NumericConversions.Convert(value, value.Numeric, kind, checksResult);
			return enumType is null ? value : ReqqValue.FromObject(Enum.ToObject(enumType, value.ToObject()!));
		};

		ReqqValue Number(object operand) =>
			ReqqValue.FromObject(operand is Enum ? System.Convert.ChangeType(operand, underlying) : operand);
	}

	/// <summary>
	/// <c>+</c> and <c>-</c> on a delegate, as the binder binds them (BodyBinder.BindDelegateBinary):
	/// Delegate.Combine and Remove of two delegates of one type, or of one and null; the
	/// <see cref="InvalidCastException"/> of a failed conversion for two of different types, which
	/// Combine would refuse.
	/// <see langword="null"/> for any other operator or operands, text among them ('+' does not
	/// concatenate), which the predefined operators answer.
	/// </summary>
	Plan? DelegatePlan(BoundExpression l, BoundExpression r)
	{
		if (binary is not (BinaryOperator.Add or BinaryOperator.Subtract))
			return null;
		var (left, right) = (l.Type.IsDelegate, r.Type.IsDelegate);
		if (!(left && (right || r.Type.Kind == TypeKind.Null) || right && l.Type.Kind == TypeKind.Null))
			return null;
		if (left && right && l.Type != r.Type)
			throw new InvalidCastException($"Cannot implicitly convert type '{r.Type.Name}' to '{l.Type.Name}'.");
		if (binary == BinaryOperator.Add)
			return (a, b) => ReqqValue.FromReference(DynamicOperations.CombineDelegates((Delegate?)a.ToObject(), (Delegate?)b.ToObject()));
		return (a, b) => ReqqValue.FromReference(DynamicOperations.RemoveDelegate((Delegate?)a.ToObject(), (Delegate?)b.ToObject()));
	}

	/// <summary><c>not</c> on an enum: the complement of its number, as the enum again.</summary>
	Plan EnumNotPlan(Type enumType)
	{
		var underlying = Enum.GetUnderlyingType(enumType);
		var kind = NumericKinds.Of(underlying);
		var isChecked = this.isChecked;
		return (a, _) =>
		{
			var number = ReqqValue.FromObject(System.Convert.ChangeType(a.ToObject()!, underlying));
			var value = DynamicOperations.Unary(UnaryOperator.LogicalNot, number, isChecked);
			value = NumericConversions.Convert(value, value.Numeric, kind, isChecked: false);
			return ReqqValue.FromObject(Enum.ToObject(enumType, value.ToObject()!));
		};
	}

	/// <summary>What a lifted operator gives for a null operand, as <see cref="LiftedNull"/> says.</summary>
	static ReqqValue WhenNull(LiftedNull whenNull, bool leftNull, bool rightNull) => whenNull switch
	{
		LiftedNull.Equal => ReqqValue.From(leftNull && rightNull),
		LiftedNull.NotEqual => ReqqValue.From(leftNull != rightNull),
		LiftedNull.False => ReqqValue.From(false),
		_ => ReqqValue.Null,
	};

	// ── Conversions ─────────────────────────────────────────────────────────────────

	/// <summary>
	/// A conversion from a run-time type that has no predefined one to the site's type: one the type
	/// defines, or one the binder finds through the type the sandbox shows; else the
	/// <see cref="InvalidCastException"/> of a conversion from <c>dynamic</c>.
	/// </summary>
	Plan ResolveConversion(Type runtime)
	{
		var to = target!;
		var from = TypeSymbol.From(DynamicBinder.Visible(scope, runtime));
		if (Conversions.ClassifyImplicit(from, to, null) == ConversionKind.None)
		{
			var clrType = to.ClrType;
			if (shape == Shape.ExplicitConversion && Conversions.FindUserDefined(from, to, null, isExplicit: true, isChecked) is { } user
				&& Standard(from, user.Source) is { } before && Standard(TypeSymbol.From(user.Method.ReturnType), to) is { } after)
			{
				var invoker = MethodInvoker.Create(user.Method);
				if (clrType.IsValueType)
					return (value, _) => ReqqValue.FromObject(after(Call(invoker, before(value.ToObject()))));
				return (value, _) => ReqqValue.FromReference(after(Call(invoker, before(value.ToObject()))));
			}

			if (shape == Shape.ExplicitConversion)
				return (value, _) => throw new InvalidCastException($"Cannot convert type '{ReqqText.TypeName(value.RuntimeType!)}' to '{ReqqText.TypeName(clrType)}'.");
			return (value, _) => throw DynamicOperations.NotImplicit(value.RuntimeType!, clrType);
		}

		var convert = DynamicBinder.Converter(from, to, null);
		if (to.ClrType.IsValueType)
			return (value, _) => ReqqValue.FromObject(convert(value.ToObject()));
		return (value, _) => ReqqValue.FromReference(convert(value.ToObject()));

		// The standard conversion before or after a type's explicit operator (C# spec §10.5.5): an implicit one, one between
		// numbers or enums, or a reference to a type derived from its own; null when there is none.
		Func<object?, object?>? Standard(TypeSymbol source, TypeSymbol destination)
		{
			if (Conversions.ClassifyImplicit(source, destination, null) is not (ConversionKind.None or ConversionKind.UserDefined))
				return DynamicBinder.Converter(source, destination, null);
			var type = destination.ClrType;
			return Conversions.ClassifyExplicit(source, destination) switch
			{
				ConversionKind.None => null,
				ConversionKind.ExplicitReference => value => value is null || type.IsInstanceOfType(value) ? value
					: throw new InvalidCastException($"Cannot convert type '{ReqqText.TypeName(value.GetType())}' to '{ReqqText.TypeName(type)}'."),
				_ => value => DynamicOperations.TryConvertExplicitly(ReqqValue.FromObject(value), type, isChecked, out var converted) ? converted.ToObject()
					: throw new InvalidCastException($"Cannot convert type '{source.Name}' to '{destination.Name}'."),
			};
		}
	}

	// ── Calls ───────────────────────────────────────────────────────────────────────

	// An operator is a static method of one or two parameters: passed one by one, with no array.
	// An exception it throws reaches the script as itself, as from every other call.

	static object? Call(MethodInvoker invoker, object? x)
	{
		try
		{
			return invoker.Invoke(null, x);
		}
		catch (TargetInvocationException e) when (e.InnerException is { } inner)
		{
			ExceptionDispatchInfo.Throw(inner);
			throw;
		}
	}

	static object? Call(MethodInvoker invoker, object? x, object? y)
	{
		try
		{
			return invoker.Invoke(null, x, y);
		}
		catch (TargetInvocationException e) when (e.InnerException is { } inner)
		{
			ExceptionDispatchInfo.Throw(inner);
			throw;
		}
	}
}
