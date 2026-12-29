using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Members of dynamic values, and calls with a dynamic argument (.NET interop §2, Members of
// dynamic values): each is bound to a DynamicBinder, a site that finds the member or the overload
// when the line runs, by this binder's rules applied to the run-time types. The site keeps each
// argument as bound here, so a static one keeps its type and a constant its value; the tiers pass
// every value to it as a dynamic.
sealed partial class BodyBinder
{
	/// <summary>
	/// The arguments of a call, bound in order; one passed by reference is a <see cref="BoundByReference"/>,
	/// for overload resolution. A named argument is its value: its name is for <see cref="ArgumentNames"/>.
	/// An argument with a <c>.name</c> in it is a terse lambda where one of <paramref name="methods"/> or
	/// <paramref name="extensions"/>, the methods the call may be of, takes one (<see cref="BindArgument"/>).
	/// </summary>
	List<BoundExpression> BindArguments(List<SyntaxNode> nodes, IReadOnlyList<MethodBase>? methods = null, MethodInfo[]? extensions = null)
	{
		LookAtArguments(nodes, methods ?? [], extensions ?? []);
		var arguments = new List<BoundExpression>(nodes.Count);
		for (var i = 0; i < nodes.Count; i++)
			arguments.Add(ArgumentValue(nodes[i]) is { Kind: NodeKind.ByReference } reference ? BindByReference(reference)
				: BindArgument(nodes, i, at => TakesLambda(at, nodes, methods ?? [], extensions ?? [])));
		return arguments;
	}

	/// <summary>An argument without its name: the value of <c>name: value</c>, or the node itself.</summary>
	static SyntaxNode ArgumentValue(SyntaxNode node) => node.Kind == NodeKind.NamedArgument ? node.Children[^1] : node;

	/// <summary>The name of each argument, null for a positional one; default when none has a name.</summary>
	static ImmutableArray<string?> ArgumentNames(List<SyntaxNode> nodes)
	{
		if (!nodes.Exists(n => n.Kind == NodeKind.NamedArgument))
			return default;
		var names = ImmutableArray.CreateBuilder<string?>(nodes.Count);
		foreach (var node in nodes)
			names.Add(node.Kind == NodeKind.NamedArgument ? node.Text : null);
		return names.MoveToImmutable();
	}

	/// <summary>
	/// <c>out n</c> or <c>ref n</c> as an argument (.NET interop §2, <i><c>ref</c> and <c>out</c>
	/// arguments</i>): its variable, or, for an <c>out</c> whose name the scope has no variable of
	/// yet, the name the call will declare once a method gives it a type. Only a variable can follow
	/// the word (RQ0157), and <c>ref</c> needs one that exists.
	/// </summary>
	BoundExpression BindByReference(SyntaxNode node)
	{
		var isOut = node.Text == "out";
		if (node.Children is not [{ Kind: NodeKind.Name, IsMissing: false } target])
		{
			if (node.Children is [var other])
				BindExpression(other, allowVoid: true);
			Report(DiagnosticCode.ByReferenceNotVariable, node, node.Text);
			return new BoundError(node);
		}

		var name = target.Text;
		var variable = Lookup(name);
		MeanVariable(target);
		if (AssignsConstant(name, target, $"passed with '{node.Text}'") || variable is not null && !Writable(variable, target))
			return new BoundError(node);
		// A session variable that may take another type takes the parameter's (Referenced).
		if (variable?.Type is { } type && !(isOut && MayTakeAnyType(variable, target, isOut: true)))
			return type.Kind == TypeKind.Error ? new BoundError(node) : new BoundByReference(node, isOut, variable, type);
		if (!isOut)
		{
			Report(DiagnosticCode.UndefinedName, target, name);
			return new BoundError(node);
		}

		return new BoundByReference(node, true, null, TypeSymbol.Error) { Declares = name, Existing = variable };
	}

	/// <summary>
	/// Whether one of <paramref name="arguments"/> is <c>dynamic</c>, which makes the call's overload a run-time choice.
	/// Not a <c>dynamic</c> variable passed by reference where one of <paramref name="candidates"/> refers to an
	/// <c>object</c>, which is what the variable is to .NET: <c>out v</c>, again, for a <c>Dictionary of (string, dynamic)</c>.
	/// </summary>
	static bool HasDynamic(List<BoundExpression> arguments, IEnumerable<MethodBase> candidates)
	{
		return arguments.Any(a => a.Type.Kind == TypeKind.Dynamic && !(a is BoundByReference && candidates.Any(RefersToObject)));

		static bool RefersToObject(MethodBase method) => method.GetParameters().Any(p => p.ParameterType is { IsByRef: true } type
			&& type.GetElementType() is { } to && (to == typeof(object) || to.IsGenericMethodParameter));
	}

	/// <summary>
	/// A site that does <paramref name="kind"/> when it runs: on <paramref name="receiver"/>'s
	/// run-time type when <paramref name="candidates"/> is <see langword="null"/>, else choosing
	/// among them. A null receiver reads as the default of <paramref name="emptyOf"/> when it is given.
	/// </summary>
	BoundExpression BindDynamic(SyntaxNode node, DynamicKind kind, string name, MethodBase[]? candidates, BoundExpression? receiver, List<BoundExpression> arguments, string action, Type? emptyOf = null, bool extension = false, List<SyntaxNode>? argumentNodes = null)
	{
		// A name given twice is wrong whatever method runs; the others are matched to the method chosen when it runs.
		var names = argumentNodes is null ? default : ArgumentNames(argumentNodes);
		if (!names.IsDefault)
		{
			for (var i = 1; i < names.Length; i++)
			{
				if (names[i] is { } named && names.IndexOf(named) < i)
				{
					Report(DiagnosticCode.ArgumentGivenTwice, argumentNodes![i], named);
					return new BoundError(node);
				}
			}

			// A name no candidate has is wrong whatever method runs, and the candidates are known now: said here, not when
			// the line runs (RQ1006), where C# waits for the run (.NET interop §2, decided 2026-12-19).
			if (candidates is not null)
			{
				for (var i = 0; i < names.Length; i++)
				{
					if (names[i] is { } named && !candidates.Any(c => Names(c, named)))
					{
						var group = candidates.Length > 0 && candidates[0] is ConstructorInfo constructor ? TypeSymbol.From(constructor.DeclaringType!).Name : name;
						Report(DiagnosticCode.NoParameterNamed, argumentNodes![i], $"'{group}'", named);
						return new BoundError(node);
					}
				}
			}
		}

		// The name of an enum's member: nothing says which enum before the call runs.
		if (arguments.Exists(a => a is BoundUnboundEnum))
		{
			foreach (var argument in arguments)
				if (argument is BoundUnboundEnum)
					Natural(argument);
			return new BoundError(node);
		}

		// C#'s CS1977 and CS1976: a run-time choice of overload cannot give a lambda or a method group its delegate type.
		if (arguments.Find(a => a is BoundUnboundFunction) is { } function)
		{
			Report(DiagnosticCode.LambdaInDynamicCall, function.Syntax);
			return new BoundError(node);
		}

		if (arguments.Find(a => a is BoundByReference) is { } reference)
		{
			Report(DiagnosticCode.NotSupportedYet, reference.Syntax, "'out' and 'ref' in a call with a dynamic value (convert the value to its type first, as in 'string(x)')");
			// Declared all the same, so that its uses report nothing more.
			foreach (var argument in arguments)
				if (argument is BoundByReference { Declares: { } declared } made && Lookup(declared)?.Type is null)
					Defines(made.Syntax.Children[0], Define(declared, TypeSymbol.Error, made.Existing));
			return new BoundError(node);
		}

		if (arguments.Any(a => a.Type.Kind == TypeKind.Error))
			return new BoundError(node);

		// The parameters an argument may name: not an extension method's 'this', which takes the receiver, nor an indexer
		// setter's 'value', which takes what is assigned; Positions refuses those names too.
		bool Names(MethodBase method, string named)
		{
			ReadOnlySpan<ParameterInfo> parameters = method.GetParameters();
			if (extension && parameters.Length > 0)
				parameters = parameters[1..];
			if (method is { IsSpecialName: true, Name: ['s', 'e', 't', '_', ..] } && parameters.Length > 0)
				parameters = parameters[..^1];
			foreach (var parameter in parameters)
				if (parameter.Name == named)
					return true;
			return false;
		}

		var site = new DynamicBinder(program.Types, kind, name, candidates, [.. arguments.Select(a => a.Type.Kind == TypeKind.Dynamic ? null : AtRunTime(a))],
			receiver is null ? null : Text(receiver.Syntax), action, emptyOf, extension, names);
		return new BoundDynamicOperation(node, site,
			receiver is null ? null : Convert(receiver, TypeSymbol.Dynamic, receiver.Syntax),
			[.. arguments.Select(a => Convert(a, TypeSymbol.Dynamic, a.Syntax))]);
	}

	/// <summary><c>d.Name</c> on a <c>dynamic</c> value.</summary>
	BoundExpression BindDynamicMember(SyntaxNode node, BoundExpression receiver, string name) =>
		BindDynamic(node, DynamicKind.GetMember, name, null, receiver, [], $"read .{name}");

	/// <summary>
	/// A method called with a <c>dynamic</c> argument, among <paramref name="methods"/>: static ones
	/// when <paramref name="receiver"/> is <see langword="null"/>. A method of a mutable struct
	/// variable is RQ0030: the IL tier would call it on a copy, where the interpreter changes the
	/// variable.
	/// </summary>
	BoundExpression BindDynamicArgumentCall(SyntaxNode call, SyntaxNode at, BoundExpression? receiver, string name, List<MethodInfo> methods, List<BoundExpression> arguments, List<SyntaxNode> argumentNodes)
	{
		if (receiver is not null && !CheckDynamicReceiver(receiver, at))
			return new BoundError(call);
		return BindDynamic(call, DynamicKind.Call, name, [.. methods], receiver, arguments, $"call .{name}", argumentNodes: argumentNodes);
	}

	/// <summary>
	/// An indexer of a static type read with a <c>dynamic</c> index, among the getters of
	/// <paramref name="indexers"/>. Written, it becomes the matching write (<see cref="BindAssignmentTarget"/>).
	/// A null collection reads as empty, as with a static index (language design §5): the element
	/// type's default, or null when the indexers do not agree on one.
	/// </summary>
	BoundExpression BindDynamicIndexer(SyntaxNode node, BoundExpression receiver, List<PropertyInfo> indexers, List<BoundExpression> arguments, List<SyntaxNode> argumentNodes)
	{
		if (!CheckDynamicReceiver(receiver, node))
			return new BoundError(node);

		Type? element = null;
		if (ReadsAsSequence(receiver.Type))
			foreach (var indexer in indexers)
				element = element is null || element == indexer.PropertyType ? indexer.PropertyType : typeof(object);

		return BindDynamic(node, DynamicKind.GetIndex, "this[]", [.. indexers.Select(p => p.GetMethod!)], receiver, arguments, "index it", element, argumentNodes: argumentNodes);
	}

	/// <summary>A type called with a <c>dynamic</c> argument: its constructor chosen when it runs, the object converted back to the type.</summary>
	BoundExpression BindDynamicCreation(SyntaxNode call, TypeSymbol type, ConstructorInfo[] constructors, List<BoundExpression> arguments, List<SyntaxNode> argumentNodes)
	{
		var created = BindDynamic(call, DynamicKind.Create, type.Name, constructors, null, arguments, "", argumentNodes: argumentNodes);
		return created is BoundError ? created : FromDynamic(created, type);
	}

	/// <summary>A <c>dynamic</c> value converted implicitly to <paramref name="type"/>, by a site that finds the conversion of its run-time type when it runs.</summary>
	BoundConversion FromDynamic(BoundExpression expression, TypeSymbol type) =>
		new(expression.Syntax, expression, type, ConversionKind.FromDynamic, IsChecked, DynamicOperatorBinder.ForConversion(program.Types, type));

	/// <summary>Whether a member of <paramref name="receiver"/> may be called through a site; RQ0030 for a mutable struct variable.</summary>
	bool CheckDynamicReceiver(BoundExpression receiver, SyntaxNode at)
	{
		var type = receiver.Type;
		if (receiver is not BoundVariable || type.Kind != TypeKind.Clr || !IsMutableStruct(type.ClrType))
			return true;
		NotSupported(at, "a dynamic argument to a member of a mutable struct variable");
		return false;
	}

	/// <summary>A struct whose members could change it: not a primitive, an enum, <c>decimal</c>, a <c>T?</c> or a <c>readonly</c> struct.</summary>
	static bool IsMutableStruct(Type type) =>
		type.IsValueType && !type.IsPrimitive && !type.IsEnum && type != typeof(decimal) && Nullable.GetUnderlyingType(type) is null
		&& !type.IsDefined(typeof(IsReadOnlyAttribute), inherit: false);
}
