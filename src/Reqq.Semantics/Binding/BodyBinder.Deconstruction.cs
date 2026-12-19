using System.Collections.Immutable;
using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Deconstruction (language design §4): '(a, b) = value' and 'do (key, value) over items'. Lowered,
// as 'parse' is, to what both tiers already run: temporaries, a tuple's fields, a 'Deconstruct' call
// with 'out' temporaries, or a run-time site for a dynamic value, then one assignment per target.
// C#'s order: the receivers and indexes of member and element targets first, then the right side,
// whole, then the assignments from left to right, so '(x, y) = (y, x)' swaps.
sealed partial class BodyBinder
{
	/// <summary>One target of a deconstruction: a name, <c>name as Type</c>, a member or element, a discard, or a tuple of targets.</summary>
	sealed class DeconstructionTarget(SyntaxNode syntax)
	{
		public SyntaxNode Syntax { get; } = syntax;

		/// <summary>For a member or element target, what it writes, its receiver and indexes already evaluated.</summary>
		public BoundExpression? Place { get; init; }

		/// <summary>For a tuple of targets, its targets; <see langword="null"/> for a single one.</summary>
		public List<DeconstructionTarget>? Elements { get; init; }

		/// <summary>For <c>name as Type</c>, the type its new variable is declared with when it is assigned.</summary>
		public TypeSymbol? Declared { get; init; }

		/// <summary>Whether the target is a <c>.</c>, which throws its element away.</summary>
		public bool IsDiscard { get; init; }

		/// <summary>Whether the target could not be bound (a diagnostic says why): its element is evaluated and dropped.</summary>
		public bool Failed { get; init; }

		/// <summary>The target as the messages count it: <c>2 targets</c>.</summary>
		public string Count => $"{Elements!.Count} targets";
	}

	/// <summary><c>(a, b) = value</c>: <paramref name="targetNode"/> is the tuple of targets.</summary>
	BoundStatement BindDeconstruction(SyntaxNode clause, SyntaxNode targetNode, SyntaxNode valueNode)
	{
		var statements = ImmutableArray.CreateBuilder<BoundStatement>();
		var target = BindTarget(targetNode, statements);
		var pending = new List<(DeconstructionTarget Target, BoundExpression Value)>();
		Evaluate(target, valueNode, statements, pending);
		foreach (var (each, value) in pending)
			Assign(each, value, statements);
		return new BoundBlock(clause, statements.ToImmutable());
	}

	/// <summary>
	/// <c>do (key, value) over items</c>: each item, in <paramref name="item"/>, deconstructed into the
	/// targets at the top of each pass.
	/// </summary>
	void DeconstructItem(SyntaxNode targetNode, BoundExpression item, ImmutableArray<BoundStatement>.Builder statements) =>
		Assign(BindTarget(targetNode, statements), item, statements);

	/// <summary>
	/// A target, bound before the value it is given: a member or element target evaluates its receiver
	/// and indexes into temporaries now (<see cref="BindAssignmentTarget"/>), as C# does. A name is
	/// looked up only when it is assigned, after the whole right side, which cannot see a name the
	/// deconstruction declares.
	/// </summary>
	DeconstructionTarget BindTarget(SyntaxNode node, ImmutableArray<BoundStatement>.Builder statements)
	{
		node = Unparenthesized(node);
		switch (node.Kind)
		{
			case NodeKind.Tuple:
			{
				var elements = new List<DeconstructionTarget>();
				foreach (var child in node.Children)
					if (child.Kind != NodeKind.Token)
						elements.Add(BindTarget(child, statements));
				return new DeconstructionTarget(node) { Elements = elements };
			}
			case NodeKind.Discard:
				return new DeconstructionTarget(node) { IsDiscard = true };
			case NodeKind.Name when !node.IsMissing:
				return new DeconstructionTarget(node);
			// 'name as Type': the type now, the variable when it is assigned, so the right side cannot see it.
			case NodeKind.Declaration:
				return new DeconstructionTarget(node) { Declared = node.After(Keyword.As) is { } type ? BindType(type) : TypeSymbol.Error };
			case NodeKind.MemberAccess or NodeKind.Index:
			{
				var place = BindAssignmentTarget(node, statements);
				if (place is BoundEventAccess)
				{
					// An event takes handlers with '+=' and '-='; a deconstruction would assign it.
					Report(DiagnosticCode.InvalidAssignmentTarget, node);
					place = null;
				}

				return new DeconstructionTarget(node) { Place = place, Failed = place is null };
			}
			default:
				if (!node.IsMissing)
					Report(DiagnosticCode.InvalidAssignmentTarget, node);
				return new DeconstructionTarget(node) { Failed = true };
		}
	}

