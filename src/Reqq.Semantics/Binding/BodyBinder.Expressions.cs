using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

sealed partial class BodyBinder
{
	/// <summary>
	/// An expression. Unless <paramref name="allowVoid"/>, it must have a value: a call to a
	/// procedure that returns nothing is <see cref="DiagnosticCode.NoValue"/>.
	/// </summary>
	BoundExpression BindExpression(SyntaxNode node, bool allowVoid = false)
	{
		var expression = BindExpressionCore(node);
		if (allowVoid || expression.Type.Kind != TypeKind.Void)
			return expression;

		Report(DiagnosticCode.NoValue, node, expression switch
		{
			BoundCall call => call.Procedure.Name,
			// By its syntax, not its lowering: a command whose handler's task gives nothing is a wait around the call (§8). In
			// brackets too, which bind to what they hold.
			_ when Unparenthesized(node) is { Kind: NodeKind.Address, Children: [var environment, ..] } => $"address {environment.Text}",
			BoundMethodCall call => call.Method.Name,
			_ => node.Text,
		});
		return new BoundError(node);
	}

	BoundExpression BindCondition(SyntaxNode node) => Convert(BindExpression(node), TypeSymbol.Bool, node);

	BoundExpression BindExpressionCore(SyntaxNode node)
	{
		program.EnsureStack(node);
		if (node.IsMissing)
			return new BoundError(node);

		switch (node.Kind)
		{
			case NodeKind.Literal:
				return BindLiteral(node);
			case NodeKind.Name:
				return BindName(node);
			case NodeKind.Parenthesized:
				// '(x: 1)' is a tuple of one named element, which no tuple is: as for '(x as int)' (RQ0186).
				if (node.Children is [_, { Kind: NodeKind.NamedArgument } single, ..])
				{
					Report(DiagnosticCode.TupleElementName, single, single.Text, "a tuple has two or more elements, and one value in parentheses only groups it");
					if (single.Children[^1] is { Kind: not NodeKind.ByReference } element)
						BindValue(element);
					return new BoundError(node);
				}
				return node.Children is [_, var inner, ..] ? BindExpressionCore(inner) : new BoundError(node);
			case NodeKind.Collection:
				return Natural(BindCollection(node));
			case NodeKind.SelectValue:
				return Natural(BindSelectValue(node));
			case NodeKind.IfValue:
				return Natural(BindIfValue(node));
			case NodeKind.Unary:
				return BindUnary(node);
			case NodeKind.Await:
				return BindAwait(node);
			case NodeKind.Binary:
				return BindBinaryNode(node);
			case NodeKind.BlankConcatenation or NodeKind.AbuttalConcatenation:
			{
				var children = node.Children;
				var left = BindExpression(children[0]);
				if (node.Kind == NodeKind.BlankConcatenation && children[1].Kind == NodeKind.Collection && Indexable(LastTerm(left).Type))
					Report(DiagnosticCode.BlankBeforeIndex, children[1]);
				return Concatenate(node, left, BindExpression(children[1]), node.Kind == NodeKind.BlankConcatenation ? " " : "");
			}
			case NodeKind.Is:
				return BindIs(node);
			case NodeKind.Comparison:
				Report(DiagnosticCode.ComparisonWithoutLeft, node, Text(node));
				return new BoundError(node);
			case NodeKind.SameAs:
				return BindSameAs(node);
			case NodeKind.Call:
				return BindCall(node);
			case NodeKind.InterpolatedString:
				return BindInterpolatedString(node);
			case NodeKind.Address:
				return BindAddress(node);
			case NodeKind.Tuple:
				return BindTuple(node);
			case NodeKind.Discard:
				Report(DiagnosticCode.DiscardOutsideDeconstruction, node);
				return new BoundError(node);
			case NodeKind.Declaration:
				Report(DiagnosticCode.DeclarationOutsideDeconstruction, node, node.Text);
				return new BoundError(node);
			case NodeKind.MemberAccess:
				return BindMemberAccess(node);
			case NodeKind.Index:
				return BindIndex(node);
			case NodeKind.Generic or NodeKind.Nullable:
				return ValueOf(Target.Of(BindType(node)), node);
			case NodeKind.Item:
				return BindItem(node);
			case NodeKind.Changed:
				return BindChanged(node);
			case NodeKind.Lambda:
				// Where nothing gives it a delegate type: its natural type (BindValue leaves it for a conversion).
				return BindLambda(node, null);
			case NodeKind.DefaultValue:
				return BindDefaultDictionary(node);
			case NodeKind.NamedArgument:
				// Every place that takes named arguments unwraps them first (BindArguments); here, none can be.
				Report(DiagnosticCode.NamedArgumentNotAllowed, node, node.Text);
				if (node.Children[^1] is { Kind: not NodeKind.ByReference } value)
					BindValue(value);
				return new BoundError(node);
			case NodeKind.ByReference:
				// An argument of something other than a .NET method or constructor: a procedure, an array, an index.
				Report(DiagnosticCode.ByReferenceMismatch, node, $"'{node.Text}' passes a variable to a .NET method's 'out' or 'ref' parameter, and nothing here takes one");
				return new BoundError(node);
			default:
				// Skipped tokens and the like: the parser has reported them.
				return new BoundError(node);
		}
	}

	BoundExpression Unsupported(SyntaxNode node, string what)
	{
		NotSupported(node, what);
		return new BoundError(node);
	}

	BoundExpression BindLiteral(SyntaxNode node)
	{
		var token = node.Token;
		var lex = program.Tree.Lex;
		if (token.Has(TokenFlags.HasError))
			return new BoundError(node); // the lexer has reported it

		switch (token.Kind)
		{
			case TokenKind.Number:
				var value = Literals.DecodeNumber(lex.GetText(token));
				if (value is null)
				{
					Report(DiagnosticCode.ConstantOverflow, node, "any type of its kind");
					return new BoundError(node);
				}

				return new BoundLiteral(node, value, TypeSymbol.From(value.GetType()));
			case TokenKind.String:
				return new BoundLiteral(node, Literals.DecodeString(lex, token), TypeSymbol.String);
			case TokenKind.Utf8String or TokenKind.HexString or TokenKind.BinaryString:
				return new BoundBytes(node, Literals.DecodeBytes(lex, token));
			case TokenKind.Char:
				return new BoundLiteral(node, Literals.DecodeChar(lex, token), TypeSymbol.From(typeof(char)));
		}

		return token.Keyword switch
		{
			Keyword.True => new BoundLiteral(node, true, TypeSymbol.Bool),
			Keyword.False => new BoundLiteral(node, false, TypeSymbol.Bool),
			Keyword.Null => new BoundLiteral(node, null, TypeSymbol.Null),
			_ => new BoundError(node),
		};
	}

	/// <summary>
	/// Notes what the name <paramref name="node"/> is, for an editor's colors (<see cref="ProgramBinder.Names"/>). A lambda bound more
	/// than once notes its names again, and the last time, the one that counts, stays.
	/// </summary>
	void Note(SyntaxNode node, TextKind kind)
	{
		if (program.Names is { } names && node is { Kind: NodeKind.Name, IsMissing: false })
			names[node.Index] = kind;
	}

	BoundExpression BindName(SyntaxNode node)
	{
		LookAround(node);
		var bound = BindNameCore(node);
		MeanValue(node, bound);
		// An error's name is noted in UnknownName, and one that may be an enum's member in ConvertEnumName.
		if (program.Names is not null && bound is not (BoundError or BoundEnumName))
			Note(node, bound is BoundProcedureGroup ? TextKind.Procedure : FindConstant(node.Text) is not null ? TextKind.Constant : TextKind.Name);
		return bound;
	}

