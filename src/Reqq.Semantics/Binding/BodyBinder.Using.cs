using System.Collections.Immutable;
using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

// 'do using' (.NET interop §2, Disposing: do using): lowered here to the assignment of the value, a
// hidden IDisposable copy of it, and a BoundTryFinally whose finally disposes the copy when it is not
// null. The tiers know try/finally and calls, nothing of 'using', so they cannot disagree on it.
sealed partial class BodyBinder
{
	static readonly TypeSymbol DisposableType = TypeSymbol.From(typeof(IDisposable));
	static readonly MethodInfo DisposeMethod = typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose))!;

	/// <summary>
	/// <c>do using name [as Type] = value … end</c>, or <c>do using value … end</c>: the value is
	/// disposed when the block ends, however it ends, as C#'s <c>using</c> disposes it. The name lives
	/// only in the block and cannot be assigned there (RQ0162). The value must convert to
	/// <see cref="IDisposable"/> (RQ0161); that conversion, made once before the block starts, is
	/// what is disposed: a struct boxed, an empty nullable value as null, which is not disposed, and a
	/// <c>dynamic</c> value that is not disposable an <see cref="InvalidCastException"/> before the
	/// block runs, as in C#.
	/// </summary>
	/// <remarks>
	/// With several resources, <c>do using a = x, b = y</c>, the ones after the first are <paramref name="more"/>, from
	/// <paramref name="next"/> on: each is a <c>do using</c> around the rest, as C# makes several declarations in one
	/// <c>using</c>, so they are disposed in the reverse order, and one that fails to open leaves the ones before it
	/// disposed (.NET interop §2). A later one's value may use an earlier one's name.
	/// </remarks>
	BoundStatement BindUsing(SyntaxNode header, List<SyntaxNode> body, SyntaxNode clause, List<SyntaxNode> more, int next)
	{
		var statements = ImmutableArray.CreateBuilder<BoundStatement>();
		SyntaxNode? nameNode = null;
		SyntaxNode? valueNode;
		BoundExpression value;
		TypeSymbol? declared = null;
		if (header.Children is [{ Kind: NodeKind.Declaration } declaration])
		{
			nameNode = declaration;
			declared = declaration.After(Keyword.As) is { } typeNode ? BindType(typeNode) : TypeSymbol.Error;
			valueNode = declaration.After(TokenKind.Equals);
			value = valueNode is { } v ? Convert(BindValue(v), declared, v) : new BoundError(declaration);
		}
		else if (header.Children is [{ Kind: NodeKind.Name } name, ..] && header.After(TokenKind.Equals) is { } assigned)
		{
			nameNode = name;
			valueNode = assigned;
			value = Natural(BindValue(assigned));
			if (value.Type.Kind == TypeKind.Null)
			{
				Report(DiagnosticCode.CannotInferFromNull, name, name.Text);
				value = new BoundError(assigned);
			}
		}
		else
		{
			valueNode = header.Children is [var only] ? only : null;
			value = valueNode is { } v ? Natural(BindValue(v)) : new BoundError(header);
		}

		var usable = value is not BoundError && value.Type.Kind != TypeKind.Error;
		// A nullable struct is disposable when its struct is: C# boxes it as its value, or as null.
		var nullable = usable && value.Type.IsNullableValue
			&& Conversions.ClassifyImplicit(value.Type.WithoutNullable, DisposableType, null) == ConversionKind.Boxing;
		if (usable && !nullable && Conversions.ClassifyImplicit(value.Type, DisposableType, null) == ConversionKind.None)
		{
			Report(DiagnosticCode.NotDisposable, valueNode!.Value, value.Type.Name);
			usable = false;
		}

		VariableSymbol? variable = null;
		if (nameNode is { } named)
		{
			var name = named.Text;
			// A name the body has already, or a lambda's outer body: C# refuses a local that hides another.
			// A name a procedure exposes before the top level assigns it has no type yet, and no variable.
			if (!DeclaresExposed(name, named) && (Peek(name) is { Type: not null } || FindConstant(name) is not null))
				Report(DiagnosticCode.AlreadyDeclared, named, name);
			var type = declared ?? (usable ? value.Type : TypeSymbol.Error);
			variable = new VariableSymbol(name, type, owner is null ? VariableKind.TopLevel : VariableKind.Local, owner, slots.Count) { IsReadOnly = true };
			slots.Add(variable);
			Defines(named, variable);
			statements.Add(new BoundAssignment(header, variable, value));
		}

		// What is disposed, as IDisposable. A class or interface value is converted when the block
		// starts, which is when a dynamic value that is not disposable fails, as in C#; the variable
		// cannot be assigned, so it still holds that value at the end. A struct in a variable is
		// converted (boxed) at the end instead: calls in the block change the struct in place, and
		// C# disposes the variable as the block left it, not a copy from before.
		var copy = Temporary(DisposableType, 'u');
		var atEnd = variable?.Type is { Kind: TypeKind.Clr, ClrType.IsValueType: true };
		if (usable && !atEnd)
			statements.Add(new BoundAssignment(header, copy, ToDisposable(variable is null ? value : new BoundVariable(header, variable))));

		if (variable is not null)
			blockVariables.Add((variable.Name, variable));
		var block = next < more.Count ? new BoundBlock(clause, [BindUsing(more[next], body, clause, more, next + 1)]) : BindStatements(body, clause);
		if (variable is not null)
			blockVariables.RemoveAt(blockVariables.Count - 1);

		// An error in Dispose is placed at the 'do using' clause.
		var dispose = ImmutableArray.CreateBuilder<BoundStatement>();
		if (usable && atEnd)
			dispose.Add(new BoundAssignment(clause, copy, ToDisposable(new BoundVariable(clause, variable!))));
		dispose.Add(new BoundIf(clause, new BoundIsNull(clause, new BoundVariable(clause, copy), negated: true),
			new BoundExpressionStatement(clause, new BoundMethodCall(clause, new BoundVariable(clause, copy), DisposeMethod, [])), null));
		statements.Add(new BoundTryFinally(clause, block, new BoundBlock(clause, dispose.ToImmutable())));
		return new BoundBlock(clause, statements.ToImmutable());

		// A nullable struct goes through object, whose boxing is C#'s (its value, or null); the cast
		// from that box cannot fail.
		BoundExpression ToDisposable(BoundExpression held) => nullable
			? new BoundConversion(held.Syntax, Convert(held, TypeSymbol.Object, held.Syntax), DisposableType, ConversionKind.ExplicitReference, false)
			: Convert(held, DisposableType, held.Syntax);
	}
}
