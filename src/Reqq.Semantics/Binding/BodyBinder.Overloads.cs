using System.Collections.Immutable;
using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Semantics.Binding;

// Overload resolution: C#'s rules (C# spec §12.6.4) for the methods this slice can call. An
// applicable candidate takes every argument by an implicit conversion, in its normal form or, for
// a params array, its expanded form; the better function member wins, with C#'s tie-breaks
// (normal form over expanded, no defaults over defaults).
sealed partial class BodyBinder
{
	/// <summary>
	/// A candidate that takes the arguments: in which form, the parameter type each argument goes to,
	/// and the parameter it goes to (<see cref="Map"/>, by name or position; null for argument i to
	/// parameter i, the params array taking the rest in the expanded form). A generic method's
	/// <see cref="TypeArguments"/> have the element names and <c>dynamic</c> its .NET ones do not.
	/// </summary>
	internal sealed record Candidate(MethodBase Method, ParameterInfo[] Parameters, bool Expanded, bool UsesDefaults, TypeSymbol[] Targets, int[]? Map = null, TypeSymbol[]? TypeArguments = null)
	{
		/// <summary>The index of the parameter argument <paramref name="argument"/> goes to.</summary>
		public int ParameterOf(int argument) =>
			Map is { } map ? map[argument] : Expanded && argument >= Parameters.Length - 1 ? Parameters.Length - 1 : argument;
	}

	/// <summary>What keeps a call's arguments from going to a method's parameters (<see cref="Positions(string[], bool, int, ImmutableArray{string?}, bool, int, out MapFailure, out int)"/>).</summary>
	internal enum MapFailure : byte
	{
		None,
		/// <summary>More positional arguments than parameters.</summary>
		Count,
		/// <summary>A name no parameter has (RQ0163).</summary>
		NoParameter,
		/// <summary>A parameter given two arguments (RQ0164).</summary>
		Twice,
		/// <summary>A positional argument after a named one out of its position (RQ0165).</summary>
		PositionalAfterNamed,
		/// <summary>A name for the params array, which only the normal form takes by name.</summary>
		ParamsByName,
	}

	/// <summary>The name a try-call gives its hidden <c>out</c> argument: whatever the method's last parameter is called.</summary>
	internal const string LastParameter = "<last>";

	/// <summary>
	/// The parameter each of <paramref name="count"/> arguments goes to, by C#'s rules for named
	/// arguments (C# spec §12.6.2.2): a positional one to the parameter at its position (in the expanded
	/// form, one past the fixed parameters to the params array), a named one to the parameter of its
	/// name. A positional argument may follow a named one only while every named one before it is in
	/// its own position; no parameter takes two arguments; the params array is named only in the normal
	/// form. The parameters before <paramref name="unnamed"/> cannot be named: an extension method's
	/// <c>this</c>. Null, with the reason and the argument, when the arguments do not map.
	/// </summary>
	internal static int[]? Positions(string?[] parameterNames, bool hasParams, int count, ImmutableArray<string?> names, bool expanded, int unnamed, out MapFailure failure, out int at)
	{
		failure = MapFailure.None;
		at = -1;
		var length = parameterNames.Length;
		var last = length - 1;
		if (expanded && !hasParams)
		{
			failure = MapFailure.Count;
			return null;
		}

		var map = new int[count];
		var taken = new bool[length];
		var outOfPlace = false;
		for (var i = 0; i < count; i++)
		{
			var name = names.IsDefault ? null : names[i];
			int p;
			if (name is null)
			{
				if (outOfPlace)
				{
					(failure, at) = (MapFailure.PositionalAfterNamed, i);
					return null;
				}

				p = expanded && i >= last ? last : i;
				if (p >= length)
				{
					(failure, at) = (MapFailure.Count, i);
					return null;
				}
			}
			else
			{
				p = name == LastParameter ? last : Array.IndexOf(parameterNames, name, Math.Min(unnamed, length));
				if (p < 0)
				{
					(failure, at) = (MapFailure.NoParameter, i);
					return null;
				}

				if (expanded && p == last)
				{
					(failure, at) = (MapFailure.ParamsByName, i);
					return null;
				}

				outOfPlace |= p != i;
			}

			if (taken[p] && !(expanded && p == last))
			{
				(failure, at) = (MapFailure.Twice, i);
				return null;
			}

			taken[p] = true;
			map[i] = p;
		}

		return map;
	}

	/// <summary><see cref="Positions(string[], bool, int, ImmutableArray{string?}, bool, int, out MapFailure, out int)"/> for a .NET method's parameters.</summary>
	internal static int[]? Positions(ParameterInfo[] parameters, int count, ImmutableArray<string?> names, bool expanded, bool extension, out MapFailure failure, out int at) =>
		Positions(Array.ConvertAll(parameters, p => p.Name), parameters.Length > 0 && IsParams(parameters[^1]), count, names, expanded, extension ? 1 : 0, out failure, out at);