	BoundExpression BindNameCore(SyntaxNode node)
	{
		var name = node.Text;
		if (FindConstant(name) is { } constant)
			return UseConstant(node, constant);
		if (constantBeingBound is not null)
		{
			if (KeptConstantBelow(name) is { } kept)
			{
				BindConstant(kept);
				return FindConstant(name) is { } early ? UseConstant(node, early) : new BoundError(node);
			}

			// A constant below, or the one being bound, is out of reach (RQ0100); no variable can be meant here.
			if (IsEnumSite(node) && constantNames?.Contains(name) != true)
				return new BoundEnumName(node, this, FindProcedure(name) is not null);
			if (NotConstantName(node, name))
				return new BoundError(node);
		}
		// A name the host exposed is its everywhere: no script declares it (RQ0104).
		if (FindExposed(name) is { } exposed)
			return ReadExposed(node, name, exposed.Type);
		var variable = Lookup(name);
		if (variable?.Type is not null)
			return new BoundVariable(node, variable);
		if (variable is null && IsGroupSite(node) && FindProcedure(name) is { } procedure)
			return new BoundProcedureGroup(node, this, procedure);
		if (variable is null && ReadArguments(node) is { } arguments)
			return arguments;
		if (variable is null && constantBeingBound is null && IsEnumSite(node))
			return new BoundEnumName(node, this, FindProcedure(name) is not null);
		return UnknownName(node);
	}

	/// <summary>
	/// The name at <paramref name="node"/>, which is no value: says what it is, if it is anything. <paramref name="expected"/>
	/// is the enum its place expects, which has no such member either.
	/// </summary>
	internal BoundExpression UnknownName(SyntaxNode node, TypeSymbol? expected = null)
	{
		var name = node.Text;
		// In a constant's value, where only an enum's member would have done.
		if (constantBeingBound is not null && NotConstantName(node, name))
			return new BoundError(node);
		var variable = Lookup(name);
		// 'say Math' is an error until its dot is typed, and the name of a type all the same.
		if (program.Names is not null)
			Note(node, TypeSymbol.FromKeyword(name) is not null || program.Types.Find(name, 0).Length > 0 ? TextKind.Type
				: program.Types.IsNamespace(name) ? TextKind.Namespace
				: variable is null && FindProcedure(name) is not null ? TextKind.Procedure : TextKind.Name);
		if (program.Word is not null)
			Mean(node, TypeSymbol.FromKeyword(name) ?? (program.Types.Find(name, 0) is [var named, ..] ? named
				: program.Types.IsNamespace(name) ? name
				: (object?)variable ?? FindProcedure(name)));
		if (TypeSymbol.FromKeyword(name) is not null || program.Types.Find(name, 0).Length > 0)
			Report(DiagnosticCode.NotAValue, node, name, program.Tree.Lex[program.Tree[node.Index].Token + 1].Kind == TokenKind.OpenParen ? "a type before a blank" : "a type");
		else if (program.Types.IsNamespace(name))
			Report(DiagnosticCode.NotAValue, node, name, "a namespace");
		else if (variable is null && RequestedByName(name, 0))
		{
			// A type a 'use' asked for, which RQ0177 has reported there.
		}
		else if (variable is null && program.Types.FindOuter(name) is [var outer, ..])
			ReportNotGranted(node, outer);
		else if (variable is null && char.IsUpper(name[0]) && NotGranted(name, 0) is { } notGranted)
			ReportNotGranted(node, notGranted);
		// 'say f (2)': the blank makes two values of it, 'f' and '(2)'.
		else if (variable is null && expected is null && FindProcedure(name) is not null)
			Report(DiagnosticCode.NotAValue, node, name, "a procedure");
		else
			Report(DiagnosticCode.UndefinedName, node, name, expected is not null ? $"{expected.Name} has no member of that name either."
				: variable is null && name == ScriptName ? "The script's own file is 'script.path', and its folder 'script.folder'." : HiddenHint(name) ?? InstructionHint(name) ?? (variable is null ? NestedHint(name) : null));
		return new BoundError(node);
	}

	/// <summary>The hint for <c>SpecialFolder</c>, a granted type nested in <c>Environment</c>: how a script names it.</summary>
	string? NestedHint(string name) =>
		char.IsUpper(name[0]) && program.Types.FindNestedNamed(name) is { } nested ? $"A type nested in another is written with it: '{NestedName(nested)}'." : null;

	/// <summary><c>Environment.SpecialFolder</c>: a nested type as a script names it, without its namespace.</summary>
	static string NestedName(Type type) => type.DeclaringType is { } outer ? $"{NestedName(outer)}.{type.Name}" : type.Name;

	/// <summary>
	/// The hint for <c>lam x to say x</c>: an instruction's word where a value is; for <c>x = if(a) to 1 else 2</c>, which calls <c>if</c>;
	/// and for <c>x otherwise 0</c>, which joins <c>x</c>, a variable and <c>0</c> since the operator is <c>default</c>.
	/// </summary>
	static string? InstructionHint(string name) => name is "say" or "call" or "raise"
		? $"'{name}' is an instruction, not a value: for instructions in a lambda, write them between 'do' and 'end' instead of after 'to'."
		: name == "if" ? "An 'if' that gives a value has a blank after it and a condition on its line: 'if (a > b) to a else b'."
		: name == "otherwise" ? "Reqq's word for 'otherwise' is 'default': 'name default \"none\"'." : null;

	// ── Operators ───────────────────────────────────────────────────────────────────

	BoundExpression BindUnary(SyntaxNode node)
	{
		var operandNode = node.Children[0];
		var op = node.TokenKind switch
		{
			TokenKind.Minus => UnaryOperator.Negate,
			TokenKind.Plus => UnaryOperator.Plus,
			_ => UnaryOperator.LogicalNot,
		};

		// C#'s special case: -2147483648 is an int and -9223372036854775808 a long, though the
		// literals alone are a uint and a ulong.
		if (op == UnaryOperator.Negate && operandNode.Kind == NodeKind.Literal && operandNode.TokenKind == TokenKind.Number)
		{
			switch (Literals.DecodeNumber(program.Tree.Lex.GetText(operandNode.Token)))
			{
				case 2147483648u:
					return new BoundLiteral(node, int.MinValue, TypeSymbol.Int);
				case 9223372036854775808ul:
					return new BoundLiteral(node, long.MinValue, TypeSymbol.From(typeof(long)));
			}
		}

		var operand = BindExpression(operandNode);
		return MakeUnary(node, op, operand);
	}

	BoundExpression MakeUnary(SyntaxNode node, UnaryOperator op, BoundExpression operand)
	{
		if ((BindEnumUnary(node, op, operand) ?? BindUserUnary(node, op, operand)) is { } special)
			return special;

		switch (Operators.ResolveUnary(ref op, operand, out var type))
		{
			case OperatorResolution.NotDefined:
				Report(DiagnosticCode.OperatorNotDefined, node, op == UnaryOperator.Negate ? "-" : op == UnaryOperator.Plus ? "+" : "not", operand.Type.Name);
				return new BoundError(node);
			case OperatorResolution.Ambiguous:
				Report(DiagnosticCode.AmbiguousOperator, node, op == UnaryOperator.Negate ? "-" : "+", operand.Type.Name);
				return new BoundError(node);
		}

		if (type.Kind == TypeKind.Error)
			return new BoundError(node);

		var converted = Convert(operand, type, operand.Syntax);
		if (converted is BoundLiteral literal)
		{
			var value = Operators.FoldUnary(op, literal.Value, type, out var error);
			if (error != Operators.FoldError.None)
			{
				Report(DiagnosticCode.ConstantOverflow, node, type.Name);
				return new BoundError(node);
			}

			if (value is not null)
				return new BoundLiteral(node, value, type);
		}

		var site = type.Kind == TypeKind.Dynamic ? DynamicOperatorBinder.ForUnary(program.Types, op, IsChecked) : null;
		return new BoundUnary(node, op, converted, type, IsChecked, site);
	}

