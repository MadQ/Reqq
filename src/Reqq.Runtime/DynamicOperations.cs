using System.Reflection;
using System.Runtime.CompilerServices;

namespace Reqq.Runtime;

/// <summary>
/// Operators and conversions on <c>dynamic</c> values, resolved on the types the values have when
/// the operation runs, with C#'s rules (numeric model §7), as C#'s run-time binder does for its
/// <c>dynamic</c>. Shared by both tiers.
/// </summary>
/// <remarks>
/// These are the predefined operators and conversions, resolved from the values' tags every time,
/// which costs less than a cache lookup. An operator or conversion whose run-time types define
/// their own is the site's (<see cref="DynamicSite"/>), which resolves it once per pair of types and
/// comes here for the rest.
/// </remarks>
public static class DynamicOperations
{
	/// <summary>
	/// A binary operator on two dynamic values. <see cref="BinaryOperator.LogicalAnd"/> and
	/// <see cref="BinaryOperator.LogicalOr"/> arrive here only when the left operand did not settle
	/// the result; they are then the plain <c>and</c> and <c>or</c> of whatever the operands are.
	/// </summary>
	public static ReqqValue Binary(BinaryOperator op, ReqqValue left, ReqqValue right, bool isChecked)
	{
		op = op switch
		{
			BinaryOperator.LogicalAnd => BinaryOperator.BitwiseAnd,
			BinaryOperator.LogicalOr => BinaryOperator.BitwiseOr,
			_ => op,
		};

		var lk = left.Numeric;
		var rk = right.Numeric;
		if (lk != NumericKind.None && rk != NumericKind.None)
		{
			if (op is BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight)
			{
				// As in C#: the value promotes on its own, the count converts to int.
				var shifted = NumericKinds.Promote(lk, lk, NumericKinds.Integral);
				if (shifted == NumericKind.None || (rk != NumericKind.Int32 && !NumericKinds.IsImplicit(rk, NumericKind.Int32)))
					throw NotDefined(op, left, right);
				return Arithmetic.Binary(op, NumericConversions.Convert(left, lk, shifted, isChecked),
					NumericConversions.Convert(right, rk, NumericKind.Int32, isChecked), shifted, isChecked);
			}

			var candidates = op is BinaryOperator.BitwiseAnd or BinaryOperator.BitwiseOr or BinaryOperator.Xor
				? NumericKinds.Integral
				: NumericKinds.Arithmetic;
			var kind = NumericKinds.Promote(lk, rk, candidates);
			if (kind == NumericKind.None)
				throw NotDefined(op, left, right);
			return Arithmetic.Binary(op, NumericConversions.Convert(left, lk, kind, isChecked),
				NumericConversions.Convert(right, rk, kind, isChecked), kind, isChecked);
		}

		if (ReferenceEquals(left.Tag, TypeTag.Boolean) && ReferenceEquals(right.Tag, TypeTag.Boolean))
		{
			var a = left.AsBoolean;
			var b = right.AsBoolean;
			return op switch
			{
				BinaryOperator.BitwiseAnd => ReqqValue.From(a & b),
				BinaryOperator.BitwiseOr => ReqqValue.From(a | b),
				BinaryOperator.Xor or BinaryOperator.NotEqual => ReqqValue.From(a != b),
				BinaryOperator.Equal => ReqqValue.From(a == b),
				_ => throw NotDefined(op, left, right),
			};
		}

		// A string against a string, or against a null: the null reads as "" (absence reads as empty,
		// language design §5), as the binder makes a null of a declared string read when both sides
		// are declared strings. Two nulls are left to AreEqual, which gives the same answer.
		var lo = left.ToObject();
		var ro = right.ToObject();

		// Two tuples compare element by element, each with Reqq's own '=', and stop at the first that
		// settles it, as the binder lowers '=' on two tuples whose types are static (language design §4).
		if (op is BinaryOperator.Equal or BinaryOperator.NotEqual && IsValueTuple(lo) && IsValueTuple(ro))
		{
			var lt = (ITuple)lo!;
			var rt = (ITuple)ro!;
			if (lt.Length != rt.Length)
				throw NotDefined(op, left, right);
			for (var i = 0; i < lt.Length; i++)
				if (!Binary(BinaryOperator.Equal, ReqqValue.FromObject(lt[i]), ReqqValue.FromObject(rt[i]), isChecked).AsBoolean)
					return ReqqValue.From(op == BinaryOperator.NotEqual);
			return ReqqValue.From(op == BinaryOperator.Equal);
		}

		if ((lo is string || ro is string) && (lo is string or null) && (ro is string or null))
		{
			// Ordinal, as Reqq compares strings (numeric model §5). '+' does not concatenate.
			var order = string.CompareOrdinal((string?)lo ?? "", (string?)ro ?? "");
			return op switch
			{
				BinaryOperator.Equal => ReqqValue.From(order == 0),
				BinaryOperator.NotEqual => ReqqValue.From(order != 0),
				BinaryOperator.Less => ReqqValue.From(order < 0),
				BinaryOperator.LessOrEqual => ReqqValue.From(order <= 0),
				BinaryOperator.Greater => ReqqValue.From(order > 0),
				BinaryOperator.GreaterOrEqual => ReqqValue.From(order >= 0),
				_ => throw NotDefined(op, left, right),
			};
		}

		if (op is BinaryOperator.Equal or BinaryOperator.NotEqual && AreEqual(left, right) is { } equal)
			return ReqqValue.From(op == BinaryOperator.Equal ? equal : !equal);

		throw NotDefined(op, left, right);
	}

