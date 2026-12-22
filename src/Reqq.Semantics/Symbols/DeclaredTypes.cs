using System.Reflection;
using System.Runtime.CompilerServices;

namespace Reqq.Semantics.Symbols;

/// <summary>
/// The type of what a .NET member gives or takes, as a symbol that keeps what .NET's own type does not
/// say (language design §4): tuple element names and <c>dynamic</c>. They come from three places, as in
/// C#: the attributes the compiler leaves on the member, the type arguments of the receiver
/// (<c>points[0]</c> on a <c>List of (x as int, y as int)</c>), and those of a generic method
/// (<c>points.First()</c>). A member that has none of them costs a look at its attributes.
/// </summary>
static class DeclaredTypes
{
	/// <summary>The type of the value of <paramref name="member"/>, a field, a property or an event of <paramref name="receiver"/>.</summary>
	public static TypeSymbol OfValue(MemberInfo member, TypeSymbol? receiver)
	{
		return Read(TypeOf(member), member, member, receiver, null, static m => TypeOf(m));

		static Type TypeOf(MemberInfo member) => member switch
		{
			FieldInfo field => field.FieldType,
			PropertyInfo property => property.PropertyType,
			_ => ((EventInfo)member).EventHandlerType!,
		};
	}

	/// <summary>What <paramref name="method"/> returns, called on <paramref name="receiver"/> (or a static method of that type) with <paramref name="typeArguments"/>.</summary>
	public static TypeSymbol OfReturn(MethodInfo method, TypeSymbol? receiver, IReadOnlyList<TypeSymbol>? typeArguments = null) =>
		method.ReturnType == typeof(void)
			? TypeSymbol.Void
			: Read(method.ReturnType, method.ReturnParameter, method, receiver, typeArguments, static m => ((MethodInfo)m).ReturnType);

	/// <summary>
	/// What an <c>address</c> handler of the host's gives (language design §8), whose delegate returns
	/// <paramref name="result"/>: a delegate type says neither names nor <c>dynamic</c>, but the method behind the handler
	/// does, a lambda's too. A method that returns another type, as a delegate's covariance allows, says nothing about it.
	/// </summary>
	public static TypeSymbol OfHandler(Delegate handler, Type result) =>
		handler.Method.ReturnType == result ? OfReturn(handler.Method, null) : TypeSymbol.From(result);

	/// <summary>
	/// The type of <paramref name="parameter"/>, of a method called on <paramref name="receiver"/> with
	/// <paramref name="typeArguments"/>: the type referred to, for a by-reference one. The method may be
	/// a generic method's definition, given its type arguments here alone, for type inference to ask.
	/// </summary>
	public static TypeSymbol OfParameter(ParameterInfo parameter, TypeSymbol? receiver, IReadOnlyList<TypeSymbol>? typeArguments = null)
	{
		var position = parameter.Position;
		return Read(parameter.ParameterType, parameter, parameter.Member, receiver, typeArguments, m => ((MethodBase)m).GetParameters()[position].ParameterType);
	}

	/// <summary><paramref name="open"/> with each type parameter replaced by what <paramref name="map"/> gives for it.</summary>
	public static TypeSymbol Substitute(Type open, Func<Type, TypeSymbol> map) => new Reader(null, null, map).Read(open);

	/// <summary>
	/// The symbol of <paramref name="closed"/>, the type <paramref name="member"/> has for
	/// <paramref name="receiver"/> and <paramref name="typeArguments"/>, read from the type it is declared
	/// with, <paramref name="declared"/>: only there does a type parameter show where an argument goes.
	/// </summary>
	static TypeSymbol Read(Type closed, ICustomAttributeProvider attributes, MemberInfo member, TypeSymbol? receiver, IReadOnlyList<TypeSymbol>? typeArguments, Func<MemberInfo, Type> declared)
	{
		if (closed.IsByRef)
			closed = closed.GetElementType()!;
		var isDefinition = closed.ContainsGenericParameters;
		if (!isDefinition && !(closed == typeof(object) || closed.IsArray || closed.IsConstructedGenericType))
			return TypeSymbol.From(closed);

		var names = attributes.IsDefined(typeof(TupleElementNamesAttribute), false)
			? ((TupleElementNamesAttribute)attributes.GetCustomAttributes(typeof(TupleElementNamesAttribute), false)[0]).TransformNames
			: null;
		var dynamics = attributes.IsDefined(typeof(DynamicAttribute), false)
			? ((DynamicAttribute)attributes.GetCustomAttributes(typeof(DynamicAttribute), false)[0]).TransformFlags
			: null;
		var isDetailed = receiver is { HasDetails: true } || typeArguments is not null && typeArguments.Any(t => t.HasDetails);
		if (names is null && dynamics is null && !isDetailed && !isDefinition)
			return TypeSymbol.From(closed);

		if (member is MethodInfo { IsGenericMethod: true } generic)
		{
			typeArguments ??= [.. generic.GetGenericArguments().Select(TypeSymbol.From)];
			member = generic.GetGenericMethodDefinition();
		}

		IReadOnlyList<TypeSymbol> own = [];
		if (member.DeclaringType is { IsConstructedGenericType: true } declaring)
		{
			own = (receiver is { Kind: TypeKind.Clr } ? receiver.As(declaring) : TypeSymbol.From(declaring)).Arguments;
			member = declaring.GetGenericTypeDefinition().GetMemberWithSameMetadataDefinitionAs(member);
		}

		var read = new Reader(names, dynamics, p => p.IsGenericMethodParameter ? typeArguments![p.GenericParameterPosition] : own[p.GenericParameterPosition], Modifiers(attributes)).Read(declared(member));
		// A definition is read with the arguments given; anything else must come out as the type it has.
		return isDefinition || read.ClrType == closed ? read : TypeSymbol.From(closed);
	}