	/// <summary>
	/// Evaluates what <paramref name="target"/> is given, into temporaries, before any target is
	/// assigned. A tuple value written for a tuple of as many targets gives each target its element
	/// directly, as C# does, so <c>(a, b) = (null, 1)</c> converts the <c>null</c> to the type of an
	/// existing <c>a</c>; anything else is evaluated whole, and taken apart when it is assigned.
	/// </summary>
	void Evaluate(DeconstructionTarget target, SyntaxNode valueNode, ImmutableArray<BoundStatement>.Builder statements, List<(DeconstructionTarget, BoundExpression)> pending)
	{
		var written = Unparenthesized(valueNode);
		if (target.Elements is { } elements && written.Kind == NodeKind.Tuple)
		{
			var values = new List<SyntaxNode>();
			var names = new List<(string? Name, SyntaxNode? Explicit)>();
			foreach (var child in written.Children)
			{
				if (child.Kind == NodeKind.Token)
					continue;
				// 'x: 1' names an element nobody reads here, as in C#; the name is still checked (RQ0186).
				var named = child.Kind == NodeKind.NamedArgument;
				values.Add(named ? child.Children[^1] : child);
				names.Add(named ? (child.Text, child) : (null, null));
			}

			if (values.Count == elements.Count)
			{
				ElementNames(names);
				for (var i = 0; i < values.Count; i++)
					Evaluate(elements[i], values[i], statements, pending);
				return;
			}
		}

		var value = BindValue(valueNode);
		value = target.Elements is null ? ForTarget(target, value) : Natural(value);
		// A discard's null or lambda has nothing to evaluate, and no type for a temporary.
		if (target.IsDiscard && (value.Type.Kind == TypeKind.Null || value is BoundUnboundFunction))
			return;
		pending.Add((target, Once(value, statements)));
	}

	/// <summary>
	/// The value of a single target, converted now when the target's type is known (an existing
	/// variable, a member, an element), so that <c>null</c> and a lambda take it, as in an ordinary
	/// assignment. A new name takes the value's own type; <c>null</c> has none to give it (RQ0119).
	/// </summary>
	BoundExpression ForTarget(DeconstructionTarget target, BoundExpression value)
	{
		if (target.Failed || target.IsDiscard)
			return Natural(value);
		if (target.Place is BoundDynamicOperation)
		{
			// Converted when the line runs, by the site that writes it; a null has no type of its own to wait with.
			value = Natural(value);
			return value.Type.Kind == TypeKind.Null ? Convert(value, TypeSymbol.Dynamic, value.Syntax) : value;
		}

		if (target.Place is { } place)
			return Convert(value, Written(place).Type, value.Syntax);
		if (target.Declared is { } declared)
			return declared.Kind == TypeKind.Error ? Natural(value) : Convert(value, declared, value.Syntax);
		// A name the host exposed takes its type, as a variable does (with no setter, Assign reports it).
		if (FindExposed(target.Syntax.Text) is { } exposed)
			return exposed.Settable ? Convert(value, TypeSymbol.From(exposed.Type), value.Syntax) : Natural(value);
		if (Lookup(target.Syntax.Text) is { Type: { } type, IsReadOnly: false })
			return Convert(value, type, value.Syntax);
		value = Natural(value);
		if (value.Type.Kind != TypeKind.Null)
			return value;
		Report(DiagnosticCode.CannotInferFromNull, target.Syntax, target.Syntax.Text);
		return new BoundError(value.Syntax);
	}

