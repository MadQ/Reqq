using System.Collections.Immutable;
using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Overload resolution: C#'s rules (C# spec §12.6.4) for the methods this slice can call. An
// applicable candidate takes every argument by an implicit conversion, in its normal form or, for
// a params array, its expanded form; the better function member wins, with C#'s tie-breaks
// (normal form over expanded, no defaults over defaults).
sealed partial class BodyBinder
{
	/// <summary>A candidate that takes the arguments: in which form, and the parameter type each argument goes to.</summary>
	internal sealed record Candidate(MethodBase Method, ParameterInfo[] Parameters, bool Expanded, bool UsesDefaults, TypeSymbol[] Targets);

	/// <summary>
	/// The method of <paramref name="candidates"/> that best takes the arguments, with the arguments
	/// converted to its parameters; <see langword="null"/> when none does, or several do equally
	/// well (a diagnostic says which). No argument is <c>dynamic</c>: a call with one is resolved
	/// when it runs (<see cref="BindDynamic"/>).
	/// </summary>
	(MethodBase Method, ImmutableArray<BoundExpression> Arguments)? ResolveOverload(SyntaxNode at, string name, MethodBase[] candidates, List<BoundExpression> arguments, List<SyntaxNode> argumentNodes)
	{
		// A lambda's type is of the error kind until a candidate gives it one.
		if (arguments.Any(a => a.Type.Kind == TypeKind.Error && a is not BoundUnboundLambda))
			return null;

		var resolution = Resolve(candidates, arguments);
		if (resolution.Best is not { } best)
		{
			if (resolution.Unusable is { } why)
			{
				Report(DiagnosticCode.NotSupportedYet, at, $"'{name}': {why}");
				return null;
			}

			// One candidate that takes this many arguments: say which argument does not fit, as C# does.
			if (candidates.Where(c => Unusable(c) is null && c.GetParameters().Length == arguments.Count).ToList() is [var only]
				&& only.GetParameters() is var parameters && !(parameters.Length > 0 && IsParams(parameters[^1])))
			{
				for (var i = 0; i < arguments.Count; i++)
					Convert(arguments[i], TypeSymbol.From(parameters[i].ParameterType), argumentNodes[i]);
				return null;
			}

			Report(DiagnosticCode.NoMatchingOverload, at, name, string.Join(", ", arguments.Select(a => a.Type.Name)));
			return null;
		}

		if (resolution.Tie is { } other)
		{
			Report(DiagnosticCode.AmbiguousCall, at, Signature(best.Method), Signature(other.Method));
			return null;
		}

		return (best.Method, Arguments(at, best, arguments, argumentNodes));
	}

	/// <summary>
	/// What overload resolution found: the <see cref="Best"/> candidate, unless <see cref="Tie"/>
	/// takes the arguments as well; or no candidate, with <see cref="Unusable"/> saying why when not
	/// one of them could be called at all.
	/// </summary>
	internal readonly record struct Resolution(Candidate? Best, Candidate? Tie, string? Unusable);

	/// <summary>
	/// Overload resolution by the arguments' types (and constants) alone, reporting nothing: the
	/// binder's for the arguments it binds, the run-time binder's for the run-time types of
	/// <c>dynamic</c> arguments (<see cref="DynamicBinder"/>), so a call means the same either way.
	/// </summary>
	internal static Resolution Resolve(MethodBase[] candidates, List<BoundExpression> arguments)
	{
		var usable = new List<MethodBase>(candidates.Length);
		string? unusable = null;
		foreach (var candidate in candidates)
		{
			if (Unusable(candidate) is { } why)
				unusable ??= why;
			else
				usable.Add(candidate);
		}

		if (usable.Count == 0)
			return new(null, null, unusable);

		var applicable = new List<Candidate>();
		foreach (var method in usable)
			if ((Applicable(method, arguments, expanded: false) ?? Applicable(method, arguments, expanded: true)) is { } candidate)
				applicable.Add(candidate);
		if (applicable.Count == 0)
			return new(null, null, null);

		// Only the methods of the most derived types stay: a method declared in a base type loses to one declared in a type that derives from it.
		// Each is judged against the whole list before any is dropped.
		var kept = new List<Candidate>(applicable.Count);
		foreach (var candidate in applicable)
		{
			var hidden = false;
			foreach (var other in applicable)
			{
				if (other.Method.DeclaringType != candidate.Method.DeclaringType && candidate.Method.DeclaringType!.IsAssignableFrom(other.Method.DeclaringType))
				{
					hidden = true;
					break;
				}
			}

			if (!hidden)
				kept.Add(candidate);
		}

		applicable = kept;

		var best = applicable[0];
		foreach (var candidate in applicable)
			if (Compare(candidate, best, arguments) > 0)
				best = candidate;
		foreach (var other in applicable)
			if (other != best && Compare(best, other, arguments) <= 0)
				return new(best, other, null);
		return new(best, null, null);
	}