	/// <summary>How many custom modifiers the type has, <c>volatile</c>'s say: <see cref="DynamicAttribute"/> starts with a flag for each.</summary>
	static int Modifiers(ICustomAttributeProvider member) => member switch
	{
		FieldInfo field => field.GetRequiredCustomModifiers().Length + field.GetOptionalCustomModifiers().Length,
		PropertyInfo property => property.GetRequiredCustomModifiers().Length + property.GetOptionalCustomModifiers().Length,
		ParameterInfo parameter => parameter.GetRequiredCustomModifiers().Length + parameter.GetOptionalCustomModifiers().Length,
		_ => 0,
	};
	/// <summary>
	/// Reads one type as C# decodes it: <see cref="DynamicAttribute"/> has a flag for each type in it,
	/// from the outside in, and <see cref="TupleElementNamesAttribute"/> the names of each tuple type,
	/// before those of the tuple types in its elements. A type parameter counts as one type, whatever its
	/// argument is.
	/// </summary>
	sealed class Reader(IList<string?>? names, IList<bool>? dynamics, Func<Type, TypeSymbol> map, int modifiers = 0)
	{
		int nextName;
		int nextFlag = modifiers;

		public TypeSymbol Read(Type type)
		{
			var isDynamic = Flag();
			if (type.IsGenericParameter)
				return map(type);
			if (isDynamic && type == typeof(object))
				return TypeSymbol.Dynamic;
			if (type.IsByRef)
				return Read(type.GetElementType()!);
			if (type.IsArray)
			{
				var element = Read(type.GetElementType()!);
				return type.IsSZArray ? TypeSymbol.ArrayOf(element) : TypeSymbol.Constructed(element.ClrType.MakeArrayType(type.GetArrayRank()), [element]);
			}

			if (Tuples.IsTuple(type))
			{
				var elements = new List<TypeSymbol>();
				var own = Names(Tuples.ElementTypes(type).Count);
				Elements(type, elements);
				return TypeSymbol.Tuple(elements, own);
			}

			if (!type.IsGenericType)
				return TypeSymbol.From(type);
			TypeSymbol[] arguments = [.. type.GetGenericArguments().Select(Read)];
			return TypeSymbol.Constructed(type.GetGenericTypeDefinition().MakeGenericType([.. arguments.Select(a => a.ClrType)]), arguments);
		}

		/// <summary>The elements of a tuple type, those of its rest among them, which is a type of its own to both attributes.</summary>
		void Elements(Type type, List<TypeSymbol> elements)
		{
			var arguments = type.GetGenericArguments();
			for (var i = 0; i < arguments.Length; i++)
			{
				if (i < Tuples.MaxDirect)
				{
					elements.Add(Read(arguments[i]));
					continue;
				}

				Flag();
				if (Tuples.IsTuple(arguments[i]))
					Names(Tuples.ElementTypes(arguments[i]).Count);
				Elements(arguments[i], elements);
			}
		}

		bool Flag() => dynamics is not null && nextFlag < dynamics.Count && dynamics[nextFlag++];

		string?[]? Names(int count)
		{
			if (names is null)
				return null;
			var own = new string?[count];
			for (var i = 0; i < count && nextName < names.Count; i++)
				own[i] = names[nextName++];
			return own;
		}
	}
}
