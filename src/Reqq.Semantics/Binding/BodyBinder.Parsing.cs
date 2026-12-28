using System.Collections.Immutable;
using System.Reflection;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

sealed partial class BodyBinder
{
	static readonly MethodInfo CursorStart = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Start))!;
	static readonly MethodInfo CursorJoined = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Joined))!;
	static readonly MethodInfo CursorPulled = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Pulled))!;
	static readonly MethodInfo CursorArgument = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Argument))!;
	static readonly MethodInfo CursorLiteral = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Literal))!;
	static readonly MethodInfo CursorAbsolute = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Absolute))!;
	static readonly MethodInfo CursorRelative = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Relative))!;
	static readonly MethodInfo CursorBack = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Back))!;
	static readonly MethodInfo CursorLast = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Last))!;
	static readonly MethodInfo CursorWord = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Word), Type.EmptyTypes)!;
	static readonly MethodInfo CursorSkipWord = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.SkipWord))!;
	static readonly MethodInfo CursorRest = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.Rest), Type.EmptyTypes)!;
	static readonly MethodInfo CursorTextOrNull = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.WordOrNull), Type.EmptyTypes)!;
	static readonly MethodInfo CursorRestTextOrNull = typeof(TemplateCursor).GetMethod(nameof(TemplateCursor.RestOrNull), Type.EmptyTypes)!;
	static readonly MethodInfo CursorTypedWord = GenericCursorMethod(nameof(TemplateCursor.Word));
	static readonly MethodInfo CursorTypedRest = GenericCursorMethod(nameof(TemplateCursor.Rest));
	static readonly MethodInfo CursorWordOrNull = GenericCursorMethod(nameof(TemplateCursor.WordOrNull));
	static readonly MethodInfo CursorRestOrNull = GenericCursorMethod(nameof(TemplateCursor.RestOrNull));
	static readonly MethodInfo CursorWordOrNullReference = GenericCursorMethod(nameof(TemplateCursor.WordOrNullReference));
	static readonly MethodInfo CursorRestOrNullReference = GenericCursorMethod(nameof(TemplateCursor.RestOrNullReference));
	static readonly MethodInfo CursorEnumWord = GenericCursorMethod(nameof(TemplateCursor.EnumWord));
	static readonly MethodInfo CursorEnumRest = GenericCursorMethod(nameof(TemplateCursor.EnumRest));
	static readonly MethodInfo CursorEnumWordOrNull = GenericCursorMethod(nameof(TemplateCursor.EnumWordOrNull));
	static readonly MethodInfo CursorEnumRestOrNull = GenericCursorMethod(nameof(TemplateCursor.EnumRestOrNull));

	static MethodInfo GenericCursorMethod(string name) =>
		typeof(TemplateCursor).GetMethods().Single(m => m.Name == name && m.IsGenericMethodDefinition);

	/// <summary>
	/// <c>parse var</c>, <c>parse value … with</c> and <c>parse arg</c> (language design §7,
	/// <i>Parsing text</i>).
	/// Lowered to calls on a <see cref="TemplateCursor"/> in a temporary, as <c>await</c> is lowered
	/// to calls: <c>&lt;p&gt; = TemplateCursor.Start(source, upper, lower, caseless)</c>, then for each
	/// pattern its call, then for the targets before it <c>target = &lt;p&gt;.Word()</c> (or
	/// <c>Rest()</c> for the last). Both tiers see only calls and assignments, so they cannot disagree
	/// about a template. A pattern is bound before the targets in front of it, which it is matched
	/// before: <c>parse var s a (a)</c> reads the <c>a</c> there was. <c>parse arg</c> with one
	/// template parses the arguments joined with blanks; with commas, each template starts the cursor
	/// again on its own argument.
	/// </summary>
	BoundStatement? BindParse(SyntaxNode clause)
	{
		var children = clause.Children;
		bool upper = false, lower = false, caseless = false;
		var i = 0;
		for (; i < children.Length && children[i].Kind == NodeKind.Token; i++)
		{
			switch (children[i].Keyword)
			{
				case Keyword.Upper:
					upper = true;
					continue;
				case Keyword.Lower:
					lower = true;
					continue;
				case Keyword.Caseless:
					caseless = true;
					continue;
			}

			break;
		}

		// A missing source is reported by the parser.
		if (i >= children.Length || children[i].IsMissing || children[i].Keyword is not (Keyword.Var or Keyword.Value or Keyword.Arg or Keyword.Pull))
			return null;

		var cursor = Temporary(TypeSymbol.From(typeof(TemplateCursor)), 'p');
		var statements = ImmutableArray.CreateBuilder<BoundStatement>();
		void Start(SyntaxNode at, BoundExpression source, MethodInfo? start = null) =>
			statements.Add(new BoundAssignment(at, cursor, new BoundMethodCall(at, null, start ?? CursorStart,
				[source, BoolLiteral(at, upper), BoolLiteral(at, lower), BoolLiteral(at, caseless)])));

		BoundExpression source;
		var sourceKeyword = children[i++];
		if (sourceKeyword.Keyword == Keyword.Arg)
		{
			// One that was not passed is null, and then every target is (TemplateCursor.Pulled).
			var arguments = new BoundScriptArguments(sourceKeyword);
			if (Array.FindIndex(children, i, child => child.Kind == NodeKind.Token) < 0)
			{
				// One template (or none): the arguments as Rexx's one argument string.
				Start(clause, new BoundMethodCall(sourceKeyword, null, CursorJoined, [arguments]), CursorPulled);
				if (i < children.Length)
					BindTemplate(children[i], cursor, statements);
				return new BoundBlock(clause, statements.ToImmutable());
			}

			// Templates separated by commas, one per argument; an empty one has no node and only skips its argument.
			var index = 0;
			for (; i < children.Length; i++)
			{
				if (children[i].Kind != NodeKind.Template)
				{
					index++;
					continue;
				}

				var template = children[i];
				Start(template, new BoundMethodCall(template, null, CursorArgument, [arguments, new BoundLiteral(template, index, TypeSymbol.Int)]), CursorPulled);
				BindTemplate(template, cursor, statements);
			}

			return new BoundBlock(clause, statements.ToImmutable());
		}

		if (sourceKeyword.Keyword == Keyword.Pull)
		{
			// A line of the run's input; at its end every target is null (TemplateCursor.Pulled).
			Start(clause, new BoundPulledLine(sourceKeyword), CursorPulled);
			if (i < children.Length && children[i].Kind == NodeKind.Template)
				BindTemplate(children[i], cursor, statements);
			return new BoundBlock(clause, statements.ToImmutable());
		}

		if (sourceKeyword.Keyword == Keyword.Var)
		{
			var name = children[i++];
			source = name.IsMissing ? new BoundError(name) : Convert(BindExpression(name), TypeSymbol.String, name);
		}
		else if (children[i].Kind == NodeKind.Token && children[i].Keyword == Keyword.With)
		{
			// 'parse value with a b': nothing to parse, as in Rexx.
			source = new BoundLiteral(sourceKeyword, "", TypeSymbol.String);
			i++;
		}
		else
		{
			var value = children[i++];
			source = Convert(BindValue(value), TypeSymbol.String, value);
			i++; // 'with'
		}

		Start(clause, source);

		// Only the first template: the parser reports a comma outside 'parse arg'.
		if (i < children.Length && children[i].Kind == NodeKind.Template)
			BindTemplate(children[i], cursor, statements);
		return new BoundBlock(clause, statements.ToImmutable());
	}

	static BoundLiteral BoolLiteral(SyntaxNode syntax, bool value) => new(syntax, value, TypeSymbol.Bool);

	void BindTemplate(SyntaxNode template, VariableSymbol cursor, ImmutableArray<BoundStatement>.Builder statements)
	{
		var pending = new List<SyntaxNode>();
		foreach (var item in template.Children)
		{
			switch (item.Kind)
			{
				case NodeKind.Literal when item.TokenKind == TokenKind.String:
					statements.Add(CursorCall(item, cursor, CursorLiteral, BindExpression(item)));
					break;
				case NodeKind.Literal:
					statements.Add(CursorCall(item, cursor, CursorAbsolute, Convert(BindExpression(item), TypeSymbol.Int, item)));
					break;
				case NodeKind.Parenthesized or NodeKind.Tuple:
					statements.Add(CursorCall(item, cursor, CursorLiteral, Convert(BindValue(item), TypeSymbol.String, item)));
					break;
				case NodeKind.TemplatePosition:
				{
					var method = item.TokenKind switch
					{
						TokenKind.Plus => CursorRelative,
						TokenKind.Minus => CursorBack,
						_ => CursorAbsolute,
					};
					var operand = item.Children[0];
					var position = operand.IsMissing ? new BoundError(operand) : Convert(BindValue(operand), TypeSymbol.Int, operand);
					statements.Add(CursorCall(item, cursor, method, position));
					break;
				}
				default:
					// A target, a '.', or a member the parser reported: each takes its share of the segment.
					pending.Add(item);
					continue;
			}

			AssignTargets(pending, cursor, statements);
		}

		if (pending.Count > 0)
		{
			statements.Add(CursorCall(template, cursor, CursorLast));
			AssignTargets(pending, cursor, statements);
		}
	}

	/// <summary>
	/// The targets of one segment: each but the last takes a word, the last the rest; a <c>.</c> takes its share and drops it. One with a
	/// default (<c>dir or "."</c>) is read as null when nothing is left for it, and then <c>otherwise</c> gives it the default.
	/// </summary>
	void AssignTargets(List<SyntaxNode> targets, VariableSymbol cursor, ImmutableArray<BoundStatement>.Builder statements)
	{
		for (var k = 0; k < targets.Count; k++)
		{
			var target = targets[k];
			var last = k == targets.Count - 1;
			BoundExpression? fallback = null;
			if (target.Kind == NodeKind.TargetDefault)
			{
				// Bound before the target is declared, which it can't read. A missing one is reported by the parser.
				var written = target.Children[1];
				fallback = written.IsMissing ? new BoundError(written) : BindMember(written);
				target = target.Children[0];
			}

			if (target.Kind == NodeKind.Declaration)
			{
				AssignTypedTarget(target, last, cursor, fallback, statements);
				continue;
			}

			// A name the host exposed: its setter takes the text, as a variable would (RQ0174 for a type text does not convert to).
			if (target is { Kind: NodeKind.Name, IsMissing: false } && FindExposed(target.Text) is { } exposed)
			{
				var type = TypeSymbol.From(exposed.Type);
				if (Settable(target.Text, exposed, target))
				{
					if (Conversions.ClassifyImplicit(TypeSymbol.String, type, null) != ConversionKind.None)
					{
						statements.Add(SetExposed(target, target.Text, exposed.Type, ReadText(target, type, last, cursor, fallback)));
						continue;
					}

					Report(DiagnosticCode.ParseTargetNotString, target, target.Text, type.Name);
				}

				if (!last)
					statements.Add(CursorCall(target, cursor, CursorSkipWord));
				continue;
			}

			var variable = target.Kind == NodeKind.Name && !target.IsMissing ? ParseTarget(target) : null;
			if (variable is null)
			{
				// A '.', or a target already reported: the share is dropped. A last one need not be taken at all.
				if (!last)
					statements.Add(CursorCall(target, cursor, CursorSkipWord));
				continue;
			}

			statements.Add(new BoundAssignment(target, variable, ReadText(target, variable.Type!, last, cursor, fallback)));
		}

		targets.Clear();
	}

	/// <summary>A target's word, or the rest for the last one, as text converted to <paramref name="type"/>; or <paramref name="fallback"/>, if it has one, when nothing is left.</summary>
	BoundExpression ReadText(SyntaxNode target, TypeSymbol type, bool last, VariableSymbol cursor, BoundExpression? fallback)
	{
		var receiver = new BoundVariable(target, cursor);
		if (fallback is null)
			return Convert(new BoundMethodCall(target, receiver, last ? CursorRest : CursorWord, []), type, target);
		var text = new BoundMethodCall(target, receiver, last ? CursorRestTextOrNull : CursorTextOrNull, []);
		// As the target's type, which the default must fit: an object takes a number too.
		if (Conversions.ClassifyImplicit(TypeSymbol.String, type, null) != ConversionKind.UserDefined)
			return BindCoalesce(target, Convert(text, type, target), fallback);
		// A type's own conversion runs only for a text that is there: given null, it could throw, or make a value of it that hides the default.
		var held = Temporary(TypeSymbol.String);
		var value = Convert(new BoundVariable(target, held), type, target);
		if (!type.CanBeNull)
			value = Convert(value, TypeSymbol.NullableOf(type), target);
		var read = new BoundSequence(target, [new BoundAssignment(target, held, text)],
			new BoundOrNull(target, new BoundIsNull(target, new BoundVariable(target, held), negated: true), value));
		return type.IsNullableValue ? BindCoalesce(target, read, fallback) : new BoundCoalesce(target, read, Convert(fallback, type, fallback.Syntax), type);
	}

	/// <summary>
	/// The variable a target assigns: a new one is declared <c>string</c>, an existing one must take a
	/// string implicitly (RQ0174). <see langword="null"/> after a diagnostic.
	/// </summary>
	VariableSymbol? ParseTarget(SyntaxNode target)
	{
		var variable = ParseTargetCore(target);
		if (variable is not null)
			Defines(target, variable);
		else
			MeanVariable(target);
		return variable;
	}

	VariableSymbol? ParseTargetCore(SyntaxNode target)
	{
		var name = target.Text;
		var variable = Lookup(name);
		if (AssignsConstant(name, target) || variable is not null && !Writable(variable, target))
			return null;
		if (variable?.Type is null)
			return Define(name, TypeSymbol.String, variable);
		variable = Taking(variable, TypeSymbol.String, target);

		if (variable.Type!.Kind != TypeKind.Error && Conversions.ClassifyImplicit(TypeSymbol.String, variable.Type, null) == ConversionKind.None)
		{
			Report(DiagnosticCode.ParseTargetNotString, target, name, variable.Type.Name);
			return null;
		}

		NoteAssigned(variable);
		return variable;
	}

	/// <summary>
	/// <c>count as int</c>: a new variable of that type, declared as a declaration declares one (RQ0104 for a
	/// name the scope has), given its word read by the type's own parser in the run's culture. A type a string
	/// converts to (<c>string</c>, <c>object</c>, <c>dynamic</c>) takes the word as it is; any other must be an enum,
	/// read by a member's name, or one .NET parses from text, <c>ISpanParsable</c>; or a nullable one of those,
	/// which takes null when no word is left (RQ0195 otherwise). With a default, <paramref name="fallback"/>, it is read as a nullable one.
	/// </summary>
	void AssignTypedTarget(SyntaxNode target, bool last, VariableSymbol cursor, BoundExpression? fallback, ImmutableArray<BoundStatement>.Builder statements)
	{
		var name = target.Text;
		var typeNode = target.After(Keyword.As);
		var type = typeNode is { } written ? BindType(written) : TypeSymbol.Error;
		var variable = Declare(name, type, target);
		Defines(target, variable);
		BoundExpression? read = null;
		if (type.Kind == TypeKind.Error)
		{
		}
		else if (Conversions.ClassifyImplicit(TypeSymbol.String, type, null) != ConversionKind.None)
			read = ReadText(target, type, last, cursor, fallback);
		else
		{
			// A reference type's '?' is not in its TypeSymbol, so it is read from what is written: 'address as IPAddress?'.
			var nullable = type.IsNullableValue || typeNode!.Value.Kind == NodeKind.Nullable || fallback is not null;
			var clr = type.WithoutNullable.ClrType;
			MethodInfo? method = null;
			if (EnumOf(type) is not null)
				method = nullable ? (last ? CursorEnumRestOrNull : CursorEnumWordOrNull) : last ? CursorEnumRest : CursorEnumWord;
			else if (type.Kind == TypeKind.Clr && Parsable(clr))
				method = !nullable ? (last ? CursorTypedRest : CursorTypedWord)
					: clr.IsValueType ? (last ? CursorRestOrNull : CursorWordOrNull)
					: last ? CursorRestOrNullReference : CursorWordOrNullReference;

			if (method is not null)
			{
				read = new BoundMethodCall(target, new BoundVariable(target, cursor), method.MakeGenericMethod(clr),
					[new BoundScriptCulture(target), new BoundLiteral(target, name, TypeSymbol.String), new BoundLiteral(target, type.Name, TypeSymbol.String)]);
				// Converted to the type that is written: an error about a default for an 'int' names int, and not the 'int?' it is read as.
				if (fallback is not null)
					read = type.IsNullableValue ? BindCoalesce(target, read, fallback) : new BoundCoalesce(target, read, Convert(fallback, type, fallback.Syntax), type);
			}
			else
				Report(DiagnosticCode.ParseTargetNotParsable, typeNode!.Value, type.Name);
		}

		if (read is not null)
			statements.Add(new BoundAssignment(target, variable, Convert(read, type, target)));
		else if (!last)
			statements.Add(CursorCall(target, cursor, CursorSkipWord));
	}

	/// <summary>Whether <paramref name="type"/> parses itself from text: it implements <c>ISpanParsable</c> of itself, as int, decimal, DateTime and Guid do.</summary>
	static bool Parsable(Type type)
	{
		foreach (var face in type.GetInterfaces())
			if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(ISpanParsable<>) && face.GenericTypeArguments[0] == type)
				return true;
		return false;
	}

	static BoundExpressionStatement CursorCall(SyntaxNode syntax, VariableSymbol cursor, MethodInfo method, params ImmutableArray<BoundExpression> arguments) =>
		new(syntax, new BoundMethodCall(syntax, new BoundVariable(syntax, cursor), method, arguments));
}
