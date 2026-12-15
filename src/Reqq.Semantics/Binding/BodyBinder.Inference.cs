using System.Reflection;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

// Type inference for generic methods (.NET interop §2, Generic methods): C#'s (C# spec §12.6.3),
// for the arguments Reqq has. A value with a type gives a lower bound; a lambda gives exact bounds
// from the parameter types it declares, and, once its delegate type's parameter types are fixed,
// a lower bound from the return type its body infers; a method group does the same through
// overload resolution. Null says nothing, as in C#.
sealed partial class BodyBinder
{
	/// <summary>Why a generic method could not be made for some arguments.</summary>
	internal enum InferenceFailure : byte
	{
		/// <summary>It could.</summary>
		None,

		/// <summary>The arguments do not say what each type argument is.</summary>
		CannotInfer,

		/// <summary>The type arguments break a constraint of the method.</summary>
		Constraint,
	}

	/// <summary>
	/// <paramref name="definition"/> made with the type arguments inferred from
	/// <paramref name="arguments"/>, which go to the parameters of <paramref name="parameterTypes"/>
	/// (an element type for each argument in a <c>params</c> array); null when the arguments do not
	/// say what each one is, or what they say breaks a constraint.
	/// </summary>
	internal static MethodInfo? InferTypeArguments(MethodInfo definition, Type[] parameterTypes, List<BoundExpression> arguments, out InferenceFailure failure, out string? why)
	{
		why = null;
		if (new TypeInference(definition.GetGenericArguments(), parameterTypes, arguments).Run() is not { } types)
		{
			failure = InferenceFailure.CannotInfer;
			return null;
		}

		return MakeGeneric(definition, types, out failure, out why);
	}

	/// <summary>
	/// The type arguments of <paramref name="definition"/> that <paramref name="arguments"/> say, each
	/// null that they do not: all of them when inference succeeds. A call no candidate takes is judged
	/// with these, to give its lambdas their parameter types (#8): a lambda whose body has errors says
	/// nothing of its result, but what the other arguments fix is known.
	/// </summary>
	internal static Type?[] InferWhatItCan(MethodInfo definition, Type[] parameterTypes, List<BoundExpression> arguments)
	{
		var inference = new TypeInference(definition.GetGenericArguments(), parameterTypes, arguments);
		inference.Run();
		return inference.Fixed;
	}

	/// <summary><paramref name="definition"/> made with <paramref name="types"/>, or null with the constraint they break.</summary>
	internal static MethodInfo? MakeGeneric(MethodInfo definition, Type[] types, out InferenceFailure failure, out string? why)
	{
		var parameters = definition.GetGenericArguments();
		why = ConstraintBroken(parameters, types);
		if (why is null)
		{
			try
			{
				failure = InferenceFailure.None;
				return definition.MakeGenericMethod(types);
			}
			catch (ArgumentException)
			{
				// What the check below does not know: the runtime's own rules, which it applies here.
				why = $"{string.Join(", ", types.Select(t => TypeSymbol.From(t).Name))} does not meet the constraints on its type parameters.";
			}
		}

		failure = InferenceFailure.Constraint;
		return null;
	}