	/// <summary>Assigns <paramref name="value"/>, already evaluated, to <paramref name="target"/>; a tuple of targets takes it apart first.</summary>
	void Assign(DeconstructionTarget target, BoundExpression value, ImmutableArray<BoundStatement>.Builder statements)
	{
		if (target.Elements is not null)
		{
			Deconstruct(target, value, statements);
			return;
		}

		if (target.IsDiscard || target.Failed)
			return;

		var at = target.Syntax;
		if (target.Place is BoundDynamicOperation { Site: DynamicBinder read } dynamic)
		{
			// As BindMemberAssignment: the matching site writes it, converting when it runs.
			if (value.Type.Kind == TypeKind.Error)
				return;
			var write = read.ForWrite(value.Type.Kind == TypeKind.Dynamic ? null : value);
			statements.Add(new BoundExpressionStatement(at,
				new BoundDynamicOperation(at, write, dynamic.Receiver, [.. dynamic.Arguments, Convert(value, TypeSymbol.Dynamic, at)])));
			return;
		}

		if (target.Place is { } place)
		{
			place = Written(place);
			if (value.Type.Kind != TypeKind.Error)
				statements.Add(MemberAssignment(at, place, Convert(value, place.Type, at)));
			return;
		}

		// 'name as Type': declared now, as 'name as Type' is (RQ0104 for a name the scope has), and given the value.
		var name = at.Text;
		if (target.Declared is { } declared)
		{
			var declaredVariable = Declare(name, declared, at);
			if (value.Type.Kind != TypeKind.Error && declared.Kind != TypeKind.Error)
				statements.Add(new BoundAssignment(at, declaredVariable, Convert(value, declared, at)));
			return;
		}

		// A name the host exposed: its setter is called with the value.
		if (FindExposed(name) is { } exposed)
		{
			if (Settable(name, exposed, at) && value.Type.Kind != TypeKind.Error)
				statements.Add(SetExposed(at, name, exposed.Type, Convert(value, TypeSymbol.From(exposed.Type), at)));
			return;
		}

		// A name: assigned as 'name = value' assigns it, declared with the value's type the first time.
		var variable = Lookup(name);
		if (AssignsConstant(name, at) || variable is not null && !Writable(variable, at))
			return;
		if (variable?.Type is null)
			variable = Define(name, value.Type, variable);
		else if (owner is null)
			program.DefinedAtTopLevel.Add(variable);
		if (value.Type.Kind != TypeKind.Error)
			statements.Add(new BoundAssignment(at, variable, Convert(value, variable.Type!, at)));
	}

	/// <summary>
	/// Takes <paramref name="value"/> apart into the targets of <paramref name="target"/>: a tuple of as
	/// many elements (RQ0184 otherwise), a <c>dynamic</c> value when the line runs (RQ1011), or the
	/// type's own <c>Deconstruct</c> method with as many <c>out</c> parameters (RQ0185 otherwise). When
	/// it cannot be, the names among the targets are declared with the error type, so their later
	/// uses report nothing more.
	/// </summary>
	void Deconstruct(DeconstructionTarget target, BoundExpression value, ImmutableArray<BoundStatement>.Builder statements)
	{
		var elements = target.Elements!;
		var at = target.Syntax;
		var type = value.Type;
		List<BoundExpression>? parts = null;
		if (type.Kind == TypeKind.Error)
		{
		}
		else if (type.Kind == TypeKind.Dynamic)
			parts = DynamicParts(at, value, elements.Count, statements);
		else if (type.IsTuple)
		{
			if (type.TupleElements.Length == elements.Count)
			{
				parts = new List<BoundExpression>(elements.Count);
				for (var i = 0; i < elements.Count; i++)
					parts.Add(TupleElement(value.Syntax, value, i));
			}
			else
				Report(DiagnosticCode.DeconstructionCount, at, type.Name, target.Count);
		}
		else
			parts = MethodParts(target, value, statements);

		for (var i = 0; i < elements.Count; i++)
		{
			var part = parts is null ? new BoundError(elements[i].Syntax) : parts[i];
			// A nested tuple of targets takes its part apart: a part read more than once is held.
			if (elements[i].Elements is not null && part is not (BoundVariable or BoundError))
				part = Once(part, statements);
			Assign(elements[i], part, statements);
		}
	}