	/// <summary>
	/// The method of <paramref name="candidates"/> that best takes the arguments, with the arguments
	/// converted to its parameters; <see langword="null"/> when none does, or several do equally
	/// well (a diagnostic says which). No argument is <c>dynamic</c>: a call with one is resolved
	/// when it runs (<see cref="BindDynamic"/>). <paramref name="receiver"/> is the type the method is
	/// called on, whose element names a lambda among the arguments sees.
	/// </summary>
	(MethodBase Method, ImmutableArray<BoundExpression> Arguments, TypeSymbol[]? TypeArguments)? ResolveOverload(SyntaxNode at, string name, MethodBase[] candidates, List<BoundExpression> arguments, List<SyntaxNode> argumentNodes, TypeSymbol[]? typeArguments = null, bool extension = false, TypeSymbol? receiver = null)
	{
		var names = ArgumentNames(argumentNodes);
		// A lambda's type is of the error kind until a candidate gives it one, and so is the type of an 'out' argument that declares its variable.
		if (arguments.Any(a => a.Type.Kind == TypeKind.Error && a is not (BoundUnboundFunction or BoundByReference { Variable: null })))
			return null;

		if (typeArguments is not null && !candidates.Any(c => GenericArity(c) == typeArguments.Length))
		{
			ReportTypeArgumentCount(at, name, candidates);
			return null;
		}

		var resolution = Resolve(candidates, arguments, typeArguments, extension, byReference: References.All, names: names, receiver: receiver);
		if (resolution.Best is not { } best)
		{
			if (!names.IsDefault && ReportNaming(name, candidates, arguments.Count, names, argumentNodes, typeArguments, extension))
				return null;

			if (resolution.Unusable is { } why)
			{
				Report(DiagnosticCode.NotSupportedYet, at, $"'{name}': {why}");
				return null;
			}

			// A try-call (.NET interop §2, Try-calls): no method takes the arguments as written, so the last 'out' argument of one
			// that returns bool may have been left out. It is passed a hidden variable, which the call site turns into a BoundOrNull.
			var shaped = candidates.Where(c => c is MethodInfo { ReturnType: var returns } && returns == typeof(bool)
				&& c.GetParameters() is var all && all.Length == arguments.Count + 1 && all[^1].IsOut).ToArray();
			if (shaped.Length > 0)
			{
				List<BoundExpression> withOut = [.. arguments, new BoundByReference(at, true, null, TypeSymbol.Error)];
				var tried = Resolve(shaped, withOut, typeArguments, extension, byReference: References.All, names: names.IsDefault ? default : names.Add(LastParameter), receiver: receiver);
				if (tried.Best is { } found)
				{
					if (tried.Tie is { } tie)
					{
						Report(DiagnosticCode.AmbiguousCall, at, Signature(found.Method), Signature(tie.Method));
						return null;
					}

					return (found.Method, Arguments(at, found, withOut, [.. argumentNodes, at], extension, typeArguments is null), found.TypeArguments);
				}
			}

			// A lambda with errors of its own: those are the call's, as in C#, and not that no candidate takes it.
			if (ReportLambdaErrors(candidates, arguments, typeArguments, extension, names, receiver))
				return null;

			if (ReportUnknownNames(candidates, arguments))
				return null;

			// One candidate that takes this many arguments: say which argument does not fit, as C# does; for a generic one,
			// first whether its type arguments can be found.
			if (candidates.Where(c => Unusable(c, byReference: References.All) is null && (typeArguments is null || GenericArity(c) == typeArguments.Length) && c.GetParameters().Length == arguments.Count).ToList() is [var only]
				&& only.GetParameters() is var parameters && !(parameters.Length > 0 && IsParams(parameters[^1]))
				&& Positions(parameters, arguments.Count, names, false, extension, out _, out _) is { } map)
			{
				var known = typeArguments;
				if (only is MethodInfo { IsGenericMethodDefinition: true } definition)
				{
					var made = typeArguments is not null
						? MakeGeneric(definition, typeArguments, out var failure, out var broken)
						: InferTypeArguments(definition, ParameterTypes(definition, arguments.Count, expanded: false, map)!, arguments, out failure, out broken, out known, TargetsOf(definition, false, map, receiver));
					if (made is null)
					{
						if (failure == InferenceFailure.CannotInfer)
							Report(DiagnosticCode.CannotInferTypeArguments, at, name);
						else
							Report(DiagnosticCode.TypeArgumentConstraint, at, $"'{name}'", broken);
						return null;
					}

					parameters = made.GetParameters();
				}

				var reported = program.Diagnostics.Count;
				for (var i = 0; i < arguments.Count; i++)
					ReportMismatch(arguments[i], parameters[map[i]], argumentNodes[i], receiver, known);
				for (var d = reported; d < program.Diagnostics.Count; d++)
					if (program.Diagnostics[d].Severity == DiagnosticSeverity.Error)
						return null;
			}

			Report(DiagnosticCode.NoMatchingOverload, at, name, string.Join(", ", arguments.Select(ArgumentText)));
			return null;
		}

		if (resolution.Tie is { } other)
		{
			Report(DiagnosticCode.AmbiguousCall, at, Signature(best.Method), Signature(other.Method));
			return null;
		}

		return (best.Method, Arguments(at, best, arguments, argumentNodes, extension, typeArguments is null), best.TypeArguments);
	}

