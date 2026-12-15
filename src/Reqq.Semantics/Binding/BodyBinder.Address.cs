using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

sealed partial class BodyBinder
{
	static readonly MethodInfo CreateFormattable = typeof(FormattableStringFactory).GetMethod(nameof(FormattableStringFactory.Create), [typeof(string), typeof(object[])])!;

	/// <summary>The name of the innermost <c>do address</c> block being bound, whose environment its commands go to; null outside one.</summary>
	SyntaxNode? addressBlock;

	/// <summary>The environment of the <c>do address</c> block a command is in: this body's, or for a lambda the body it is written in.</summary>
	SyntaxNode? AddressBlock => addressBlock ?? parent?.AddressBlock;

	/// <summary><c>address env command</c>, as a clause or an expression: its children are the environment's name and the command.</summary>
	BoundExpression BindAddress(SyntaxNode node) =>
		node.Children is [var environment, var command, ..] ? BindCommand(node, environment, command)
			// 'address env' alone, which the parser reported (RQ0039).
			: new BoundError(node);

	/// <summary>
	/// <c>do address env … end</c> (language design §8): the clauses in it that start with a string are
	/// commands for <c>env</c>, which the parser made <see cref="NodeKind.Command"/>; everything else is
	/// ordinary. A procedure written in it is bound on its own, outside it, as the parser reads it.
	/// </summary>
	BoundStatement BindAddressBlock(SyntaxNode header, List<SyntaxNode> body, SyntaxNode clause)
	{
		var outer = addressBlock;
		addressBlock = header.Children is [var name, ..] ? name : null;
		// Once, at the header, rather than at each command (whose BindCommand stays quiet about it), and also for a block with none.
		if (addressBlock is { IsMissing: false } block && program.Types.FindEnvironment(block.Text) is null)
			Report(DiagnosticCode.UnknownEnvironment, block, block.Text);
		try
		{
			return BindStatements(body, clause);
		}
		finally
		{
			addressBlock = outer;
		}
	}

	/// <summary>A command in a <c>do address</c> block: a clause that starts with a string, whose value is discarded.</summary>
	BoundStatement BindBlockCommand(SyntaxNode clause)
	{
		var command = clause.Children[0];
		if (AddressBlock is not { IsMissing: false } environment)
		{
			// A block whose name the parser reported: the command is still bound, so the errors in it are not held back.
			BindCommandText(command);
			return new BoundExpressionStatement(clause, new BoundError(clause));
		}
		return new BoundExpressionStatement(clause, BindCommand(clause, environment, command, reportUnknown: false));
	}

	/// <summary>
	/// A command for an environment, lowered to a call of the handler's <c>Invoke</c> with a
	/// <see cref="FormattableString"/>, so the tiers need nothing new but the handler itself
	/// (<see cref="BoundEnvironment"/>). Its type is what the handler returns, void for an
	/// <c>Action</c>. The command is bound before the environment is looked up, so its own errors are
	/// reported either way; an unknown environment is RQ0175 unless <paramref name="reportUnknown"/>
	/// is false, for a block's command, whose block reported it. A result the script may not use as
	/// its own type is seen as its nearest granted base class.
	/// </summary>
	BoundExpression BindCommand(SyntaxNode syntax, SyntaxNode environment, SyntaxNode command, bool reportUnknown = true)
	{
		var text = BindCommandText(command);
		if (environment.IsMissing)
			return new BoundError(syntax);

		var name = environment.Text;
		if (program.Types.FindEnvironment(name) is not { Type: var type })
		{
			if (reportUnknown)
				Report(DiagnosticCode.UnknownEnvironment, environment, name);
			return new BoundError(syntax);
		}

		if (text is null)
			return new BoundError(syntax);

		var index = program.Environments.IndexOf(name);
		if (index < 0)
		{
			index = program.Environments.Count;
			program.Environments.Add(name);
		}

		var result = type.GetMethod("Invoke")!.ReturnType;
		var seen = result;
		// Granted is not enough: a private type nested in a granted one counts as granted, and compiled code cannot name it.
		while (seen != typeof(void) && !(seen.IsVisible && program.Types.IsGranted(seen)))
			seen = seen.BaseType ?? typeof(object);
		if (seen != result && !result.IsValueType)
		{
			// A result the script may not use as its own type is seen as its nearest granted public base class, as a dynamic
			// value is seen as its nearest granted one. Func's covariance makes the handler one of that type, so the compiled code never names a type it may not
			// see, which the IL tier could not load when the host keeps it private.
			type = typeof(Func<,>).MakeGenericType(typeof(FormattableString), seen);
		}

		BoundExpression call = new BoundMethodCall(syntax, new BoundEnvironment(environment, index, TypeSymbol.From(type)), type.GetMethod("Invoke")!, [text])
		{
			Action = $"send a command to 'address {name}'",
		};
		// A public value type not granted: boxed to what the script sees (one the host keeps private, ReqqEngine boxes).
		return seen == type.GetMethod("Invoke")!.ReturnType ? call : Convert(call, TypeSymbol.From(seen), syntax);
	}

	/// <summary>
	/// The command as the handler gets it, <c>FormattableStringFactory.Create(format, arguments)</c>: a
	/// string literal with its braces doubled and no arguments, or an interpolated string with a hole
	/// <c>{i,alignment:format}</c> per value and the values boxed. Anything else is RQ0176, and null.
	/// </summary>
	BoundExpression? BindCommandText(SyntaxNode command)
	{
		var isText = command.Kind == NodeKind.InterpolatedString || command is { Kind: NodeKind.Literal, TokenKind: TokenKind.String };
		var bound = BindExpression(command);
		if (!isText)
		{
			if (bound.Type.Kind != TypeKind.Error)
				Report(DiagnosticCode.CommandNotLiteral, command);
			return null;
		}

		var format = new StringBuilder();
		var arguments = ImmutableArray.CreateBuilder<BoundExpression>();
		switch (bound)
		{
			case BoundLiteral { Value: string literal }:
				AppendEscaped(format, literal);
				break;
			case BoundInterpolatedString interpolated:
				foreach (var part in interpolated.Parts)
				{
					if (part.Value is null)
					{
						AppendEscaped(format, part.Text);
						continue;
					}

					// Invariant: the format is read back by string.Format's parser, which wants an ASCII minus sign whatever culture binds the script.
					format.Append(CultureInfo.InvariantCulture, $"{{{arguments.Count}");
					if (part.Alignment is { } alignment)
						format.Append(CultureInfo.InvariantCulture, $",{alignment}");
					if (part.Format is { } partFormat)
						format.Append(':').Append(partFormat);
					format.Append('}');
					arguments.Add(Convert(part.Value, TypeSymbol.Object, part.Value.Syntax));
				}

				break;
			default:
				return null; // an error the literal or a hole reported
		}

		return new BoundMethodCall(command, null, CreateFormattable,
			[new BoundLiteral(command, format.ToString(), TypeSymbol.String), new BoundArrayCreation(command, TypeSymbol.From(typeof(object[])), arguments.ToImmutable())]);
	}

	/// <summary>Text as a composite format reads it back: <c>{</c> and <c>}</c> doubled.</summary>
	static void AppendEscaped(StringBuilder format, string? text)
	{
		foreach (var c in text.AsSpan())
		{
			if (c is '{' or '}')
				format.Append(c);
			format.Append(c);
		}
	}
}
