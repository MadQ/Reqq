using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// Patterns after 'is' (language design §6): 'n is >= 2 and < 10 or 33', 'e is IOException or TimeoutException'. The syntax
// tree is that of the 'and's and 'or's, as anywhere: only an 'is' has a left side, and the parts after it are bound here
// with its value. What comes out is what the long form gives, so the tiers see nothing new.
sealed partial class BodyBinder
{
	/// <summary>An <c>is</c> whose parts are being bound: its value, held so that it is evaluated once.</summary>
	sealed class Subject(SyntaxNode node, BoundExpression operand)
	{
		public readonly SyntaxNode Node = node;
		public readonly BoundExpression Operand = operand;

		/// <summary>The value to test: a variable, or a constant.</summary>
		public BoundExpression Value = operand;

		/// <summary>The type an earlier part joined by <c>and</c> found the value to have: <c>x is int and &gt; 3</c> compares an <c>int</c>.</summary>
		public TypeSymbol? Narrowed;

		/// <summary>What is known of the value's type here: the type found, unless its own says as much.</summary>
		public TypeSymbol Known => Narrowed is { } found && !IsA(Operand.Type, found) ? found : Operand.Type;

		/// <summary>Takes in that the value is of <paramref name="type"/>, which may say less than an earlier part did.</summary>
		public void Narrow(TypeSymbol type)
		{
			if (Narrowed is null || !IsA(Narrowed, type))
				Narrowed = type;
		}

		static bool IsA(TypeSymbol type, TypeSymbol other) =>
			type.Kind == TypeKind.Clr && other.Kind == TypeKind.Clr && other.ClrType.IsAssignableFrom(type.WithoutNullable.ClrType);

		/// <summary>The parts of the pattern, in groups joined by <c>or</c>, of parts joined by <c>and</c>: for its warnings.</summary>
		public readonly List<List<PatternPart>> Groups = [];
	}

	/// <summary>The <c>and</c> or <c>or</c> last found to have no pattern in it: its left operand, bound next, has none either, and is not searched again.</summary>
	int plainChain = -1;

	/// <summary>
	/// The conditions that <paramref name="node"/>, an <c>and</c> or <c>or</c>, joins, when an <c>is</c> or a comparison without a
	/// left side is among them; <see langword="null"/> when none is, and they are operands as any others.
	/// </summary>
	BoundExpression? BindPatternChain(SyntaxNode node)
	{
		if (node.Index == plainChain)
		{
			plainChain = node.Children[0].Index;
			return null;
		}

		// Groups joined by 'or', of conditions joined by 'and', as the two bind.
		var groups = new List<List<SyntaxNode>>();
		foreach (var group in Joined(node, Keyword.Or))
			groups.Add(Joined(group, Keyword.And));
		if (!groups.Exists(g => g.Exists(HasPattern)))
		{
			plainChain = node.Children[0].Index;
			return null;
		}

		var bound = new Dictionary<int, BoundExpression>();
		var ok = true;
		Subject? subject = null;
		var subjects = new List<Subject>();
		// Whether the condition before this one is the subject's; and whether the whole group before this one is.
		var goesOn = false;
		var wholeGroup = false;
		foreach (var group in groups)
		{
			var continues = false;
			var whole = true;
			var first = true;
			SyntaxNode? firstPart = null;
			if (subject is not null)
				subject.Narrowed = null;
			foreach (var condition in group)
			{
				if (condition.Kind == NodeKind.Is)
				{
					whole &= first;
					MentionJoinedText(condition);
					subject = new Subject(condition, BindExpression(condition.Children[0]));
					subjects.Add(subject);
					var isAlone = !HasPart(groups, condition, subject.Operand.Type);
					subject.Groups.Add([]);
					bound[condition.Index] = BindIs(condition, subject, isAlone);
					goesOn = true;
				}
				else if (subject is not null && IsPart(condition, subject.Known))
				{
					// Its 'is' must be right before it, and an 'or' may only go on with a pattern when nothing but the pattern is on either side.
					if (!goesOn || first && !wholeGroup)
					{
						Report(DiagnosticCode.PatternNeedsBrackets, condition, Text(condition));
						return new BoundError(node);
					}

					if (first)
					{
						continues = true;
						firstPart = condition;
						subject.Groups.Add([]);
					}

					bound[condition.Index] = BindPart(condition, subject, subject.Groups[^1]);
				}
				else
				{
					var other = BindMember(condition);
					// 'x is 1 or y': a value that is no condition, so meant for the pattern, which takes constants only.
					if (goesOn && other is not (BoundUnboundEnum or BoundUnboundFunction) && other.Type is { Kind: TypeKind.Clr } type && type.WithoutNullable != TypeSymbol.Bool)
					{
						Report(DiagnosticCode.PatternNotConstant, condition, Text(condition));
						other = new BoundError(condition);
					}

					goesOn = whole = false;
					bound[condition.Index] = other;
				}

				first = false;
				ok &= bound[condition.Index].Type.Kind != TypeKind.Error;
			}

			if (continues && !whole)
			{
				Report(DiagnosticCode.PatternNeedsBrackets, firstPart!.Value, Text(firstPart.Value));
				return new BoundError(node);
			}

			wholeGroup = whole;
		}

		foreach (var each in subjects)
			WarnOfUseless(each);
		return Join(node);

		// The tree again, each condition in it bound.
		BoundExpression Join(SyntaxNode at)
		{
			if (bound.TryGetValue(at.Index, out var condition))
				return condition;
			var children = at.Children;
			var left = Join(children[0]);
			var right = Join(children[1]);
			if (!ok && (left.Type.Kind == TypeKind.Error || right.Type.Kind == TypeKind.Error))
				return new BoundError(at);
			return BindBinary(at, at.Keyword == Keyword.And ? BinaryOperator.BitwiseAnd : BinaryOperator.BitwiseOr, left, right);
		}
	}