	/// <summary>
	/// When no candidate takes the arguments: each lambda among them bound for its own errors, with
	/// what the candidates that could take it give it (#8; .NET interop §2, <i>Lambdas and delegates</i>).
	/// True when one reported an error, which is then the call's error.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A candidate counts when it is usable, takes the arguments where they are written, every
	/// argument but the lambdas fits it, and each lambda's place is a delegate type that takes as many
	/// parameters as the lambda has. A generic one is judged with the type arguments written with
	/// <c>of</c>, or with those inference fixes from the other arguments: a lambda whose body has
	/// errors says nothing of its result, so inference as a whole fails (RQ0155).
	/// </para>
	/// <para>
	/// When the candidates that count all give a lambda one delegate type, fully known, it is bound to
	/// that type, its result included (<c>Where(lam n to n + 1)</c>). When they give it the same
	/// parameter types, it is bound with those and infers its result, so only its body speaks
	/// (<c>Max</c>'s dozen candidates). Else it is not bound: an error that holds for one candidate
	/// only could blame a lambda that is right for the one meant, so RQ0130 says no more than it knows.
	/// </para>
	/// </remarks>
	bool ReportLambdaErrors(MethodBase[] candidates, List<BoundExpression> arguments, TypeSymbol[]? typeArguments, bool extension, ImmutableArray<string?> names, TypeSymbol? receiver)
	{
		var count = arguments.Count;
		var lambdas = new List<int>();
		for (var i = 0; i < count; i++)
			if (arguments[i] is BoundUnboundLambda)
				lambdas.Add(i);
		if (lambdas.Count == 0)
			return false;

		// What the candidates that count give each lambda: its delegate type, with the type parameters inference did not fix left in.
		// The types resolution compares are .NET's; named has the first one with its element names, which the body may read.
		var given = new List<Type>?[count];
		var named = new TypeSymbol?[count];
		foreach (var candidate in candidates)
		{
			if (Unusable(candidate, byReference: References.All) is not null || typeArguments is not null && GenericArity(candidate) != typeArguments.Length)
				continue;
			var parameters = candidate.GetParameters();
			foreach (var expanded in (ReadOnlySpan<bool>)[false, true])
			{
				var map = names.IsDefault ? null : Positions(parameters, count, names, expanded, extension, out _, out _);
				if (!names.IsDefault && map is null || !TakesAll(parameters, count, expanded, map)
					|| ParameterTypes(candidate, count, expanded, map) is not { } types)
					continue;

				var targets = TargetsOf(candidate, expanded, map, receiver);
				TypeSymbol?[] known = typeArguments ?? [];
				if (candidate is MethodInfo { IsGenericMethodDefinition: true } definition)
				{
					if (typeArguments is not null && MakeGeneric(definition, typeArguments, out _, out _) is null)
						continue;
					known = typeArguments ?? InferWhatItCan(definition, types, arguments, targets);
					try
					{
						for (var i = 0; i < count; i++)
							types[i] = Substitute(types[i], position => known[position]?.ClrType);
					}
					catch (ArgumentException)
					{
						continue; // a type the fixed ones break a constraint of
					}
				}

				if (!FitsAllBut(arguments, types, parameters, expanded, map))
					continue;
				// The result's type parameters that are not known as object, as inference asks a lambda for its result: the body infers its own.
				var filled = Array.ConvertAll(known, t => t ?? TypeSymbol.Object);
				foreach (var i in lambdas)
				{
					if ((given[i] ??= []).Contains(types[i]))
						continue;
					given[i]!.Add(types[i]);
					try
					{
						named[i] ??= targets(i, filled);
					}
					catch (ArgumentException)
					{
						// object breaks a constraint of the delegate type: this one says nothing.
					}
				}
			}
		}

		var reported = false;
		foreach (var i in lambdas)
		{
			if (given[i] is not [var first, ..] delegates)
				continue;
			var inferReturn = delegates.Count > 1 || first.ContainsGenericParameters;
			if (inferReturn)
			{
				var parameterTypes = ParameterTypesOf(first);
				if (parameterTypes.Any(t => t.ContainsGenericParameters) || !delegates.TrueForAll(d => ParameterTypesOf(d).SequenceEqual(parameterTypes)))
					continue;
			}

			if (named[i] is not { } target)
				continue;

			var lambda = (BoundUnboundLambda)arguments[i];
			var start = program.Diagnostics.Count;
			lambda.Binder.BindLambda(lambda.Syntax, target, inferReturn);
			// A result of null says nothing of its type, so inferring it fails (RQ0119), and its hint, 'as Type', is not one a
			// lambda's result can take. That is the trial's doing, not the lambda's error: the candidates' result types decide it.
			// Only at the lambda's own result, by its node: a variable or a nested lambda in it that infers nothing from null is still an error.
			if (inferReturn && ResultSpans(lambda.Syntax) is { Count: > 0 } results)
				for (var d = program.Diagnostics.Count - 1; d >= start; d--)
					if (program.Diagnostics[d] is { Code: DiagnosticCode.CannotInferFromNull } inferred && results.Contains(inferred.Span))
						program.Diagnostics.RemoveAt(d);
			if (HasErrorsIn(lambda.Syntax, start))
			{
				reported = true;
				continue;
			}

			// It is not the problem: RQ0130 is. Only what lies in the lambda goes, as after a trial: a procedure bound on the way keeps its own.
			for (var d = program.Diagnostics.Count - 1; d >= start; d--)
				if (Within(program.Diagnostics[d], lambda.Syntax))
					program.Diagnostics.RemoveAt(d);
		}

		return reported;

		static Type[] ParameterTypesOf(Type delegateType) => [.. delegateType.GetMethod("Invoke")!.GetParameters().Select(p => p.ParameterType)];
	}

	/// <summary>
	/// Where the lambda at <paramref name="syntax"/> gives its result: its expression, or the value of
	/// each <c>return</c> of its own, not of a lambda written in it. The places its binding reports a
	/// result it cannot infer (RQ0119).
	/// </summary>
	static List<TextSpan> ResultSpans(SyntaxNode syntax)
	{
		var shape = ShapeOf(syntax);
		if (shape.Expression is { } expression)
			return [expression.Span];
		var spans = new List<TextSpan>();
		foreach (var statement in shape.Statements ?? [])
			Collect(statement);
		return spans;

		void Collect(SyntaxNode node)
		{
			if (node.Kind == NodeKind.Lambda)
				return;
			if (node.Kind == NodeKind.Return && node.Children is [var value, ..])
				spans.Add(value.Span);
			foreach (var child in node.Children)
				Collect(child);
		}
	}

	/// <summary>
	/// Whether a form of a method with <paramref name="parameters"/> takes <paramref name="count"/>
	/// arguments: each goes to a parameter, and every parameter left out has a default (in the
	/// expanded form, the <c>params</c> array alone may get none). <paramref name="map"/> as for
	/// <see cref="ParameterTypes"/>.
	/// </summary>
	static bool TakesAll(ParameterInfo[] parameters, int count, bool expanded, int[]? map)
	{
		var last = parameters.Length - 1;
		if (expanded && (parameters.Length == 0 || !IsParams(parameters[^1])))
			return false;
		var given = new bool[parameters.Length];
		for (var i = 0; i < count; i++)
		{
			var p = map is not null ? map[i] : expanded && i >= last ? last : i;
			if (p >= parameters.Length)
				return false;
			given[p] = true;
		}

		for (var p = 0; p < (expanded ? last : parameters.Length); p++)
			if (!given[p] && (expanded || !parameters[p].IsOptional))
				return false;
		return true;
	}

	/// <summary>
	/// Whether each argument but the lambdas fits the type it goes to in <paramref name="types"/>, as
	/// <see cref="Fits"/> judges it (<c>ref</c>, <c>out</c> and <c>in</c> included), one with a type
	/// parameter still in it taken as fitting; and each lambda goes to a delegate type that takes as
	/// many parameters as it has. <paramref name="map"/> as for <see cref="ParameterTypes"/>.
	/// </summary>
	static bool FitsAllBut(List<BoundExpression> arguments, Type[] types, ParameterInfo[] parameters, bool expanded, int[]? map)
	{
		var last = parameters.Length - 1;
		for (var i = 0; i < arguments.Count; i++)
		{
			var type = types[i];
			var p = map is not null ? map[i] : expanded && i >= last ? last : i;
			var fits = arguments[i] switch
			{
				BoundUnboundLambda lambda => type.IsSubclassOf(typeof(MulticastDelegate))
					&& type.GetMethod("Invoke")!.GetParameters().Length == ShapeOf(lambda.Syntax).Count,
				// An element of a params array, which is passed by value.
				var argument when expanded && p == last => argument is not BoundByReference
					&& (type.ContainsGenericParameters || Converts(argument, TypeSymbol.From(type))),
				var argument => FitsAs(argument, type, parameters[p]),
			};
			if (!fits)
				return false;
		}

		return true;

		// Fits, with the parameter's type as inference left it.
		static bool FitsAs(BoundExpression argument, Type type, ParameterInfo parameter)
		{
			var target = type.IsByRef ? type.GetElementType()! : type;
			if (argument is BoundByReference reference)
				return type.IsByRef && reference.IsOut == parameter.IsOut
					&& (reference.Variable is null || target.ContainsGenericParameters || reference.Type.ClrType == target);
			if (type.IsByRef && !IsReadOnlyReference(parameter))
				return false;
			return target.ContainsGenericParameters || Converts(argument, TypeSymbol.From(target));
		}
	}

