using System.Collections.Concurrent;
using System.Reflection;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>Which conversions exist between two types: C#'s rules, for the types this slice binds.</summary>
public static class Conversions
{
	/// <summary>Whether C# converts <paramref name="from"/> to <paramref name="to"/> implicitly.</summary>
	public static bool IsImplicitNumeric(NumericKind from, NumericKind to) => NumericKinds.IsImplicit(from, to);

	/// <summary>
	/// The implicit conversion from <paramref name="from"/> to <paramref name="to"/>, or
	/// <see cref="ConversionKind.None"/>. <paramref name="constant"/> is the value when the
	/// expression is a constant, for the constant conversions (<c>b as byte = 1</c>).
	/// </summary>
	public static ConversionKind ClassifyImplicit(TypeSymbol from, TypeSymbol to, BoundLiteral? constant = null)
	{
		var standard = ClassifyStandardImplicit(from, to, constant);
		if (standard != ConversionKind.None)
			return standard;
		if (IsTupleConversion(from, to))
			return ConversionKind.ImplicitTuple;
		return FindUserDefined(from, to, constant, isExplicit: false, isChecked: false) is not null ? ConversionKind.UserDefined : ConversionKind.None;
	}

	/// <summary>
	/// C#'s implicit tuple conversion (language design §4): a tuple type to another of as many elements,
	/// each converting implicitly, or to a nullable one. Not from a nullable tuple type, which would need
	/// its null carried through.
	/// </summary>
	static bool IsTupleConversion(TypeSymbol from, TypeSymbol to)
	{
		if (to.IsNullableValue && !from.IsNullableValue)
			to = to.WithoutNullable;
		if (from.Kind != TypeKind.Clr || to.Kind != TypeKind.Clr || !Tuples.IsTuple(from.ClrType) || !Tuples.IsTuple(to.ClrType))
			return false;
		var sources = Tuples.ElementTypes(from.ClrType);
		var targets = Tuples.ElementTypes(to.ClrType);
		if (sources.Count != targets.Count)
			return false;
		for (var i = 0; i < sources.Count; i++)
			if (ClassifyImplicit(TypeSymbol.From(sources[i]), TypeSymbol.From(targets[i])) == ConversionKind.None)
				return false;
		return true;
	}

	/// <summary>C#'s standard implicit conversions (C# spec §10.4.2): every implicit conversion but a user-defined one.</summary>
	static ConversionKind ClassifyStandardImplicit(TypeSymbol from, TypeSymbol to, BoundLiteral? constant)
	{
		if (ReferenceEquals(from, to) || from.Kind == TypeKind.Error || to.Kind == TypeKind.Error)
			return ConversionKind.Identity;
		if (from.Kind == TypeKind.Void || to.Kind is TypeKind.Void or TypeKind.Null)
			return ConversionKind.None;
		if (from.Kind == TypeKind.Null)
			return to.CanBeNull ? ConversionKind.NullLiteral : ConversionKind.None;
		if (to.Kind == TypeKind.Dynamic)
			return ConversionKind.ToDynamic;
		if (from.Kind == TypeKind.Dynamic)
			return ConversionKind.FromDynamic;
		if (to.ClrType == typeof(object))
			return ConversionKind.ToObject;
		if (IsReferenceOrBoxing(from, to) is var reference and not ConversionKind.None)
			return reference;

		if (IsImplicitNumeric(from.Numeric, to.Numeric))
			return ConversionKind.ImplicitNumeric;
		if (constant is not null && IsConstantConversion(constant.Value, to.Numeric))
			return ConversionKind.ImplicitConstant;
		if (constant is not null && IsEnum(to) && IsZero(constant.Value))
			return ConversionKind.ImplicitConstant;

		if (to.IsNullableValue)
		{
			var underlying = to.WithoutNullable;
			var source = from.WithoutNullable;
			if (ReferenceEquals(source, underlying) || IsImplicitNumeric(source.Numeric, underlying.Numeric)
				|| (!from.IsNullableValue && constant is not null && IsConstantConversion(constant.Value, underlying.Numeric)))
				return ConversionKind.ImplicitNullable;
		}

		return ConversionKind.None;
	}

