using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// .NET interop (.NET interop §1, §2): type names, members, constructors, indexers and overload
// resolution, all from the metadata of the types the host granted. C#'s rules, for the members
// this slice binds: no generic methods, no ref or out parameters, no spans. A member of a dynamic
// value, or a call with a dynamic argument, is bound to a site that applies these rules when it
// runs (BodyBinder.Dynamic.cs).
sealed partial class BodyBinder
{
	const BindingFlags MemberFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;

	/// <summary>
	/// What a name, a dotted name or a generic type stands for where a value, a type or a namespace
	/// may stand: exactly one of the three. A namespace is <see cref="Known"/> when a granted type is
	/// in it; an unknown one is only kept to say which type was meant when it turns out not granted.
	/// </summary>
	/// <remarks>
	/// Or <c>Ungranted</c>, a type the script may not use, which what comes after it decides about: the name of a type nested
	/// in it goes on to that type, which may be granted on its own; anything else is an error about this one.
	/// </remarks>
	readonly record struct Target(BoundExpression? Value, TypeSymbol? Type, string? Namespace, bool Known = true, Type? Ungranted = null)
	{
		public static Target Of(BoundExpression value) => new(value, null, null);
		public static Target Of(TypeSymbol type) => new(null, type, null);
	}

	/// <summary>
	/// <paramref name="node"/> as a value, a type or a namespace. A variable wins over a type of the
	/// same name, as a local does in C#.
	/// </summary>
	Target BindTarget(SyntaxNode node)
	{
		var target = BindTargetCore(node);
		LookLeft(node, target);
		if (program.Word is not null && node.Kind == NodeKind.Name)
		{
			if (target.Value is { } value)
				MeanValue(node, value);
			else
				Mean(node, target.Type ?? (object?)target.Ungranted ?? target.Namespace);
		}

		if (program.Names is not null && node.Kind == NodeKind.Name)
		{
			if (target.Type is not null || target.Ungranted is not null)
				Note(node, TextKind.Type);
			else if (target.Namespace is not null)
				Note(node, TextKind.Namespace);
			else if (target.Value is not BoundError)
				Note(node, FindConstant(node.Text) is not null ? TextKind.Constant : TextKind.Name);
		}

		return target;
	}

	Target BindTargetCore(SyntaxNode node)
	{
		if (node.IsMissing)
			return Target.Of(new BoundError(node));

		switch (node.Kind)
		{
			case NodeKind.Name:
			{
				var name = node.Text;
				if (FindConstant(name) is { } constant)
					return Target.Of(UseConstant(node, constant));
				if (FindExposed(name) is { } exposed)
					return Target.Of(ReadExposed(node, name, exposed.Type));
				if (Lookup(name) is { Type: not null } variable)
					return Target.Of(new BoundVariable(node, variable));
				if (TypeSymbol.FromKeyword(name) is { Kind: TypeKind.Clr } keyword)
					return Target.Of(keyword);
				var types = program.Types.Find(name, 0);
				if (types.Length == 1)
					return Target.Of(TypeSymbol.From(types[0]));
				if (types.Length > 1)
				{
					ReportAmbiguousType(node, name, types);
					return Target.Of(new BoundError(node));
				}

				if (program.Types.IsNamespace(name))
					return new Target(null, null, name);
				if (name == "System" || name == "Microsoft" || program.Types.AllowsNamespacesUnder(name))
					return new Target(null, null, name, Known: false);
				if (Lookup(name) is null)
				{
					var outers = program.Types.FindOuter(name);
					if (outers.Length > 1)
					{
						ReportAmbiguousType(node, name, outers);
						return Target.Of(new BoundError(node));
					}

					if (outers.Length == 1)
						return new Target(null, null, null, Ungranted: outers[0]);
					// As UnknownName finds it, which says the rest.
					if (constantBeingBound is null && char.IsUpper(name[0]) && !RequestedByName(name, 0) && NotGranted(name, 0) is { } guess)
						return new Target(null, null, null, Ungranted: guess);
				}

				return Target.Of(BindName(node));
			}
			case NodeKind.MemberAccess:
				return BindMemberTarget(node);
			case NodeKind.Generic:
				return Target.Of(BindType(node));
			case NodeKind.Parenthesized when Unparenthesized(node) is { Kind: NodeKind.Name or NodeKind.MemberAccess or NodeKind.Generic } inner:
			{
				// '(Comparer of int).Default': parentheses only group a type, as they do a value (.NET interop §1).
				var target = BindTarget(inner);
				return target.Namespace is null ? target : Target.Of(ValueOf(target, inner));
			}
			default:
				return Target.Of(BindExpression(node));
		}
	}

	/// <summary><c>a.b</c>: a type or namespace in a namespace, a nested type or static member of a type, or an instance member of a value.</summary>
	Target BindMemberTarget(SyntaxNode node)
	{
		var target = BindMemberTargetCore(node);
		if (target.Value is null)
			MeanMember(node, target.Type ?? (object?)target.Ungranted ?? target.Namespace);
		if (program.Names is not null)
			Note(node.Children[^1], target.Type is not null || target.Ungranted is not null ? TextKind.Type : target.Namespace is not null ? TextKind.Namespace : TextKind.Member);
		return target;
	}

	Target BindMemberTargetCore(SyntaxNode node)
	{
		var children = node.Children;
		var nameNode = children[^1];
		if (ReadScriptFile(node) is { } file)
			return Target.Of(file);
		// 'Dictionary.KeyCollection' without its type arguments: RQ0141.
		if (children[0].Kind == NodeKind.Name && IsNestedInGenericValue(node, 0))
			return Target.Of(BindType(node));
		var target = BindTarget(children[0]);
		if (nameNode.IsMissing || nameNode.Kind != NodeKind.Name)
			return Target.Of(new BoundError(node));
		var name = nameNode.Text;
		target = ColorColor(children[0], target, name);

		if (target.Namespace is { } ns)
		{
			if (program.Types.FindQualified(ns, name, 0) is { } type)
				return IsInTwoLibraries(node, type) ? Target.Of(new BoundError(node)) : Target.Of(TypeSymbol.From(type));
			var qualified = $"{ns}.{name}";
			if (program.Types.IsNamespace(qualified))
				return new Target(null, null, qualified);
			if ((program.Types.FindOuter(ns, name) ?? LoadableTypes.Find(ns, name, program.Types)) is { } notGranted)
				return new Target(null, null, null, Ungranted: notGranted);

			// Perhaps a namespace with nothing granted in it: what is in it says.
			return new Target(null, null, qualified, Known: false);
		}

		if (target.Ungranted is { } outer)
		{
			if (NestedType(outer, name, 0) is { } nested)
				return program.Types.IsGranted(nested) ? Target.Of(TypeSymbol.From(nested)) : new Target(null, null, null, Ungranted: nested);
			ReportNotGranted(children[0], outer);
			return Target.Of(new BoundError(node));
		}

		if (target.Type is { } owner)
			return BindStaticMember(node, owner, nameNode);
		return Target.Of(BindInstanceMember(node, target.Value!, nameNode));
	}

	/// <summary>
	/// C#'s <i>Color Color</i> rule (.NET interop §2, decided 2026-12-19): a variable named like its own type, the name
	/// <paramref name="left"/> of <paramref name="target"/>, reaches the type's static members too. When every member of
	/// the type called <paramref name="member"/> is static (an enum's member, a static method), the name is the type;
	/// otherwise it stays the variable, which wins as a C# local does. Any simple name whose value is of that type counts,
	/// as in C#: a variable, a constant, or a name the host exposes (as C#'s rule covers a property), its type the one the
	/// script sees it as. A name that is not a value binds to the type before this is asked.
	/// </summary>
	Target ColorColor(SyntaxNode left, Target target, string member)
	{
		if (left.Kind != NodeKind.Name || target.Value is not { Type: { Kind: TypeKind.Clr } type }
			|| program.Types.Find(left.Text, 0) is not [var named] || named != type.ClrType)
			return target;
		var members = type.ClrType.GetMember(member, MemberFlags);
		if (members.Length == 0 || !members.All(IsStatic))
			return target;
		Note(left, TextKind.Type);
		Mean(left, type);
		return Target.Of(type);

		static bool IsStatic(MemberInfo member) => member switch
		{
			FieldInfo field => field.IsStatic,
			MethodBase method => method.IsStatic,
			PropertyInfo property => (property.GetMethod ?? property.SetMethod)?.IsStatic == true,
			EventInfo @event => @event.AddMethod?.IsStatic == true,
			Type => true,
			_ => false,
		};
	}

	/// <summary>A value where only a type or a namespace was found: <see cref="DiagnosticCode.NotAValue"/>, or for a namespace nothing granted is in, what it is not.</summary>
	BoundExpression ValueOf(Target target, SyntaxNode node)
	{
		if (target.Value is { } value)
			return value;
		if (target.Ungranted is { } ungranted)
			ReportNotGranted(node, ungranted);
		else if (target.Type is { } type)
		{
			if (type.Kind != TypeKind.Error)
				Report(DiagnosticCode.NotAValue, node, type.Name, "a type");
		}
		else if (target.Known)
		{
			Report(DiagnosticCode.NotAValue, node, target.Namespace, "a namespace");
		}
		else
		{
			Report(DiagnosticCode.UndefinedName, node, target.Namespace);
		}

		return new BoundError(node);
	}

	/// <summary>A member access in a value's place: <c>s.Length</c>, <c>Math.PI</c>.</summary>
	BoundExpression BindMemberAccess(SyntaxNode node) => ValueOf(BindMemberTarget(node), node);

	// ── Types ───────────────────────────────────────────────────────────────────────

	/// <summary>The granted type <paramref name="name"/> with <paramref name="arity"/> type parameters, or a diagnostic that says why there is none.</summary>
	Type? ResolveTypeName(SyntaxNode at, string name, int arity)
	{
		var types = program.Types.Find(name, arity);
		if (types.Length == 1)
			return types[0];
		if (types.Length > 1)
		{
			ReportAmbiguousType(at, name, types);
			return null;
		}

		for (var other = 0; other <= 8; other++)
		{
			if (other != arity && program.Types.Find(name, other).Length > 0)
			{
				Report(DiagnosticCode.TypeArgumentCount, at, name, TypeArgumentsOf(name, other));
				return null;
			}
		}

		if (RequestedByName(name, arity))
		{
			// A type a 'use' asked for, which RQ0177 has reported there.
		}
		else if (arity == 0 && program.Types.FindOuter(name) is [var outer, ..])
			ReportNotGranted(at, outer);
		else if (NotGranted(name, arity) is { } notGranted)
			ReportNotGranted(at, notGranted);
		else
			Report(DiagnosticCode.UnknownType, at, name, arity == 0 ? NestedHint(name) : null);
		return null;
	}