	/// <summary>Whether <paramref name="value"/> is a <c>ValueTuple</c>, as Reqq's tuples are; <see cref="ITuple"/> alone could be any type's.</summary>
	static bool IsValueTuple(object? value) =>
		value is ITuple && value.GetType() is { IsGenericType: true } type && type.Namespace == "System" && type.Name.StartsWith("ValueTuple`", StringComparison.Ordinal);

	/// <summary>
	/// Whether each struct type <see cref="AreEqual"/> has met defines <c>==</c>; weak, so a host's types from a collectible
	/// <see cref="System.Runtime.Loader.AssemblyLoadContext"/> can still be unloaded.
	/// </summary>
	static readonly ConditionalWeakTable<Type, StrongBox<bool>> Equatable = new();

	/// <summary>
	/// <c>=</c> on values of types without a numeric, <c>bool</c> or string comparison: null equals
	/// only null; two references compare by reference (C#'s <c>object</c> equality); two values of one
	/// value type that defines <c>==</c> (an enum, or one whose operator the sandbox hides) by value;
	/// <see langword="null"/> when C# has no <c>==</c> for the two types, as for a struct that defines
	/// none (<c>KeyValuePair</c>), which C#'s run-time binder refuses too (.NET interop §2, decided
	/// 2026-12-19; before, such structs were compared with <c>Equals</c>).
	/// </summary>
	static bool? AreEqual(ReqqValue left, ReqqValue right)
	{
		if (left.IsNull || right.IsNull)
			return left.IsNull && right.IsNull;

		var a = left.ToObject()!;
		var b = right.ToObject()!;
		// Half has no NumericKind, so it reaches here; its == is IEEE (NaN is not NaN), Equals is not.
		if (a is Half ha && b is Half hb)
			return ha == hb;

		var ta = a.GetType();
		var tb = b.GetType();
		if (ta == tb)
			return !ta.IsValueType ? ReferenceEquals(a, b) : HasEquality(ta) ? a.Equals(b) : null;
		if (!ta.IsValueType && !tb.IsValueType && (ta.IsAssignableFrom(tb) || tb.IsAssignableFrom(ta)))
			return ReferenceEquals(a, b);
		return null;

		// Once per type: the reflection allocates, and this runs at every = of two such structs.
		static bool HasEquality(Type type) => Equatable.GetValue(type, static t => new StrongBox<bool>(FindEquality(t))).Value;

		// An enum's == is C#'s own; another struct's is an op_Equality that takes two of it, by value or 'in', or its
		// nullable form, which C# lifts two values to.
		static bool FindEquality(Type type)
		{
			if (type.IsEnum)
				return true;
			foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
				if (method.Name == "op_Equality" && method.GetParameters() is [var l, var r] && Takes(l) && Takes(r))
					return true;
			return false;

			bool Takes(ParameterInfo parameter)
			{
				var held = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
				return held == type || Nullable.GetUnderlyingType(held) == type;
			}
		}
	}