	/// <summary>The operands of a chain of <paramref name="keyword"/>s, left to right; <paramref name="node"/> alone when it is none.</summary>
	static List<SyntaxNode> Joined(SyntaxNode node, Keyword keyword)
	{
		var operands = new List<SyntaxNode>();
		while (node.Kind == NodeKind.Binary && node.Keyword == keyword)
		{
			var children = node.Children;
			operands.Add(children[1]);
			node = children[0];
		}

		operands.Add(node);
		operands.Reverse();
		return operands;
	}

	/// <summary>Whether <paramref name="condition"/> starts a pattern, or could only be a part of one.</summary>
	static bool HasPattern(SyntaxNode condition)
	{
		while (true)
			if (condition.Kind == NodeKind.Unary && condition.Keyword == Keyword.Not)
				condition = condition.Children[0];
			else if (condition.Kind == NodeKind.Parenthesized && condition.Children is [_, var inner, ..])
				condition = inner;
			else
				break;
		return condition.Kind is NodeKind.Is or NodeKind.Comparison;
	}

	/// <summary>Whether the condition after <paramref name="condition"/>, an <c>is</c>, is another part of its pattern.</summary>
	bool HasPart(List<List<SyntaxNode>> groups, SyntaxNode condition, TypeSymbol type)
	{
		var found = false;
		foreach (var group in groups)
			foreach (var next in group)
			{
				// By either type: a copy of the value that turns out not to be needed does no harm. The narrower one first: a
				// member of its enum is found there, where the other would look for a type of the name everywhere.
				if (found)
					return IsPart(next, TypeAfter(condition.Children[^1], type)) || IsPart(next, type);
				found = next.Index == condition.Index;
			}
		return false;
	}

	/// <summary>The type a value of <paramref name="type"/> has where the part <paramref name="node"/> is true, as far as its names say.</summary>
	TypeSymbol TypeAfter(SyntaxNode node, TypeSymbol type)
	{
		var children = node.Children;
		switch (node.Kind)
		{
			case NodeKind.Parenthesized when children is [_, var inner, ..]:
				return TypeAfter(inner, type);
			case NodeKind.Binary when node.Keyword == Keyword.And:
				return TypeAfter(children[1], TypeAfter(children[0], type));
			case NodeKind.Name when !node.IsMissing && TypeSymbol.FromKeyword(node.Text) is { } keyword:
				return keyword;
			// A member of the value's enum, rather than a type of that name.
			case NodeKind.Name when !node.IsMissing && IsMemberOf(type, node.Text):
				return type;
			case NodeKind.Name or NodeKind.MemberAccess when !node.IsMissing && QualifiedName(node) is { } name && FindTypeQuietly(name) is { } found:
				return TypeSymbol.From(found);
			default:
				return type;
		}
	}