	/// <summary>
	/// Whether <paramref name="count"/> type arguments after <paramref name="name"/>'s <c>of</c> are one
	/// tuple type: <c>array</c>, or a simple name with a generic type of one parameter and none of
	/// <paramref name="count"/> (language design §4).
	/// </summary>
	bool OneTupleArgument(SyntaxNode name, int count) =>
		count > 1 && name is { Kind: NodeKind.Name, IsMissing: false }
		&& (name.Text == "array" || program.Types.Find(name.Text, count).Length == 0 && program.Types.Find(name.Text, 1).Length > 0);

	/// <summary>The tuple type of <paramref name="elements"/>, named by <paramref name="names"/>, or the error type when one is.</summary>
	static TypeSymbol TupleType(IReadOnlyList<TypeSymbol> elements, IReadOnlyList<string?>? names = null) =>
		elements.Any(e => e.Kind == TypeKind.Error) ? TypeSymbol.Error : TypeSymbol.Tuple(elements, names);

	/// <summary>
	/// <paramref name="value"/>, which .NET holds as the .NET type of <paramref name="type"/>, read as that
	/// type, with the tuple element names and <c>dynamic</c> it has (language design §4): the value of a
	/// member or an element, whose node knows its .NET type only. The value as it is when that says it all.
	/// </summary>
	static BoundExpression Retyped(BoundExpression value, TypeSymbol type)
	{
		if (value.Type.IsDynamicOrError || type.Kind == TypeKind.Dynamic)
			return value.Type.IsDynamicOrError ? value : new BoundConversion(value.Syntax, value, type, ConversionKind.ToDynamic, false);
		return value.Type == type && !TypeSymbol.Exactly.Equals(value.Type, type)
			? new BoundConversion(value.Syntax, value, type, ConversionKind.Identity, false)
			: value;
	}

	/// <summary>
	/// The index of the element of the tuple type <paramref name="type"/> that <paramref name="name"/>
	/// reads: its name, or <c>ItemN</c> for element N, the elements past the seventh included;
	/// <see langword="null"/> for any other name, which is the tuple's own member if it has one.
	/// </summary>
	static int? TupleElementIndex(TypeSymbol type, string name)
	{
		if (!type.ElementNames.IsDefault && type.ElementNames.IndexOf(name) is var named and >= 0)
			return named;
		return ItemNumber(name) is { } n && n <= type.TupleElements.Length ? n - 1 : null;
	}