	/// <summary>A unary operator on a dynamic value: <c>not</c> is logical on a <c>bool</c>, the complement on an integer.</summary>
	public static ReqqValue Unary(UnaryOperator op, ReqqValue operand, bool isChecked)
	{
		var k = operand.Numeric;
		if (op is UnaryOperator.LogicalNot or UnaryOperator.Complement)
		{
			if (ReferenceEquals(operand.Tag, TypeTag.Boolean))
				return ReqqValue.From(!operand.AsBoolean);
			var integral = k == NumericKind.None ? NumericKind.None : NumericKinds.Promote(k, k, NumericKinds.Integral);
			if (integral == NumericKind.None)
				throw ReqqErrors.OperatorNotDefined("not", ReqqText.TypeName(operand.RuntimeType));
			return Arithmetic.Unary(UnaryOperator.Complement, NumericConversions.Convert(operand, k, integral, isChecked), integral, isChecked);
		}

		var kind = k == NumericKind.None ? NumericKind.None
			: NumericKinds.Promote(k, k, op == UnaryOperator.Negate ? NumericKinds.Negatable : NumericKinds.Arithmetic);
		if (kind == NumericKind.None)
			throw ReqqErrors.OperatorNotDefined(OperatorSpelling.Of(op), ReqqText.TypeName(operand.RuntimeType));
		return Arithmetic.Unary(op, NumericConversions.Convert(operand, k, kind, isChecked), kind, isChecked);
	}

	/// <summary>
	/// A dynamic value converted implicitly to <paramref name="target"/>, as C# converts a
	/// <c>dynamic</c>, by a predefined conversion of its run-time type, or
	/// <see cref="InvalidCastException"/>. A reference type's value comes back as the reference
	/// (see <see cref="ReqqValue"/>). The conversions a type defines are its site's
	/// (<see cref="DynamicSite.Convert"/>), which tries this first.
	/// </summary>
	public static ReqqValue ConvertTo(ReqqValue value, Type target) =>
		TryConvertTo(value, target, out var result) ? result : throw NotImplicit(value.RuntimeType!, target);

	/// <summary>
	/// <see cref="ConvertTo"/> without the exception for a value whose run-time type has no
	/// predefined implicit conversion to <paramref name="target"/>: <see langword="false"/>, so a
	/// conversion the type defines can be looked for. A null is converted or thrown for here: no
	/// conversion a type defines makes a null into a value type.
	/// </summary>
	/// <exception cref="InvalidCastException">A null converted to a value type that is not a <c>T?</c>.</exception>
	public static bool TryConvertTo(ReqqValue value, Type target, out ReqqValue result)
	{
		result = value;
		if (target == typeof(object))
		{
			result = ReqqValue.FromReference(value.ToObject());
			return true;
		}

		var underlying = Nullable.GetUnderlyingType(target);
		if (value.IsNull)
		{
			if (!target.IsValueType || underlying is not null)
				return true;
			throw new InvalidCastException($"Cannot convert null to '{ReqqText.TypeName(target)}' because it is a non-nullable value type.");
		}

		underlying ??= target;
		var type = value.RuntimeType!;
		if (type == underlying)
		{
			if (!underlying.IsValueType)
				result = ReqqValue.FromReference(value.ToObject());
			return true;
		}

		var from = value.Numeric;
		var to = NumericKinds.Of(underlying);
		if (NumericKinds.IsImplicit(from, to))
		{
			result = NumericConversions.Convert(value, from, to, isChecked: true);
			return true;
		}

		if (!underlying.IsValueType && underlying.IsInstanceOfType(value.ToObject()))
		{
			result = ReqqValue.FromReference(value.ToObject());
			return true;
		}

		return false;
	}