	/// <summary><c>not x</c> on a bound condition, for <c>until</c>.</summary>
	BoundExpression Not(BoundExpression condition) => MakeUnary(condition.Syntax, UnaryOperator.LogicalNot, condition);

	BoundExpression BindBinaryNode(SyntaxNode node)
	{
		if (node.Keyword is Keyword.And or Keyword.Or && BindPatternChain(node) is { } pattern)
			return pattern;
		var children = node.Children;
		// '+' and '-' may combine delegates, where a lambda or a method group takes the other operand's type.
		var delegates = node.TokenKind is TokenKind.Plus or TokenKind.Minus;
		// Beside an enum, a name may be its member's (TakeEnum).
		var members = node.TokenKind is TokenKind.Equals or TokenKind.EqualsEquals or TokenKind.LessGreater or TokenKind.Less or TokenKind.LessEquals
			or TokenKind.Greater or TokenKind.GreaterEquals || node.Keyword is Keyword.And or Keyword.Or or Keyword.Xor;
		var left = delegates ? BindValue(children[0]) : members ? BindMember(children[0]) : BindExpression(children[0]);
		var right = delegates ? BindValue(children[1]) : members || node.Keyword == Keyword.Default ? BindMember(children[1]) : BindExpression(children[1]);
		if (node.TokenKind == TokenKind.BarBar)
			return Concatenate(node, left, right, "");
		if (node.Keyword == Keyword.Default)
		{
			// '"name:" name default "none"': 'default' binds looser than the blank, so it asks whether the joined text is null.
			if (left is BoundConcatenation or BoundInterpolatedString)
				Report(DiagnosticCode.DefaultAfterText, node);
			return BindCoalesce(node, left, right);
		}

		BinaryOperator op;
		switch (node.TokenKind)
		{
			case TokenKind.Plus: op = BinaryOperator.Add; break;
			case TokenKind.Minus: op = BinaryOperator.Subtract; break;
			case TokenKind.Star: op = BinaryOperator.Multiply; break;
			case TokenKind.Slash: op = BinaryOperator.Divide; break;
			case TokenKind.Percent: op = BinaryOperator.Remainder; break;
			case TokenKind.StarStar: op = BinaryOperator.Power; break;
			case TokenKind.Equals or TokenKind.EqualsEquals: op = BinaryOperator.Equal; break;
			case TokenKind.LessGreater: op = BinaryOperator.NotEqual; break;
			case TokenKind.Less: op = BinaryOperator.Less; break;
			case TokenKind.LessEquals: op = BinaryOperator.LessOrEqual; break;
			case TokenKind.Greater: op = BinaryOperator.Greater; break;
			case TokenKind.GreaterEquals: op = BinaryOperator.GreaterOrEqual; break;
			default:
				switch (node.Keyword)
				{
					case Keyword.And: op = BinaryOperator.BitwiseAnd; break;
					case Keyword.Or: op = BinaryOperator.BitwiseOr; break;
					case Keyword.Xor: op = BinaryOperator.Xor; break;
					case Keyword.Shl: op = BinaryOperator.ShiftLeft; break;
					case Keyword.Shr: op = BinaryOperator.ShiftRight; break;
					case Keyword.Ushr: op = BinaryOperator.UnsignedShiftRight; break;
					default: return new BoundError(node);
				}

				break;
		}

		if (op is BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual)
			MentionJoinedText(node);
		return BindBinary(node, op, left, right);
	}

	/// <summary>
	/// RQ0224 for <c>say "same:" a = b</c>: a comparison binds looser than the blank, so it compares the joined text. Only where
	/// that text starts with a string, which reads as a label: <c>if first last = "Ada Lovelace"</c> means what it says. Asked of
	/// the syntax, as strings alone are joined to one when bound; with parentheses around the text, it is meant.
	/// </summary>
	void MentionJoinedText(SyntaxNode comparison)
	{
		var left = comparison.Children[0];
		var joined = false;
		while (left.Kind is NodeKind.BlankConcatenation or NodeKind.AbuttalConcatenation || left.TokenKind == TokenKind.BarBar && left.Kind == NodeKind.Binary)
		{
			left = left.Children[0];
			joined = true;
		}

		if (joined && (left.Kind == NodeKind.InterpolatedString || left.Kind == NodeKind.Literal && left.TokenKind == TokenKind.String))
			Report(DiagnosticCode.ComparisonAfterText, comparison, comparison.Text);
	}

	/// <summary>
	/// A binary operator on bound operands: picks C#'s predefined operator, converts both operands
	/// to its type and folds constants. <c>and</c>/<c>or</c>/<c>xor</c> come in as the bitwise
	/// operators and become logical ones on <c>bool</c>.
	/// </summary>
	BoundExpression BindBinary(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		var outer = digitsAreCodes;
		digitsAreCodes = op is not (BinaryOperator.Multiply or BinaryOperator.Divide or BinaryOperator.Remainder or BinaryOperator.Power
			or BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight);
		var bound = BindOperator(node, op, left, right);
		digitsAreCodes = outer;
		return bound;
	}

	/// <summary>
	/// Whether the operands of the binary operator being bound may be digits in single quotes without a RQ0230: <c>c - '0'</c>, <c>'0' + n</c> and
	/// <c>c >= '0'</c> mean the codes, and bits do too, of a built-in type and of one with operators of its own. Nobody multiplies by a character.
	/// </summary>
	bool digitsAreCodes;