	/// <summary>
	/// The explicit conversion C# allows where there is no implicit one: numeric to numeric, and
	/// <c>T?</c> to <c>T</c>. <see cref="ConversionKind.None"/> otherwise.
	/// </summary>
	public static ConversionKind ClassifyExplicit(TypeSymbol from, TypeSymbol to)
	{
		if (from.IsNumeric && to.IsNumeric)
			return ConversionKind.ExplicitNumeric;
		if (from.IsNullableValue && ReferenceEquals(from.WithoutNullable, to))
			return ConversionKind.ExplicitNullable;
		if (IsEnumConversion(from.WithoutNullable, to.WithoutNullable) && (to.IsNullableValue || !from.IsNullableValue))
			return ConversionKind.ExplicitEnum;
		if (from.Kind != TypeKind.Clr || to.Kind != TypeKind.Clr || from.ClrType.IsValueType)
			return ConversionKind.None;

		var source = from.ClrType;
		var target = to.WithoutNullable.ClrType;
		if (target.IsValueType)
			return source.IsAssignableFrom(target) && !target.IsByRefLike ? ConversionKind.Unboxing : ConversionKind.None;

		// C#'s explicit reference conversions: to a derived type, or across an interface a class
		// could still implement (a sealed class that does not is the one case left out).
		if (source.IsAssignableFrom(target)
			|| (target.IsInterface && (source.IsInterface || !source.IsSealed))
			|| (source.IsInterface && (!target.IsSealed || source.IsAssignableFrom(target))))
			return ConversionKind.ExplicitReference;
		return ConversionKind.None;

		// C#'s explicit enumeration conversions: a number or an enum to an enum, an enum to a number.
		static bool IsEnumConversion(TypeSymbol from, TypeSymbol to) =>
			(IsEnum(from) || IsEnum(to)) && (IsEnum(from) || from.IsNumeric) && (IsEnum(to) || to.IsNumeric);
	}

	/// <summary>Whether <paramref name="type"/> is an enum (not a nullable one).</summary>
	public static bool IsEnum(TypeSymbol type) => type.Kind == TypeKind.Clr && type.ClrType.IsEnum;

	/// <summary>The numeric type an enum is stored as: <c>int</c> for most.</summary>
	public static TypeSymbol UnderlyingOf(TypeSymbol enumType) => TypeSymbol.From(Enum.GetUnderlyingType(enumType.ClrType));

	/// <summary>Whether <paramref name="value"/> is an integer constant zero, which C# converts to any enum implicitly.</summary>
	static bool IsZero(object? value) => value is int or long or uint or ulong or short or ushort or byte or sbyte && System.Convert.ToDecimal(value) == 0;

	/// <summary>Whether a constant converted by an explicit conversion of this kind folds to a constant of the target type.</summary>
	public static bool FoldsExplicitly(ConversionKind kind) => kind is ConversionKind.ExplicitNumeric or ConversionKind.ExplicitEnum;

	/// <summary>
	/// C#'s implicit reference conversions (to a base class or an implemented interface, variance and
	/// array covariance included) and boxing conversions (a value type to an interface it implements).
	/// A nullable value type is left out: it boxes as its value, which needs a conversion of its own.
	/// </summary>
	static ConversionKind IsReferenceOrBoxing(TypeSymbol from, TypeSymbol to)
	{
		if (from.Kind != TypeKind.Clr || to.Kind != TypeKind.Clr || to.ClrType.IsValueType || from.IsNullableValue)
			return ConversionKind.None;
		if (!to.ClrType.IsAssignableFrom(from.ClrType))
			return ConversionKind.None;
		// The runtime lets int[] pass as uint[]; C# does not: arrays of value types convert only to themselves.
		if (from.ClrType.IsArray && to.ClrType.IsArray && from.ClrType.GetElementType()!.IsValueType)
			return ConversionKind.None;
		return from.ClrType.IsValueType ? ConversionKind.Boxing : ConversionKind.ImplicitReference;
	}

	/// <summary>
	/// A user-defined conversion: the operator, and the types it converts from and to, which a
	/// standard conversion reaches before and leaves after. <see cref="Lifted"/> when the operator
	/// is used in its lifted form, from and to the nullable forms of its types.
	/// </summary>
	public readonly record struct UserConversion(MethodInfo Method, TypeSymbol Source, TypeSymbol Target, bool Lifted);

	static readonly ConcurrentDictionary<(TypeSymbol, TypeSymbol, bool, bool), UserConversion?> userConversions = new();