	/// <summary>Why this slice cannot call <paramref name="method"/>, or <see langword="null"/> when it can.</summary>
	internal static string? Unusable(MethodBase method)
	{
		if (method.IsGenericMethodDefinition)
			return "generic methods";
		// C# reaches these only through a type parameter (CS8926); a direct call is invalid IL.
		if (method is { IsStatic: true, DeclaringType.IsInterface: true } && (method.IsAbstract || method.IsVirtual))
			return "static abstract and static virtual interface members";
		foreach (var parameter in method.GetParameters())
		{
			var type = parameter.ParameterType;
			if (type.IsByRef)
				return "ref and out parameters";
			if (type.IsPointer || type.IsByRefLike || type.IsFunctionPointer)
				return "span and pointer parameters";
		}

		if (method is MethodInfo { ReturnType: var returns } && (returns.IsByRef || returns.IsByRefLike || returns.IsPointer || returns.IsFunctionPointer))
			return "methods that return a span, a pointer or a reference";
		return null;
	}

	static bool IsParams(ParameterInfo parameter) => parameter.ParameterType.IsArray && parameter.IsDefined(typeof(ParamArrayAttribute));

	/// <summary><paramref name="method"/> as a candidate for <paramref name="arguments"/> in one form, or <see langword="null"/> when it does not take them in that form.</summary>
	static Candidate? Applicable(MethodBase method, List<BoundExpression> arguments, bool expanded)
	{
		var parameters = method.GetParameters();
		var targets = new TypeSymbol[arguments.Count];
		if (!expanded)
		{
			if (arguments.Count > parameters.Length)
				return null;
			for (var i = 0; i < arguments.Count; i++)
				if (!Converts(arguments[i], targets[i] = TypeSymbol.From(parameters[i].ParameterType)))
					return null;
			for (var i = arguments.Count; i < parameters.Length; i++)
				if (!parameters[i].IsOptional)
					return null;
			return new Candidate(method, parameters, false, arguments.Count < parameters.Length, targets);
		}

		if (parameters.Length == 0 || !IsParams(parameters[^1]) || arguments.Count < parameters.Length - 1)
			return null;
		var element = TypeSymbol.From(parameters[^1].ParameterType.GetElementType()!);
		for (var i = 0; i < arguments.Count; i++)
		{
			targets[i] = i < parameters.Length - 1 ? TypeSymbol.From(parameters[i].ParameterType) : element;
			if (!Converts(arguments[i], targets[i]))
				return null;
		}

		return new Candidate(method, parameters, true, false, targets);

		static bool Converts(BoundExpression argument, TypeSymbol type) => argument is BoundUnboundLambda lambda
			? lambda.ConvertsTo(type)
			: Conversions.ClassifyImplicit(argument.Type, type, argument as BoundLiteral) != ConversionKind.None;
	}

	/// <summary>
	/// Above zero when <paramref name="a"/> is the better function member for the arguments, below
	/// zero when <paramref name="b"/> is, zero when neither is.
	/// </summary>
	static int Compare(Candidate a, Candidate b, List<BoundExpression> arguments)
	{
		bool aBetter = false, bBetter = false, same = true;
		for (var i = 0; i < arguments.Count; i++)
		{
			var (ta, tb) = (a.Targets[i], b.Targets[i]);
			same &= ReferenceEquals(ta, tb);
			switch (BetterConversion(arguments[i], ta, tb))
			{
				case > 0: aBetter = true; break;
				case < 0: bBetter = true; break;
			}
		}

		if (aBetter != bBetter)
			return aBetter ? 1 : -1;
		if (aBetter || !same)
			return 0;

		// The tie-breaks, for parameter types that are the same for every argument.
		if (a.Expanded != b.Expanded)
			return a.Expanded ? -1 : 1;
		if (a.UsesDefaults != b.UsesDefaults)
			return a.UsesDefaults ? -1 : 1;
		return 0;
	}