	/// <summary><see cref="BindBinary"/> itself.</summary>
	BoundExpression BindOperator(SyntaxNode node, BinaryOperator op, BoundExpression left, BoundExpression right)
	{
		// Before the error check: an unbound lambda's type is of the error kind until a delegate gives it one.
		if (BindDelegateBinary(node, op, left, right) is { } delegates)
			return delegates;
		(left, right) = TakeEnum(node, op, left, right);
		if (HintedAtParentheses(node, op, left, right))
			return new BoundError(node);
		// No enum gave a name a meaning, so it is none.
		if (left is BoundUnboundEnum)
			left = Natural(left);
		if (right is BoundUnboundEnum)
			right = Natural(right);
		// No delegate: a lambda or a group is bound as it would have been anywhere else, with the same diagnostics ("call it with parentheses").
		if (left is BoundUnboundFunction)
			left = BindExpression(left.Syntax);
		if (right is BoundUnboundFunction)
			right = BindExpression(right.Syntax);
		if (left.Type.Kind == TypeKind.Error || right.Type.Kind == TypeKind.Error)
			return new BoundError(node);

		if (op == BinaryOperator.Add && (left.Type == TypeSymbol.String || right.Type == TypeSymbol.String))
		{
			Report(DiagnosticCode.PlusDoesNotConcatenate, node);
			return new BoundError(node);
		}

		if (op is BinaryOperator.Equal or BinaryOperator.NotEqual && (left.Type.Kind == TypeKind.Null || right.Type.Kind == TypeKind.Null))
		{
			var tested = left.Type.Kind == TypeKind.Null ? right.Type : left.Type;
			Report(DiagnosticCode.EqualsNull, node, Operators.Spelling(op), tested.CanBeNull ? null : "never null");
			return new BoundError(node);
		}

		// Two strings compare as text: a null one as "" (language design §5). So does a string ordered
		// against a dynamic value: a null string has no run-time type left to say it is one, so it is
		// read as "" here. Not for = and <>: DynamicOperations already reads a null as "" against a
		// run-time string, and against anything else a null equals only null, which "" would not.
		var ordering = op is BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual;
		if ((ordering || op is BinaryOperator.Equal or BinaryOperator.NotEqual)
			&& (left.Type == TypeSymbol.String && right.Type == TypeSymbol.String
				|| ordering && IsTextOrDynamic(left.Type) && IsTextOrDynamic(right.Type) && (left.Type == TypeSymbol.String || right.Type == TypeSymbol.String)))
		{
			if (left.Type == TypeSymbol.String)
				left = ReadAsText(left);
			if (right.Type == TypeSymbol.String)
				right = ReadAsText(right);
		}

		static bool IsTextOrDynamic(TypeSymbol type) => type == TypeSymbol.String || type.Kind == TypeKind.Dynamic;

		if (op is BinaryOperator.Equal or BinaryOperator.NotEqual && BindTupleEquality(node, op, left, right) is { } tuples)
			return tuples;
		if ((BindEnumBinary(node, op, left, right) ?? BindUserBinary(node, op, left, right)) is { } special)
			return special;

		switch (Operators.ResolveBinary(ref op, left, right, out var operandType, out var resultType))
		{
			case OperatorResolution.NotDefined:
				// 'x is Limit + 1': only a value that starts as no type does is read whole after 'is'.
				var hint = node.Kind == NodeKind.Binary && node.Children[0] is { Kind: NodeKind.Is } test
					? $". For a value after 'is', put parentheses around it: 'is ({Text(test.Children[^1])} {Operators.Spelling(op)} {Text(node.Children[1])})'" : "";
				Report(DiagnosticCode.OperatorNotDefined, node, Operators.Spelling(op), $"{left.Type.Name} and {right.Type.Name}{hint}");
				return new BoundError(node);
			case OperatorResolution.Ambiguous:
				Report(DiagnosticCode.AmbiguousOperator, node, Operators.Spelling(op), $"{left.Type.Name} and {right.Type.Name}");
				return new BoundError(node);
		}

		if (op is BinaryOperator.Equal or BinaryOperator.NotEqual && operandType == TypeSymbol.Object
			&& (left.Type == TypeSymbol.String ? right.Type : right.Type == TypeSymbol.String ? left.Type : null) is { } other && other != TypeSymbol.String)
			Report(DiagnosticCode.ObjectComparedWithText, node, other.Name);
		// 'not x > 3': on a bool x, 'not x = y' says the same either way.
		if (node is { Kind: NodeKind.Binary, Children: [{ Kind: NodeKind.Unary, Keyword: Keyword.Not }, ..] } && left.Type.WithoutNullable.IsNumeric
			&& (ordering || op is BinaryOperator.Equal or BinaryOperator.NotEqual))
			Report(DiagnosticCode.NotBeforeComparison, node, Operators.Spelling(op), left.Type.Name);

		var shift = op is BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight or BinaryOperator.UnsignedShiftRight;
		var l = Convert(left, operandType, left.Syntax);
		var r = Convert(right, shift && !operandType.IsDynamicOrError
			? right.Type.IsNullableValue ? TypeSymbol.NullableOf(TypeSymbol.Int) : TypeSymbol.Int
			: operandType, right.Syntax);

		if (l is BoundLiteral a && r is BoundLiteral b)
		{
			var value = Operators.FoldBinary(op, a.Value, b.Value, operandType, out var error);
			switch (error)
			{
				case Operators.FoldError.Overflow:
					Report(DiagnosticCode.ConstantOverflow, node, resultType.Name);
					return new BoundError(node);
				case Operators.FoldError.DivisionByZero:
					Report(DiagnosticCode.DivisionByConstantZero, node);
					return new BoundError(node);
			}

			if (value is not null)
				return new BoundLiteral(node, value, resultType);
		}

		// On dynamic, the site keeps each static operand as it was before its conversion to dynamic: its type chooses a type's operator.
		var site = operandType.Kind == TypeKind.Dynamic ? DynamicOperatorBinder.ForBinary(program.Types, op, left, right, IsChecked) : null;
		return new BoundBinary(node, op, l, r, operandType, resultType, IsChecked, site);
	}

	/// <summary>The term of <paramref name="left"/> a blank and an array literal follow: its last, as <c>say "item:" xs [1]</c> concatenates the literal with <c>"item:" xs</c>.</summary>
	static BoundExpression LastTerm(BoundExpression left)
	{
		while (left is BoundConcatenation concatenation)
			left = concatenation.Right;
		return left;
	}

	/// <summary>
	/// Whether a value of <paramref name="type"/> is one a script would index, so that an array literal after it and a blank
	/// (RQ0205) reads as an index written the old way: an array, a type with an indexer, or <c>dynamic</c> (the REPL's untyped
	/// variables). Not a string: <c>say "Items:" [1, 2]</c> is what the literal after a blank is for.
	/// </summary>
	static bool Indexable(TypeSymbol type) =>
		type.Kind == TypeKind.Dynamic
		|| type.Kind == TypeKind.Clr && type.ClrType != typeof(string) && (type.ClrType.IsArray || Indexers(type.ClrType).Count > 0);

	/// <summary>Concatenation: any two values become text. Constant strings and characters fold; numbers do not, as their text depends on the culture at run time.</summary>
	static BoundExpression Concatenate(SyntaxNode node, BoundExpression left, BoundExpression right, string separator)
	{
		// What the lexer could make nothing of ('a[^1]') is reported there, and joins nothing.
		if (left.Syntax.Kind == NodeKind.Skipped || right.Syntax.Kind == NodeKind.Skipped)
			return new BoundError(node);
		if (left is BoundLiteral { Value: string or char or null } a && right is BoundLiteral { Value: string or char or null } b
			&& a.Type.Kind != TypeKind.Error && b.Type.Kind != TypeKind.Error)
			return new BoundLiteral(node, $"{a.Value}{separator}{b.Value}", TypeSymbol.String);
		return new BoundConcatenation(node, left, right, separator);
	}

	/// <summary><c>a default b</c>: C#'s <c>??</c>, with its result type (<c>T</c> for a <c>T?</c> left side when <c>b</c> converts to <c>T</c>).</summary>
	BoundExpression BindCoalesce(SyntaxNode node, BoundExpression left, BoundExpression right)
	{
		var type = left.Type;
		if (right is BoundUnboundEnum)
			right = EnumOf(type) is { } e ? Convert(right, e, right.Syntax) : Natural(right);
		if (type.Kind == TypeKind.Error || right.Type.Kind == TypeKind.Error)
			return new BoundCoalesce(node, left, right, type);
		// On dynamic the right side becomes a dynamic value too: a box from an object becomes the primitive.
		if (type.Kind == TypeKind.Dynamic)
			return new BoundCoalesce(node, left, Convert(right, type, right.Syntax), type);
		if (type.Kind == TypeKind.Null)
			return right;
		if (!type.CanBeNull)
		{
			Report(DiagnosticCode.NeverNull, left.Syntax, type.Name);
			return new BoundError(node);
		}

		var underlying = type.WithoutNullable;
		if (type.IsNullableValue && Conversions.ClassifyImplicit(right.Type, underlying, right as BoundLiteral) != ConversionKind.None)
			return new BoundCoalesce(node, left, Convert(right, underlying, right.Syntax), underlying);
		return new BoundCoalesce(node, left, Convert(right, type, right.Syntax), type);
	}