	/// <summary>
	/// When no candidate takes the arguments and some are named: whether the names are why, and if
	/// so, which one is wrong (RQ0163, RQ0164, RQ0165), reported. They are when no candidate can map
	/// the arguments to its parameters in either form, and all fail the same way at the same argument.
	/// Otherwise the types are why, or it cannot be told, and nothing is reported.
	/// </summary>
	bool ReportNaming(string name, MethodBase[] candidates, int count, ImmutableArray<string?> names, List<SyntaxNode> argumentNodes, TypeSymbol[]? typeArguments, bool extension)
	{
		var failures = new List<(MapFailure Failure, int At)>();
		MethodBase? first = null;
		foreach (var candidate in candidates)
		{
			// The candidates overload resolution looked at: of the arity written, and callable.
			if ((typeArguments is not null && GenericArity(candidate) != typeArguments.Length) || Unusable(candidate, byReference: References.All) is not null)
				continue;
			var parameters = candidate.GetParameters();
			if (Positions(parameters, count, names, false, extension, out var failure, out var at) is not null
				|| Positions(parameters, count, names, true, extension, out _, out _) is not null)
				return false;
			failures.Add((failure, at));
			first ??= candidate;
		}

		if (failures.Count == 0)
			return false;
		// With several candidates, the names are surely at fault only when every candidate fails the same way at the same argument.
		var (worst, index) = failures[0];
		if (!failures.TrueForAll(f => f == failures[0]))
			return false;
		return ReportMapFailure(worst, index, names, argumentNodes, failures.Count == 1 ? Signature(first!) : $"'{name}'");
	}

	/// <summary>
	/// RQ0163, RQ0164 or RQ0165 for <see cref="Positions"/> failing at argument <paramref name="index"/>,
	/// with <paramref name="target"/> as what has no such parameter; false for a failure that is not about names.
	/// </summary>
	bool ReportMapFailure(MapFailure failure, int index, ImmutableArray<string?> names, List<SyntaxNode> argumentNodes, string target)
	{
		var node = argumentNodes[index];
		switch (failure)
		{
			case MapFailure.NoParameter:
				Report(DiagnosticCode.NoParameterNamed, node, target, names[index]);
				return true;
			case MapFailure.Twice:
				// Always a named argument: a positional one after a named one in another position is PositionalAfterNamed first.
				Report(DiagnosticCode.ArgumentGivenTwice, node, names[index]);
				return true;
			case MapFailure.PositionalAfterNamed:
				Report(DiagnosticCode.PositionalAfterNamed, node, LastNamed(names, index));
				return true;
			default:
				return false;
		}

		// The named argument out of its position that a positional one at 'index' follows.
		static string LastNamed(ImmutableArray<string?> names, int index)
		{
			for (var i = index - 1; i >= 0; i--)
				if (names[i] is { } named)
					return named;
			return "?";
		}
	}

	/// <summary>How a diagnostic shows an argument's type: <c>int</c>, <c>ref int</c>, or <c>out</c> for an <c>out</c> argument that declares its variable.</summary>
	static string ArgumentText(BoundExpression argument) => argument switch
	{
		BoundByReference { Variable: null } => "out",
		BoundByReference reference => $"{(reference.IsOut ? "out" : "ref")} {reference.Type.Name}",
		BoundUnboundEnum => $"'{argument.Syntax.Tree.Source.ToString(argument.Syntax.Span)}'",
		_ => argument.Type.Name,
	};

	/// <summary>
	/// Why <paramref name="argument"/> does not go to <paramref name="parameter"/>, for the one
	/// candidate a call can mean: a reference where a value goes or the reverse (RQ0159), a variable
	/// of another type (RQ0158), or a value that does not convert.
	/// </summary>
	void ReportMismatch(BoundExpression argument, ParameterInfo parameter, SyntaxNode node, TypeSymbol? receiver, TypeSymbol[]? typeArguments)
	{
		var type = parameter.ParameterType;
		var word = parameter.IsOut ? "out" : "ref";
		if (argument is BoundByReference reference)
		{
			var written = reference.IsOut ? "out" : "ref";
			if (!type.IsByRef)
				Report(DiagnosticCode.ByReferenceMismatch, node, $"Parameter '{parameter.Name}' takes a value, not a variable passed with '{written}'");
			else if (reference.IsOut != parameter.IsOut)
				Report(DiagnosticCode.ByReferenceMismatch, node, $"Parameter '{parameter.Name}' is '{word}', so its variable is passed with '{word}', not '{written}'");
			else if (reference.Variable is { } variable && reference.Type.ClrType != type.GetElementType())
				Report(DiagnosticCode.ByReferenceType, node, variable.Name, TypeSymbol.From(type.GetElementType()!).Name);
			return;
		}

		if (type.IsByRef && !IsReadOnlyReference(parameter))
		{
			Report(DiagnosticCode.ByReferenceMismatch, node, $"Parameter '{parameter.Name}' is '{word}': pass a variable with '{word} name'");
			return;
		}

		Convert(argument, DeclaredTypes.OfParameter(parameter, receiver, typeArguments).Held, node);
	}