	/// <summary>N for <c>ItemN</c>, with N one or more and written without a leading zero; otherwise <see langword="null"/>.</summary>
	static int? ItemNumber(string name) =>
		name.StartsWith("Item", StringComparison.Ordinal) && name.Length > 4 && name[4] != '0'
			&& int.TryParse(name.AsSpan(4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
			? n : null;

	/// <summary>A type name that is qualified (<c>System.Text.StringBuilder</c>) or nested, with <paramref name="arity"/> type parameters.</summary>
	Type? ResolveQualifiedType(SyntaxNode node, int arity)
	{
		var children = node.Children;
		var nameNode = children[^1];
		if (nameNode.IsMissing)
			return null;
		var name = nameNode.Text;
		if (FindNestedInGeneric(node, arity) is { } inGeneric)
			return inGeneric.Type;
		if (IsOnlyGeneric(children[0]))
		{
			// 'Dictionary.Nothing': Dictionary is known, but not without type arguments.
			Note(children[0], TextKind.Type);
			Report(DiagnosticCode.UnknownType, node, Text(node));
			return null;
		}

		var target = BindTarget(children[0]);
		if (target.Namespace is { } ns)
		{
			if (program.Types.FindQualified(ns, name, arity) is { } type)
				return IsInTwoLibraries(node, type) ? null : type;
			if ((arity == 0 ? program.Types.FindOuter(ns, name) : null) is { } path)
				ReportNotGranted(node, path);
			else if (LoadableTypes.Find(ns, arity == 0 ? name : $"{name}`{arity}", program.Types) is { } notGranted)
				ReportNotGranted(node, notGranted);
			else
				Report(DiagnosticCode.UnknownType, node, $"{ns}.{name}");
			return null;
		}

		if (target.Ungranted is { } outer)
		{
			var inner = NestedType(outer, name, arity);
			if (inner is not null && program.Types.IsGranted(inner))
				return inner;
			ReportNotGranted(inner is null ? children[0] : node, inner ?? outer);
			return null;
		}

		if (target.Type is { Kind: TypeKind.Clr } owner && NestedType(owner.ClrType, name, arity) is { } nested)
			return RefuseNestedAfterArguments(node, nested) ? null : nested;
		if (target.Type?.Kind != TypeKind.Error && target.Value is not BoundError)
			Report(DiagnosticCode.UnknownType, node, $"{Text(children[0])}.{name}");
		return null;
	}

	/// <summary>A public type nested in <paramref name="owner"/>; in a constructed generic type, constructed with its type arguments.</summary>
	static Type? NestedType(Type owner, string name, int arity)
	{
		var nested = owner.GetNestedType(arity == 0 ? name : $"{name}`{arity}", BindingFlags.Public);
		if (nested is null || !nested.IsGenericTypeDefinition || !owner.IsConstructedGenericType)
			return nested;
		// A type nested in List<T> is generic in T too: List<int>.Enumerator is Enumerator made with int.
		var outer = owner.GenericTypeArguments;
		return nested.GetGenericArguments().Length == outer.Length ? nested.MakeGenericType(outer) : nested;
	}

	/// <summary><c>List of int</c>, <c>Dictionary of (string, int)</c>: a granted generic type made with its type arguments.</summary>
	TypeSymbol BindGenericType(SyntaxNode node)
	{
		var children = node.Children;
		var nameNode = children[0];

		// 'List? of int' (language design §4): the '?' is on the name, and makes the whole type nullable.
		var nullable = nameNode.Kind == NodeKind.Nullable;
		if (nullable)
			nameNode = nameNode.Children[0];
		// The list counts against the type's parameters (language design §4): a type that takes one
		// gets the list as one tuple type, 'List of (int, int)', unless one takes them all. Simple
		// names only, and those of the types nested in them: a qualified one says '((int, int))', as anyone may.
		if (MeantStaticMember(nameNode, children[^1]) is { } meant)
		{
			Report(DiagnosticCode.UnknownType, children[^1], Text(children[^1]), $"For the static member of '{meant.Type}', write '({meant.Type}).{meant.Member}'.");
			return TypeSymbol.Error;
		}

		var (written, names) = BindTypeList(TypeArgumentNodes(node));
		var arguments = Counted(written, names, OneTupleArgument(nameNode, written.Count) || written.Count > 1 && IsOneTupleNested(nameNode, written.Count), Text(nameNode));

		// 'array of T' (§4): the keyword before 'of', which no .NET type spells in lowercase.
		if (nameNode is { Kind: NodeKind.Name, Text: "array" })
		{
			if (arguments.Any(a => a.Kind == TypeKind.Error))
				return TypeSymbol.Error;
			var rank = 1;
			if (children[1].Kind == NodeKind.Literal && !IsRank(children[1], out rank))
			{
				Report(DiagnosticCode.NotARank, children[1], children[1].Text);
				return TypeSymbol.Error;
			}

			var array = TypeSymbol.ArrayOf(arguments[0], rank);
			return nullable ? TypeSymbol.NullableOf(array) : array;
		}

		var definition = nameNode.Kind switch
		{
			NodeKind.Name when !nameNode.IsMissing => ResolveTypeName(nameNode, nameNode.Text, arguments.Count),
			NodeKind.MemberAccess => ResolveQualifiedType(nameNode, arguments.Count),
			_ => null,
		};
		MeanMember(nameNode, definition);
		if (definition is null || arguments.Any(a => a.Kind == TypeKind.Error))
			return TypeSymbol.Error;

		try
		{
			// dynamic as a type argument is object to .NET, and the symbol remembers it, as in C#.
			var type = TypeSymbol.Constructed(definition.MakeGenericType([.. arguments.Select(a => a.ClrType)]), arguments);
			return nullable ? TypeSymbol.NullableOf(type) : type;
		}
		catch (ArgumentException)
		{
			Report(DiagnosticCode.TypeArgumentConstraint, node, Text(nameNode), $"{string.Join(", ", arguments.Select(a => a.Name))} does not meet the constraints on its type parameters.");
			return TypeSymbol.Error;
		}
	}

	/// <summary>The dimensions the <c>2d</c> of <c>array 2d of int</c> says: 1 to 32, .NET's limit.</summary>
	static bool IsRank(SyntaxNode node, out int rank)
	{
		var text = node.Text.AsSpan();
		rank = 0;
		return text is [.. var digits, 'd' or 'D'] && int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out rank)
			&& rank is >= 1 and <= 32;
	}

	/// <summary>Whether another library, say, has a type of the full name of <paramref name="type"/> too, so that no name tells which is meant; reports it.</summary>
	bool IsInTwoLibraries(SyntaxNode at, Type type)
	{
		if (program.Types.Namesakes(type) is not { Length: > 1 } types)
			return false;
		Report(DiagnosticCode.TypeInTwoLibraries, at, types[0].FullName!.Split('`')[0], string.Join(" and ", types.Select(t => $"'{t.Assembly.GetName().Name}'").Order(StringComparer.Ordinal)));
		return true;
	}

	void ReportAmbiguousType(SyntaxNode at, string name, ReadOnlySpan<Type> types)
	{
		var names = new List<string>(types.Length);
		foreach (var type in types)
			if ($"'{type.FullName}'" is var full && !names.Contains(full))
				names.Add(full);
		// All of one name: a qualified name says no more than the simple one.
		if (names.Count == 1 && IsInTwoLibraries(at, types[0]))
			return;
		names.Sort(StringComparer.Ordinal);
		Report(DiagnosticCode.AmbiguousType, at, name, string.Join(" or ", names));
	}

	/// <summary>Whether a script may use the members of <paramref name="type"/>; reports <see cref="DiagnosticCode.TypeNotGranted"/> when not.</summary>
	bool CheckGranted(TypeSymbol type, SyntaxNode at)
	{
		if (program.Types.IsGranted(type.ClrType))
			return true;
		ReportNotGranted(at, type.ClrType, type.Name);
		return false;
	}

	string Text(SyntaxNode node) => program.Tree.Source.ToString(node.Span);

	// ── Members ─────────────────────────────────────────────────────────────────────

	/// <summary>The public members called <paramref name="name"/> that a value or type of <paramref name="type"/> has: inherited ones included, and for an interface, those of the interfaces it extends and of <see cref="object"/>.</summary>
	internal static List<MemberInfo> FindMembers(Type type, string name)
	{
		var members = new List<MemberInfo>();
		foreach (var member in type.GetMember(name, MemberFlags))
			if (IsUsable(member))
				members.Add(member);
		if (type.IsInterface)
		{
			foreach (var inherited in type.GetInterfaces())
				foreach (var member in inherited.GetMember(name, BindingFlags.Public | BindingFlags.Instance))
					if (IsUsable(member))
						members.Add(member);
			foreach (var member in typeof(object).GetMember(name, BindingFlags.Public | BindingFlags.Instance))
				members.Add(member);
		}

		return members;

		static bool IsUsable(MemberInfo member) => member switch
		{
			MethodInfo method => !method.IsSpecialName,
			PropertyInfo property => property.GetIndexParameters().Length == 0 && property.GetMethod is { IsPublic: true },
			_ => true,
		};
	}

	static bool IsStatic(MemberInfo member) => member switch
	{
		FieldInfo field => field.IsStatic,
		PropertyInfo property => property.GetMethod!.IsStatic,
		MethodBase method => method.IsStatic,
		EventInfo e => e.AddMethod?.IsStatic == true,
		_ => true, // a nested type
	};

	/// <summary>
	/// <see cref="FindMembers"/> for <c>Type.Name</c>, without the static members <paramref name="type"/>
	/// inherits from a type the script may not use. Granting a type grants what it declares, not what
	/// its bases do: <c>Action.CreateDelegate</c> is <see cref="Delegate"/>'s, and would make a delegate
	/// to any public method, which the sandbox exists to stop.
	/// </summary>
	List<MemberInfo> FindStaticMembers(Type type, string name)
	{
		var members = FindMembers(type, name);
		members.RemoveAll(m => IsStatic(m) && !program.Types.IsGranted(m.DeclaringType!));
		return members;
	}

	/// <summary>The fields, properties and methods of <paramref name="members"/> that are static, or with <paramref name="isStatic"/> false, that are not.</summary>
	internal static List<MemberInfo> OfStaticness(List<MemberInfo> members, bool isStatic)
	{
		var result = new List<MemberInfo>(members.Count);
		foreach (var member in members)
			if (IsStatic(member) == isStatic)
				result.Add(member);
		return result;
	}

	/// <summary>The methods of <paramref name="members"/> that are static, or with <paramref name="isStatic"/> false, that are not.</summary>
	internal static List<MethodInfo> MethodsOf(List<MemberInfo> members, bool isStatic)
	{
		var result = new List<MethodInfo>(members.Count);
		foreach (var member in members)
			if (member is MethodInfo method && method.IsStatic == isStatic)
				result.Add(method);
		return result;
	}

	/// <summary>
	/// Why a value of <paramref name="type"/> cannot be held in this slice: a ref struct (a span)
	/// lives only on the stack, which a variable's slot is not in the interpreter, and a pointer is
	/// unsafe code; <see langword="null"/> when it can.
	/// </summary>
	static string? Unholdable(Type type) =>
		type.IsByRefLike ? "ref struct types such as spans"
		: type.IsPointer || type.IsFunctionPointer ? "pointer types"
		: null;

	/// <summary><paramref name="type"/> when a value of it can be held, else <see cref="TypeSymbol.Error"/> with a diagnostic that says why not.</summary>
	TypeSymbol Holdable(SyntaxNode at, TypeSymbol type)
	{
		if (type.Kind != TypeKind.Clr || Unholdable(type.ClrType) is not { } why)
			return type;
		NotSupported(at, why);
		return TypeSymbol.Error;
	}

	/// <summary>
	/// Why this slice cannot read or write <paramref name="member"/>, as <see cref="Unusable"/> says
	/// for a method: a static abstract or virtual interface property, which C# reaches only through a
	/// type parameter (CS8926), or one whose value cannot be held (<see cref="Unholdable"/>).
	/// </summary>
	internal static string? UnusableMember(MemberInfo member) => member switch
	{
		FieldInfo field => Unholdable(field.FieldType),
		// Either accessor says: both have the property's modifiers. FindMembers keeps only properties
		// with a public getter today, so a write-only one never gets here; this does not depend on it.
		PropertyInfo property when (property.GetMethod ?? property.SetMethod) is { IsStatic: true, DeclaringType.IsInterface: true } accessor
			&& (accessor.IsAbstract || accessor.IsVirtual)
			=> "static abstract and static virtual interface members",
		PropertyInfo property => property.PropertyType.IsByRef ? "properties that return a reference" : Unholdable(property.PropertyType),
		_ => null,
	};

	/// <summary>Of several fields or properties of one name (one hiding another), the one declared in the most derived type.</summary>
	internal static MemberInfo MostDerived(IEnumerable<MemberInfo> members)
	{
		MemberInfo? best = null;
		foreach (var member in members)
			if (best is null || best.DeclaringType!.IsAssignableFrom(member.DeclaringType))
				best = member;
		return best!;
	}

	/// <summary><c>Type.Name</c>: a nested type, or a static field, property or constant.</summary>
	Target BindStaticMember(SyntaxNode node, TypeSymbol type, SyntaxNode nameNode)
	{
		var name = nameNode.Text;
		if (type.Kind != TypeKind.Clr || !CheckGranted(type, node))
			return Target.Of(new BoundError(node));

		if (NestedType(type.ClrType, name, 0) is { } nested)
			return RefuseNestedAfterArguments(node, nested) ? Target.Of(new BoundError(node)) : Target.Of(TypeSymbol.From(nested));

		var members = FindStaticMembers(type.ClrType, name);
		var statics = OfStaticness(members, isStatic: true);
		if (statics.Count == 0)
		{
			if (members.Count > 0)
				Report(DiagnosticCode.InstanceThroughType, node, name, type.Name);
			else
				Report(DiagnosticCode.UnknownMember, node, type.Name, name);
			return Target.Of(new BoundError(node));
		}

		return Target.Of(ReadMember(node, null, type, name, statics));
	}

	/// <summary>What a member of a <c>dynamic</c> value is, to an editor (<see cref="NameView"/>).</summary>
	static readonly NamedValue FoundWhenItRuns = new(TypeSymbol.Dynamic, "found when the script runs");
	/// <summary><c>value.Name</c>: an instance field or property.</summary>
	BoundExpression BindInstanceMember(SyntaxNode node, BoundExpression receiver, SyntaxNode nameNode)
	{
		var name = nameNode.Text;
		var type = receiver.Type;
		switch (type.Kind)
		{
			case TypeKind.Error:
				return new BoundError(node);
			case TypeKind.Dynamic:
				Mean(nameNode, FoundWhenItRuns);
				return BindDynamicMember(node, receiver, name);
			case TypeKind.Null or TypeKind.Void:
				Report(DiagnosticCode.UnknownMember, node, type.Name, name);
				return new BoundError(node);
		}

		if (type.IsNullableValue)
		{
			// The members of T? that C# code uses, as the operations Reqq already has for them.
			switch (name)
			{
				case "HasValue":
					MeanNamed(nameNode, TypeSymbol.Bool, "whether it is not null");
					return new BoundIsNull(node, receiver, negated: true);
				case "Value":
					MeanNamed(nameNode, type.WithoutNullable, "the value; an error when it is null");
					return new BoundConversion(node, receiver, type.WithoutNullable, ConversionKind.ExplicitNullable, IsChecked);
			}
		}

		// A tuple's element by its name or as 'ItemN', past the seventh too, as C# reads them (language design §4).
		if (type.IsTuple && TupleElementIndex(type, name) is { } element)
		{
			MeanNamed(nameNode, type.TupleElements[element], "an element of a tuple");
			return TupleElement(node, receiver, element);
		}

		if (!CheckGranted(type, node))
			return new BoundError(node);

		var members = FindMembers(type.ClrType, name);
		var instance = OfStaticness(members, isStatic: false);
		if (members.Count == 0 && !type.IsNullableValue && Receiving(program.Types.FindExtensions(name), type.ClrType) is { Length: > 0 } extensions)
		{
			// An extension method named without parentheses: a method group of its own, which is not done yet.
			if (IsGroupSite(node))
				return Unsupported(node, "an extension method as a delegate");
			ReportNotCalled(node, name, extensions, areExtensions: true);
			return new BoundError(node);
		}

		if (instance.Count == 0 || type.IsNullableValue)
		{
			if (type.IsNullableValue && members.Count > 0)
				return Unsupported(node, $"'.{name}' of a nullable value (use '.Value.{name}')");
			if (members.Count > 0)
				Report(DiagnosticCode.StaticThroughValue, node, name, TypeSymbol.From(members[0].DeclaringType!).Name);
			else
				Report(DiagnosticCode.UnknownMember, node, type.Name, name);
			return new BoundError(node);
		}

		return ReadMember(node, receiver, type, name, instance);
	}

	/// <summary>
	/// Tells the view of a word that the name <paramref name="node"/> ends with is one of <paramref name="methods"/> and
	/// <paramref name="extensions"/>: the first, until a call chooses (<see cref="MethodCall"/>).
	/// </summary>
	void MeanMethods(SyntaxNode node, List<MethodInfo> methods, MethodInfo[] extensions)
	{
		if (program.Word is not null && methods.Count + extensions.Length is var count and > 0)
			MeanMember(node, methods.Count > 0 ? methods[0] : extensions[0], others: count - 1, isExtension: methods.Count == 0);
	}
	/// <summary>A read of one of <paramref name="members"/>, which all have one name: a field, a property, or an error for a method group or an event.</summary>
	BoundExpression ReadMember(SyntaxNode node, BoundExpression? receiver, TypeSymbol type, string name, List<MemberInfo> members)
	{
		if (members.Any(m => m is MethodInfo))
		{
			if (program.Word is not null)
				MeanMethods(node, [.. members.OfType<MethodInfo>()], []);
			if (IsGroupSite(node))
				return new BoundMethodGroup(node, this, receiver is { Type: var t } && t == TypeSymbol.String ? ReadAsText(receiver) : receiver, name, [.. members.OfType<MethodInfo>()]);
			ReportNotCalled(node, name, members.OfType<MethodInfo>());
			return new BoundError(node);
		}

		// An event and a field or property of one name, one hiding the other (new): the most derived, as in C#.
		var member = MostDerived(members.Where(m => m is EventInfo or FieldInfo or PropertyInfo));
		if (program.Word is not null)
			MeanMember(node, member, member is FieldInfo or PropertyInfo && UnusableMember(member) is null ? DeclaredTypes.OfValue(member, type) : null);
		if (member is EventInfo @event)
			return ReadEvent(node, receiver, @event);
		if (UnusableMember(member) is { } why)
			return Unsupported(node, $"'{name}': {why}");
		switch (member)
		{
			case FieldInfo { IsLiteral: true } constant:
				// A const: its value, so int.MaxValue folds like a literal.
				return new BoundLiteral(node, constant.GetValue(null), TypeSymbol.From(constant.FieldType));
			case FieldInfo field:
				return Retyped(new BoundFieldAccess(node, receiver, field), DeclaredTypes.OfValue(field, type));
			case PropertyInfo property:
				return Retyped(new BoundPropertyAccess(node, receiver, property, [])
				{
					NullReadsAsEmpty = receiver is not null && CountsElements(property) && ReadsAsSequence(receiver.Type),
				}, DeclaredTypes.OfValue(property, type));
			default:
				Report(DiagnosticCode.UnknownMember, node, type.Name, name);
				return new BoundError(node);
		}
	}

	// ── Calls ───────────────────────────────────────────────────────────────────────

	/// <summary>
	/// <c>receiver.Name(arguments)</c> or <c>Type.Name(arguments)</c>: a method, or a type in a
	/// namespace or a type, made. With <paramref name="generic"/>, the <c>Name of T</c> around
	/// <paramref name="callee"/>: a generic method given its type arguments, or a generic type made.
	/// </summary>
	BoundExpression BindMemberCall(SyntaxNode call, SyntaxNode callee, List<SyntaxNode> argumentNodes, SyntaxNode? generic = null)
	{
		var children = callee.Children;
		var nameNode = children[^1];
		// 'Dictionary.KeyCollection of (string, int)(d)', of a type nested in a generic one: made.
		if (IsNestedInGenericValue(callee, generic is { } given ? TypeArgumentNodes(given).Count : 0))
			return BindObjectCreation(call, generic ?? callee, BindType(generic ?? callee), argumentNodes);
		var target = BindTarget(children[0]);
		if (nameNode.IsMissing || nameNode.Kind != NodeKind.Name)
			return BindArgumentsOnly(call, argumentNodes);
		var name = nameNode.Text;
		target = ColorColor(children[0], target, name);

		if (target.Namespace is not null || target.Ungranted is not null)
		{
			if (generic is not null)
				return BindObjectCreation(call, generic.Value, BindType(generic.Value), argumentNodes);
			var made = BindMemberTarget(callee);
			if (made.Type is { } madeType)
				return BindObjectCreation(call, callee, madeType, argumentNodes);
			ValueOf(made, callee);
			return BindArgumentsOnly(call, argumentNodes);
		}

		(List<TypeSymbol> Types, List<(string? Name, SyntaxNode? Explicit)> Names)? typeArguments = null;
		if (generic is not null)
		{
			// A nested generic type of a type is made, as Outer.Inner of int() always was; a method is given the type arguments.
			if (target.Type is { Kind: TypeKind.Clr } outer && NestedType(outer.ClrType, name, TypeArgumentNodes(generic.Value).Count) is not null)
				return BindObjectCreation(call, generic.Value, BindType(generic.Value), argumentNodes);
			var bound = BindTypeList(TypeArgumentNodes(generic.Value));
			if (bound.Types.Exists(t => t.Kind is not (TypeKind.Clr or TypeKind.Dynamic)))
				return BindArgumentsOnly(call, argumentNodes);
			typeArguments = bound;
			Note(nameNode, TextKind.Method); // in a type's place, by its look
		}

		if (target.Type is { } type)
		{
			if (type.Kind != TypeKind.Clr || !CheckGranted(type, callee))
				return BindArgumentsOnly(call, argumentNodes);
			if (generic is null && NestedType(type.ClrType, name, 0) is { } nested)
			{
				Note(nameNode, TextKind.Type);
				Mean(nameNode, nested);
				return RefuseNestedAfterArguments(callee, nested) ? BindArgumentsOnly(call, argumentNodes) : BindObjectCreation(call, callee, TypeSymbol.From(nested), argumentNodes);
			}

			var members = FindStaticMembers(type.ClrType, name);
			var methods = MethodsOf(members, isStatic: true);
			MeanMethods(callee, methods, []);
			if (generic is null && methods.Count == 0 && IsDelegateMember(OfStaticness(members, isStatic: true)))
				return BindDelegateCall(call, callee, ReadMember(callee, null, type, name, OfStaticness(members, isStatic: true)), argumentNodes);
			if (methods.Count == 0)
				return NoMethod(call, callee, type, name, members, argumentNodes, isStatic: true);
			return BindMethodCall(call, callee, null, name, methods, argumentNodes, CountedTypeArguments(typeArguments, name, methods), type);
		}

		var receiver = target.Value!;
		var receiverType = receiver.Type;
		switch (receiverType.Kind)
		{
			case TypeKind.Error:
				return BindArgumentsOnly(call, argumentNodes);
			case TypeKind.Dynamic when typeArguments is not null:
				BindArgumentsOnly(call, argumentNodes);
				return Unsupported(generic.GetValueOrDefault(), "type arguments on a call chosen when it runs");
			case TypeKind.Dynamic:
				Mean(nameNode, FoundWhenItRuns);
				return BindDynamic(call, DynamicKind.Call, name, null, receiver, BindArguments(argumentNodes), $"call .{name}", argumentNodes: argumentNodes);
			case TypeKind.Null or TypeKind.Void:
				Report(DiagnosticCode.UnknownMember, callee, receiverType.Name, name);
				return BindArgumentsOnly(call, argumentNodes);
		}

		if (receiverType.IsNullableValue)
		{
			if (program.Word is not null)
				MeanMethods(callee, MethodsOf(FindMembers(receiverType.ClrType, name), isStatic: false), []);
			if (program.Call is not null && MethodsOf(FindMembers(receiverType.ClrType, name), isStatic: false) is { Count: > 0 } nullable)
				LookAtCall(call, nullable);
			return BindNullableCall(call, callee, receiver, name, argumentNodes);
		}

		if (!CheckGranted(receiverType, callee))
			return BindArgumentsOnly(call, argumentNodes);

		var found = FindMembers(receiverType.ClrType, name);
		var instance = MethodsOf(found, isStatic: false);
		var extensions = Receiving(program.Types.FindExtensions(name), receiverType.ClrType);
		MeanMethods(callee, instance, extensions);
		if (instance.Count == 0 && generic is null && IsDelegateMember(OfStaticness(found, isStatic: false)))
			return BindDelegateCall(call, callee, ReadMember(callee, receiver, receiverType, name, OfStaticness(found, isStatic: false)), argumentNodes);
		if (instance.Count == 0 && extensions.Length == 0)
			return NoMethod(call, callee, receiverType, name, found, argumentNodes, isStatic: false);
		if (receiverType == TypeSymbol.String)
			receiver = ReadAsText(receiver);
		if (extensions.Length == 0)
			return BindMethodCall(call, callee, receiver, name, instance, argumentNodes, CountedTypeArguments(typeArguments, name, instance));
		return BindInstanceOrExtensionCall(call, callee, receiver, name, found, instance, extensions, argumentNodes,
			CountedTypeArguments(typeArguments, name, instance.Concat<MethodBase>(extensions)));
	}

	/// <summary>
	/// The extension method called <paramref name="name"/> that takes <paramref name="receiver"/> alone, as <c>await</c> looks
	/// for a <c>GetAwaiter()</c> and <c>do over</c> for a <c>GetEnumerator()</c> when the type has none of its own (C#'s rule,
	/// .NET interop §2): chosen by overload resolution among the granted ones, its type arguments inferred; null when none
	/// applies, or when two do equally well, which <paramref name="ambiguous"/> then says, as C# reports the ambiguity.
	/// </summary>
	Candidate? PatternExtension(string name, BoundExpression receiver, out string? ambiguous)
	{
		ambiguous = null;
		var extensions = Array.FindAll(Receiving(program.Types.FindExtensions(name), receiver.Type.ClrType), m => m.GetParameters().Length == 1);
		if (extensions.Length == 0)
			return null;
		var resolution = Resolve(extensions, [receiver], extension: true);
		if (resolution is { Best: { } best, Tie: { } tie })
		{
			ambiguous = $"two extension methods take it equally well, {Signature(best.Method)} and {Signature(tie.Method)}";
			return null;
		}

		return resolution.Best?.Method is MethodInfo { ContainsGenericParameters: false } method
			&& !method.GetParameters()[0].ParameterType.IsByRef ? resolution.Best : null;
	}

	/// <summary>
	/// A call of <paramref name="method"/> on <paramref name="receiver"/>: an instance method on it, or an extension method
	/// (<see cref="PatternExtension"/>) given it, converted to the <c>this</c> parameter's type.
	/// </summary>
	BoundMethodCall PatternCall(SyntaxNode node, BoundExpression receiver, MethodInfo method, string action) =>
		method.IsStatic
			? new BoundMethodCall(node, null, method, [Convert(receiver, TypeSymbol.From(method.GetParameters()[0].ParameterType), node)]) { Action = action }
			: new BoundMethodCall(node, receiver, method, []) { Action = action };

	/// <summary>
	/// The extension methods whose <c>this</c> parameter a value of <paramref name="receiver"/> can
	/// be given, before any type argument is known: the others are not candidates at all, so that
	/// <c>n.Count()</c> on an int says there is no <c>Count</c> rather than that its type arguments
	/// cannot be inferred. Which of the rest applies is overload resolution's to say.
	/// </summary>
	static MethodInfo[] Receiving(ReadOnlySpan<MethodInfo> extensions, Type receiver)
	{
		var receiving = new List<MethodInfo>(extensions.Length);
		foreach (var method in extensions)
			if (TypeScope.MayReceive(receiver, method.GetParameters()[0].ParameterType))
				receiving.Add(method);
		return [.. receiving];
	}

	/// <summary>
	/// <c>receiver.Name(arguments)</c> where <c>Name</c> is also an extension method (.NET interop §2,
	/// <i>Extension methods</i>): the instance methods first, as in C#, and the extension methods
	/// when none of those takes the arguments, the receiver passed as the first argument.
	/// </summary>
	BoundExpression BindInstanceOrExtensionCall(SyntaxNode call, SyntaxNode callee, BoundExpression receiver, string name, List<MemberInfo> found, List<MethodInfo> instance, MethodInfo[] extensions, List<SyntaxNode> argumentNodes, TypeSymbol[]? typeArguments)
	{
		LookAtCall(call, instance, extensions);
		var arguments = BindArguments(argumentNodes, instance, extensions);
		List<BoundExpression> withReceiver = [receiver, .. arguments];
		var names = ArgumentNames(argumentNodes);
		var receiverNames = names.IsDefault ? default : names.Insert(0, null);
		var hasInstance = instance.Count > 0;
		if (typeArguments is { Length: var arity })
		{
			// Type arguments written with 'of' pick the methods with that many type parameters, instance and extension alike,
			// as in C#: 'list.Contains of int(…)' is Enumerable's, as List's own Contains takes none. The count is wrong only
			// when no method of either kind has it, and the message then lists both kinds' counts; unless the name is a member that
			// is not an instance method, which says more, as below: 'sep.Join of string(…)' is string's static Join.
			if (!instance.Exists(m => GenericArity(m) == arity) && !Array.Exists(extensions, m => GenericArity(m) == arity))
			{
				if (!hasInstance && found.Count > 0)
					ReportNoMethod(callee, receiver.Type, name, found, isStatic: false);
				else
					ReportTypeArgumentCount(callee, name, [.. instance, .. extensions]);
				return new BoundError(call);
			}

			instance = instance.FindAll(m => GenericArity(m) == arity);
		}

		if (HasDynamic(arguments, instance.Concat(extensions)))
		{
			// As C#'s run-time binder: the instance methods when there are any, else the extension methods, chosen at run time too.
			if (MadeWith(callee, name, instance.Count > 0 ? instance : [.. extensions], typeArguments) is not { } made)
				return new BoundError(call);
			if (instance.Count > 0)
				return BindDynamicArgumentCall(call, callee, receiver, name, made, arguments, argumentNodes);
			return BindDynamic(call, DynamicKind.Call, name, [.. made], null, withReceiver, $"call .{name}", extension: true, argumentNodes: [receiver.Syntax, .. argumentNodes]);
		}

		// The instance methods' own errors when neither they nor an extension method take the arguments.
		if (instance.Count > 0 && (Resolve([.. instance], arguments, typeArguments, byReference: References.All, names: names, receiver: receiver.Type).Best is not null
			|| Resolve(extensions, withReceiver, typeArguments, extension: true, byReference: References.All, names: receiverNames).Best is null))
		{
			if (ResolveOverload(callee, name, [.. instance], arguments, argumentNodes, typeArguments, receiver: receiver.Type) is not var (method, converted, made))
				return new BoundError(call);
			return MethodCall(call, receiver, (MethodInfo)method, converted, made, receiver.Type);
		}

		// A member of the name that is not an instance method says more than an extension method that does not apply: 'separator.Join(…)' is string's static Join.
		if (!hasInstance && found.Count > 0 && Resolve(extensions, withReceiver, typeArguments, extension: true, byReference: References.All, names: receiverNames).Best is null)
		{
			// Unless a lambda's own error is why it does not apply: 'list.Count(lam x to x.Nope)' is LINQ's Count, and the property is not what is wrong.
			if (!ReportLambdaErrors(extensions, withReceiver, typeArguments, true, receiverNames, null))
				ReportNoMethod(callee, receiver.Type, name, found, isStatic: false);
			return new BoundError(call);
		}

		var resolved = ResolveOverload(callee, name, extensions, withReceiver, [callee.Children[0], .. argumentNodes], typeArguments, extension: true);
		if (resolved is not var (extension, withThis, inferred))
			return new BoundError(call);
		return MethodCall(call, null, (MethodInfo)extension, ReceiverReadsAsEmpty((MethodInfo)extension, receiver, withThis), inferred);
	}

	/// <summary>
	/// <paramref name="methods"/> as candidates for a site: those with as many type parameters as
	/// <paramref name="typeArguments"/>, made with them; all of them when none are written. When
	/// none is left, the error the call would have without a <c>dynamic</c> argument is reported
	/// now (RQ0141 for the count, RQ0142 for a constraint), not left to the run time, and the
	/// answer is <see langword="null"/>.
	/// </summary>
	List<MethodInfo>? MadeWith(SyntaxNode at, string name, List<MethodInfo> methods, TypeSymbol[]? typeArguments)
	{
		if (typeArguments is null)
			return methods;

		var made = new List<MethodInfo>(methods.Count);
		var sameArity = false;
		string? broken = null;
		foreach (var method in methods)
		{
			if (GenericArity(method) != typeArguments.Length)
				continue;
			sameArity = true;
			if (MakeGeneric(method, typeArguments, out _, out var why) is { } generic)
				made.Add(generic);
			else
				broken ??= why;
		}

		if (!sameArity)
			ReportTypeArgumentCount(at, name, methods);
		else if (made.Count == 0)
			Report(DiagnosticCode.TypeArgumentConstraint, at, $"'{name}'", broken);
		return made.Count == 0 ? null : made;
	}

	static readonly MethodInfo EmptyArray = typeof(Array).GetMethod(nameof(Array.Empty))!;

	/// <summary>
	/// The element type of the empty array a null receiver of an extension method reads as, when its
	/// <c>this</c> parameter is <c>IEnumerable</c>, <c>IEnumerable&lt;T&gt;</c> or an array, and the receiver's
	/// static type can hold a null and is not a string; otherwise <see langword="null"/>, and the
	/// receiver is passed as it is. One rule for the binder and the run-time binder, so a call means
	/// the same whether an argument is <c>dynamic</c> or not.
	/// </summary>
	internal static Type? EmptyElementOf(Type thisParameter, TypeSymbol receiver)
	{
		// An array too: .NET 10 gives Enumerable.Reverse an overload for T[], which an array receiver prefers.
		var element = thisParameter == typeof(System.Collections.IEnumerable) ? typeof(object)
			: thisParameter.IsConstructedGenericType && thisParameter.GetGenericTypeDefinition() == typeof(IEnumerable<>) ? thisParameter.GenericTypeArguments[0]
			: thisParameter.IsSZArray ? thisParameter.GetElementType()
			: null;
		return element is null || !receiver.CanBeNull || receiver == TypeSymbol.String ? null : element;
	}

	/// <summary>
	/// The arguments of an extension method, the first of which, the receiver, reads as empty when
	/// it is null and the <c>this</c> parameter is <c>IEnumerable</c> or <c>IEnumerable of T</c>
	/// (language design §5): <c>items.Where(…)</c> on a null <c>items</c> is empty. Any other
	/// <c>this</c> parameter takes the null, as in C#.
	/// </summary>
	ImmutableArray<BoundExpression> ReceiverReadsAsEmpty(MethodInfo method, BoundExpression receiver, ImmutableArray<BoundExpression> arguments)
	{
		var type = method.GetParameters()[0].ParameterType;
		if (EmptyElementOf(type, receiver.Type) is not { } element)
			return arguments;

		var first = arguments[0];
		var thisType = TypeSymbol.From(type);
		var empty = Convert(new BoundMethodCall(first.Syntax, null, EmptyArray.MakeGenericMethod(element), []), thisType, first.Syntax);
		return arguments.SetItem(0, new BoundCoalesce(first.Syntax, first, empty, thisType));
	}

	/// <summary>
	/// The type arguments after a generic method's <c>of</c>, counted as after a type's (language
	/// design §4): a list that no candidate takes as written, where some take one type argument, is
	/// one tuple type, so <c>Enumerable.Empty of (int, int)()</c> is an empty sequence of pairs as
	/// <c>List of (int, int)</c> is a list of them. Any other list is as written.
	/// </summary>
	TypeSymbol[]? CountedTypeArguments((List<TypeSymbol> Types, List<(string? Name, SyntaxNode? Explicit)> Names)? typeArguments, string name, IEnumerable<MethodBase> candidates)
	{
		if (typeArguments is not var (types, names))
			return null;
		var arities = candidates.Where(m => m.IsGenericMethodDefinition).Select(m => m.GetGenericArguments().Length);
		return [.. Counted(types, names, types.Count > 1 && !arities.Contains(types.Count) && arities.Contains(1), name)];
	}

	/// <summary>
	/// The type arguments <paramref name="types"/> give after <paramref name="owner"/>'s <c>of</c>: one tuple type
	/// of them all, with its element names, when the list is that (<paramref name="oneTuple"/>), else each as it is
	/// written, where a name has no element to name (RQ0186).
	/// </summary>
	List<TypeSymbol> Counted(List<TypeSymbol> types, List<(string? Name, SyntaxNode? Explicit)> names, bool oneTuple, string owner)
	{
		if (oneTuple)
			return [TupleType(types, ElementNames(names))];
		foreach (var (name, at) in names)
			if (at is { } named)
				Report(DiagnosticCode.TupleElementName, named, name, types.Count == 1
					? "a tuple has two or more elements, and one type in parentheses only groups it"
					: $"the types in this list are type arguments of '{owner}', not the elements of one tuple");
		return types;
	}

	/// <summary>The types <paramref name="nodes"/> write, each with the name <c>x as int</c> gives it, if any.</summary>
	(List<TypeSymbol> Types, List<(string? Name, SyntaxNode? Explicit)> Names) BindTypeList(List<SyntaxNode> nodes)
	{
		var types = new List<TypeSymbol>(nodes.Count);
		var names = new List<(string? Name, SyntaxNode? Explicit)>(nodes.Count);
		foreach (var node in nodes)
		{
			var named = node.Kind == NodeKind.Declaration;
			types.Add(BindType(named ? node.Children[^1] : node));
			names.Add(named ? (node.Text, node) : (null, null));
		}

		return (types, names);
	}

	/// <summary>The type nodes after <c>of</c> in a generic name: one, or those of a list in parentheses.</summary>
	static List<SyntaxNode> TypeArgumentNodes(SyntaxNode generic)
	{
		var node = generic.Children[^1];
		if (node.Kind != NodeKind.Tuple)
			return [node];
		var nodes = new List<SyntaxNode>();
		foreach (var child in node.Children)
			if (child.Kind != NodeKind.Token)
				nodes.Add(child);
		return nodes;
	}

	/// <summary>Whether <paramref name="members"/> is a field or a property of a delegate type, which <c>x.Handler(a)</c> calls, as in C#.</summary>
	internal static bool IsDelegateMember(List<MemberInfo> members) =>
		// An event among them is passed over when a field or property hides it (new); when the event is the most derived, there is nothing to call.
		members.Count > 0 && members.TrueForAll(m => m is EventInfo or FieldInfo or PropertyInfo) && MostDerived(members) switch
		{
			FieldInfo field => TypeSymbol.From(field.FieldType).IsDelegate,
			PropertyInfo property => property.GetIndexParameters().Length == 0 && TypeSymbol.From(property.PropertyType).IsDelegate,
			_ => false,
		};

	/// <summary>A call that names no method it can use: the reason, after the arguments are bound for their own errors.</summary>
	BoundExpression NoMethod(SyntaxNode call, SyntaxNode callee, TypeSymbol type, string name, List<MemberInfo> members, List<SyntaxNode> argumentNodes, bool isStatic)
	{
		ReportNoMethod(callee, type, name, members, isStatic);
		return BindArgumentsOnly(call, argumentNodes);
	}

	/// <summary>Why <paramref name="members"/> has no method <paramref name="name"/> to call: one of the other staticness, a member that is not a method, or none at all.</summary>
	void ReportNoMethod(SyntaxNode callee, TypeSymbol type, string name, List<MemberInfo> members, bool isStatic)
	{
		if (members.Any(m => m is MethodInfo method && method.IsStatic != isStatic))
		{
			var declaring = TypeSymbol.From(members.First(m => m is MethodInfo).DeclaringType!).Name;
			if (isStatic)
				Report(DiagnosticCode.InstanceThroughType, callee, name, type.Name);
			else
				Report(DiagnosticCode.StaticThroughValue, callee, name, declaring);
		}
		else if (MostDerived(members.Where(m => m is EventInfo or FieldInfo or PropertyInfo)) is EventInfo @event)
		{
			// Raising an event is for the type that declares it, as in C#: RQ0160 says what can be done with one.
			Report(DiagnosticCode.EventUse, callee, @event.Name);
		}
		else if (members.Count > 0)
		{
			Report(DiagnosticCode.NotAMethod, callee, name);
		}
		else
		{
			Report(DiagnosticCode.UnknownMember, callee, type.Name, name);
		}
	}

	/// <summary>The methods of <c>T?</c> that C# code uses, as the operations Reqq already has: <c>GetValueOrDefault()</c> and <c>GetValueOrDefault(d)</c>.</summary>
	BoundExpression BindNullableCall(SyntaxNode call, SyntaxNode callee, BoundExpression receiver, string name, List<SyntaxNode> argumentNodes)
	{
		var underlying = receiver.Type.WithoutNullable;
		if (name == "GetValueOrDefault" && argumentNodes.Count <= 1)
		{
			if (argumentNodes.Count == 0)
				return new BoundCoalesce(call, receiver, new BoundDefault(call, underlying), underlying);

			// A dynamic argument converts to T here, as 'i as int = d' does, and the result is T (#5): Nullable<T> has one
			// GetValueOrDefault that takes a value, so a choice made when the call runs could only make the same one.
			// Its one parameter, as .NET names it, takes the argument by name too.
			var argument = argumentNodes[0];
			var value = ArgumentValue(argument);
			if (argument.Kind == NodeKind.NamedArgument && argument.Text != "defaultValue")
			{
				Report(DiagnosticCode.NoParameterNamed, argument, Signature(receiver.Type.ClrType.GetMethod(name, [underlying.ClrType])!), argument.Text);
				BindValue(value);
				return new BoundError(call);
			}

			var fallback = Convert(BindMember(value), underlying, value);
			// Nothing to run: a constant, or a variable, whose value is the same read now or when the receiver is null.
			if (fallback is BoundLiteral or BoundDefault or BoundVariable or BoundError)
				return new BoundCoalesce(call, receiver, fallback, underlying);

			// The argument of a .NET call runs whether or not the value is null, as in C#: 'default' alone would skip it.
			// Spilled after the receiver, so their effects come in the order they are written.
			var spilled = ImmutableArray.CreateBuilder<BoundAssignment>(2);
			if (receiver is not BoundVariable)
				receiver = Spill(receiver);
			fallback = Spill(fallback);
			return new BoundSequence(call, spilled.ToImmutable(), new BoundCoalesce(call, receiver, fallback, underlying));

			BoundVariable Spill(BoundExpression value)
			{
				var temporary = Temporary(value.Type);
				spilled.Add(new BoundAssignment(value.Syntax, temporary, value));
				return new BoundVariable(value.Syntax, temporary);
			}
		}

		BindArgumentsOnly(call, argumentNodes);
		return Unsupported(callee, $"'.{name}' of a nullable value (use '.Value.{name}')");
	}

	BoundExpression BindArgumentsOnly(SyntaxNode call, List<SyntaxNode> argumentNodes)
	{
		// A lambda among them is left unbound: it has nothing to take a type from. So is a '.name', as whose item it is depends on
		// what is called. An 'out' or 'ref' is not wrong here, only unused.
		foreach (var argument in argumentNodes)
		{
			if (ArgumentValue(argument) is { Kind: not NodeKind.ByReference } value && !program.HasItem(value))
				BindValue(value);
		}

		MeanSkipped(argumentNodes);
		return new BoundError(call);
	}

	BoundExpression BindMethodCall(SyntaxNode call, SyntaxNode at, BoundExpression? receiver, string name, List<MethodInfo> methods, List<SyntaxNode> argumentNodes, TypeSymbol[]? typeArguments = null, TypeSymbol? type = null)
	{
		LookAtCall(call, methods);
		var arguments = BindArguments(argumentNodes, methods);
		if (HasDynamic(arguments, methods))
		{
			// The site chooses among methods already given their type arguments, so it infers nothing.
			if (MadeWith(at, name, methods, typeArguments) is not { } made)
				return new BoundError(call);
			return BindDynamicArgumentCall(call, at, receiver, name, made, arguments, argumentNodes);
		}

		type ??= receiver?.Type;
		var resolved = ResolveOverload(at, name, [.. methods], arguments, argumentNodes, typeArguments, receiver: type);
		if (resolved is not var (method, converted, inferred))
			return new BoundError(call);
		return MethodCall(call, receiver, (MethodInfo)method, converted, inferred, type);
	}

	/// <summary>
	/// The call of the method overload resolution chose; a try-call (.NET interop §2, <i>Try-calls</i>)
	/// when its last argument is the hidden variable <see cref="ResolveOverload"/> passes for the
	/// <c>out</c> argument left out: the variable's value as a <c>T?</c> when the method returns
	/// <see langword="true"/>, null otherwise. What it gives has the element names and <c>dynamic</c> that
	/// <paramref name="typeArguments"/> and <paramref name="type"/>, the type it is called on, say (<see cref="DeclaredTypes"/>).
	/// </summary>
	BoundExpression MethodCall(SyntaxNode call, BoundExpression? receiver, MethodInfo method, ImmutableArray<BoundExpression> arguments, TypeSymbol[]? typeArguments, TypeSymbol? type = null)
	{
		// Not a delegate's Invoke: the name called is the delegate's then, which may be 'Invoke' too, and 'f.Invoke()' has been noted.
		if (program.Word is not null && !(method.Name == "Invoke" && typeof(Delegate).IsAssignableFrom(method.DeclaringType)))
			MeanMember(call, method, others: null, isExtension: method.IsStatic && type is null, named: method.Name);
		LookAtChosen(call, method);
		(method, arguments) = RegexTimed(call, method, arguments);
		var made = new BoundMethodCall(call, receiver, method, arguments);
		if (arguments is not [.., BoundByReference { Variable: { Kind: VariableKind.Temporary } hidden }])
			return Retyped(made, DeclaredTypes.OfReturn(method, type, typeArguments));
		return new BoundOrNull(call, made, Convert(new BoundVariable(call, hidden), TypeSymbol.NullableOf(hidden.Type!), call));
	}

	/// <summary>
	/// A type called: its constructor, chosen by overload resolution. A value type called with no
	/// arguments and no parameterless constructor of its own is its default value, as in C#.
	/// </summary>
	BoundExpression BindObjectCreation(SyntaxNode call, SyntaxNode at, TypeSymbol type, List<SyntaxNode> argumentNodes)
	{
		if (type.Kind != TypeKind.Clr || !CheckGranted(type, at))
			return BindArgumentsOnly(call, argumentNodes);

		var clr = type.ClrType;
		if (Unholdable(clr) is { } unholdable)
		{
			NotSupported(at, unholdable);
			return BindArgumentsOnly(call, argumentNodes);
		}

		// An enum has no constructors: calling one is its cast (numeric model §4).
		if (clr.IsEnum)
			return BindCast(call, at, type, argumentNodes);

		string? why = clr switch
		{
			{ IsInterface: true } => "it is an interface",
			{ IsAbstract: true, IsSealed: true } => "it is a static class",
			{ IsAbstract: true } => "it is abstract",
			_ when typeof(Delegate).IsAssignableFrom(clr) => "it is a delegate type; delegates come with lambdas",
			_ => null,
		};
		if (why is not null)
		{
			Report(DiagnosticCode.CannotCreate, at, type.Name, why);
			return BindArgumentsOnly(call, argumentNodes);
		}

		var constructors = clr.GetConstructors();
		// 'array 2d of int(3, 4)' takes a length for each dimension, as C#'s 'new int[3, 4]'; .NET's other constructor, with lower bounds too, is no C#.
		if (clr.IsVariableBoundArray)
			constructors = [.. constructors.Where(c => c.GetParameters().Length == clr.GetArrayRank())];
		LookAtCall(call, constructors);
		if (clr.IsValueType && argumentNodes.Count == 0 && !constructors.Any(c => c.GetParameters().Length == 0))
			return new BoundDefault(call, type);
		if (constructors.Length == 0)
		{
			Report(DiagnosticCode.CannotCreate, at, type.Name, "it has no public constructor");
			return BindArgumentsOnly(call, argumentNodes);
		}

		var arguments = BindArguments(argumentNodes, constructors);
		if (HasDynamic(arguments, constructors))
			return BindDynamicCreation(call, type, constructors, arguments, argumentNodes);
		// One value that no constructor takes: the type's cast, as int(x) is (numeric model §4), so every type is called one way.
		// A constructor that takes it wins, so a call that can make an object always does. With no cast either, the
		// constructors' error says why, but text is read where the type reads it, as for int("10"). A null
		// literal is not cast: calling a type never gives null for one, which is a mistake, not a conversion.
		(MethodBase Method, ImmutableArray<BoundExpression> Arguments, TypeSymbol[]? TypeArguments)? resolved = null;
		if (arguments is [{ Type.Kind: not (TypeKind.Error or TypeKind.Null) } only] && only is not BoundByReference && ArgumentNames(argumentNodes).IsDefault)
		{
			var resolution = Resolve(constructors, arguments, byReference: References.All, receiver: type);
			// The constructor found here is the one ResolveOverload would find: taken as it is, not resolved twice.
			if (resolution is { Best: { } best, Tie: null })
				resolved = (best.Method, Arguments(at, best, arguments, argumentNodes, extension: false, inferred: false), null);
			else if (resolution is { Best: null, Unusable: null })
			{
				if (TryConvertExplicitly(only, type, call) is { } cast)
					return cast;
				if (only.Type == TypeSymbol.String && ReadFromText(only, type, call) is { } read)
					return read;
			}
		}

		resolved ??= ResolveOverload(at, type.Name, constructors, arguments, argumentNodes, receiver: type);
		if (resolved is not var (constructor, converted, _))
			return new BoundError(call);
		LookAtChosen(call, constructor);
		var (timed, withTimeout) = RegexTimed(call, (ConstructorInfo)constructor, converted);
		return new BoundObjectCreation(call, timed, withTimeout, type);
	}

	static readonly MethodInfo TimeSpanFromTicks = typeof(TimeSpan).GetMethod(nameof(TimeSpan.FromTicks), [typeof(long)])!;

	static readonly MethodInfo RegexAtMost = typeof(Runtime.RegexLimit).GetMethod(nameof(Runtime.RegexLimit.AtMost))!;

	/// <summary>
	/// A <see cref="Regex"/> constructor or static method that names no match timeout, swapped for its overload that takes one,
	/// given the scope's <see cref="TypeScope.RegexTimeout"/> (and <see cref="RegexOptions.None"/> when the call names no
	/// options), so a script's pattern cannot backtrack for ever (.NET interop §1, decided 2026-12-19). Anything else, and
	/// every call when the host turned the timeout off, is left as it is, but that a timeout the call names is held to the
	/// scope's <see cref="TypeScope.RegexLimit"/>. Instance methods take the timeout of their
	/// <see cref="Regex"/>, which was made with one.
	/// </summary>
	(T Method, ImmutableArray<BoundExpression> Arguments) RegexTimed<T>(SyntaxNode at, T method, ImmutableArray<BoundExpression> arguments) where T : MethodBase
	{
		var timeout = program.Types.RegexTimeout;
		if (program.Types.RegexLimit is { } most && RegexTimeoutParameter(method) is var named and >= 0 && named < arguments.Length)
			return (method, arguments.SetItem(named, new BoundMethodCall(at, null, RegexAtMost, [arguments[named], new BoundLiteral(at, most.Ticks, TypeSymbol.From(typeof(long)))])));
		// The Regex check first: it is cheap, and GetParameters copies an array for every call bound.
		if (RegexTimedOverload(method, timeout, out var addsOptions) is not T timed || method.GetParameters().Length != arguments.Length)
			return (method, arguments);
		var ticks = new BoundMethodCall(at, null, TimeSpanFromTicks, [new BoundLiteral(at, timeout.Ticks, TypeSymbol.From(typeof(long)))]);
		return (timed, addsOptions ? [.. arguments, new BoundDefault(at, TypeSymbol.From(typeof(RegexOptions))), ticks] : [.. arguments, ticks]);
	}

	/// <summary>The index of the match timeout among the parameters of <paramref name="method"/>, a <see cref="Regex"/> constructor or static method; -1 for none, or for another method.</summary>
	internal static int RegexTimeoutParameter(MethodBase method) =>
		method.DeclaringType != typeof(Regex) || !method.IsStatic && method is MethodInfo ? -1
			: Array.FindIndex(method.GetParameters(), p => p.ParameterType == typeof(TimeSpan));

	/// <summary>
	/// The overload of a <see cref="Regex"/> constructor or static method <paramref name="method"/> that takes a match timeout
	/// after its own parameters, and <paramref name="addsOptions"/> when <see cref="RegexOptions"/> come before the
	/// timeout; null when <paramref name="method"/> is no such call, names a timeout already, has no such overload, or
	/// <paramref name="timeout"/> is none. The binder's (<see cref="RegexTimed"/>) and the run-time binder's.
	/// </summary>
	internal static MethodBase? RegexTimedOverload(MethodBase method, TimeSpan timeout, out bool addsOptions)
	{
		addsOptions = false;
		if (method.DeclaringType != typeof(Regex) || !method.IsStatic && method is MethodInfo || timeout == Timeout.InfiniteTimeSpan)
			return null;
		var parameters = method.GetParameters();
		if (parameters.Any(p => p.ParameterType == typeof(TimeSpan)))
			return null;
		addsOptions = parameters.Length == 0 || parameters[^1].ParameterType != typeof(RegexOptions);
		Type[] wanted = [.. parameters.Select(p => p.ParameterType), .. addsOptions ? [typeof(RegexOptions)] : Type.EmptyTypes, typeof(TimeSpan)];
		return method is ConstructorInfo
			? typeof(Regex).GetConstructor(wanted)
			: typeof(Regex).GetMethod(method.Name, BindingFlags.Public | BindingFlags.Static, wanted);
	}

	// ── Indexers ────────────────────────────────────────────────────────────────────

	/// <summary><c>target[arguments]</c>: an array element, or an indexer chosen by overload resolution.</summary>
	BoundExpression BindIndex(SyntaxNode node)
	{
		var children = node.Children;
		var argumentNodes = new List<SyntaxNode>();
		for (var i = 1; i < children.Length; i++)
			if (children[i].Kind != NodeKind.Token)
				argumentNodes.Add(children[i]);

		var target = ValueOf(BindTarget(children[0]), children[0]);
		var type = target.Type;
		switch (type.Kind)
		{
			case TypeKind.Error:
				return BindArgumentsOnly(node, argumentNodes);
			case TypeKind.Dynamic:
				return BindDynamic(node, DynamicKind.GetIndex, "this[]", null, target, BindArguments(argumentNodes), "index it", argumentNodes: argumentNodes);
		}

		if (type.Kind == TypeKind.Clr && type.ClrType.IsArray)
		{
			var rank = type.ClrType.GetArrayRank();
			if (argumentNodes.Count != rank)
			{
				Report(DiagnosticCode.ArgumentCount, node, type.Name, rank == 1 ? "1 index" : $"{rank} indexes");
				return BindArgumentsOnly(node, argumentNodes);
			}

			var indices = ImmutableArray.CreateBuilder<BoundExpression>(rank);
			foreach (var argument in argumentNodes)
				indices.Add(Convert(BindExpression(argument), TypeSymbol.Int, argument));
			return Retyped(new BoundArrayElement(node, target, indices.MoveToImmutable()) { NullReadsAsEmpty = true }, type.ElementType!);
		}

		if (type.Kind != TypeKind.Clr || type.IsNullableValue || Indexers(type.ClrType) is not { Count: > 0 } indexers)
		{
			Report(DiagnosticCode.NotIndexable, node, type.Name);
			return BindArgumentsOnly(node, argumentNodes);
		}

		if (!CheckGranted(type, node))
			return BindArgumentsOnly(node, argumentNodes);

		// 'out' and 'ref' pass a variable to a method's or a constructor's parameter only: an indexer takes neither in C#,
		// and one from another language that did would need the interpreter to copy back through it too (RQ0159).
		if (argumentNodes.Any(a => ArgumentValue(a).Kind == NodeKind.ByReference))
		{
			foreach (var argument in argumentNodes)
				BindValue(ArgumentValue(argument));
			return new BoundError(node);
		}

		var bound = BindArguments(argumentNodes, [.. indexers.Select(p => p.GetMethod!)]);
		var candidates = indexers;
		if (TupleKey(node, indexers, bound, argumentNodes) is { } key)
		{
			bound = [key.Value];
			argumentNodes = [node];
			candidates = key.Indexers;
		}

		if (HasDynamic(bound, []))
			return BindDynamicIndexer(node, target, indexers, bound, argumentNodes);
		var resolved = ResolveOverload(node, "this[]", [.. candidates.Select(p => p.GetMethod!)], bound, argumentNodes, receiver: type);
		if (resolved is not var (getter, arguments, _))
			return new BoundError(node);
		var indexer = indexers.First(p => p.GetMethod == getter);
		return Retyped(new BoundPropertyAccess(node, target, indexer, arguments)
		{
			NullReadsAsEmpty = ReadsAsSequence(type),
		}, DeclaredTypes.OfValue(indexer, type));
	}

	/// <summary>The indexers of <paramref name="type"/> with a public getter: its default members, an interface's inherited ones included.</summary>
	internal static List<PropertyInfo> Indexers(Type type)
	{
		var indexers = new List<PropertyInfo>();
		Add(type);
		if (type.IsInterface)
			foreach (var inherited in type.GetInterfaces())
				Add(inherited);
		return indexers;

		void Add(Type t)
		{
			foreach (var member in t.GetDefaultMembers())
				if (member is PropertyInfo { GetMethod.IsPublic: true } property && property.GetIndexParameters().Length > 0)
					indexers.Add(property);
		}
	}

	// ── Assignment to members ───────────────────────────────────────────────────────

	/// <summary>
	/// <c>a.b = value</c> or <c>a[i] = value</c>, and the compound forms. In a compound assignment the
	/// receiver and the indexes are evaluated once, into temporaries, as C# does.
	/// </summary>
	BoundStatement? BindMemberAssignment(SyntaxNode clause, SyntaxNode targetNode, SyntaxNode valueNode)
	{
		var statements = ImmutableArray.CreateBuilder<BoundStatement>();
		var adds = clause.TokenKind is TokenKind.PlusEquals or TokenKind.MinusEquals;
		var saved = eventSite;
		if (adds && targetNode.Kind == NodeKind.MemberAccess)
			eventSite = targetNode;
		var target = BindAssignmentTarget(targetNode, clause.TokenKind != TokenKind.Equals ? statements : null);
		eventSite = saved;
		if (target is null)
		{
			BindValue(valueNode); // a lambda is left alone: what would give it its type is what failed
			return null;
		}

		if (target is BoundEventAccess @event)
			return BindEventAssignment(clause, @event, valueNode);

		BoundExpression value;
		BoundExpression? operand = null;
		if (clause.TokenKind == TokenKind.Equals)
		{
			value = BindValue(valueNode);
			if (target is BoundDynamicOperation)
				value = Natural(value);
		}
		else
		{
			// A lambda or a method group added to a delegate takes the delegate's type (BindDelegateBinary).
			operand = adds ? BindValue(valueNode) : BindExpression(valueNode);
			// A lambda or a method group added to a member of a dynamic value has no delegate type to take
			// there: its natural one, so it is a handler like a variable of that type (or its error says why not).
			// When it runs, it takes the member's own type if that has the same signature (DynamicBinder.Retypes).
			var written = operand is BoundUnboundFunction;
			if (adds && written && target is BoundDynamicOperation { Site: DynamicBinder { Kind: DynamicKind.GetMember } })
				operand = Natural(operand);
			// A handler of a delegate type added to a member of a dynamic value: an event or a delegate,
			// which is known only when it runs (DynamicBinder.Handler). Any other operand is read, added and written.
			if (adds && target is BoundDynamicOperation { Site: DynamicBinder { Kind: DynamicKind.GetMember } member } dynamicMember
				&& operand.Type.IsDelegate)
			{
				var site = member.ForHandler(clause.TokenKind == TokenKind.PlusEquals, operand, written);
				BoundStatement handler = new BoundExpressionStatement(clause,
					new BoundDynamicOperation(clause, site, dynamicMember.Receiver, [.. dynamicMember.Arguments, Convert(operand, TypeSymbol.Dynamic, valueNode)]));
				if (statements.Count == 0)
					return handler;
				statements.Add(handler);
				return new BoundBlock(clause, statements.ToImmutable());
			}
			value = clause.TokenKind == TokenKind.BarBarEquals
				? Concatenate(clause, target, operand, "")
				: BindBinary(clause, CompoundOperator(clause.TokenKind), target, operand);
		}

		BoundStatement assignment;
		if (target is BoundDynamicOperation { Site: DynamicBinder read } dynamic)
		{
			// A member or element of a dynamic value, or an indexer with a dynamic index: written by the
			// matching site, which converts the value to the member's type when it runs.
			if (value.Type.Kind == TypeKind.Error)
				return null;
			var write = read.ForWrite(value.Type.Kind == TypeKind.Dynamic ? null : value);
			assignment = new BoundExpressionStatement(clause,
				new BoundDynamicOperation(clause, write, dynamic.Receiver, [.. dynamic.Arguments, Convert(value, TypeSymbol.Dynamic, valueNode)]));
		}
		else
		{
			value = operand is null ? Convert(value, target.Type, valueNode) : ConvertCompound(value, target.Type, operand, clause);
			// A 'dynamic' element is read as 'dynamic' and written as the object it is.
			var place = Written(target);
			assignment = MemberAssignment(clause, place, ReferenceEquals(place, target) ? value : Convert(value, place.Type, valueNode));
		}
		if (statements.Count == 0)
			return assignment;
		statements.Add(assignment);
		return new BoundBlock(clause, statements.ToImmutable());
	}

	/// <summary>
	/// The member or element an assignment writes, checked for being writable; <see langword="null"/>
	/// when it is not (a diagnostic says why). With <paramref name="once"/>, a receiver or index that
	/// is not a variable or a constant is evaluated into a temporary first, so a compound assignment
	/// reads and writes the same place.
	/// </summary>
	/// <remarks>
	/// A place of a type that says more than its .NET type, a <c>dynamic</c> element say, comes back read as
	/// that type (<see cref="Retyped"/>), so that a compound assignment reads it as one and a lambda takes its
	/// names (language design §4); <see cref="Written"/> gives the place itself.
	/// </remarks>
	BoundExpression? BindAssignmentTarget(SyntaxNode node, ImmutableArray<BoundStatement>.Builder? once)
	{
		var bound = node.Kind == NodeKind.Index ? BindIndex(node) : BindMemberAccess(node);
		var written = Written(bound);
		var place = CheckedPlace(node, written, once);
		return place is null || ReferenceEquals(written, bound) ? place : Retyped(place, bound.Type);
	}

	/// <summary>The place a target given by <see cref="BindAssignmentTarget"/> writes: the member or element under the conversion that only retypes it.</summary>
	static BoundExpression Written(BoundExpression target) =>
		target is BoundConversion { Kind: ConversionKind.Identity or ConversionKind.ToDynamic, Operand: var written and (BoundFieldAccess or BoundPropertyAccess or BoundArrayElement) } ? written : target;

	/// <summary>The member or element <paramref name="bound"/> for <see cref="BindAssignmentTarget"/>, checked for being writable.</summary>
	BoundExpression? CheckedPlace(SyntaxNode node, BoundExpression bound, ImmutableArray<BoundStatement>.Builder? once)
	{
		switch (bound)
		{
			case BoundError:
				return null;
			case BoundEventAccess @event:
				// Its accessor is called once, with the receiver evaluated once: nothing to spill.
				return @event;
			case BoundFieldAccess field:
				if (field.Field.IsInitOnly)
					return ReadOnly(node, field.Field.Name);
				if (!IsWritableReceiver(field.Receiver, node, field.Field.Name))
					return null;
				return once is null ? field : new BoundFieldAccess(node, SpillPlace(field.Receiver, once), field.Field);
			case BoundPropertyAccess property:
			{
				var setter = property.Property.SetMethod;
				var name = property.Arguments.IsEmpty ? property.Property.Name : "this[]";
				// Regex.CacheSize is the host's process's: the one setting of it the safe core has (.NET interop §1).
				if (setter is not { IsPublic: true } || IsInitOnly(setter)
					|| setter.IsStatic && setter.DeclaringType == typeof(Regex) && !program.Types.AllowsEverything)
					return ReadOnly(node, name);
				if (!IsWritableReceiver(property.Receiver, node, name))
					return null;
				return once is null ? property
					: new BoundPropertyAccess(node, SpillPlace(property.Receiver, once), property.Property, [.. property.Arguments.Select(a => Spill(a, once)!)]);
			}
			case BoundArrayElement element:
				return once is null ? element : new BoundArrayElement(node, Spill(element.Array, once)!, [.. element.Indices.Select(i => Spill(i, once)!)]);
			case BoundDynamicOperation { Site: DynamicBinder { Kind: DynamicKind.GetMember or DynamicKind.GetIndex } } dynamic:
				// Whether it can be written is known only when it runs (RQ1005). An indexer of a receiver whose
				// type is static, read with a dynamic index, is checked as with a static index: a struct that is
				// not a variable is a copy, and the write would be lost. A value the script made dynamic itself,
				// dynamic(x), is a dynamic like any other: its box is what is written.
				if (dynamic.Site is DynamicBinder { Kind: DynamicKind.GetIndex, HasStaticCandidates: true }
					&& dynamic.Receiver is BoundConversion { Kind: ConversionKind.ToDynamic, Operand: var original }
					&& !IsWritableReceiver(original, node, "this[]"))
					return null;
				return once is null ? dynamic
					: new BoundDynamicOperation(node, dynamic.Site, Spill(dynamic.Receiver, once), [.. dynamic.Arguments.Select(a => Spill(a, once)!)]);
			case BoundLiteral:
				return ReadOnly(node, node.Children[^1].Text);
			default:
				Report(DiagnosticCode.InvalidAssignmentTarget, node);
				return null;
		}

		BoundExpression? ReadOnly(SyntaxNode at, string name)
		{
			Report(DiagnosticCode.ReadOnlyMember, at, name);
			return null;
		}
	}

	/// <summary>
	/// Whether a member of <paramref name="receiver"/> may be assigned: a reference, a value-type
	/// variable, or a value-type field of either, as C# has it: <c>t.Item9</c> (in <c>t.Rest</c>) and
	/// <c>n.outer.a</c> (<see cref="MemberAssignment"/> writes them). A value type anywhere else is a
	/// copy, and assigning to its member would be lost (C#'s CS1612): <see cref="DiagnosticCode.CopyNotAssignable"/>.
	/// </summary>
	bool IsWritableReceiver(BoundExpression? receiver, SyntaxNode at, string member)
	{
		if (IsVariable(receiver))
		{
			// A struct in a read-only variable, a do using's or one given with 'using', is read-only through and
			// through, as C#'s CS1654: no field, property or indexer is assigned through it (each assignment comes here). A
			// call that changes it is allowed, as in C#.
			if (ReadOnlyStruct(receiver) is { } variable)
				return Writable(variable, at);
			return true;
		}

		Report(DiagnosticCode.CopyNotAssignable, at, member, receiver!.Type.Name);
		return false;

		static bool IsVariable(BoundExpression? receiver) =>
			receiver is null or BoundVariable || !receiver.Type.ClrType.IsValueType || receiver.Type.Kind != TypeKind.Clr
			|| Unretyped(receiver) is BoundFieldAccess { Field.IsInitOnly: false } field && IsVariable(field.Receiver);

		// The read-only variable a struct receiver is in, through fields of structs; null for any other receiver.
		static VariableSymbol? ReadOnlyStruct(BoundExpression? receiver) =>
			receiver is null || receiver.Type.Kind != TypeKind.Clr || !receiver.Type.ClrType.IsValueType ? null
			: receiver is BoundVariable { Variable: { IsReadOnly: true } variable } ? variable
			: Unretyped(receiver) is BoundFieldAccess field ? ReadOnlyStruct(field.Receiver)
			: null;
	}

	/// <summary>A field read under the conversions that only retype it (its tuple element names); anything else as it is.</summary>
	static BoundExpression? Unretyped(BoundExpression? expression) =>
		expression is BoundConversion { Kind: ConversionKind.Identity, Operand: BoundFieldAccess field } ? field : expression;

	/// <summary>
	/// A receiver for a compound assignment, evaluated once: a value-type field of a value-type field
	/// stays the field, so the write reaches it, and only what holds it is spilled.
	/// </summary>
	BoundExpression? SpillPlace(BoundExpression? receiver, ImmutableArray<BoundStatement>.Builder once) =>
		Unretyped(receiver) is BoundFieldAccess { Type.ClrType.IsValueType: true } field
			? new BoundFieldAccess(field.Syntax, SpillPlace(field.Receiver, once), field.Field)
			: Spill(receiver, once);

	/// <summary>
	/// <c>place = value</c> for a member or an element. A member of a value-type field of a value type,
	/// <c>t.Rest.Item2</c> or <c>n.Item1.Item1</c>, has no place of its own to write in the tiers: the
	/// field is copied out, changed and copied back, as many levels as there are, after what holds it
	/// and the value are evaluated (in C#'s order). Nothing else can see the copy in between.
	/// </summary>
	BoundStatement MemberAssignment(SyntaxNode at, BoundExpression place, BoundExpression value)
	{
		if (Unretyped(ReceiverOf(place)) is not BoundFieldAccess { Type.ClrType.IsValueType: true })
		{
			// A compound assignment reads the same place first, and so does a 'change', so a null receiver is found by that.
			if (Unretyped(place) is IWrittenPlace written && !(at.Kind == NodeKind.Assignment && at.TokenKind != TokenKind.Equals) && at.Kind is not (NodeKind.ChangeWhen or NodeKind.ChangeDefault))
				written.IsWritten = true;
			return new BoundMemberAssignment(at, place, value);
		}

		var statements = ImmutableArray.CreateBuilder<BoundStatement>();
		place = WithReceiver(place, SpillPlace(ReceiverOf(place), statements));
		Write(place, value is BoundVariable ? value : Once(value, statements));
		return new BoundBlock(at, statements.ToImmutable());

		void Write(BoundExpression target, BoundExpression written)
		{
			if (Unretyped(ReceiverOf(target)) is BoundFieldAccess { Type.ClrType.IsValueType: true } field)
			{
				var copy = Temporary(field.Type);
				statements.Add(new BoundAssignment(at, copy, field));
				statements.Add(new BoundMemberAssignment(at, WithReceiver(target, new BoundVariable(at, copy)), written));
				Write(field, new BoundVariable(at, copy));
			}
			else
				statements.Add(new BoundMemberAssignment(at, target, written));
		}

		static BoundExpression? ReceiverOf(BoundExpression target) => target switch
		{
			BoundFieldAccess field => field.Receiver,
			BoundPropertyAccess property => property.Receiver,
			_ => null,
		};

		static BoundExpression WithReceiver(BoundExpression target, BoundExpression? receiver) => target switch
		{
			BoundFieldAccess field => new BoundFieldAccess(field.Syntax, receiver, field.Field),
			BoundPropertyAccess property => new BoundPropertyAccess(property.Syntax, receiver, property.Property, property.Arguments),
			_ => target,
		};
	}

	/// <summary>A value evaluated once into a temporary, unless it is a variable or a constant already; a value-type receiver is always a variable here.</summary>
	BoundExpression? Spill(BoundExpression? value, ImmutableArray<BoundStatement>.Builder once) =>
		value is null or BoundVariable or BoundLiteral ? value : Once(value, once);

	/// <summary>Whether <paramref name="setter"/> is an <c>init</c> accessor, which only an object initializer may call.</summary>
	internal static bool IsInitOnly(MethodInfo setter) =>
		setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));
}