	static readonly System.Reflection.MethodInfo ToUtf8Method = typeof(ReqqText).GetMethod(nameof(ReqqText.ToUtf8))!;
	static readonly System.Reflection.MethodInfo ReferenceEqualsMethod = typeof(object).GetMethod(nameof(ReferenceEquals))!;
	static readonly System.Reflection.MethodInfo SameObjectMethod = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.SameObject))!;

	/// <summary>
	/// <c>a is [not] same as b</c> (numeric model §5, <i>Same object</i>): C#'s <see cref="object.ReferenceEquals"/>, never an
	/// <c>operator ==</c>. A value type or a string is RQ0204, as it has no identity to compare; a side whose type could hold one
	/// (<c>dynamic</c>, <c>object</c>, an interface, <see cref="Enum"/>, <see cref="ValueType"/>) is checked as it runs (RQ1018).
	/// </summary>
	BoundExpression BindSameAs(SyntaxNode node)
	{
		var children = node.Children;
		var left = BindExpression(children[0]);
		var right = BindExpression(children[^1]);
		var reported = false; // once for the clause: '1 is same as 1' is one mistake
		var checkedAtRun = NeedsIdentity(left, children[0]) | NeedsIdentity(right, children[^1]);
		BoundExpression same = new BoundMethodCall(node, null, checkedAtRun ? SameObjectMethod : ReferenceEqualsMethod,
			[Convert(left, TypeSymbol.Object, children[0]), Convert(right, TypeSymbol.Object, children[^1])]);
		return children.Any(c => c.Is(Keyword.Not)) ? Not(same) : same;

		// Reports a side that cannot have an identity; answers whether one it holds must be checked as it runs.
		bool NeedsIdentity(BoundExpression side, SyntaxNode at)
		{
			switch (side.Type.Kind)
			{
				case TypeKind.Dynamic:
					return true;
				case not TypeKind.Clr:
					return false; // null is no object, and is the same as null; an error was reported
			}

			var type = side.Type.ClrType;
			if (type.IsValueType || type == typeof(string))
			{
				if (!reported)
					Report(DiagnosticCode.NoIdentity, at, side.Type.Name);
				reported = true;
				return false;
			}

			return type == typeof(object) || type.IsInterface || type == typeof(ValueType) || type == typeof(Enum);
		}
	}

	// ── Calls ───────────────────────────────────────────────────────────────────────

	/// <summary>
	/// A <see cref="NodeKind.Call"/>: a procedure, a .NET method (<c>sb.Append(x)</c>,
	/// <c>Math.Max(a, b)</c>), or a type, which makes an object (<c>StringBuilder()</c>,
	/// <c>List of int()</c>). It may return nothing; <see cref="BindExpression"/> checks that where
	/// a value is needed.
	/// </summary>
	BoundExpression BindCall(SyntaxNode call)
	{
		var children = call.Children;
		var callee = children[0];
		var arguments = new List<SyntaxNode>();
		for (var i = 1; i < children.Length; i++)
			if (children[i].Kind != NodeKind.Token)
				arguments.Add(children[i]);
		return BindCall(call, callee, arguments);
	}

	BoundExpression BindCall(SyntaxNode call, SyntaxNode callee, List<SyntaxNode> arguments)
	{
		if (callee.IsMissing)
			return BindArgumentsOnly(call, arguments);

		switch (callee.Kind)
		{
			case NodeKind.MemberAccess:
				return BindMemberCall(call, callee, arguments);
			case NodeKind.Generic when callee.Children[0].Kind == NodeKind.MemberAccess:
				// a.Name of T(…): a generic method given its type arguments, or a generic type in a namespace or a type, made.
				return BindMemberCall(call, callee.Children[0], arguments, callee);
			case NodeKind.Generic:
				return BindObjectCreation(call, callee, BindType(callee), arguments);
			case NodeKind.Name:
				break;
			default:
				// Any other value called: a delegate (make()(3)), or a dynamic value's Invoke.
				return BindDelegateCall(call, callee, BindExpression(callee), arguments);
		}

		// A variable of a delegate type (or dynamic) first, as a C# local wins over a method; then a procedure, a keyword
		// type (the functional cast), and a granted .NET type.
		var name = callee.Text;
		// A name the host exposed, of a delegate type: the getter's value is called, as a delegate variable's is.
		if (FindExposed(name) is { } exposed && TypeSymbol.From(exposed.Type.IsVisible ? exposed.Type : Seen(exposed.Type)).IsDelegate)
			return BindDelegateCall(call, callee, ReadExposed(callee, name, exposed.Type), arguments);
		// Peek, not Lookup: a lambda that calls a procedure named like a variable around it does not capture that variable.
		if (Peek(name) is { Type: { } variableType } && (variableType.IsDelegate || variableType.Kind == TypeKind.Dynamic))
		{
			var variable = new BoundVariable(callee, Lookup(name)!);
			Mean(callee, variable.Variable);
			return variableType.Kind == TypeKind.Dynamic && constantBeingBound is null && FindProcedure(name) is { } beside
				? BindCallOfEither(call, callee, variable, beside, arguments)
				: BindDelegateCall(call, callee, variable, arguments);
		}

		if (FindProcedure(name) is { } called)
		{
			Note(callee, TextKind.Procedure);
			Mean(callee, called);
			return BindProcedureCall(call, callee, arguments);
		}

		if (TypeSymbol.FromKeyword(name) is { } keywordType)
		{
			Note(callee, TextKind.Type);
			Mean(callee, keywordType);
			// BigInteger(1, 2)-like calls of the named numeric types with constructors make objects; one value is a cast.
			if (arguments.Count != 1 && keywordType.Kind == TypeKind.Clr && keywordType.ClrType.GetConstructors().Length > 0)
				return BindObjectCreation(call, callee, keywordType, arguments);
			return BindCast(call, callee, keywordType, arguments);
		}

		var types = program.Types.Find(name, 0);
		if (types.Length > 0)
		{
			Note(callee, TextKind.Type);
			Mean(callee, types[0]);
		}

		if (types.Length == 1)
			return BindObjectCreation(call, callee, TypeSymbol.From(types[0]), arguments);
		if (types.Length > 1)
		{
			ReportAmbiguousType(callee, name, types);
			return BindArgumentsOnly(call, arguments);
		}

		// A generic type called without its type arguments, or one that is not granted: say so, rather than "no procedure"
		// (nothing more for a type a 'use' asked for, which RQ0177 has reported).
		if (char.IsUpper(name[0]) && (Enumerable.Range(1, 8).Any(arity => program.Types.Find(name, arity).Length > 0)
			|| NotGrantedQuietly(name) is not null) || RequestedByName(name, 0))
		{
			Note(callee, TextKind.Type);
			ResolveTypeName(callee, name, 0);
			return BindArgumentsOnly(call, arguments);
		}

		// No procedure of the name, but a variable of a type that is not a delegate, or a name the host exposed: say that,
		// rather than "no procedure".
		if (FindExposed(name) is { } notDelegate)
			return BindDelegateCall(call, callee, ReadExposed(callee, name, notDelegate.Type), arguments);
		MeanVariable(callee);
		if (Lookup(name) is { Type: { Kind: not TypeKind.Error } } value)
			return BindDelegateCall(call, callee, new BoundVariable(callee, value), arguments);
		return BindProcedureCall(call, callee, arguments);
	}

	static readonly System.Reflection.MethodInfo IfCallableMethod = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.IfCallable))!;

	/// <summary>
	/// <c>q()</c> where <c>q</c> is a <c>dynamic</c> <paramref name="variable"/> and <paramref name="procedure"/> has the same name
	/// (.NET interop §2, <i>Lambdas and delegates</i>): the variable's value when it can be called, as a delegate variable
	/// wins, else the procedure, as it wins over a variable of any other type. Which it is shows only when the line runs, so
	/// the call is a dynamic one, of the value or of a delegate of the procedure: the arguments are bound, and run, once.
	/// </summary>
	BoundExpression BindCallOfEither(SyntaxNode call, SyntaxNode callee, BoundVariable variable, ProcedureSymbol procedure, List<SyntaxNode> arguments)
	{
		// A lambda, which no dynamic call takes, can only be for the procedure. The names of the procedure's parameters say that it
		// is meant: no delegate a script makes has such names, only a host's own delegate type or object can.
		var names = ArgumentNames(arguments);
		if (arguments.Exists(a => Unparenthesized(a).Kind == NodeKind.Lambda)
			|| !names.IsDefault && names.All(name => name is null || procedure.Parameters.Any(p => p.Name == name)))
		{
			Mean(callee, procedure);
			return BindProcedureCall(call, callee, arguments);
		}

		// With arguments the procedure does not take, the value is all there is to call.
		if (arguments.Count < procedure.RequiredParameters || arguments.Count > procedure.Parameters.Length)
			return BindDelegateCall(call, callee, variable, arguments);

		if (program.Word is { } word && word.Asks(callee))
			word.MayMean(callee, procedure);
		var other = new BoundProcedureGroup(callee, this, procedure) { Taking = arguments.Count }.Natural();
		if (other is BoundError)
			return BindArgumentsOnly(call, arguments);
		var callable = new BoundMethodCall(callee, null, IfCallableMethod, [Convert(variable, TypeSymbol.Object, callee)]);
		var target = new BoundCoalesce(callee, Convert(callable, TypeSymbol.Dynamic, callee), Convert(other, TypeSymbol.Dynamic, callee), TypeSymbol.Dynamic);
		return BindDelegateCall(call, callee, target, arguments);
	}

	/// <summary>A call to the procedure <paramref name="callee"/> names: arguments converted to the parameter types, defaults for the ones left out.</summary>
	BoundExpression BindProcedureCall(SyntaxNode syntax, SyntaxNode callee, List<SyntaxNode> argumentNodes)
	{
		// In a constant's value, before the signatures are bound: no call gives a constant, and binding one could
		// bind the procedure's body against signatures that are not there yet.
		if (constantBeingBound is { } constantName && FindProcedure(callee.Text) is not null)
		{
			Report(DiagnosticCode.NotConstant, syntax, constantName, callee.Text);
			MeanSkipped(argumentNodes, all: true);
			return new BoundError(syntax);
		}

		if (program.Call is { } view && view.Asks(syntax) && FindProcedure(callee.Text) is { } asked)
			view.Offers(asked);
		var arguments = new List<BoundExpression>(argumentNodes.Count);
		for (var i = 0; i < argumentNodes.Count; i++)
			arguments.Add(BindArgument(argumentNodes, i, TakesLambda));

		if (FindProcedure(callee.Text) is not { } procedure)
		{
			Report(DiagnosticCode.UnknownProcedure, callee, callee.Text, HiddenHint(callee.Text) ?? InstructionHint(callee.Text) ?? NestedHint(callee.Text));
			MeanSkipped(argumentNodes);
			return new BoundError(syntax);
		}

		MeanArguments(argumentNodes, procedure);
		var parameters = procedure.Parameters;
		if (program.Caret is not null)
			foreach (var (i, argument) in argumentNodes.Index())
				LookWhereTo(argument, (argument.Kind == NodeKind.NamedArgument ? parameters.FirstOrDefault(p => p.Name == argument.Text) : parameters.ElementAtOrDefault(i))?.Type);
		var required = procedure.RequiredParameters;
		if (arguments.Count > parameters.Length || arguments.Count < required)
		{
			var count = required == parameters.Length
				? parameters.Length switch { 0 => "no arguments", 1 => "1 argument", var n => $"{n} arguments" }
				: $"{required} to {parameters.Length} arguments";
			Report(DiagnosticCode.ArgumentCount, callee, procedure.Name, count);
			MeanSkipped(argumentNodes);
			return new BoundError(syntax);
		}

		// Named arguments (.NET interop §2, Named arguments): a procedure's parameters are named as a .NET method's are.
		var names = ArgumentNames(argumentNodes);
		var parameterNames = new string?[parameters.Length];
		for (var i = 0; i < parameters.Length; i++)
			parameterNames[i] = parameters[i].Name;
		if (Positions(parameterNames, false, arguments.Count, names, false, 0, out var failure, out var at) is not { } map)
		{
			// The count was checked above and a procedure has no 'params', so the failure is always about names.
			ReportMapFailure(failure, at, names, argumentNodes, $"'{procedure.Name}'");
			MeanSkipped(argumentNodes);
			return new BoundError(syntax);
		}

		var converted = new BoundExpression[arguments.Count];
		for (var i = 0; i < arguments.Count; i++)
			converted[i] = Convert(arguments[i], parameters[map[i]].Type!, argumentNodes[i]);
		var spilled = InSourceOrder(converted, map, out var from);

		var result = ImmutableArray.CreateBuilder<BoundExpression>(parameters.Length);
		for (var p = 0; p < parameters.Length; p++)
		{
			var i = Array.IndexOf(map, p);
			if (i >= 0)
				result.Add(converted[i]);
			else if (parameters[p].Default is { } value)
				result.Add(value);
			else
			{
				Report(DiagnosticCode.MissingArgument, callee, parameters[p].Name, procedure.Name);
				return new BoundError(syntax);
			}
		}

		if (!spilled.IsDefaultOrEmpty)
			result[from] = new BoundSequence(syntax, spilled, result[from]);
		return CallProcedure(syntax, procedure, result.MoveToImmutable(), callee);

		// Whether argument i goes to a parameter that is a delegate of one parameter; an unknown procedure is the error there.
		bool TakesLambda(int i)
		{
			if (FindProcedure(callee.Text) is not { } called)
				return true;
			var all = called.Parameters;
			var name = ArgumentNames(argumentNodes) is { IsDefault: false } given ? given[i] : null;
			foreach (var (at, parameter) in all.Index())
				if (name is null ? at == i : parameter.Name == name)
					return parameter.Type is { Kind: TypeKind.Clr } type && TakesOneValue(type.ClrType);
			return false;
		}
	}

	// ── Interpolated strings ────────────────────────────────────────────────────────

	BoundExpression BindInterpolatedString(SyntaxNode node)
	{
		var children = node.Children;
		var tree = program.Tree;
		var start = tree[children[0].Index].Token;
		var end = tree[children[^1].Index].Token;
		var parts = ImmutableArray.CreateBuilder<BoundInterpolationPart>();
		var allText = true;
		foreach (var child in children)
		{
			if (child.Kind == NodeKind.InterpolatedText)
			{
				parts.Add(new BoundInterpolationPart(Literals.DecodeInterpolatedText(tree.Lex, start, tree[child.Index].Token, end), null, null, null));
			}
			else if (child.Kind == NodeKind.Interpolation && child.Children is [_, var valueNode, ..])
			{
				allText = false;
				var value = BindExpression(valueNode);
				int? alignment = null;
				if (child.After(TokenKind.Comma) is { } alignmentNode)
				{
					var bound = Convert(BindExpression(alignmentNode), TypeSymbol.Int, alignmentNode);
					if (bound is BoundLiteral { Value: int a })
						alignment = a;
					else if (bound.Type.Kind != TypeKind.Error)
						Report(DiagnosticCode.ConstantRequired, alignmentNode, "The alignment");
				}

				string? format = null;
				foreach (var part in child.Children)
					if (part.Is(TokenKind.InterpolationFormat))
						format = part.Text[1..];
				parts.Add(new BoundInterpolationPart(null, value, alignment, format));
			}
		}

		// '$"…"u8': its text as bytes, made as the string is, so with the run's culture.
		var bytes = Literals.IsUtf8(tree.Lex, end);
		if (allText)
		{
			var text = string.Concat(parts.Select(p => p.Text));
			return bytes ? new BoundBytes(node, System.Text.Encoding.UTF8.GetBytes(text)) : new BoundLiteral(node, text, TypeSymbol.String);
		}

		var interpolated = new BoundInterpolatedString(node, parts.ToImmutable());
		return bytes ? new BoundMethodCall(node, null, ToUtf8Method, [interpolated]) : interpolated;
	}

	// ── Types and conversions ───────────────────────────────────────────────────────

	/// <summary>A type written in the source: C#'s keyword types, <c>dynamic</c>, the numeric model's named types, granted .NET types (simple, qualified, nested or generic), and <c>T?</c>.</summary>
	TypeSymbol BindType(SyntaxNode node)
	{
		program.EnsureStack(node);
		if (node.IsMissing)
			return TypeSymbol.Error;
		// The classifier cannot see every type's place: that 'int' in 'x is string or int' is one takes the value's type to say.
		// What is left of a dot is noted as it is bound.
		if (program.Names is not null)
			Note(node.Kind == NodeKind.MemberAccess ? node.Children[^1] : node, TextKind.Type);

		switch (node.Kind)
		{
			case NodeKind.Name:
				if (TypeSymbol.FromKeyword(node.Text) is { } type)
				{
					Mean(node, type);
					return type;
				}

				var simple = ResolveTypeName(node, node.Text, 0);
				Mean(node, simple);
				return simple is { } clr ? Holdable(node, TypeSymbol.From(clr)) : TypeSymbol.Error;
			case NodeKind.MemberAccess:
				var dotted = ResolveQualifiedType(node, 0);
				MeanMember(node, dotted);
				return dotted is { } qualified ? Holdable(node, TypeSymbol.From(qualified)) : TypeSymbol.Error;
			case NodeKind.Nullable:
				return TypeSymbol.NullableOf(BindType(node.Children[0]));
			case NodeKind.Generic:
				return Holdable(node, BindGenericType(node));
			case NodeKind.Tuple:
			{
				// '(int, string)' (language design §4). One type in parentheses only groups it, as '(3)' does a value:
				// the parser makes a Tuple node of any parentheses in a type. 'x as int' names an element.
				var elements = new List<TypeSymbol>();
				var names = new List<(string? Name, SyntaxNode? Explicit)>();
				foreach (var child in node.Children)
				{
					if (child.Kind == NodeKind.Token)
						continue;
					var named = child.Kind == NodeKind.Declaration;
					elements.Add(BindType(named ? child.Children[^1] : child));
					names.Add(named ? (child.Text, child) : (null, null));
				}

				if (elements.Count == 1)
				{
					if (names[0].Explicit is { } single)
						Report(DiagnosticCode.TupleElementName, single, single.Text, "a tuple has two or more elements, and one type in parentheses only groups it");
					return elements[0];
				}

				return Holdable(node, TupleType(elements, ElementNames(names)));
			}
			default:
				NotSupported(node, node.Kind.ToString());
				return TypeSymbol.Error;
		}
	}

	/// <summary>
	/// <paramref name="expression"/> converted implicitly to <paramref name="type"/>, or
	/// <see cref="DiagnosticCode.CannotConvert"/> at <paramref name="where"/>. Constant numeric
	/// conversions are folded, so <c>b as byte = 1</c> stores a <c>byte</c> constant. The place expects
	/// <paramref name="type"/>, so a variable with the name of a member of that enum is RQ0208.
	/// </summary>
	BoundExpression Convert(BoundExpression expression, TypeSymbol type, SyntaxNode where)
	{
		LookWhereTo(where, type);
		if (ownTypes)
			return ConvertPlain(expression, type, where);
		if (EnumOf(type) is { } e && ClashIn(expression, e) is { } clash)
			return ReportClash(clash, e);
		// An array literal that has the type already: made again, its elements are converted, and so checked.
		if (expression.Type == type && HoldsClash(expression, type) && ConvertCollection(expression, type) is { } collection)
			return collection;
		if (expression.Type == type && PartsOf(expression) is { } select && HoldsClash(expression, type))
			return select.Binder.MakeSelect(select, type);
		return ConvertPlain(expression, type, where);
	}

	/// <summary>
	/// <see cref="Convert"/> where <paramref name="type"/> comes from the value itself or from a cast around it, so that
	/// nothing expects an enum of a name and no RQ0208 is due.
	/// </summary>
	BoundExpression ConvertPlain(BoundExpression expression, TypeSymbol type, SyntaxNode where)
	{
		if (expression is BoundUnboundFunction function)
			return function.ConvertTo(type, where);
		if (expression.Type == type)
			return expression;
		if (ConvertTuple(expression, type) is { } tuple)
			return tuple;
		if (ConvertCollection(expression, type) is { } collection)
			return collection;

		// Each value by itself, unless only their common type converts, by a conversion of its own.
		if (PartsOf(expression) is { } select && (select.Values.All(v => Converts(v, type)) || Conversions.ClassifyImplicit(expression.Type, type) == ConversionKind.None))
			return select.Binder.MakeSelect(select, type);

		var literal = expression as BoundLiteral;
		var kind = Conversions.ClassifyImplicit(expression.Type, type, literal);
		if (kind != ConversionKind.None)
			WarnOfDigit(expression, type, where);
		switch (kind)
		{
			case ConversionKind.None:
				Report(DiagnosticCode.CannotConvert, where, expression.Type.Name, type.Name);
				return new BoundError(expression.Syntax);
			case ConversionKind.Identity:
				return expression;
			case ConversionKind.NullLiteral:
				return new BoundLiteral(expression.Syntax, null, type);
			case ConversionKind.UserDefined:
				return UserConversion(expression, type, Conversions.FindUserDefined(expression.Type, type, literal, isExplicit: false, isChecked: false)!.Value, where);
			case ConversionKind.ImplicitTuple:
				return ConvertTupleExpression(expression, type, where);
			case ConversionKind.FromDynamic:
				return FromDynamic(expression, type);
			case ConversionKind.ImplicitConstant when Conversions.IsEnum(type):
				// The constant 0, which converts to any enum.
				return new BoundLiteral(expression.Syntax, Enum.ToObject(type.ClrType, 0), type);
			case ConversionKind.ImplicitNumeric or ConversionKind.ImplicitConstant when literal?.Value is { } value:
				var converted = Operators.ConvertConstant(value, type, out _);
				if (converted is not null)
					return new BoundLiteral(expression.Syntax, converted, type);
				break;
		}

		return new BoundConversion(expression.Syntax, expression, type, kind, IsChecked);
	}

	/// <summary>
	/// The functional cast <c>int(x)</c>, <c>DayOfWeek(3)</c> (numeric model §4): one value,
	/// converted as C#'s <c>(int)x</c> converts it, but for text, which C# does not cast: it is read (<see cref="ReadFromText"/>).
	/// </summary>
	BoundExpression BindCast(SyntaxNode call, SyntaxNode callee, TypeSymbol type, List<SyntaxNode> arguments)
	{
		if (arguments.Count != 1)
		{
			BindArgumentsOnly(call, arguments);
			Report(DiagnosticCode.ArgumentCount, callee, type.Name, "one value");
			return new BoundError(call);
		}

		var operand = BindExpression(arguments[0]);
		if (operand.Type == TypeSymbol.String && ReadFromText(operand, type, call) is { } read)
			return read;

		if (operand.Type.Kind == TypeKind.Dynamic && ReadsText(type))
			return new BoundConversion(call, operand, type, ConversionKind.FromDynamic, IsChecked, DynamicOperatorBinder.ForExplicitConversion(program.Types, type, IsChecked)) { ReadsText = true };

		var converted = ConvertExplicitly(operand, type, call);
		// 'DayOfWeek(Monday)' says which Monday is meant, so what expects the enum takes the cast's value, not the name (ClashIn).
		if (EnumOf(converted.Type) is null)
			return converted;
		return converted is BoundLiteral { Value: var value }
			? new BoundLiteral(call, value, converted.Type)
			: new BoundConversion(call, converted, converted.Type, ConversionKind.Identity, false);
	}

	/// <summary>
	/// RQ0230 for a digit in single quotes that becomes a number (numeric model §4): both quotes make a string in Rexx, where <c>n = '5'</c> can be
	/// counted with, and here <c>n</c> would be 53 without a word. A letter's code, and a variable's, is asked for on purpose.
	/// </summary>
	void WarnOfDigit(BoundExpression expression, TypeSymbol type, SyntaxNode where)
	{
		// Written there: a constant's name was given on purpose.
		if (!digitsAreCodes && expression is BoundLiteral { Value: char digit, Syntax.Kind: NodeKind.Literal } && char.IsAsciiDigit(digit) && type.Kind == TypeKind.Clr && type.WithoutNullable.ClrType is var number && number != typeof(char) && IsNumber(number))
			Report(DiagnosticCode.DigitAsNumber, where, digit.ToString());

		static bool IsNumber(Type type) =>
			type.GetInterfaces().Any(face => face.IsGenericType && face.GetGenericTypeDefinition() == typeof(System.Numerics.INumberBase<>));
	}

	static readonly System.Reflection.MethodInfo TextRead = typeof(TextReading).GetMethod(nameof(TextReading.Read))!;
	static readonly System.Reflection.MethodInfo TextReadOrNull = typeof(TextReading).GetMethod(nameof(TextReading.ReadOrNull))!;
	static readonly System.Reflection.MethodInfo TextReadEnum = typeof(TextReading).GetMethod(nameof(TextReading.ReadEnum))!;
	static readonly System.Reflection.MethodInfo TextReadEnumOrNull = typeof(TextReading).GetMethod(nameof(TextReading.ReadEnumOrNull))!;

	/// <summary>Whether a cast to <paramref name="type"/> reads text: an enum, by a member's name, or a type .NET parses from text, or a nullable one of those, as a typed <c>parse</c> target does. Not <c>string</c>, which .NET has parse itself: text is one already, blanks and all.</summary>
	static bool ReadsText(TypeSymbol type) => type.Kind == TypeKind.Clr && type != TypeSymbol.String && (EnumOf(type) is not null || Parsable(type.WithoutNullable.ClrType));

	/// <summary>
	/// <c>int(s)</c> of a string (numeric model §4): read in the script's culture by the reader of a typed <c>parse</c> target, <see cref="TextReading"/>.
	/// RQ0145 for a type that only has a <c>Parse</c> of its own; null, with nothing reported, for one that reads no text.
	/// </summary>
	BoundExpression? ReadFromText(BoundExpression text, TypeSymbol type, SyntaxNode call)
	{
		if (ReadsText(type))
		{
			var method = EnumOf(type) is not null ? (type.IsNullableValue ? TextReadEnumOrNull : TextReadEnum) : type.IsNullableValue ? TextReadOrNull : TextRead;
			return new BoundMethodCall(call, null, method.MakeGenericMethod(type.WithoutNullable.ClrType),
				[text, new BoundScriptCulture(call), new BoundLiteral(call, type.WithoutNullable.Name, TypeSymbol.String)]);
		}

		if (!Parses(type))
			return null;
		Report(DiagnosticCode.CastIsNotParse, call, type.WithoutNullable.Name);
		return new BoundError(call);
	}

	/// <summary>Whether <paramref name="type"/> (or the type a nullable one wraps) reads a value from text: a static <c>Parse(string)</c>.</summary>
	static bool Parses(TypeSymbol type) =>
		type.Kind == TypeKind.Clr
		&& type.WithoutNullable.ClrType.GetMethod("Parse", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, [typeof(string)]) is not null;

	/// <summary>
	/// <paramref name="expression"/> converted to <paramref name="type"/> as C#'s cast
	/// <c>(type)expression</c> does: an implicit conversion, else a standard explicit one, else a
	/// user-defined one (C# spec §10.3). A constant folds where it fits.
	/// </summary>
	BoundExpression ConvertExplicitly(BoundExpression expression, TypeSymbol type, SyntaxNode where)
	{
		if (TryConvertExplicitly(expression, type, where) is { } converted)
			return converted;

		Report(DiagnosticCode.CannotConvert, where, expression.Type.Name, expression.Type == TypeSymbol.String && EnumOf(type) is { } e
			? $"{type.Name}. To read one from text, use '{e.Name}(…)'" : type.Name);
		return new BoundError(expression.Syntax);
	}

	/// <summary>
	/// <see cref="ConvertExplicitly"/>, or <see langword="null"/> with nothing reported when C# has
	/// no cast from the expression's type to <paramref name="type"/>.
	/// </summary>
	BoundExpression? TryConvertExplicitly(BoundExpression expression, TypeSymbol type, SyntaxNode where)
	{
		if (expression.Type.Kind == TypeKind.Error || type.Kind == TypeKind.Error)
			return expression;
		// A cast to the type it has, but for element names: the names the cast says.
		if (expression.Type == type)
			return Retyped(expression, type);

		// A dynamic value: C#'s explicit conversion of its run-time type, a type's own operators included, checked as the file
		// says, where the implicit one would refuse byte(d) for an int that fits.
		if (expression.Type.Kind == TypeKind.Dynamic && type.Kind == TypeKind.Clr && type != TypeSymbol.Object)
			return new BoundConversion(expression.Syntax, expression, type, ConversionKind.FromDynamic, IsChecked, DynamicOperatorBinder.ForExplicitConversion(program.Types, type, IsChecked));

		var literal = expression as BoundLiteral;
		if (Conversions.ClassifyImplicit(expression.Type, type, literal) != ConversionKind.None)
			return ConvertPlain(expression, type, where);

		var kind = Conversions.ClassifyExplicit(expression.Type, type);
		if (kind != ConversionKind.None)
		{
			WarnOfDigit(expression, type, where);
			if (literal?.Value is { } value && Conversions.FoldsExplicitly(kind) && !type.IsNullableValue)
			{
				var converted = kind == ConversionKind.ExplicitEnum
					// Checked whatever #checked says: a constant that overflows is RQ0108 either way (numeric model §6).
					? Operators.ConvertEnumConstant(value, type, out var error, isChecked: true)
					: Operators.ConvertConstant(value, type, out error);
				if (error != Operators.FoldError.None)
				{
					Report(DiagnosticCode.ConstantOverflow, where, type.Name);
					return new BoundError(expression.Syntax);
				}

				if (converted is not null)
					return new BoundLiteral(expression.Syntax, converted, type);
			}

			return new BoundConversion(expression.Syntax, expression, type, kind, IsChecked);
		}

		// C#'s explicit nullable conversion from S? to T: the value (InvalidOperationException for
		// null), then S's own conversion to T, so int(x) takes a long? or a DayOfWeek? as (int)x does.
		if (expression.Type.IsNullableValue && !type.IsNullableValue && expression.Type.WithoutNullable is var underlying
			&& (Conversions.ClassifyExplicit(underlying, type) != ConversionKind.None
				|| Conversions.ClassifyImplicit(underlying, type) is not (ConversionKind.None or ConversionKind.UserDefined)))
			return ConvertExplicitly(new BoundConversion(expression.Syntax, expression, underlying, ConversionKind.ExplicitNullable, IsChecked), type, where);

		if (Conversions.FindUserDefined(expression.Type, type, literal, isExplicit: true, IsChecked) is { } user)
		{
			WarnOfDigit(expression, type, where);
			return UserConversion(expression, type, user, where, isExplicit: true);
		}

		return null;
	}
}