	/// <summary>
	/// Element <paramref name="index"/> of a tuple: its field, through <c>Rest</c> past the seventh, of
	/// the element's type in the tuple's type (language design §4): <c>dynamic</c> for a <c>dynamic</c>
	/// element, whose field is an <c>object</c>, and a tuple type with its names for one that has them.
	/// </summary>
	static BoundExpression TupleElement(SyntaxNode syntax, BoundExpression tuple, int index)
	{
		var type = tuple.Type.TupleElements[index];
		var field = index;
		while (field >= Tuples.MaxDirect)
		{
			tuple = new BoundFieldAccess(syntax, tuple, tuple.Type.ClrType.GetField("Rest")!);
			field -= Tuples.MaxDirect;
		}

		var element = new BoundFieldAccess(syntax, tuple, tuple.Type.ClrType.GetField($"Item{field + 1}")!);
		if (type.Kind == TypeKind.Dynamic)
			return new BoundConversion(syntax, element, type, ConversionKind.ToDynamic, false);
		return ReferenceEquals(type, element.Type) ? element : new BoundConversion(syntax, element, type, ConversionKind.Identity, false);
	}

	/// <summary>
	/// The parts of a <c>dynamic</c> value, taken apart when the line runs by a site
	/// (<see cref="DynamicKind.Deconstruct"/>) into an <c>object?[]</c>: each part is <c>dynamic</c>.
	/// </summary>
	List<BoundExpression> DynamicParts(SyntaxNode at, BoundExpression value, int count, ImmutableArray<BoundStatement>.Builder statements)
	{
		var site = DynamicBinder.ForDeconstruct(program.Types, count, Text(value.Syntax));
		var items = Temporary(TypeSymbol.From(typeof(object[])), 'd');
		statements.Add(new BoundAssignment(at, items, Convert(new BoundDynamicOperation(at, site, value, []), items.Type!, at)));
		var parts = new List<BoundExpression>(count);
		for (var i = 0; i < count; i++)
			parts.Add(Convert(new BoundArrayElement(at, new BoundVariable(at, items), [new BoundLiteral(at, i, TypeSymbol.Int)]), TypeSymbol.Dynamic, at));
		return parts;
	}

	/// <summary>
	/// The parts a type's own <c>Deconstruct</c> method gives: called once with an <c>out</c>
	/// temporary per target, which are the parts. <see langword="null"/> after a diagnostic: RQ0185
	/// when there is no single such method, or the type is not granted.
	/// </summary>
	List<BoundExpression>? MethodParts(DeconstructionTarget target, BoundExpression value, ImmutableArray<BoundStatement>.Builder statements)
	{
		var at = target.Syntax;
		var type = value.Type;
		var count = target.Elements!.Count;
		if (type.Kind != TypeKind.Clr)
		{
			Report(DiagnosticCode.NotDeconstructable, at, type.Name, target.Count);
			return null;
		}

		if (!CheckGranted(type, at))
			return null;
		var methods = DeconstructMethods(FindMembers(type.ClrType, "Deconstruct"), count);
		if (methods.Count != 1)
		{
			Report(DiagnosticCode.NotDeconstructable, at, type.Name, target.Count);
			return null;
		}

		var parameters = methods[0].GetParameters();
		var arguments = ImmutableArray.CreateBuilder<BoundExpression>(count);
		var parts = new List<BoundExpression>(count);
		foreach (var parameter in parameters)
		{
			var part = Temporary(TypeSymbol.From(parameter.ParameterType.GetElementType()!));
			arguments.Add(new BoundByReference(at, true, part, part.Type!));
			parts.Add(new BoundVariable(at, part));
		}

		statements.Add(new BoundExpressionStatement(at,
			new BoundMethodCall(at, value, methods[0], arguments.MoveToImmutable()) { Action = "deconstruct it" }));
		return parts;
	}

	/// <summary>
	/// The <c>Deconstruct</c> methods among <paramref name="members"/> that take a value apart into
	/// <paramref name="count"/> parts: instance methods returning nothing, with that many parameters, all
	/// <c>out</c>, and not generic. The binder and the run-time binder use one only when there is one.
	/// </summary>
	internal static List<MethodInfo> DeconstructMethods(IEnumerable<MemberInfo> members, int count)
	{
		var found = new List<MethodInfo>();
		foreach (var member in members)
		{
			if (member is not MethodInfo { IsStatic: false, IsGenericMethodDefinition: false } method || method.ReturnType != typeof(void))
				continue;
			var parameters = method.GetParameters();
			if (parameters.Length == count && Array.TrueForAll(parameters, p => p.IsOut))
				found.Add(method);
		}

		return found;
	}
}