	/// <summary>
	/// The user-defined conversion from <paramref name="from"/> to <paramref name="to"/>, by C#'s
	/// algorithm (C# spec §10.5.4, implicit, and §10.5.5, explicit): the operators of both types
	/// and their base classes that convert between types the two reach by standard conversions,
	/// the most specific source and target among them, and the one operator between those.
	/// <see langword="null"/> when there is none, or no single most specific one.
	/// </summary>
	/// <remarks>
	/// To a nullable type, from a type that is not nullable, the conversion is the one to the
	/// underlying type, then the nullable conversion; between two nullable types it is the lifted
	/// form of the one between their underlying types. That is how Roslyn reads the spec, which
	/// taken literally finds nothing for <c>b as BigInteger? = 5</c>.
	/// </remarks>
	public static UserConversion? FindUserDefined(TypeSymbol from, TypeSymbol to, BoundLiteral? constant, bool isExplicit, bool isChecked)
	{
		if (from.Kind != TypeKind.Clr || to.Kind != TypeKind.Clr || from.ClrType == typeof(object) || to.ClrType == typeof(object))
			return null;
		// A constant matters only where a constant conversion reaches the operator's source (an int literal to a byte operand,
		// a long one to ulong, a zero of any integer type to an enum): only those can, and any other shares the cached answer.
		if (constant is not null && (from.Numeric is NumericKind.Int32 or NumericKind.Int64 || IsZero(constant.Value)))
			return Find(from, to, constant, isExplicit, isChecked);
		return userConversions.GetOrAdd((from, to, isExplicit, isChecked), static key => Find(key.Item1, key.Item2, null, key.Item3, key.Item4));

		static UserConversion? Find(TypeSymbol from, TypeSymbol to, BoundLiteral? constant, bool isExplicit, bool isChecked)
		{
			if (from.IsNullableValue && to.IsNullableValue)
			{
				return Specific(from.WithoutNullable, to.WithoutNullable, null, isExplicit, isChecked) is { } inner
					&& IsPlainValueType(inner.Method.ReturnType) && IsPlainValueType(inner.Source.ClrType)
					? inner with { Source = TypeSymbol.NullableOf(inner.Source), Target = TypeSymbol.NullableOf(inner.Target), Lifted = true }
					: null;
			}

			return Specific(from, to.IsNullableValue ? to.WithoutNullable : to, constant, isExplicit, isChecked);
		}

		static bool IsPlainValueType(Type type) => type.IsValueType && Nullable.GetUnderlyingType(type) is null;
	}

	/// <summary>The most specific user-defined conversion operator from <paramref name="from"/> to <paramref name="to"/>, or <see langword="null"/>.</summary>
	static UserConversion? Specific(TypeSymbol from, TypeSymbol to, BoundLiteral? constant, bool isExplicit, bool isChecked)
	{
		// The types of a nullable's underlying type (C# spec §10.5.5's S0 and T0), never Nullable<T>'s own operators.
		var types = new List<Type>();
		AddWithBases(types, from.WithoutNullable.ClrType);
		AddWithBases(types, to.WithoutNullable.ClrType);

		// The operators of those types that convert from a type the source reaches (or, explicitly, one that reaches the source) to a type that reaches the target (or the other way).
		var operators = new List<(MethodInfo Method, TypeSymbol Source, TypeSymbol Target)>();
		foreach (var type in types)
		{
			var declared = ConversionOperators(type);
			foreach (var method in declared)
			{
				var parameter = method.GetParameters()[0];
				var explicitName = method.Name is "op_Explicit" or "op_CheckedExplicit";
				if (method.Name is not "op_Implicit" && !(isExplicit && explicitName))
					continue;
				if (method.Name == "op_Explicit" && isChecked && declared.Any(c => c.Name == "op_CheckedExplicit" && c.ReturnType == method.ReturnType && c.GetParameters()[0].ParameterType == parameter.ParameterType))
					continue;
				if (method.Name == "op_CheckedExplicit" && !isChecked)
					continue;
				// An 'in' parameter takes the value as a plain one does (§2, 'ref' and 'out' arguments); its type is the one converted from.
				var parameterType = BodyBinder.IsReadOnlyReference(parameter) ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
				if (!IsHoldable(parameterType) || !IsHoldable(method.ReturnType))
					continue;

				var source = TypeSymbol.From(parameterType);
				var target = TypeSymbol.From(method.ReturnType);
				var sourceFits = Encompasses(source, from, constant) || (isExplicit && Encompasses(from, source, null));
				var targetFits = Encompasses(to, target, null) || (isExplicit && Encompasses(target, to, null));
				if (sourceFits && targetFits && !operators.Any(o => o.Method == method))
					operators.Add((method, source, target));
			}
		}

		if (operators.Count == 0)
			return null;

		var sx = operators.Any(o => ReferenceEquals(o.Source, from))
			? from
			: isExplicit && operators.Where(o => Encompasses(o.Source, from, constant)).Select(o => o.Source).ToArray() is { Length: > 0 } reached
				? MostEncompassed(reached)
				: isExplicit ? MostEncompassing(operators.Select(o => o.Source).ToArray()) : MostEncompassed(operators.Select(o => o.Source).ToArray());
		var tx = operators.Any(o => ReferenceEquals(o.Target, to))
			? to
			: isExplicit && operators.Where(o => Encompasses(to, o.Target, null)).Select(o => o.Target).ToArray() is { Length: > 0 } reaching
				? MostEncompassing(reaching)
				: isExplicit ? MostEncompassed(operators.Select(o => o.Target).ToArray()) : MostEncompassing(operators.Select(o => o.Target).ToArray());
		if (sx is null || tx is null)
			return null;

		UserConversion? found = null;
		foreach (var (method, source, target) in operators)
		{
			if (!ReferenceEquals(source, sx) || !ReferenceEquals(target, tx))
				continue;
			if (found is not null)
				return null;
			found = new UserConversion(method, source, target, false);
		}

		return found;

		static void AddWithBases(List<Type> types, Type type)
		{
			if (type.IsInterface)
				return;
			for (var t = type; t is not null && t != typeof(object) && t != typeof(ValueType); t = t.IsValueType ? null : t.BaseType)
				if (!types.Contains(t))
					types.Add(t);
		}

		static bool IsHoldable(Type type) => !type.IsByRefLike && !type.IsPointer && !type.IsByRef && !type.IsFunctionPointer;
	}

