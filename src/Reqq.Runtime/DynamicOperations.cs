namespace Reqq.Runtime;

/// <summary>
/// Operators and conversions on <c>dynamic</c> values, resolved on the types the values have when
/// the operation runs, with C#'s rules (numeric model §7), as C#'s run-time binder does for its
/// <c>dynamic</c>. Shared by both tiers.
/// </summary>
/// <remarks>
/// Slice 1 resolves each operation every time. The call-site caches the design asks for (keyed by
/// the pair of tags an operation has seen) come with the performance work, measured.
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

	/// <summary>
	/// <c>=</c> on values of types without a numeric, <c>bool</c> or string comparison: null equals
	/// only null; two values of one value type compare by value, two references by reference (C#'s
	/// <c>object</c> equality); <see langword="null"/> when C# has no <c>==</c> for the two types.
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
			return ta.IsValueType ? a.Equals(b) : ReferenceEquals(a, b);
		if (!ta.IsValueType && !tb.IsValueType && (ta.IsAssignableFrom(tb) || tb.IsAssignableFrom(ta)))
			return ReferenceEquals(a, b);
		return null;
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
				throw ReqqException.OperatorNotDefined("not", ReqqText.TypeName(operand.RuntimeType));
			return Arithmetic.Unary(UnaryOperator.Complement, NumericConversions.Convert(operand, k, integral, isChecked), integral, isChecked);
		}

		var kind = k == NumericKind.None ? NumericKind.None
			: NumericKinds.Promote(k, k, op == UnaryOperator.Negate ? NumericKinds.Negatable : NumericKinds.Arithmetic);
		if (kind == NumericKind.None)
			throw ReqqException.OperatorNotDefined(OperatorSpelling.Of(op), ReqqText.TypeName(operand.RuntimeType));
		return Arithmetic.Unary(op, NumericConversions.Convert(operand, k, kind, isChecked), kind, isChecked);
	}

	/// <summary>
	/// A dynamic value converted implicitly to <paramref name="target"/>, as C# converts a
	/// <c>dynamic</c>: the conversion of its run-time type, or <see cref="InvalidCastException"/>.
	/// A reference type's value comes back as the reference (see <see cref="ReqqValue"/>).
	/// </summary>
	public static ReqqValue ConvertTo(ReqqValue value, Type target)
	{
		if (target == typeof(object))
			return ReqqValue.FromReference(value.ToObject());

		var underlying = Nullable.GetUnderlyingType(target);
		if (value.IsNull)
		{
			if (!target.IsValueType || underlying is not null)
				return ReqqValue.Null;
			throw new InvalidCastException($"Cannot convert null to '{ReqqText.TypeName(target)}' because it is a non-nullable value type.");
		}

		underlying ??= target;
		var type = value.RuntimeType!;
		if (type == underlying)
			return underlying.IsValueType ? value : ReqqValue.FromReference(value.ToObject());

		var from = value.Numeric;
		var to = NumericKinds.Of(underlying);
		if (NumericKinds.IsImplicit(from, to))
			return NumericConversions.Convert(value, from, to, isChecked: true);
		if (!underlying.IsValueType && underlying.IsInstanceOfType(value.ToObject()))
			return ReqqValue.FromReference(value.ToObject());

		throw new InvalidCastException($"Cannot implicitly convert type '{ReqqText.TypeName(type)}' to '{ReqqText.TypeName(target)}'.");
	}

	/// <summary>A condition of type <c>dynamic</c> (a loop's test on a dynamic control variable): it must be a <c>bool</c> when it runs.</summary>
	public static bool IsTrue(ReqqValue condition) => ConvertTo(condition, typeof(bool)).AsBoolean;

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

	/// <summary>The error for <c>do x over</c> a dynamic value that is not a collection.</summary>
	public static InvalidCastException NotACollection(object value) =>
		new($"Cannot loop 'over' a {ReqqText.TypeName(value.GetType())}: it is not a collection.");

	static ReqqException NotDefined(BinaryOperator op, ReqqValue left, ReqqValue right) =>
		ReqqException.OperatorNotDefined(OperatorSpelling.Of(op), $"{ReqqText.TypeName(left.RuntimeType)} and {ReqqText.TypeName(right.RuntimeType)}");
}
