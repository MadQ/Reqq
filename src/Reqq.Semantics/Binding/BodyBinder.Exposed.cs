using System.Collections.Immutable;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// The names a host exposes (language design §12): a read calls the name's getter, an assignment its setter. Both are
// handlers the run is given as it is given its address environments' (TypeScope.WithExposed), so a read or an assignment
// is lowered to a call as a command is, and neither tier knows an exposed name from a command.
sealed partial class BodyBinder
{
	/// <summary>The type of what the host exposed as <paramref name="name"/>, and whether it gave a setter; null when it exposed none.</summary>
	(Type Type, bool Settable)? FindExposed(string name) => program.Types.FindExposed(name);

	/// <summary>
	/// A read of the exposed <paramref name="name"/>: a call of its getter. A <paramref name="type"/> compiled code cannot
	/// name is seen as its nearest public granted base class, which Func's covariance makes of the getter (ReqqEngine boxed a
	/// struct of one). A public type not granted stays itself: the script may hold the value, and a use of its members is
	/// RQ0133, which lists it in the missing grants.
	/// </summary>
	BoundExpression ReadExposed(SyntaxNode node, string name, Type type)
	{
		var shown = type.IsVisible ? type : Seen(type);
		MeanNamed(node, TypeSymbol.From(shown), "exposed by the host");
		return ExposedCall(node, TypeScope.GetterKey(name), typeof(Func<>).MakeGenericType(shown), [], $"read '{name}'");
	}

	/// <summary>An assignment of <paramref name="value"/>, already of <paramref name="type"/>, to the exposed <paramref name="name"/>: a call of its setter.</summary>
	BoundStatement SetExposed(SyntaxNode at, string name, Type type, BoundExpression value) =>
		new BoundExpressionStatement(at, ExposedCall(at, TypeScope.SetterKey(name), typeof(Action<>).MakeGenericType(type), [value], $"assign '{name}'"));

	/// <summary>The call of the handler under <paramref name="key"/>, of delegate type <paramref name="type"/>, which the program's handlers get if they lack it.</summary>
	BoundExpression ExposedCall(SyntaxNode node, string key, Type type, ImmutableArray<BoundExpression> arguments, string action)
	{
		var index = program.Environments.IndexOf(key);
		if (index < 0)
		{
			index = program.Environments.Count;
			program.Environments.Add(key);
		}

		return new BoundMethodCall(node, new BoundEnvironment(node, index, TypeSymbol.From(type)), type.GetMethod("Invoke")!, arguments) { Action = action };
	}

	/// <summary>Whether the exposed <paramref name="name"/> has a setter; RQ0202 when it has none.</summary>
	bool Settable(string name, (Type Type, bool Settable) exposed, SyntaxNode at)
	{
		if (program.Word is not null)
			MeanNamed(at, TypeSymbol.From(exposed.Type.IsVisible ? exposed.Type : Seen(exposed.Type)), "exposed by the host");
		if (exposed.Settable)
			return true;
		Report(DiagnosticCode.ExposedNotAssignable, at, name);
		return false;
	}

	/// <summary>
	/// <c>name = value</c> or a compound assignment of the exposed <paramref name="name"/>: its setter called with the value,
	/// which a compound assignment works out from the getter's, converted back to the name's type as a variable's is.
	/// </summary>
	BoundStatement? BindExposedAssignment(SyntaxNode clause, SyntaxNode target, SyntaxNode valueNode, string name, (Type Type, bool Settable) exposed)
	{
		if (!Settable(name, exposed, target))
		{
			BindExpression(valueNode);
			return null;
		}

		var type = TypeSymbol.From(exposed.Type);
		if (clause.TokenKind == TokenKind.Equals)
			return SetExposed(clause, name, exposed.Type, Convert(BindValue(valueNode), type, valueNode));

		// A lambda or a method group added to a delegate takes the delegate's type, as for a variable (BindAssignment).
		var operand = clause.TokenKind is TokenKind.PlusEquals or TokenKind.MinusEquals ? BindValue(valueNode) : BindExpression(valueNode);
		var current = ReadExposed(target, name, exposed.Type);
		var result = clause.TokenKind == TokenKind.BarBarEquals
			? Concatenate(clause, current, operand, "")
			: BindBinary(clause, CompoundOperator(clause.TokenKind), current, operand);
		return SetExposed(clause, name, exposed.Type, ConvertCompound(result, type, operand, clause));
	}

	/// <summary>Whether <paramref name="name"/>, which a clause is about to declare at <paramref name="at"/>, is one the host exposed (RQ0104).</summary>
	bool DeclaresExposed(string name, SyntaxNode at)
	{
		if (FindExposed(name) is null)
			return false;
		Report(DiagnosticCode.AlreadyDeclared, at, name, "a name its host exposes");
		return true;
	}
}