	/// <summary>
	/// C#'s explicit numeric and enumeration conversions (C# spec §10.3.2, §10.3.3) of a <c>dynamic</c>
	/// value's run-time type to <paramref name="target"/>, a number or an enum or a nullable one, for
	/// <c>byte(d)</c>: checked as <paramref name="isChecked"/> says, so with <c>#checked off</c> an int of
	/// 300 is 44, as a static <c>byte(x)</c> gives. <see langword="false"/> for a value of no number or
	/// enum type, or a target that is neither. Called after <see cref="TryConvertTo"/>, which has taken
	/// the null and every implicit conversion.
	/// </summary>
	public static bool TryConvertExplicitly(ReqqValue value, Type target, bool isChecked, out ReqqValue result)
	{
		result = value;
		if (value.IsNull)
			return false;
		var underlying = Nullable.GetUnderlyingType(target) ?? target;
		var to = NumericKinds.Of(underlying.IsEnum ? Enum.GetUnderlyingType(underlying) : underlying);
		var from = value.Numeric;
		if (value.ToObject() is Enum e)
		{
			var number = Enum.GetUnderlyingType(e.GetType());
			from = NumericKinds.Of(number);
			value = ReqqValue.FromObject(System.Convert.ChangeType(e, number, System.Globalization.CultureInfo.InvariantCulture));
		}
		if (from == NumericKind.None || to == NumericKind.None)
			return false;

		var converted = NumericConversions.Convert(value, from, to, isChecked);
		result = underlying.IsEnum ? ReqqValue.FromObject(Enum.ToObject(underlying, converted.ToObject()!)) : converted;
		return true;
	}

	/// <summary>
	/// <see cref="Delegate.Combine(Delegate, Delegate)"/> for Reqq's <c>+</c> on delegates, on both
	/// tiers, with the <see cref="InvalidCastException"/> of a failed conversion when the two are
	/// of different types. The binder refuses two static types that differ (RQ0102), but a delegate
	/// held through variance (an <c>Action of object</c> in an <c>Action of string</c>) gets past
	/// it, and Combine would then throw an <see cref="ArgumentException"/> that names neither.
	/// </summary>
	public static Delegate? CombineDelegates(Delegate? left, Delegate? right) =>
		Delegate.Combine(OfOneType(left, right), right);

	/// <summary><see cref="Delegate.Remove"/> for Reqq's <c>-</c> on delegates, checked as <see cref="CombineDelegates"/> is.</summary>
	public static Delegate? RemoveDelegate(Delegate? left, Delegate? right) =>
		Delegate.Remove(OfOneType(left, right), right);

	static Delegate? OfOneType(Delegate? left, Delegate? right) =>
		left is not null && right is not null && left.GetType() != right.GetType() ? throw NotImplicit(right.GetType(), left.GetType()) : left;

	/// <summary>The error for a value of type <paramref name="from"/> that does not convert implicitly to <paramref name="to"/>.</summary>
	public static InvalidCastException NotImplicit(Type from, Type to) =>
		new($"Cannot implicitly convert type '{ReqqText.TypeName(from)}' to '{ReqqText.TypeName(to)}'.");

	/// <summary>
	/// Whether C#'s predefined operators are the only ones for <paramref name="value"/>: null, a
	/// number, a <c>bool</c> or a string. An operator whose operands are all such is
	/// <see cref="Binary"/> or <see cref="Unary"/> directly; any other run-time type (<c>Half</c>
	/// among them, whose operators are its own) is resolved by the site.
	/// </summary>
	public static bool IsPredefined(ReqqValue value) =>
		value.Numeric != NumericKind.None || value.IsNull || ReferenceEquals(value.Tag, TypeTag.Boolean) || (value.Tag is null && value.AsReference is string);