	static readonly ConcurrentDictionary<Type, MethodInfo[]> conversionOperators = new();

	/// <summary>
	/// The conversion operators <paramref name="type"/> declares, looked up once per type: overload
	/// resolution asks for a user-defined conversion for every candidate that a standard one does not
	/// fit, mostly of types that have none.
	/// </summary>
	static MethodInfo[] ConversionOperators(Type type) => conversionOperators.GetOrAdd(type, static t =>
		[.. t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
			.Where(m => m.IsSpecialName && m.Name is "op_Implicit" or "op_Explicit" or "op_CheckedExplicit" && m.GetParameters().Length == 1)]);

	/// <summary>Whether <paramref name="outer"/> encompasses <paramref name="inner"/>: a standard implicit conversion takes <paramref name="inner"/> (or the constant) to it.</summary>
	static bool Encompasses(TypeSymbol outer, TypeSymbol inner, BoundLiteral? constant) =>
		ClassifyStandardImplicit(inner, outer, constant) != ConversionKind.None;

	/// <summary>The one type every other of <paramref name="types"/> encompasses, or <see langword="null"/>.</summary>
	static TypeSymbol? MostEncompassed(TypeSymbol[] types)
	{
		TypeSymbol? result = null;
		foreach (var candidate in types.Distinct())
		{
			if (!types.All(t => Encompasses(t, candidate, null)))
				continue;
			if (result is not null)
				return null;
			result = candidate;
		}

		return result;
	}

	/// <summary>The one type of <paramref name="types"/> that encompasses every other, or <see langword="null"/>.</summary>
	static TypeSymbol? MostEncompassing(TypeSymbol[] types)
	{
		TypeSymbol? result = null;
		foreach (var candidate in types.Distinct())
		{
			if (!types.All(t => Encompasses(candidate, t, null)))
				continue;
			if (result is not null)
				return null;
			result = candidate;
		}

		return result;
	}

	/// <summary>C#'s implicit constant conversions: an <c>int</c> constant to a smaller or unsigned integer type it fits, a <c>long</c> one to <c>ulong</c>.</summary>
	static bool IsConstantConversion(object? value, NumericKind to) => value switch
	{
		int i => to switch
		{
			NumericKind.SByte => i is >= sbyte.MinValue and <= sbyte.MaxValue,
			NumericKind.Byte => i is >= byte.MinValue and <= byte.MaxValue,
			NumericKind.Int16 => i is >= short.MinValue and <= short.MaxValue,
			NumericKind.UInt16 => i is >= ushort.MinValue and <= ushort.MaxValue,
			NumericKind.UInt32 or NumericKind.UInt64 or NumericKind.NUInt => i >= 0,
			_ => false,
		},
		long l => to == NumericKind.UInt64 && l >= 0,
		_ => false,
	};
}