	/// <summary>
	/// Whether <paramref name="node"/>, after an <c>is</c> that tests a value of <paramref name="type"/> and an <c>and</c> or <c>or</c>,
	/// is another part of the pattern rather than a condition of its own: a comparison without its left side, a literal, a
	/// type, or a constant or an enum's member that is no condition by itself. Reports nothing.
	/// </summary>
	bool IsPart(SyntaxNode node, TypeSymbol type)
	{
		var children = node.Children;
		switch (node.Kind)
		{
			case NodeKind.Comparison or NodeKind.Generic or NodeKind.Nullable:
				return true;
			case NodeKind.Literal:
				// 'x is int and true': a condition, as it always was, where the value cannot be a bool.
				return node.Token.Keyword is not (Keyword.True or Keyword.False)
					|| type.Kind != TypeKind.Clr || type.WithoutNullable == TypeSymbol.Bool || type == TypeSymbol.Object;
			case NodeKind.Unary:
				return node.Keyword == Keyword.Not ? IsPart(children[0], type) : children[0].Kind == NodeKind.Literal;
			case NodeKind.Parenthesized:
				return children is [_, { Kind: not NodeKind.NamedArgument } inner, ..] && IsPart(inner, type);
			case NodeKind.Binary:
				return node.Keyword is Keyword.And or Keyword.Or && IsPart(children[0], type)
					&& IsPart(children[1], node.Keyword == Keyword.And ? TypeAfter(children[0], type) : type);
			case NodeKind.Tuple:
				return children.All(c => c.Kind is NodeKind.Token || c.Kind is NodeKind.Name or NodeKind.MemberAccess or NodeKind.Generic or NodeKind.Nullable && IsPart(c, type));
			case NodeKind.Name when !node.IsMissing:
			{
				var name = node.Text;
				var isMember = IsMemberOf(type, name);
				if (FindConstant(name) is { } constant)
					return isMember || constant.Type != TypeSymbol.Bool;
				if (FindExposed(name) is { } exposed)
					return isMember && exposed.Type != typeof(bool);
				if (Lookup(name) is { } variable)
					return isMember && variable.Type is { Kind: TypeKind.Clr } own && own != TypeSymbol.Bool; // RQ0208, not a guess
				return isMember || IsTypeName(name);
			}
			case NodeKind.MemberAccess:
				return QualifiedName(node) is { } qualified && !IsValueName(qualified.AsSpan(0, qualified.IndexOf('.')).ToString())
					&& (FindTypeQuietly(qualified) is not null || ConstantField(qualified) is { } field && field.FieldType != typeof(bool));
			default:
				return false;
		}

		bool IsValueName(string name) => FindConstant(name) is not null || FindExposed(name) is not null || Lookup(name) is not null;
	}

	/// <summary>
	/// Whether <paramref name="name"/> is a type's simple name, granted or not. One that is not granted counts only where the
	/// name is nothing of the script's: a constant <c>Process</c> stays one, and a correct script doesn't pay for the search.
	/// </summary>
	bool IsTypeName(string name) =>
		TypeSymbol.FromKeyword(name) is not null || program.Types.Find(name, 0).Length > 0 || RequestedByName(name, 0)
		|| char.IsUpper(name[0]) && NotGrantedQuietly(name) is not null;

	/// <summary><see cref="NotGranted"/>, but null for a name that is a value in the script.</summary>
	Type? NotGrantedQuietly(string name) =>
		FindConstant(name) is not null || FindExposed(name) is not null || Peek(name) is not null ? null : NotGranted(name, 0);

	/// <summary>Whether <paramref name="type"/> is an enum, or a nullable one, with a member called <paramref name="name"/>.</summary>
	static bool IsMemberOf(TypeSymbol type, string name) =>
		Conversions.IsEnum(type.WithoutNullable) && type.WithoutNullable.ClrType.GetField(name, BindingFlags.Public | BindingFlags.Static) is not null;

	/// <summary>The type the full or nested name <paramref name="qualified"/> is of, granted or not.</summary>
	Type? FindTypeQuietly(string qualified)
	{
		if (FindNamed(program.Types, qualified, 0) is { } type)
			return type;
		// 'Environment.SpecialFolder': nested in a type of a simple name.
		var parts = qualified.Split('.');
		var outer = TypeSymbol.FromKeyword(parts[0]) is { Kind: TypeKind.Clr } keyword ? keyword.ClrType
			: program.Types.Find(parts[0], 0) is [var one] ? one
			: program.Types.FindOuter(parts[0]) is [var path] ? path : NotGrantedQuietly(parts[0]);
		// Only a name that starts with nothing known may be the full name of a type nothing has loaded.
		if (outer is null)
			return parts.Length > 1 && parts[0] is "System" or "Microsoft" ? FindNamed(program.Types, qualified, 0, unloaded: true) : null;
		for (var i = 1; i < parts.Length; i++)
			outer = outer?.GetNestedType(parts[i], BindingFlags.Public);
		return outer;
	}