	/// <summary>
	/// Whether the left side of a dynamic <c>and</c> (<paramref name="isAnd"/>) or <c>or</c> settles the
	/// result without the right side: a <c>bool</c> that is false for <c>and</c>, true for <c>or</c>.
	/// </summary>
	public static bool Settles(ReqqValue left, bool isAnd) => ReferenceEquals(left.Tag, TypeTag.Boolean) && left.AsBoolean != isAnd;

	/// <summary>
	/// The items of <c>do x over items</c> when <c>items</c> is <c>dynamic</c>: a string's characters, or
	/// what any other <see cref="System.Collections.IEnumerable"/> gives, as dynamic values; none for
	/// null. Anything else is <see cref="InvalidCastException"/>. Disposing the enumerator of the
	/// result disposes the collection's own, as C#'s <c>foreach</c> does.
	/// </summary>
	public static IEnumerable<ReqqValue> Elements(ReqqValue collection) => collection.ToObject() switch
	{
		null => [],
		string text => Characters(text),
		System.Collections.IEnumerable items => Items(items),
		var other => throw NotACollection(other),
	};

	static IEnumerable<ReqqValue> Characters(string text)
	{
		foreach (var c in text)
			yield return ReqqValue.From(c);
	}

	static IEnumerable<ReqqValue> Items(System.Collections.IEnumerable items)
	{
		foreach (var item in items)
			yield return ReqqValue.FromObject(item);
	}

	/// <summary>
	/// <paramref name="value"/> when a call of it can mean something: a delegate, an object with a public <c>Invoke</c>, or one that
	/// answers for itself; else null. What a call of a <c>dynamic</c> variable asks where a procedure has its name (.NET interop §2).
	/// </summary>
	public static object? IfCallable(object? value) =>
		value is Delegate or System.Dynamic.IDynamicMetaObjectProvider
		|| value is not null && Array.Exists(value.GetType().GetMethods(), method => method is { Name: "Invoke", IsStatic: false })
			? value : null;

	/// <summary>
	/// <c>a is same as b</c> where a side's type is known only as it runs (numeric model §5, <i>Same object</i>): C#'s
	/// <see cref="object.ReferenceEquals"/>, but a value type or a string is RQ1018, as neither has an identity to compare: the
	/// answer would depend on boxing, or on interning (a literal is interned, a computed string not).
	/// </summary>
	public static bool SameObject(object? left, object? right)
	{
		if (left is ValueType or string)
			throw ReqqErrors.NoIdentity(left.GetType());
		if (right is ValueType or string)
			throw ReqqErrors.NoIdentity(right.GetType());
		return ReferenceEquals(left, right);
	}

	/// <summary>
	/// Whether <paramref name="value"/>, whose type is known only as it runs, is of a kind that can be compared with
	/// <paramref name="constant"/>, which an <c>is</c> pattern names (language design §6): the same type, or two numbers that have a
	/// type in common, as for <c>=</c>. A value of another kind is not that constant, where <c>=</c> has no answer (RQ1002).
	/// Null counts beside a string, as it reads as <c>""</c>.
	/// </summary>
	public static bool IsComparable(object? value, object constant)
	{
		if (value is null)
			return constant is string;
		if (value.GetType() == constant.GetType())
			return true;
		var (a, b) = (ReqqValue.FromObject(value).Numeric, ReqqValue.FromObject(constant).Numeric);
		return a != NumericKind.None && b != NumericKind.None && NumericKinds.Promote(a, b, NumericKinds.Arithmetic) != NumericKind.None;
	}

	/// <summary>The error for <c>do x over</c> a dynamic value that is not a collection.</summary>
	public static InvalidCastException NotACollection(object value) =>
		new($"Cannot loop 'over' a {ReqqText.TypeName(value.GetType())}: it is not a collection.");

	static ReqqException NotDefined(BinaryOperator op, ReqqValue left, ReqqValue right) =>
		ReqqErrors.OperatorNotDefined(OperatorSpelling.Of(op), $"{ReqqText.TypeName(left.RuntimeType)} and {ReqqText.TypeName(right.RuntimeType)}");
}
