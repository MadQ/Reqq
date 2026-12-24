using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Reqq.Runtime;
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
	SyntaxNode? AddressBlock => addressBlock ?? (IsNestedBody ? null : parent?.AddressBlock);

	/// <summary><c>address env command</c>, as a clause or an expression: its children are the environment's name and the command.</summary>
	BoundExpression BindAddress(SyntaxNode node) =>
		node.Children is [var environment, var command, ..] ? BindCommand(node, environment, command, InputOf(node))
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
			if (InputOf(clause) is { } input)
				BindCommandInput(input);
			return new BoundExpressionStatement(clause, new BoundError(clause));
		}
		return new BoundExpressionStatement(clause, BindCommand(clause, environment, command, InputOf(clause), reportUnknown: false));
	}

	/// <summary>The <c>with input …</c> of a command, a node of kind <see cref="NodeKind.CommandInput"/>, or null.</summary>
	static SyntaxNode? InputOf(SyntaxNode command) => command.Children is [.., { Kind: NodeKind.CommandInput } input] ? input : null;

	/// <summary>
	/// The text a command <c>with input</c> gives its handler (language design §8): a string as it is, and a sequence as a line for
	/// each value (<see cref="CommandInput"/>); a <c>dynamic</c> or <c>object</c> value is looked at when the command runs. Never
	/// null, which is a command with no input. Anything else is RQ0210, and null.
	/// </summary>
	BoundExpression? BindCommandInput(SyntaxNode input)
	{
		var value = BindExpression(input.Children[^1]);
		var type = value.Type;
		if (type.Kind == TypeKind.Error)
			return null;
		if (type == TypeSymbol.String || type.Kind == TypeKind.Null)
			return new BoundMethodCall(input, null, InputText, [Convert(value, TypeSymbol.String, value.Syntax)]);
		if (type.Kind == TypeKind.Dynamic || type == TypeSymbol.Object)
			return new BoundMethodCall(input, null, InputOfAny, [Convert(value, TypeSymbol.Object, value.Syntax), new BoundScriptCulture(input)]);
		if (type.Kind == TypeKind.Clr && typeof(System.Collections.IEnumerable).IsAssignableFrom(type.ClrType) && !typeof(IEnumerable<byte>).IsAssignableFrom(type.ClrType))
			return new BoundMethodCall(input, null, InputLines, [Convert(value, TypeSymbol.From(typeof(System.Collections.IEnumerable)), value.Syntax), new BoundScriptCulture(input)]);
		Report(DiagnosticCode.CommandInputType, input.Children[^1], type.Name);
		return null;
	}

	static readonly MethodInfo InputText = typeof(CommandInput).GetMethod(nameof(CommandInput.Text))!;
	static readonly MethodInfo InputLines = typeof(CommandInput).GetMethod(nameof(CommandInput.Lines))!;
	static readonly MethodInfo InputOfAny = typeof(CommandInput).GetMethod(nameof(CommandInput.Of))!;

	/// <summary>
	/// A command for an environment, lowered to a call of the handler's <c>Invoke</c> with a
	/// <see cref="FormattableString"/>, and the input and the run's token after it for a handler that takes them, so the tiers need nothing
	/// new but the handler itself (<see cref="BoundEnvironment"/>). Its type is what the handler returns, void for an
	/// <c>Action</c>; for a handler that returns a task, the call is wrapped in <c>await</c>'s wait (<see cref="AwaitValue"/>),
	/// and its type is the task's result's (language design §8). The command is bound before the environment is looked up, so its own errors are
	/// reported either way; an unknown environment is RQ0175 unless <paramref name="reportUnknown"/>
	/// is false, for a block's command, whose block reported it. A result the script may not use as
	/// its own type is seen as its nearest granted base class.
	/// </summary>
	BoundExpression BindCommand(SyntaxNode syntax, SyntaxNode environment, SyntaxNode command, SyntaxNode? input, bool reportUnknown = true)
	{
		var text = BindCommandText(command);
		var given = input is null ? null : BindCommandInput(input.Value);
		if (environment.IsMissing)
			return new BoundError(syntax);

		var name = environment.Text;
		if (program.Types.FindEnvironment(name) is not { Handler: var handler, Type: var type })
		{
			if (reportUnknown)
				Report(DiagnosticCode.UnknownEnvironment, environment, name);
			return new BoundError(syntax);
		}

		var invoke = type.GetMethod("Invoke")!;
		var parameters = invoke.GetParameters().Length;
		if (input is not null && parameters < 3)
		{
			Report(DiagnosticCode.EnvironmentTakesNoInput, input.Value, name);
			return new BoundError(syntax);
		}

		if (text is null || input is not null && given is null)
			return new BoundError(syntax);

		var index = program.Environments.IndexOf(name);
		if (index < 0)
		{
			index = program.Environments.Count;
			program.Environments.Add(name);
		}

		var result = invoke.ReturnType;
		// A handler that takes the token that stops the run gets it last, after the input when it takes that too, null for a
		// command without one (language design §8).
		BoundExpression Token() => new BoundPropertyAccess(syntax, new BoundScriptRun(syntax), CommandToken, []);
		ImmutableArray<BoundExpression> arguments = parameters switch
		{
			3 => [text, given ?? Convert(new BoundLiteral(syntax, null, TypeSymbol.Null), TypeSymbol.String, syntax), Token()],
			2 => [text, Token()],
			_ => [text],
		};

		// A handler that returns a task: the command waits for it, as await does, and gives its result (language design §8).
		if (result != typeof(void) && Awaitable.Find(result, out _) is { } pattern)
		{
			var awaitedType = pattern.GetResult.ReturnType;
			if (!(result.IsVisible && pattern.Awaiter.IsVisible))
			{
				// A task of a type compiled code cannot name (a Task of the host's private type): the handler is one that gives
				// an object, by Func's covariance, and its task is awaited as a dynamic value is, at run time. ReqqEngine refuses
				// a value type the script cannot name, as it would be boxed and never awaited.
				var hidden = Command(syntax, environment, index, WithResult(invoke, typeof(object)), arguments, name);
				var value = AwaitValue(syntax, syntax, Convert(hidden, TypeSymbol.Dynamic, syntax));
				if (value is BoundError)
					return value;
				// A task that gives nothing gives no value here either, though the dynamic wait gives a null: so a command used as a
				// value is RQ0118, as for a task the script can name. GC.KeepAlive is a void call that does nothing with it.
				return awaitedType == typeof(void)
					? new BoundMethodCall(syntax, null, KeepAlive, [Convert(value, TypeSymbol.Object, syntax)])
					: Convert(value, TypeSymbol.From(Seen(awaitedType)), syntax);
			}

			var waited = AwaitValue(syntax, syntax, Retyped(Command(syntax, environment, index, type, arguments, name), DeclaredTypes.OfHandler(handler, result)));
			var shown = awaitedType == typeof(void) ? awaitedType : Shown(awaitedType);
			return shown == awaitedType || waited is BoundError ? waited : Convert(waited, TypeSymbol.From(shown), syntax);
		}

		var seen = Shown(result);
		if (seen != result && !result.IsValueType)
		{
			// A result the script may not use as its own type is seen as its nearest granted public base class, as a dynamic
			// value is seen as its nearest granted one. Func's covariance makes the handler one of that type, so the compiled code never names a type it may not
			// see, which the IL tier could not load when the host keeps it private.
			type = WithResult(invoke, seen);
		}

		var call = Command(syntax, environment, index, type, arguments, name);
		// A public value type not granted: boxed to what the script sees (one the host keeps private, ReqqEngine boxes).
		var answer = seen != type.GetMethod("Invoke")!.ReturnType ? Convert(call, TypeSymbol.From(seen), syntax)
			: seen == result && result != typeof(void) ? Retyped(call, DeclaredTypes.OfHandler(handler, result))
			: call;

		// What await would take or refuse for its GetAwaiter(), the command takes or refuses too (.NET interop §2): a
		// GetAwaiter() of its own that is no awaiter is RQ0168 here as there, and with none of its own, an extension method's
		// is waited through, ambiguity included. Looked for on what the script sees, as anywhere else.
		if (result != typeof(void) && answer.Type.Kind == TypeKind.Clr && Awaitable.Find(answer.Type.ClrType, out var why) is null
			&& (why != Awaitable.NoGetAwaiter || PatternExtension("GetAwaiter", answer, out var ambiguous) is not null || ambiguous is not null))
			return AwaitValue(syntax, syntax, answer);
		return answer;
	}

	/// <summary>The call of the handler of type <paramref name="type"/>, the environment's <paramref name="index"/>th of the program, with the command.</summary>
	static BoundExpression Command(SyntaxNode syntax, SyntaxNode environment, int index, Type type, ImmutableArray<BoundExpression> arguments, string name) =>
		new BoundMethodCall(syntax, new BoundEnvironment(environment, index, TypeSymbol.From(type)), type.GetMethod("Invoke")!, arguments)
		{
			Action = $"send a command to 'address {name}'",
		};

	/// <summary>
	/// What the script sees of a handler's result type <paramref name="result"/>: itself, or its nearest granted public base
	/// class, <see cref="object"/> at the last. Granted is not enough: a private type nested in a granted one counts as
	/// granted, and compiled code cannot name it.
	/// </summary>
	Type Seen(Type result) => program.Types.Seen(result);

	/// <summary>
	/// What the script sees of the value a handler gives: as <see cref="Seen"/> says, but a public type of which nothing is
	/// granted is itself, as an exposed value's is, so that a use of its members is RQ0133, which lists the missing grant.
	/// </summary>
	Type Shown(Type result) => Seen(result) is var seen && seen == typeof(object) && result.IsVisible ? result : seen;

	/// <summary>A delegate type like <paramref name="invoke"/>'s, the command (and the input and the token, if it takes them) in, <paramref name="result"/> out.</summary>
	static Type WithResult(MethodInfo invoke, Type result) => invoke.GetParameters().Length switch
	{
		3 => typeof(Func<,,,>).MakeGenericType(typeof(FormattableString), typeof(string), typeof(CancellationToken), result),
		2 => typeof(Func<,,>).MakeGenericType(typeof(FormattableString), typeof(CancellationToken), result),
		_ => typeof(Func<,>).MakeGenericType(typeof(FormattableString), result),
	};

	/// <summary>A void call that does nothing: what a hidden task that gives nothing leaves of the dynamic wait's null.</summary>
	static readonly MethodInfo KeepAlive = typeof(GC).GetMethod(nameof(GC.KeepAlive))!;

	/// <summary>The token a command's handler gets, if it takes one (<see cref="ScriptRun.CommandToken"/>).</summary>
	static readonly PropertyInfo CommandToken = typeof(ScriptRun).GetProperty(nameof(ScriptRun.CommandToken))!;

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