	/// <summary>The constant field, or the enum member, <paramref name="qualified"/> names: <c>int.MaxValue</c>, <c>DayOfWeek.Monday</c>.</summary>
	FieldInfo? ConstantField(string qualified)
	{
		var dot = qualified.LastIndexOf('.');
		var field = FindTypeQuietly(qualified[..dot])?.GetField(qualified[(dot + 1)..], BindingFlags.Public | BindingFlags.Static);
		return field is { IsLiteral: true } ? field : null;
	}

	/// <summary><c>x is T</c>, <c>x is null</c>, or the start of a pattern, with <c>not</c> or without, joined to nothing.</summary>
	BoundExpression BindIs(SyntaxNode node)
	{
		MentionJoinedText(node);
		var subject = new Subject(node, BindExpression(node.Children[0])) { Groups = { new() } };
		var test = BindIs(node, subject, isAlone: true);
		WarnOfUseless(subject);
		return test;
	}

	/// <summary>RQ0215 for a pattern that gives every value the same answer, or else RQ0214 for one part of it that changes no answer.</summary>
	void WarnOfUseless(Subject subject)
	{
		var node = subject.Node;
		List<PatternPart> groups = [.. subject.Groups.Select(g => g.Count == 1 ? g[0] : new PatternPart.Several(node, isAnd: true, g))];
		var whole = groups.Count == 1 ? groups[0] : new PatternPart.Several(node, isAnd: false, groups);
		if (subject.Operand.Type.Kind == TypeKind.Error || !PatternPart.FindUseless(whole, subject.Operand.Type, out var always, out var list, out var index))
			return;
		if (always is { } answer)
		{
			Report(DiagnosticCode.PatternAlwaysSame, node, answer ? "true" : "false");
			return;
		}

		var part = list!.Parts[index];
		var text = part.Label ?? Text(part.Node);
		string? meant = null;
		// The two classic slips: 'not A or B' for 'not (A or B)', and 'A or B and not C' for '(A or B) and not C'.
		if (index == 1 && !list.IsAnd && list.Parts[0] is PatternPart.Not { Part.Node: var first })
			meant = $"not ({Text(first)} or {text})";
		else if (list.IsAnd && index > 0 && whole is PatternPart.Several { IsAnd: false } either && either.Parts.Contains(list))
			meant = $"(… or {string.Join(" and ", list.Parts.Take(index).Select(p => p.Label ?? Text(p.Node)))}) and {text}";
		// The word that joins it is a part of what does nothing.
		Report(DiagnosticCode.PatternPartUseless, part.Node.Kind == NodeKind.Is ? node : part.Node, index == 0 ? text : $"{(list.IsAnd ? "and" : "or")} {text}", meant);
	}

	/// <summary>
	/// The <c>is</c> of <paramref name="subject"/> and the first part of its pattern; <paramref name="isAlone"/> when the pattern has no
	/// more, and a plain test of a type or for null then needs no copy of the value.
	/// </summary>
	BoundExpression BindIs(SyntaxNode node, Subject subject, bool isAlone)
	{
		var children = node.Children;
		var target = children[^1];
		var negated = children.Any(c => c.Is(Keyword.Not));
		var parts = subject.Groups[^1];
		var operand = subject.Operand;
		if (isAlone && IsPlain(target, operand.Type))
			return BindPlain(target, subject, negated, parts);

		if (operand is BoundVariable or BoundLiteral || operand.Type.Kind is TypeKind.Error)
			return BindFirst();
		if (operand.Type.Kind is not (TypeKind.Clr or TypeKind.Dynamic))
		{
			// null, or a procedure that returns nothing, which has been reported.
			var type = operand.Type.Kind == TypeKind.Null ? TypeSymbol.Object : operand.Type;
			subject.Value = operand = Convert(operand, type, children[0]);
			if (operand is BoundLiteral || operand.Type.Kind == TypeKind.Error)
				return BindFirst();
		}

		var held = Temporary(operand.Type);
		subject.Value = new BoundVariable(children[0], held);
		var test = BindFirst();
		return test.Type.Kind == TypeKind.Error ? test : new BoundSequence(node, [new BoundAssignment(children[0], held, operand)], test);

		BoundExpression BindFirst()
		{
			if (!negated)
				return BindPart(target, subject, parts, isFirst: true);
			if (IsPlain(target, operand.Type))
				return BindPlain(target, subject, negated: true, parts);
			var inner = new List<PatternPart>();
			var test = BindPart(target, subject, inner, isFirst: true);
			subject.Narrowed = null;
			parts.Add(new PatternPart.Not(node, inner[^1]) { Label = $"not {Text(target)}" });
			return test.Type.Kind == TypeKind.Error ? test : Not(test);
		}
	}