	/// <summary>The constraint of <paramref name="parameters"/> that <paramref name="types"/> break, said as a diagnostic says it; null when they keep them all.</summary>
	static string? ConstraintBroken(Type[] parameters, Type[] types)
	{
		for (var i = 0; i < parameters.Length; i++)
		{
			var (parameter, type) = (parameters[i], types[i]);
			var name = TypeSymbol.From(type).Name;
			if (type.IsByRefLike || type.IsPointer || type.IsByRef || type == typeof(void))
				return $"{name} cannot be a type argument.";
			var attributes = parameter.GenericParameterAttributes;
			if ((attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0 && type.IsValueType)
				return $"'{parameter.Name}' must be a reference type, not {name}.";
			if ((attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0 && (!type.IsValueType || Nullable.GetUnderlyingType(type) is not null))
				return $"'{parameter.Name}' must be a value type that is not nullable, not {name}.";
			if ((attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0 && !type.IsValueType && (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null))
				return $"'{parameter.Name}' must have a public constructor without parameters, which {name} does not.";
			foreach (var constraint in parameter.GetGenericParameterConstraints())
			{
				Type required;
				try
				{
					required = Substitute(constraint, position => types[position]);
				}
				catch (ArgumentException)
				{
					// The constraint cannot even be made with these types: INumberBase of string, whose own constraint string breaks.
					return $"'{parameter.Name}' must be {TypeSymbol.From(constraint).Name} for {name}, which it is not.";
				}

				if (required == typeof(ValueType) ? !type.IsValueType : !required.IsAssignableFrom(type))
					return $"'{parameter.Name}' must be {TypeSymbol.From(required).Name}, which {name} is not.";
			}
		}

		return null;
	}

	/// <summary>
	/// <paramref name="type"/> with each type parameter of a generic method replaced by what
	/// <paramref name="map"/> gives for its position; a parameter it gives null for stays.
	/// </summary>
	internal static Type Substitute(Type type, Func<int, Type?> map)
	{
		if (!type.ContainsGenericParameters)
			return type;
		if (type.IsGenericMethodParameter)
			return map(type.GenericParameterPosition) ?? type;
		if (type.IsArray)
		{
			var element = Substitute(type.GetElementType()!, map);
			return type.IsSZArray ? element.MakeArrayType() : element.MakeArrayType(type.GetArrayRank());
		}

		if (type.IsByRef)
			return Substitute(type.GetElementType()!, map).MakeByRefType();
		if (type.IsPointer)
			return Substitute(type.GetElementType()!, map).MakePointerType();
		if (type.IsGenericType)
		{
			var arguments = type.GetGenericArguments();
			var changed = false;
			for (var i = 0; i < arguments.Length; i++)
			{
				var substituted = Substitute(arguments[i], map);
				changed |= substituted != arguments[i];
				arguments[i] = substituted;
			}

			return changed ? type.GetGenericTypeDefinition().MakeGenericType(arguments) : type;
		}

		return type;
	}

	/// <summary>
	/// One run of C#'s type inference: the type parameters of one generic method, the parameter
	/// type each argument goes to, and the bounds the arguments give each type parameter, until all
	/// are fixed. Types are compared as .NET types: <c>dynamic</c> is <see cref="object"/>, as C#
	/// infers it.
	/// </summary>
	sealed class TypeInference(Type[] typeParameters, Type[] parameterTypes, List<BoundExpression> arguments)
	{
		readonly List<Type>?[] exact = new List<Type>?[typeParameters.Length];
		readonly List<Type>?[] lower = new List<Type>?[typeParameters.Length];
		readonly List<Type>?[] upper = new List<Type>?[typeParameters.Length];
		readonly Type?[] fixedTypes = new Type?[typeParameters.Length];

		/// <summary>The type arguments fixed so far: after <see cref="Run"/>, all of them when it succeeded, else those it got to.</summary>
		public Type?[] Fixed => fixedTypes;

		/// <summary>The type arguments, or null when the arguments do not say what one of them is.</summary>
		public Type[]? Run()
		{
			// Phase 1: what each argument says by itself.
			for (var i = 0; i < arguments.Count; i++)
			{
				var target = parameterTypes[i];
				switch (arguments[i])
				{
					case BoundUnboundFunction function:
						if (function.ExplicitParameterTypes is { } declared && InvokeOf(target) is { } invoke
							&& invoke.GetParameters() is var parameters && parameters.Length == declared.Length)
						{
							for (var j = 0; j < declared.Length; j++)
								Exact(declared[j].ClrType, parameters[j].ParameterType);
						}

						break;
					// C#: a variable passed by reference gives an exact bound; an 'out' that declares its variable says nothing.
					case BoundByReference reference:
						if (reference.Variable is not null && target.IsByRef)
							Exact(reference.Type.ClrType, target.GetElementType()!);
						break;
					case { Type.Kind: TypeKind.Clr } argument:
						// A value given to an 'in' parameter is a value of the type referred to.
						Lower(argument.Type.ClrType, target.IsByRef ? target.GetElementType()! : target);
						break;
					case { Type.Kind: TypeKind.Dynamic }:
						Lower(typeof(object), target);
						break;
				}
			}

			// Phase 2: the return types of lambdas and method groups whose parameter types are known, then fixing what can be fixed, until all is.
			var done = new bool[arguments.Count];
			while (true)
			{
				InferFromFunctions(done);
				if (Array.TrueForAll(fixedTypes, t => t is not null))
					return [.. fixedTypes!];

				var fixable = new List<int>();
				for (var i = 0; i < typeParameters.Length; i++)
					if (fixedTypes[i] is null && !DependsOnUnfixed(i))
						fixable.Add(i);
				// C#'s second rule: when each one left depends on another, fix those with bounds that one depends on.
				if (fixable.Count == 0)
					for (var i = 0; i < typeParameters.Length; i++)
						if (fixedTypes[i] is null && HasBounds(i) && IsDependedOn(i))
							fixable.Add(i);
				if (fixable.Count == 0)
					return null;
				foreach (var i in fixable)
					if (!Fix(i))
						return null;
			}
		}

		/// <summary>C#'s output type inference: each lambda or method group whose delegate's parameter types are all fixed gives its return type as a lower bound.</summary>
		void InferFromFunctions(bool[] done)
		{
			for (var i = 0; i < arguments.Count; i++)
			{
				if (done[i] || arguments[i] is not BoundUnboundFunction function || InvokeOf(parameterTypes[i]) is not { } invoke)
					continue;
				if (invoke.GetParameters().Any(p => HasUnfixed(p.ParameterType)))
					continue;
				done[i] = true;
				if (invoke.ReturnType == typeof(void) || !HasUnfixed(invoke.ReturnType))
					continue;

				// The delegate with its fixed type arguments, and object for the ones only its return type has: the body infers its own.
				Type delegateType;
				try
				{
					delegateType = Substitute(parameterTypes[i], position => fixedTypes[position] ?? typeof(object));
				}
				catch (ArgumentException)
				{
					continue;
				}

				if (function.InferredReturnType(TypeSymbol.From(delegateType)) is { Kind: TypeKind.Clr or TypeKind.Dynamic } returns)
					Lower(returns.ClrType, invoke.ReturnType);
			}
		}

		/// <summary>Whether the type parameter at <paramref name="i"/> waits for another that is not fixed: one in the parameter types of a delegate whose return type has it.</summary>
		bool DependsOnUnfixed(int i)
		{
			for (var k = 0; k < arguments.Count; k++)
			{
				if (arguments[k] is not BoundUnboundFunction || InvokeOf(parameterTypes[k]) is not { } invoke || !Mentions(invoke.ReturnType, i))
					continue;
				foreach (var parameter in invoke.GetParameters())
					if (HasUnfixed(parameter.ParameterType, except: i))
						return true;
			}

			return false;
		}

		/// <summary>Whether another type parameter that is not fixed waits for the one at <paramref name="i"/>.</summary>
		bool IsDependedOn(int i)
		{
			for (var k = 0; k < arguments.Count; k++)
				if (arguments[k] is BoundUnboundFunction && InvokeOf(parameterTypes[k]) is { } invoke
					&& invoke.GetParameters().Any(p => Mentions(p.ParameterType, i)) && HasUnfixed(invoke.ReturnType, except: i))
					return true;
			return false;
		}

		bool HasBounds(int i) => exact[i] is { Count: > 0 } || lower[i] is { Count: > 0 } || upper[i] is { Count: > 0 };

		/// <summary>
		/// Fixes the type parameter at <paramref name="i"/>: of the types its bounds name, the one
		/// every exact bound is, every lower bound converts to and that converts to every upper bound,
		/// and to which all the others that qualify convert. False when there is not exactly one.
		/// </summary>
		bool Fix(int i)
		{
			var candidates = new List<Type>();
			foreach (var bounds in (ReadOnlySpan<List<Type>?>)[exact[i], lower[i], upper[i]])
				if (bounds is not null)
					foreach (var type in bounds)
						if (!candidates.Contains(type))
							candidates.Add(type);

			if (exact[i] is { } exactBounds)
				foreach (var bound in exactBounds)
					candidates.RemoveAll(c => c != bound);
			if (lower[i] is { } lowerBounds)
				foreach (var bound in lowerBounds)
					candidates.RemoveAll(c => !Converts(bound, c));
			if (upper[i] is { } upperBounds)
				foreach (var bound in upperBounds)
					candidates.RemoveAll(c => !Converts(c, bound));

			Type? chosen = null;
			foreach (var candidate in candidates)
			{
				if (!candidates.TrueForAll(other => other == candidate || Converts(other, candidate)))
					continue;
				if (chosen is not null)
					return false;
				chosen = candidate;
			}

			fixedTypes[i] = chosen;
			return chosen is not null;

			static bool Converts(Type from, Type to) =>
				from == to || Conversions.ClassifyImplicit(TypeSymbol.From(from), TypeSymbol.From(to), null) != ConversionKind.None;
		}

		// ── Inferences (C# spec §12.6.3.10–12) ─────────────────────────────────────

		/// <summary>C#'s exact inference: <paramref name="v"/> is <paramref name="u"/>.</summary>
		void Exact(Type u, Type v)
		{
			if (Unfixed(v) is { } i)
			{
				Add(exact, i, u);
				return;
			}

			if (!v.ContainsGenericParameters)
				return;
			if (v.IsArray && u.IsArray && u.GetArrayRank() == v.GetArrayRank() && u.IsSZArray == v.IsSZArray)
			{
				Exact(u.GetElementType()!, v.GetElementType()!);
			}
			else if (v.IsGenericType && u.IsGenericType && v.GetGenericTypeDefinition() == u.GetGenericTypeDefinition())
			{
				var (us, vs) = (u.GetGenericArguments(), v.GetGenericArguments());
				for (var j = 0; j < vs.Length; j++)
					Exact(us[j], vs[j]);
			}
		}

		/// <summary>C#'s lower-bound inference: <paramref name="u"/> converts to <paramref name="v"/>.</summary>
		void Lower(Type u, Type v)
		{
			if (Unfixed(v) is { } i)
			{
				Add(lower, i, u);
				return;
			}

			if (!v.ContainsGenericParameters)
				return;
			if (v.IsArray)
			{
				if (u.IsArray && u.GetArrayRank() == v.GetArrayRank() && u.IsSZArray == v.IsSZArray)
					Element(u.GetElementType()!, v.GetElementType()!, covariant: true);
				return;
			}

			if (Nullable.GetUnderlyingType(v) is { } v1)
			{
				if (Nullable.GetUnderlyingType(u) is { } u1)
					Exact(u1, v1);
				return;
			}

			if (!v.IsGenericType)
				return;
			var definition = v.GetGenericTypeDefinition();
			if (Unique(u, definition) is { } match)
				Arguments(match.GetGenericArguments(), v.GetGenericArguments(), definition, toward: true);
		}

		/// <summary>C#'s upper-bound inference: <paramref name="v"/> converts to <paramref name="u"/>.</summary>
		void Upper(Type u, Type v)
		{
			if (Unfixed(v) is { } i)
			{
				Add(upper, i, u);
				return;
			}

			if (!v.ContainsGenericParameters)
				return;
			if (v.IsArray)
			{
				if (u.IsArray && u.GetArrayRank() == v.GetArrayRank() && u.IsSZArray == v.IsSZArray)
					Element(u.GetElementType()!, v.GetElementType()!, covariant: false);
				return;
			}

			if (Nullable.GetUnderlyingType(v) is { } v1)
			{
				if (Nullable.GetUnderlyingType(u) is { } u1)
					Exact(u1, v1);
				return;
			}

			if (!u.IsGenericType)
				return;
			var definition = u.GetGenericTypeDefinition();
			if (Unique(v, definition) is { } match)
				Arguments(u.GetGenericArguments(), match.GetGenericArguments(), definition, toward: false);
		}

		/// <summary>An array's element: a reference type by the same direction as the array, a value type exactly.</summary>
		void Element(Type u, Type v, bool covariant)
		{
			if (u.IsValueType)
				Exact(u, v);
			else if (covariant)
				Lower(u, v);
			else
				Upper(u, v);
		}

		/// <summary>
		/// The type arguments of two constructions of <paramref name="definition"/>, <paramref name="us"/>
		/// the known one: each exactly, unless it is a reference type in a variant position of an
		/// interface or a delegate, which goes the way its variance says.
		/// </summary>
		void Arguments(Type[] us, Type[] vs, Type definition, bool toward)
		{
			var variance = definition.GetGenericArguments();
			var variant = definition.IsInterface || definition.IsSubclassOf(typeof(MulticastDelegate));
			for (var j = 0; j < vs.Length; j++)
			{
				var mask = variance[j].GenericParameterAttributes & GenericParameterAttributes.VarianceMask;
				if (us[j].IsValueType || !variant || mask == GenericParameterAttributes.None)
					Exact(us[j], vs[j]);
				else if ((mask == GenericParameterAttributes.Covariant) == toward)
					Lower(us[j], vs[j]);
				else
					Upper(us[j], vs[j]);
			}
		}

		/// <summary>
		/// The one construction of <paramref name="definition"/> that <paramref name="type"/> is,
		/// derives from (a class) or implements (an interface); null when there is none, or more than
		/// one, as for a type that implements <c>IEnumerable of int</c> and <c>IEnumerable of string</c>.
		/// </summary>
		static Type? Unique(Type type, Type definition)
		{
			if (type.IsGenericType && type.GetGenericTypeDefinition() == definition)
				return type;
			if (!definition.IsInterface)
			{
				for (var b = type.BaseType; b is not null; b = b.BaseType)
					if (b.IsGenericType && b.GetGenericTypeDefinition() == definition)
						return b;
				return null;
			}

			Type? found = null;
			foreach (var face in type.GetInterfaces())
			{
				if (!face.IsGenericType || face.GetGenericTypeDefinition() != definition)
					continue;
				if (found is not null)
					return null;
				found = face;
			}

			return found;
		}

		// ── Helpers ────────────────────────────────────────────────────────────────

		/// <summary>The position of <paramref name="type"/> when it is one of the method's type parameters and not yet fixed.</summary>
		int? Unfixed(Type type) =>
			type.IsGenericMethodParameter && type.GenericParameterPosition < typeParameters.Length && type == typeParameters[type.GenericParameterPosition]
				&& fixedTypes[type.GenericParameterPosition] is null
				? type.GenericParameterPosition
				: null;

		/// <summary>Whether <paramref name="type"/> has a type parameter of the method that is not fixed, other than the one at <paramref name="except"/>.</summary>
		bool HasUnfixed(Type type, int except = -1)
		{
			if (!type.ContainsGenericParameters)
				return false;
			if (Unfixed(type) is { } i)
				return i != except;
			if (type.HasElementType)
				return HasUnfixed(type.GetElementType()!, except);
			return type.IsGenericType && type.GetGenericArguments().Any(t => HasUnfixed(t, except));
		}

		/// <summary>Whether <paramref name="type"/> has the type parameter at <paramref name="i"/>.</summary>
		bool Mentions(Type type, int i)
		{
			if (!type.ContainsGenericParameters)
				return false;
			if (type.IsGenericMethodParameter)
				return type.GenericParameterPosition == i && type == typeParameters[i];
			if (type.HasElementType)
				return Mentions(type.GetElementType()!, i);
			return type.IsGenericType && type.GetGenericArguments().Any(t => Mentions(t, i));
		}

		static void Add(List<Type>?[] bounds, int i, Type type)
		{
			var list = bounds[i] ??= [];
			if (!list.Contains(type))
				list.Add(type);
		}

		/// <summary>The <c>Invoke</c> of <paramref name="type"/> when it is a delegate type, its type parameters left as they are.</summary>
		static MethodInfo? InvokeOf(Type type) =>
			type.IsSubclassOf(typeof(MulticastDelegate)) ? type.GetMethod("Invoke") : null;
	}
}