	/// <summary>RQ0141: no method of the name takes as many type arguments as were written; the message lists the counts that would do.</summary>
	void ReportTypeArgumentCount(SyntaxNode at, string name, IEnumerable<MethodBase> candidates)
	{
		var arities = candidates.Select(GenericArity).Where(n => n > 0).Distinct().Order().ToList();
		Report(DiagnosticCode.TypeArgumentCount, at, name, arities.Count == 0
			? "no type arguments"
			: $"{string.Join(" or ", arities)} type argument{(arities[^1] == 1 ? "" : "s")}");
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
	/// With <paramref name="extension"/>, the candidates are extension methods and the first argument
	/// is the receiver, which converts to the <c>this</c> parameter only by identity, a reference
	/// conversion or boxing, as in C#. With <paramref name="normalFormOnly"/>, a candidate is
	/// applicable only in its normal form with no default left out, as for C#'s method group
	/// conversions: a <c>params</c> expansion or a default never wins over a method that takes the
	/// arguments as they are. A method with by-reference parameters is a candidate as
	/// <paramref name="byReference"/> allows (<see cref="References"/>). With <paramref name="names"/>,
	/// each candidate takes the arguments by name and position (<see cref="Positions(ParameterInfo[], int, ImmutableArray{string?}, bool, bool, out MapFailure, out int)"/>).
	/// <paramref name="receiver"/> is the type the methods are called on, for the element names it gives a lambda's parameters.
	/// </summary>
	internal static Resolution Resolve(MethodBase[] candidates, List<BoundExpression> arguments, TypeSymbol[]? typeArguments = null, bool extension = false, bool normalFormOnly = false, References byReference = References.None, ImmutableArray<string?> names = default, TypeSymbol? receiver = null)
	{
		var usable = new List<MethodBase>(candidates.Length);
		string? unusable = null;
		foreach (var candidate in candidates)
		{
			// Type arguments written with 'of' pick the generic methods with that many, as in C#.
			if (typeArguments is not null && (candidate is not MethodInfo { IsGenericMethodDefinition: true } generic || generic.GetGenericArguments().Length != typeArguments.Length))
				continue;
			if (Unusable(candidate, byReference) is { } why)
				unusable ??= why;
			else
				usable.Add(candidate);
		}

		if (usable.Count == 0)
			return new(null, null, unusable);

		var applicable = new List<Candidate>();
		foreach (var method in usable)
		{
			var candidate = ApplicableForm(method, arguments, typeArguments, false, extension, names, receiver);
			if (normalFormOnly)
				candidate = candidate is { UsesDefaults: true } ? null : candidate;
			else
				candidate ??= ApplicableForm(method, arguments, typeArguments, true, extension, names, receiver);
			if (candidate is not null)
				applicable.Add(candidate);
		}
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

	/// <summary>
	/// Which by-reference parameters a caller can give an argument to (<see cref="Unusable"/>).
	/// </summary>
	internal enum References
	{
		/// <summary>
		/// None: a lambda, a method group and an event accessor, whose delegate's parameters must match
		/// the method's by kind, as in C#, so a value parameter never stands for an <c>in</c> one.
		/// </summary>
		None,

		/// <summary>
		/// <c>in</c> and <c>ref readonly</c>, which take a plain value: the run-time binder and
		/// operators, which pass values and never a variable. (Conversions follow the same rule in
		/// <see cref="Conversions"/>, by <see cref="IsReadOnlyReference"/>.)
		/// </summary>
		ReadOnly,

		/// <summary>All of them, <c>ref</c> and <c>out</c> too: a call's own arguments.</summary>
		All,
	}

	/// <summary>What <see cref="Unusable"/> says of a parameter passed by reference where none can be.</summary>
	internal const string ReferenceParameters = "ref and out parameters";

	/// <summary>
	/// Why this slice cannot call <paramref name="method"/>, or <see langword="null"/> when it can.
	/// By-reference parameters only as <paramref name="byReference"/> allows (<see cref="References"/>).
	/// </summary>
	internal static string? Unusable(MethodBase method, References byReference = References.None)
	{
		// C# reaches these only through a type parameter (CS8926); a direct call is invalid IL.
		if (method is { IsStatic: true, DeclaringType.IsInterface: true } && (method.IsAbstract || method.IsVirtual))
			return "static abstract and static virtual interface members";
		foreach (var parameter in method.GetParameters())
		{
			var type = parameter.ParameterType;
			if (type.IsByRef)
			{
				if (byReference == References.None || byReference == References.ReadOnly && !IsReadOnlyReference(parameter))
					return ReferenceParameters;
				type = type.GetElementType()!;
			}

			if (type.IsPointer || type.IsByRefLike || type.IsFunctionPointer)
				return "span and pointer parameters";
		}

		if (method is MethodInfo { ReturnType: var returns } && (returns.IsByRef || returns.IsByRefLike || returns.IsPointer || returns.IsFunctionPointer))
			return "methods that return a span, a pointer or a reference";
		return null;
	}

	/// <summary>How many type parameters <paramref name="method"/> has of its own: 0 for one that is not generic.</summary>
	static int GenericArity(MethodBase method) =>
		method is MethodInfo { IsGenericMethodDefinition: true } generic ? generic.GetGenericArguments().Length : 0;

	static bool IsParams(ParameterInfo parameter) => parameter.ParameterType.IsArray && parameter.IsDefined(typeof(ParamArrayAttribute));

	/// <summary>
	/// <paramref name="method"/> as a candidate in one form: a generic method made first, with the
	/// type arguments written with <c>of</c>, or else those inferred from the arguments in that form.
	/// </summary>
	static Candidate? ApplicableForm(MethodBase method, List<BoundExpression> arguments, TypeSymbol[]? typeArguments, bool expanded, bool extension, ImmutableArray<string?> names, TypeSymbol? receiver)
	{
		var candidate = MadeApplicable(method, arguments, typeArguments, expanded, extension, names, receiver);
		// C#: an extension method's receiver converts to its 'this' parameter by identity, a reference conversion or boxing only.
		if (extension && candidate is not null && Conversions.ClassifyImplicit(arguments[0].Type, candidate.Targets[0], null)
			is not (ConversionKind.Identity or ConversionKind.ImplicitReference or ConversionKind.Boxing or ConversionKind.ToObject))
			return null;
		return candidate;
	}

	static Candidate? MadeApplicable(MethodBase method, List<BoundExpression> arguments, TypeSymbol[]? typeArguments, bool expanded, bool extension, ImmutableArray<string?> names, TypeSymbol? receiver)
	{
		if (method is MethodInfo { IsGenericMethodDefinition: true } definition)
		{
			MethodInfo? made;
			if (typeArguments is not null)
				made = MakeGeneric(definition, typeArguments, out _, out _);
			else if ((names.IsDefault ? null : Positions(definition.GetParameters(), arguments.Count, names, expanded, extension, out _, out _)) is var map
				&& (map is not null || names.IsDefault) && ParameterTypes(definition, arguments.Count, expanded, map) is { } types)
				made = InferTypeArguments(definition, types, arguments, out _, out _, out typeArguments, TargetsOf(definition, expanded, map, receiver));
			else
				return null;
			if (made is null || Unusable(made, byReference: References.All) is not null)
				return null;
			method = made;
		}
		else
		{
			typeArguments = null;
		}

		return Applicable(method, arguments, expanded, extension, names, receiver, typeArguments);
	}

	/// <summary>
	/// The types the arguments of a call of <paramref name="method"/> go to in one form, asked for with
	/// the method's type arguments: with the element names and <c>dynamic</c> those and
	/// <paramref name="receiver"/> give them. <paramref name="map"/> as for <see cref="ParameterTypes"/>.
	/// </summary>
	static TargetOf TargetsOf(MethodBase method, bool expanded, int[]? map, TypeSymbol? receiver)
	{
		var parameters = method.GetParameters();
		var last = parameters.Length - 1;
		return (argument, typeArguments) =>
		{
			var p = map is not null ? map[argument] : expanded && argument >= last ? last : argument;
			var type = DeclaredTypes.OfParameter(parameters[p], receiver, typeArguments);
			return (expanded && p == last ? type.ElementType! : type).Held;
		};
	}

	/// <summary>
	/// The parameter type each of <paramref name="count"/> arguments goes to in one form, an element type
	/// in a <c>params</c> array; null when the form does not take that many. With <paramref name="map"/>,
	/// argument i goes to parameter <c>map[i]</c> (<see cref="Positions(ParameterInfo[], int, ImmutableArray{string?}, bool, bool, out MapFailure, out int)"/>).
	/// </summary>
	internal static Type[]? ParameterTypes(MethodBase method, int count, bool expanded, int[]? map = null)
	{
		var parameters = method.GetParameters();
		var types = new Type[count];
		if (map is not null)
		{
			for (var i = 0; i < count; i++)
				types[i] = expanded && map[i] == parameters.Length - 1 ? parameters[^1].ParameterType.GetElementType()! : parameters[map[i]].ParameterType;
			return types;
		}

		if (!expanded)
		{
			if (count > parameters.Length)
				return null;
			for (var i = 0; i < count; i++)
				types[i] = parameters[i].ParameterType;
			return types;
		}

		if (parameters.Length == 0 || !IsParams(parameters[^1]) || count < parameters.Length - 1)
			return null;
		var element = parameters[^1].ParameterType.GetElementType()!;
		for (var i = 0; i < count; i++)
			types[i] = i < parameters.Length - 1 ? parameters[i].ParameterType : element;
		return types;
	}

	/// <summary><paramref name="method"/> as a candidate for <paramref name="arguments"/> in one form, or <see langword="null"/> when it does not take them in that form.</summary>
	static Candidate? Applicable(MethodBase method, List<BoundExpression> arguments, bool expanded, bool extension = false, ImmutableArray<string?> names = default, TypeSymbol? receiver = null, TypeSymbol[]? typeArguments = null)
	{
		var parameters = method.GetParameters();
		var last = parameters.Length - 1;
		if (expanded && (parameters.Length == 0 || !IsParams(parameters[^1])))
			return null;
		// Without names, argument i goes to parameter i (the rest to the params array): no map is made.
		int[]? map = null;
		if (!names.IsDefault)
		{
			if ((map = Positions(parameters, arguments.Count, names, expanded, extension, out _, out _)) is null)
				return null;
		}
		else if (expanded ? arguments.Count < last : arguments.Count > parameters.Length)
			return null;

		var targets = new TypeSymbol[arguments.Count];
		var given = new bool[parameters.Length];
		for (var i = 0; i < arguments.Count; i++)
		{
			var p = map is not null ? map[i] : expanded && i >= last ? last : i;
			given[p] = true;
			if (expanded && p == last)
			{
				targets[i] = HoldsFunction(arguments[i]) ? DeclaredTypes.OfParameter(parameters[^1], receiver, typeArguments).ElementType!.Held
					: TypeSymbol.From(parameters[^1].ParameterType.GetElementType()!);
				if (arguments[i] is BoundByReference || !Converts(arguments[i], targets[i]))
					return null;
			}
			else if (!Fits(arguments[i], parameters[p], receiver, typeArguments, out targets[i]))
				return null;
		}

		// A parameter left out takes its default, in the normal form only; the expanded form takes every fixed one.
		var usesDefaults = false;
		for (var p = 0; p < (expanded ? last : parameters.Length); p++)
		{
			if (given[p])
				continue;
			if (expanded || !parameters[p].IsOptional)
				return null;
			usesDefaults = true;
		}

		return new Candidate(method, parameters, expanded, usesDefaults, targets, map, typeArguments);
	}

	internal static bool Converts(BoundExpression argument, TypeSymbol type) => argument switch
	{
		BoundUnboundFunction function => function.ConvertsTo(type),
		// A tuple value converts element by element (language design §4), as in C#, to a nullable tuple type too.
		BoundObjectCreation { TupleElements.IsDefault: false } tuple when TupleTargets(type.IsNullableValue ? type.WithoutNullable : type, tuple.TupleElements.Length) is { } targets
			=> tuple.TupleElements.Zip(targets).All(p => Converts(p.First, p.Second)),
		// An array literal goes to an array type element by element (language design §4), as a tuple value does.
		BoundArrayCreation or BoundConversion when CollectionElements(argument) is { IsDefault: false } elements && CollectionElementType(type) is { } element
			=> elements.All(e => Converts(e, element)),
		BoundSelectValue { Parts: { } select } when select.Values.All(v => Converts(v, type)) => true,
		_ => Conversions.ClassifyImplicit(argument.Type, type, argument as BoundLiteral) != ConversionKind.None,
	};

	/// <summary>Whether <paramref name="argument"/> is a lambda or a group, or a literal with one in it, which is bound again with the names its target gives.</summary>
	static bool HoldsFunction(BoundExpression argument) => argument switch
	{
		BoundObjectCreation { TupleElements: { IsDefault: false } elements } => elements.Any(HoldsFunction),
		BoundEntry entry => HoldsFunction(entry.Key) || HoldsFunction(entry.Value),
		BoundSpread => false,
		_ when PartsOf(argument) is { } select => select.Values.Any(HoldsFunction),
		BoundUnboundFunction => true,
		_ when CollectionElements(argument) is { IsDefault: false } elements => elements.Any(HoldsFunction),
		_ => false,
	};
	/// <summary>
	/// Whether <paramref name="argument"/> can go to <paramref name="parameter"/>, and the type it goes
	/// to: a reference parameter's type is the type referred to. An <c>out</c> argument takes only an
	/// <c>out</c> parameter and a <c>ref</c> one only another reference parameter, of its variable's
	/// type exactly, as in C#; an <c>out</c> argument that declares its variable takes any type. An
	/// <c>in</c> or <c>ref readonly</c> parameter takes an ordinary value too. The type has the element
	/// names and <c>dynamic</c> that <paramref name="receiver"/> and <paramref name="typeArguments"/> give
	/// it where the argument takes them from it: a lambda's parameters, the variable an <c>out</c> declares.
	/// </summary>
	static bool Fits(BoundExpression argument, ParameterInfo parameter, TypeSymbol? receiver, TypeSymbol[]? typeArguments, out TypeSymbol target)
	{
		var type = parameter.ParameterType;
		if (!type.IsByRef)
		{
			target = HoldsFunction(argument) ? DeclaredTypes.OfParameter(parameter, receiver, typeArguments).Held : TypeSymbol.From(type);
			return argument is not BoundByReference && Converts(argument, target);
		}

		target = argument is BoundByReference { Variable: null } ? DeclaredTypes.OfParameter(parameter, receiver, typeArguments) : TypeSymbol.From(type.GetElementType()!);
		if (argument is BoundByReference reference)
			return reference.IsOut == parameter.IsOut && (reference.Variable is null || reference.Type.ClrType == target.ClrType);
		return IsReadOnlyReference(parameter) && Converts(argument, target);
	}

	/// <summary>
	/// Whether a reference parameter is <c>in</c> or <c>ref readonly</c>: the method only reads it, so
	/// C# lets an ordinary value go to it. The attributes are matched by name, as Roslyn matches them:
	/// an assembly built against a library without them (netstandard2.0, .NET Framework) carries its
	/// own copies, which are not the runtime's types.
	/// </summary>
	internal static bool IsReadOnlyReference(ParameterInfo parameter)
	{
		if (!parameter.ParameterType.IsByRef || parameter.IsOut)
			return false;
		foreach (var attribute in parameter.CustomAttributes)
			if (attribute.AttributeType.FullName is "System.Runtime.CompilerServices.IsReadOnlyAttribute" or "System.Runtime.CompilerServices.RequiresLocationAttribute")
				return true;
		return false;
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
			same &= ta == tb;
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
		var (aGeneric, bGeneric) = (a.Method.IsGenericMethod, b.Method.IsGenericMethod);
		if (aGeneric != bGeneric)
			return aGeneric ? -1 : 1;
		if (a.Expanded != b.Expanded)
			return a.Expanded ? -1 : 1;
		if (a.UsesDefaults != b.UsesDefaults)
			return a.UsesDefaults ? -1 : 1;
		var specific = MoreSpecific(a, b, arguments.Count);
		return specific != 0 ? specific : ByValue(a, b, arguments);
	}

	/// <summary>
	/// C#'s last tie-break: a value goes better to a by-value parameter than to an <c>in</c> one, so
	/// <c>M(x)</c> calls <c>M(int)</c> over <c>M(in int)</c>. Above zero when <paramref name="a"/>
	/// takes more of the values by value, below zero when <paramref name="b"/> does, zero otherwise.
	/// </summary>
	static int ByValue(Candidate a, Candidate b, List<BoundExpression> arguments)
	{
		bool aBetter = false, bBetter = false;
		for (var i = 0; i < arguments.Count; i++)
		{
			if (arguments[i] is BoundByReference)
				continue;
			var (aReference, bReference) = (a.Parameters[a.ParameterOf(i)].ParameterType.IsByRef, b.Parameters[b.ParameterOf(i)].ParameterType.IsByRef);
			if (aReference != bReference)
			{
				if (aReference)
					bBetter = true;
				else
					aBetter = true;
			}
		}

		return aBetter == bBetter ? 0 : aBetter ? 1 : -1;
	}

	/// <summary>
	/// C#'s tie-break by the parameter types as declared, before type arguments were put in: above
	/// zero when <paramref name="a"/>'s are more specific (a type parameter is less specific than any
	/// other type, and a constructed type more so when one of its type arguments is and none is less),
	/// below zero when <paramref name="b"/>'s are, zero when neither's are.
	/// </summary>
	static int MoreSpecific(Candidate a, Candidate b, int count)
	{
		if (Declared(a.Method) is not { } pa || Declared(b.Method) is not { } pb)
			return 0;
		var (ta, tb) = (ParameterTypes(pa, count, a.Expanded, a.Map), ParameterTypes(pb, count, b.Expanded, b.Map));
		if (ta is null || tb is null)
			return 0;
		return Specific(ta, tb);

		static MethodBase? Declared(MethodBase method)
		{
			if (method is MethodInfo { IsGenericMethod: true } generic)
				method = generic.GetGenericMethodDefinition();
			if (method.DeclaringType is { IsConstructedGenericType: true } type)
				return type.GetGenericTypeDefinition().GetMemberWithSameMetadataDefinitionAs(method) as MethodBase;
			return method;
		}

		static int Specific(Type[] xs, Type[] ys)
		{
			bool xMore = false, yMore = false;
			for (var i = 0; i < xs.Length; i++)
			{
				switch (Compare(xs[i], ys[i]))
				{
					case > 0: xMore = true; break;
					case < 0: yMore = true; break;
				}
			}

			return xMore == yMore ? 0 : xMore ? 1 : -1;
		}

		static int Compare(Type x, Type y)
		{
			if (x == y)
				return 0;
			if (x.IsGenericParameter != y.IsGenericParameter)
				return x.IsGenericParameter ? -1 : 1;
			if (x.HasElementType && y.HasElementType && x.IsArray == y.IsArray)
				return Compare(x.GetElementType()!, y.GetElementType()!);
			if (x.IsGenericType && y.IsGenericType && x.GetGenericTypeDefinition() == y.GetGenericTypeDefinition())
				return Specific(x.GetGenericArguments(), y.GetGenericArguments());
			return 0;
		}
	}

	/// <summary>Which of two parameter types the argument converts to better: an exact match, then the better conversion target.</summary>
	static int BetterConversion(BoundExpression argument, TypeSymbol t1, TypeSymbol t2)
	{
		if (t1 == t2)
			return 0;
		// A reference goes to its variable's type exactly; one that declares its variable has no type to prefer one by (C#'s 'out var').
		if (argument is BoundByReference)
			return 0;
		// Better for one of its values, and worse for none, as for C#'s 'switch' expression.
		if (argument is BoundUnboundSelect { Parts: var select })
		{
			var results = select.Values.Select(v => BetterConversion(v, t1, t2)).Where(r => r != 0).Distinct();
			return results.Take(2).ToArray() is [var only] ? only : 0; // an array: a list pattern needs one
		}

		if (CollectionElements(argument) is { IsDefault: false } items)
		{
			// A literal's own array type is no better a target than another (C#), or '[1]' would pick
			// 'array of int' over 'List of int' where '[]', which has no type, is ambiguous.
			if (BetterCollectionConversion(items, t1, t2) is not 0 and var better)
				return better;
		}
		// An enum's member goes to the enum better than to its nullable type, as a value of the enum does.
		else if (argument is BoundUnboundFunction and not BoundUnboundEnum)
			return BetterLambdaConversion((BoundUnboundFunction)argument, t1, t2);
		else if (argument.Type == t1)
			return 1;
		else if (argument.Type == t2)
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
	static int BetterLambdaConversion(BoundUnboundFunction lambda, TypeSymbol t1, TypeSymbol t2)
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

	/// <summary>
	/// The arguments of the chosen candidate, one per parameter: converted, a <c>params</c> array made in
	/// the expanded form, the defaults of the parameters left out. Each goes to the parameter its name
	/// or position maps it to, and they still run in the order they are written (<see cref="InSourceOrder"/>).
	/// <paramref name="extension"/>: the first is what an extension method is called on; <paramref name="inferred"/>: no
	/// type arguments were written (both for <see cref="ExpectsEnum"/>).
	/// </summary>
	ImmutableArray<BoundExpression> Arguments(SyntaxNode at, Candidate chosen, List<BoundExpression> arguments, List<SyntaxNode> argumentNodes, bool extension, bool inferred)
	{
		var parameters = chosen.Parameters;
		var converted = new BoundExpression[arguments.Count];
		var map = new int[arguments.Count];
		for (var i = 0; i < arguments.Count; i++)
		{
			map[i] = chosen.ParameterOf(i);
			converted[i] = arguments[i] is BoundByReference reference ? Referenced(reference, chosen.Targets[i])
				: HoldsClash(arguments[i], chosen.Targets[i]) && !ExpectsEnum(chosen, arguments, i, extension, inferred) ? OwnArgument(i)
				: Convert(arguments[i], chosen.Targets[i], argumentNodes[i]);
		}

		BoundExpression OwnArgument(int i) => OfOwnType([arguments[i]], () => ConvertPlain(arguments[i], chosen.Targets[i], argumentNodes[i]));

		var spilled = InSourceOrder(converted, map, out var from);
		var result = ImmutableArray.CreateBuilder<BoundExpression>(parameters.Length);
		var fixedCount = chosen.Expanded ? parameters.Length - 1 : parameters.Length;
		for (var p = 0; p < fixedCount; p++)
		{
			var i = Array.IndexOf(map, p);
			result.Add(i >= 0 ? converted[i] : DefaultArgument(at, parameters[p]));
		}

		if (chosen.Expanded)
		{
			var arrayType = TypeSymbol.From(parameters[^1].ParameterType);
			var elements = ImmutableArray.CreateBuilder<BoundExpression>();
			for (var i = 0; i < arguments.Count; i++)
				if (map[i] == fixedCount)
					elements.Add(converted[i]);
			result.Add(new BoundArrayCreation(at, arrayType, elements.ToImmutable()));
		}

		// The spilled arguments run before the parameter the first of them goes to, or the next one after it the call
		// evaluates: an 'out' passes no value in. A 'ref' copies its variable in where it stands, so the sequence wraps it,
		// and an argument written before it that writes the variable is seen, as in C#. A spilled one goes to a parameter
		// after it, so there is one.
		if (!spilled.IsDefaultOrEmpty)
		{
			while (result[from] is BoundByReference { IsOut: true })
				from++;
			result[from] = new BoundSequence(at, spilled, result[from]);
		}

		return result.MoveToImmutable();
	}

	/// <summary>
	/// Keeps C#'s order of evaluation, the order the arguments are written, when named ones go to
	/// parameters in another order (<paramref name="map"/>, argument to parameter). The arguments in
	/// their own positions before the first named one out of it, <paramref name="from"/>, run first
	/// anyway; from there each argument that could have an effect is evaluated into a temporary, in
	/// the written order, and read from it where its parameter takes it. The assignments are returned,
	/// for the caller to run before parameter <paramref name="from"/>'s argument. Default when the
	/// order is already the written one.
	/// </summary>
	ImmutableArray<BoundAssignment> InSourceOrder(BoundExpression[] converted, int[] map, out int from)
	{
		from = 0;
		var inOrder = true;
		for (var i = 1; i < map.Length; i++)
			inOrder &= map[i] >= map[i - 1];
		if (inOrder)
			return default;
		while (map[from] == from)
			from++;

		var spilled = ImmutableArray.CreateBuilder<BoundAssignment>();
		for (var i = from; i < converted.Length; i++)
		{
			// A constant, a variable passed by reference or a lambda has no effect to order.
			if (converted[i] is BoundLiteral or BoundDefault or BoundByReference or BoundLambda or BoundError)
				continue;
			var value = converted[i];
			var temporary = Temporary(value.Type);
			spilled.Add(new BoundAssignment(value.Syntax, temporary, value));
			converted[i] = new BoundVariable(value.Syntax, temporary);
		}

		return spilled.ToImmutable();
	}

	/// <summary>
	/// An argument passed by reference as the chosen method takes it, of the type it refers to: an
	/// <c>out</c> argument's variable declared now when the scope has none, with that type, and a
	/// try-call's hidden one made; a variable that exists is written, as an assignment writes it.
	/// </summary>
	BoundExpression Referenced(BoundByReference reference, TypeSymbol type)
	{
		var variable = reference.Variable;
		if (variable is null && reference.Declares is { } name)
		{
			// An earlier 'out' of the same call may have declared it.
			variable = Lookup(name);
			if (variable?.Type is null)
			{
				variable = Define(name, type, variable ?? reference.Existing);
				Defines(reference.Syntax.Children[0], variable);
			}
			else if (Taking(variable, type, reference.Syntax.Children[0], isOut: true) is var taking && taking != variable)
			{
				variable = taking;
				Defines(reference.Syntax.Children[0], variable);
			}
			else if (variable.Type.ClrType != type.ClrType)
			{
				Report(DiagnosticCode.ByReferenceType, reference.Syntax, name, type.Name);
				return new BoundError(reference.Syntax);
			}
		}
		else if (variable is null)
		{
			variable = Temporary(type);
		}
		else
		{
			NoteAssigned(variable);
		}

		return new BoundByReference(reference.Syntax, reference.IsOut, variable, variable.Type!);
	}

	/// <summary>The value an optional parameter takes when its argument is left out: its default, as the metadata gives it.</summary>
	BoundExpression DefaultArgument(SyntaxNode at, ParameterInfo parameter)
	{
		var type = TypeSymbol.From(parameter.ParameterType);
		// Raw, as the metadata has it: DefaultValue, and HasDefaultValue too, would run a library's code for a CustomConstantAttribute of its
		// own, before the script runs. C# does not know such a one either, and passes the type's default.
		var value = parameter.RawDefaultValue;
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