	/// <summary>Whether <paramref name="target"/>, right after <c>is</c>, is <c>null</c> or a type, rather than a value or a pattern in brackets.</summary>
	bool IsPlain(SyntaxNode target, TypeSymbol type)
	{
		switch (target.Kind)
		{
			case NodeKind.Literal:
				return target.Token.Keyword == Keyword.Null;
			case NodeKind.Generic or NodeKind.Nullable or NodeKind.Tuple:
				return true;
			case NodeKind.Name:
				// A type wins over a constant of its name, as it did before a constant could be here; an enum's own member over both.
				return target.IsMissing || !IsMemberOf(type, target.Text) && (IsTypeName(target.Text) || FindConstant(target.Text) is null);
			case NodeKind.MemberAccess:
				return QualifiedName(target) is { } name && (FindTypeQuietly(name) is not null || ConstantField(name) is null);
			default:
				return false;
		}
	}

	/// <summary>A test of the subject's value for null or a type.</summary>
	BoundExpression BindPlain(SyntaxNode target, Subject subject, bool negated, List<PatternPart> parts)
	{
		// What the test is of, for a trace and an error's place: the whole of 'x is T'.
		var node = subject.Node.Children[^1].Equals(target) ? subject.Node : target;
		PatternPart part;
		BoundExpression test;
		if (target.Kind == NodeKind.Literal)
		{
			if (!subject.Operand.Type.CanBeNull)
				Report(DiagnosticCode.NeverNull, subject.Node.Children[0], subject.Operand.Type.Name);
			part = new PatternPart.Null(target);
			test = new BoundIsNull(node, subject.Value, negated);
		}
		else
		{
			var type = BindType(target);
			if (type.Kind == TypeKind.Error)
			{
				parts.Add(new PatternPart.Unknown(target));
				return new BoundError(node);
			}

			part = new PatternPart.Type(target, type);
			test = new BoundIsType(node, subject.Value, type, negated);
			if (!negated)
				subject.Narrow(type.WithoutNullable);
		}

		parts.Add(negated ? new PatternPart.Not(node, part) { Label = $"not {Text(target)}" } : part);
		return test;
	}

	/// <summary>One part of a pattern as a test of <paramref name="subject"/>'s value; adds what it is to <paramref name="parts"/>.</summary>
	BoundExpression BindPart(SyntaxNode node, Subject subject, List<PatternPart> parts, bool isFirst = false)
	{
		var children = node.Children;
		switch (node.Kind)
		{
			case NodeKind.Parenthesized when children is [_, { Kind: not NodeKind.NamedArgument } inner, ..]:
				return BindPart(inner, subject, parts, isFirst);
			case NodeKind.Unary when node.Keyword == Keyword.Not:
			{
				var narrowed = subject.Narrowed;
				var negated = new List<PatternPart>();
				var test = BindPart(children[0], subject, negated, isFirst);
				subject.Narrowed = narrowed;
				parts.Add(new PatternPart.Not(node, negated[^1]));
				return test.Type.Kind == TypeKind.Error ? test : Not(test);
			}
			case NodeKind.Binary when node.Keyword is Keyword.And or Keyword.Or:
			{
				var narrowed = subject.Narrowed;
				var isAnd = node.Keyword == Keyword.And;
				var joined = new List<PatternPart>();
				BoundExpression? all = null;
				foreach (var operand in Joined(node, node.Keyword))
				{
					if (!isAnd)
						subject.Narrowed = narrowed;
					var test = BindPart(operand, subject, joined, isFirst);
					all = all is null || test.Type.Kind == TypeKind.Error ? test
						: all.Type.Kind == TypeKind.Error ? all
						: BindBinary(node, isAnd ? BinaryOperator.BitwiseAnd : BinaryOperator.BitwiseOr, all, test);
				}

				if (!isAnd)
					subject.Narrowed = narrowed;
				parts.Add(new PatternPart.Several(node, isAnd, joined));
				return all!;
			}
			case NodeKind.Comparison:
				return CompareWith(node, subject, parts, children[0], OperatorOf(node.TokenKind));
			case NodeKind.Name when !node.IsMissing && !IsMemberOf(subject.Known, node.Text)
				&& (isFirst ? IsTypeName(node.Text) || FindConstant(node.Text) is null && Lookup(node.Text) is null : FindConstant(node.Text) is null && IsTypeName(node.Text)):
			case NodeKind.MemberAccess when IsPlain(node, subject.Known):
			case NodeKind.Generic or NodeKind.Nullable or NodeKind.Tuple:
			case NodeKind.Literal when node.Token.Keyword == Keyword.Null:
				return BindPlain(node, subject, negated: false, parts);
			default:
				return CompareWith(node, subject, parts, node, BinaryOperator.Equal);
		}

		static BinaryOperator OperatorOf(TokenKind kind) => kind switch
		{
			TokenKind.Less => BinaryOperator.Less,
			TokenKind.LessEquals => BinaryOperator.LessOrEqual,
			TokenKind.Greater => BinaryOperator.Greater,
			TokenKind.GreaterEquals => BinaryOperator.GreaterOrEqual,
			TokenKind.LessGreater => BinaryOperator.NotEqual,
			_ => BinaryOperator.Equal,
		};
	}