	/// <summary>Which of two parameter types the argument converts to better: an exact match, then the better conversion target.</summary>
	static int BetterConversion(BoundExpression argument, TypeSymbol t1, TypeSymbol t2)
	{
		if (ReferenceEquals(t1, t2))
			return 0;
		if (argument is BoundUnboundLambda lambda)
			return BetterLambdaConversion(lambda, t1, t2);
		if (ReferenceEquals(argument.Type, t1))
			return 1;
		if (ReferenceEquals(argument.Type, t2))
			return -1;

		var oneToTwo = Conversions.ClassifyImplicit(t1, t2) != ConversionKind.None;
		var twoToOne = Conversions.ClassifyImplicit(t2, t1) != ConversionKind.None;
		if (oneToTwo != twoToOne)
			return oneToTwo ? 1 : -1;
		if (SignedIsBetter(t1.Numeric, t2.Numeric))
			return 1;
		if (SignedIsBetter(t2.Numeric, t1.Numeric))
			return -1;
		return 0;

		// C#: a signed integer type is a better target than an unsigned one it does not convert to.
		static bool SignedIsBetter(NumericKind signed, NumericKind unsigned) => signed switch
		{
			NumericKind.SByte => unsigned is NumericKind.Byte or NumericKind.UInt16 or NumericKind.UInt32 or NumericKind.UInt64,
			NumericKind.Int16 => unsigned is NumericKind.UInt16 or NumericKind.UInt32 or NumericKind.UInt64,
			NumericKind.Int32 => unsigned is NumericKind.UInt32 or NumericKind.UInt64,
			NumericKind.Int64 => unsigned is NumericKind.UInt64,
			_ => false,
		};
	}

	/// <summary>
	/// C#'s better conversion from a lambda, between two delegate types with the same parameter types:
	/// one that returns a value over one that returns nothing, else the better conversion of the
	/// return type the lambda's body infers to each one's return type.
	/// </summary>
	static int BetterLambdaConversion(BoundUnboundLambda lambda, TypeSymbol t1, TypeSymbol t2)
	{
		if (!t1.IsDelegate || !t2.IsDelegate)
			return 0;
		var (invoke1, invoke2) = (t1.ClrType.GetMethod("Invoke")!, t2.ClrType.GetMethod("Invoke")!);
		if (!invoke1.GetParameters().Select(p => p.ParameterType).SequenceEqual(invoke2.GetParameters().Select(p => p.ParameterType)))
			return 0;

		var (returns1, returns2) = (invoke1.ReturnType, invoke2.ReturnType);
		if ((returns1 == typeof(void)) != (returns2 == typeof(void)))
			return returns1 == typeof(void) ? -1 : 1;
		if (returns1 == typeof(void) || lambda.InferredReturnType(t1) is not { } inferred)
			return 0;
		return BetterConversion(new BoundDefault(lambda.Syntax, inferred), TypeSymbol.From(returns1), TypeSymbol.From(returns2));
	}

	/// <summary>The arguments of the chosen candidate, one per parameter: converted, a <c>params</c> array made in the expanded form, the defaults of the parameters left out.</summary>
	ImmutableArray<BoundExpression> Arguments(SyntaxNode at, Candidate chosen, List<BoundExpression> arguments, List<SyntaxNode> argumentNodes)
	{
		var parameters = chosen.Parameters;
		var result = ImmutableArray.CreateBuilder<BoundExpression>(parameters.Length);
		var fixedCount = chosen.Expanded ? parameters.Length - 1 : parameters.Length;
		for (var i = 0; i < fixedCount; i++)
			result.Add(i < arguments.Count ? Convert(arguments[i], chosen.Targets[i], argumentNodes[i]) : DefaultArgument(at, parameters[i]));

		if (chosen.Expanded)
		{
			var arrayType = TypeSymbol.From(parameters[^1].ParameterType);
			var elements = ImmutableArray.CreateBuilder<BoundExpression>();
			for (var i = fixedCount; i < arguments.Count; i++)
				elements.Add(Convert(arguments[i], chosen.Targets[i], argumentNodes[i]));
			result.Add(new BoundArrayCreation(at, arrayType, elements.ToImmutable()));
		}

		return result.MoveToImmutable();
	}

	/// <summary>The value an optional parameter takes when its argument is left out: its default, as the metadata gives it.</summary>
	BoundExpression DefaultArgument(SyntaxNode at, ParameterInfo parameter)
	{
		var type = TypeSymbol.From(parameter.ParameterType);
		var value = parameter.HasDefaultValue ? parameter.DefaultValue : null;
		if (value is null or DBNull or Missing)
			return parameter.ParameterType.IsValueType ? new BoundDefault(at, type) : new BoundLiteral(at, null, type);

		// An enum's default is stored as its underlying number.
		var enumType = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
		if (enumType.IsEnum && value is not Enum)
			value = Enum.ToObject(enumType, value);
		return Convert(new BoundLiteral(at, value, TypeSymbol.From(value.GetType())), type, at);
	}

	/// <summary>How a diagnostic names a method or constructor: <c>Append(string)</c>, <c>StringBuilder(int)</c>.</summary>
	internal static string Signature(MethodBase method)
	{
		var name = method is ConstructorInfo ? TypeSymbol.From(method.DeclaringType!).Name : method.Name;
		return $"'{name}({string.Join(", ", method.GetParameters().Select(p => TypeSymbol.From(p.ParameterType).Name))})'";
	}
}