	/// <summary>The subject's value compared with the constant <paramref name="valueNode"/>, as the operator written out would.</summary>
	BoundExpression CompareWith(SyntaxNode node, Subject subject, List<PatternPart> parts, SyntaxNode valueNode, BinaryOperator op)
	{
		parts.Add(new PatternPart.Unknown(node));
		var value = BindMember(valueNode);
		// A bare name is the member of the value's enum, as beside '=' (TakeEnum); one that a variable has too is RQ0208.
		if (EnumOf(subject.Known) is { } e)
			value = value is BoundUnboundEnum name ? name.ConvertTo(e, valueNode) : ClashIn(value, e) is { } clash ? ReportClash(clash, e) : value;
		else
			value = Natural(value);
		if (value is BoundLiteral { Value: null } && value.Type.Kind == TypeKind.Null)
		{
			Report(DiagnosticCode.EqualsNull, node, Operators.Spelling(op), subject.Operand.Type.CanBeNull ? null : "never null");
			return new BoundError(node);
		}

		if (value is not BoundLiteral literal)
		{
			if (value.Type.Kind != TypeKind.Error)
				Report(DiagnosticCode.PatternNotConstant, valueNode, Text(valueNode));
			return new BoundError(node);
		}

		var tested = subject.Value;
		// An earlier 'and' says what it is: compared as that type, which the test before it made sure of.
		if (subject.Narrowed is { Kind: TypeKind.Clr } narrowed && narrowed != tested.Type && !IsOpen(narrowed))
			tested = TryConvertExplicitly(tested, narrowed, node) ?? tested;
		// What is known only as it runs is asked first whether it can be compared: another kind of value is not the constant,
		// where the operator alone would be an error.
		BoundExpression? comparable = null;
		if (tested.Type.Kind == TypeKind.Dynamic || tested.Type.Kind == TypeKind.Clr && IsOpen(tested.Type))
		{
			comparable = new BoundMethodCall(node, null, IsComparableMethod, [Convert(tested, TypeSymbol.Object, node), Convert(value, TypeSymbol.Object, node)]);
			tested = Convert(tested, TypeSymbol.Dynamic, node);
		}

		// '<> 3' is 'not = 3', so that it is true of what cannot be compared.
		var negate = comparable is not null && op == BinaryOperator.NotEqual;
		var test = BindBinary(node, negate ? BinaryOperator.Equal : op, tested, value);
		if (test.Type.Kind == TypeKind.Error)
			return test;
		test = test.Type.Kind == TypeKind.Dynamic ? FromDynamic(test, TypeSymbol.Bool) : Convert(test, TypeSymbol.Bool, node);
		if (literal.Value is { } constant)
			parts[^1] = new PatternPart.Compared(node, op, constant);
		if (comparable is null || test.Type.Kind == TypeKind.Error)
			return test;
		test = BindBinary(node, BinaryOperator.BitwiseAnd, comparable, test);
		return negate ? Not(test) : test;

		// Whether a value of this type may be of many others: an object, a ValueType, an Enum, an interface.
		static bool IsOpen(TypeSymbol type) => type.ClrType.IsInterface || type.ClrType == typeof(object) || type.ClrType == typeof(ValueType) || type.ClrType == typeof(Enum);
	}

	static readonly MethodInfo IsComparableMethod = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.IsComparable))!;
}
