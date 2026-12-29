using System.Reflection;
using System.Text;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;
using Binder = Reqq.Semantics.Binding.Binder;

namespace Reqq.Hosting;

/// <summary>What the call around the caret takes (<see cref="ReqqEngine.DescribeCall"/>). The parser says which call that is and which argument, the binder what it may be of.</summary>
static class CallDescriber
{
	/// <summary>The call the caret is in: its node, the place of the argument among the others, the name it is given (<c>name: value</c>), and how many there are.</summary>
	readonly record struct CallAt(SyntaxNode Node, int Argument, string? Name, int Count, bool IsClosed);

	public static ScriptCall? Describe(string source, int position, string path, ModuleResolver? modules, TypeScope scope, bool grantUses)
	{
		var at = Encoding.UTF8.GetByteCount(source.AsSpan(0, position));
		var tree = ProgramCache.Parse(source, path, modules, out _);
		if (tree.IsTooDeep || Find(tree, at) is not { } call)
			return null;
		if (call.IsClosed && Bound(tree, call) is { } known)
			return known;
		// An open bracket, of this call or around it, takes the lines below for arguments, and a procedure there is none then. So those the line leaves open are closed.
		if (Closed(source, tree, at) is not { } text)
			return call.IsClosed ? null : Bound(tree, call);
		tree = ProgramCache.Parse(text, path, modules, out _);
		return !tree.IsTooDeep && Find(tree, at) is { } closed ? Bound(tree, closed) : null;

		ScriptCall? Bound(ParseResult tree, CallAt call)
		{
			var view = new CallView(call.Node.Index);
			Binder.BindInterpreted(tree, scope, given: null, grantUses: grantUses, call: view);
			return Show(call, view);
		}
	}

	/// <summary>The same for an entry of a session, which is bound with what the entries before it defined below its own text.</summary>
	/// <param name="text">The entry.</param>
	/// <param name="caret">Where the caret is, in UTF-16 characters.</param>
	/// <param name="parse">Parses an entry.</param>
	/// <param name="close">Closes the brackets and blocks an entry has open at its end, so that they don't take in what is below it.</param>
	/// <param name="bind">Binds an entry with a view of its call.</param>
	public static ScriptCall? DescribeEntry(string text, int caret, Func<string, ParseResult> parse, Func<ParseResult, ParseResult> close, Action<ParseResult, CallView> bind)
	{
		var at = Encoding.UTF8.GetByteCount(text.AsSpan(0, caret));
		var tree = parse(text);
		if (tree.IsTooDeep || Find(tree, at) is null)
			return null;
		// Where a block lambda has no 'end' yet, a bracket after it hides it from what closes the entry. Without what is after the caret, there is no such bracket.
		return Bound(Closed(text, tree, at) ?? text) ?? Bound(text[..caret]);

		ScriptCall? Bound(string text)
		{
			var tree = close(parse(text));
			if (tree.IsTooDeep || Find(tree, at) is not { } call)
				return null;
			var view = new CallView(call.Node.Index);
			bind(tree, view);
			return Show(call, view);
		}
	}

	/// <summary>The innermost call whose arguments <paramref name="at"/>, in UTF-8 bytes, is among; null for none, and in the lines of a block lambda that is an argument, as those are code of their own.</summary>
	static CallAt? Find(ParseResult tree, int at)
	{
		CallAt? found = null;
		var innermost = -1;
		for (var n = 0; n < tree.Nodes.Length; n++)
		{
			if (tree.Nodes[n].Kind is not (NodeKind.Call or NodeKind.CallInstruction))
				continue;
			var node = new SyntaxNode(tree, n);
			var children = node.Children;
			if (children is not [{ IsMissing: false } callee, .. var rest])
				continue;
			int start;
			var isClosed = true;
			if (rest is [var open, .., var close] && open.Is(TokenKind.OpenParen))
			{
				start = open.Span.End;
				isClosed = close.Is(TokenKind.CloseParen);
				if (at < start || (isClosed ? at > close.Span.Start : IsPast(node, at)))
					continue;
				rest = rest[1..^1];
			}
			else
			{
				// 'call name a, b': up to its end, and in the blanks after it.
				start = callee.Span.End + 1;
				if (at < start || at > node.Span.End && tree.Source.ToString(TextSpan.FromBounds(node.Span.End, at)).AsSpan().ContainsAnyExcept(' ', '\t'))
					continue;
			}

			if (start <= innermost)
				continue;
			var commas = 0;
			var argument = 0;
			string? name = null;
			foreach (var child in rest)
			{
				if (child.Is(TokenKind.Comma))
				{
					commas++;
					if (child.Span.Start < at)
						(argument, name) = (commas, null);
				}
				else if (argument == commas && child.Kind == NodeKind.NamedArgument)
					name = child.Text;
			}

			innermost = start;
			found = new(node, argument, name, commas > 0 || rest.Any(child => !child.IsMissing) ? commas + 1 : 0, isClosed);
		}

		if (found is null)
			return null;
		for (var n = 0; n < tree.Nodes.Length; n++)
			if (tree.Nodes[n].Kind == NodeKind.Lambda && new SyntaxNode(tree, n) is var lambda && lambda.Span.Start >= innermost && lambda.Span.End > at
				&& Array.Find(lambda.Children, child => child.Is(Keyword.Do)) is { Tree: not null } block && block.Span.End <= at)
				return null;
		return found;
	}

	/// <summary>
	/// <paramref name="source"/> with the brackets put in that the parser misses around <paramref name="at"/>, in UTF-8 bytes; null when it misses none. Each goes where what
	/// it closes ends, but not below the caret's line, as an open bracket takes in the lines after it.
	/// </summary>
	static string? Closed(string source, ParseResult tree, int at)
	{
		var bytes = Encoding.UTF8.GetBytes(source);
		// The text of the modules comes after the script's, and is not looked at.
		var line = bytes.AsSpan(at).IndexOf((byte)'\n') is var next and >= 0 ? at + next : bytes.Length;
		var caret = at;
		var last = at;
		var before = TokenKind.EndOfClause;
		foreach (var token in tree.Lex.Tokens)
		{
			if (token.Start >= line)
				break;
			if (token.Kind is TokenKind.EndOfClause or TokenKind.EndOfFile)
				continue;
			// 'if f(1, | then': where an argument is still to come, the parser takes the 'then' for one.
			if (token.Start > at && last == at && token.Keyword != Keyword.None && before is TokenKind.OpenParen or TokenKind.OpenBracket or TokenKind.Comma)
				break;
			before = token.Kind;
			last = Math.Max(last, token.End);
			if (token.Start < at && at < token.End)
				caret = token.End;
		}

		var closers = new List<(int Place, string Text)>();
		// What is in a node comes before it, so of those that go to one place the inner bracket is first.
		for (var n = 0; n < tree.Nodes.Length; n++)
		{
			var node = new SyntaxNode(tree, n);
			if (tree.Nodes[n].Kind == NodeKind.Token || node.Children is not [.., { Kind: NodeKind.Token, IsMissing: true }] children)
				continue;
			var open = Array.FindLast(children, child => child.Is(TokenKind.OpenParen) || child.Is(TokenKind.OpenBracket));
			if (open.Tree is null || open.Span.Start >= at || IsPast(node, at))
				continue;
			closers.Add((Math.Max(caret, Math.Min(node.Span.End, last)), open.Is(TokenKind.OpenParen) ? ")" : "]"));
		}

		if (closers.Count == 0)
			return null;
		var text = new StringBuilder();
		var done = 0;
		foreach (var (place, closer) in closers.OrderBy(c => c.Place))
		{
			text.Append(Encoding.UTF8.GetString(bytes, done, place - done)).Append(closer);
			done = place;
		}

		return text.Append(Encoding.UTF8.GetString(bytes, done, bytes.Length - done)).ToString();
	}

	/// <summary>Whether something else is between the end of <paramref name="node"/>, which lacks its bracket, and <paramref name="at"/>: a token, so not a comment or a line break.</summary>
	static bool IsPast(SyntaxNode node, int at)
	{
		var end = node.Span.End;
		if (at <= end)
			return false;
		foreach (var token in node.Tree.Lex.Tokens)
		{
			if (token.Start >= at)
				break;
			if (token.Start >= end && !string.IsNullOrWhiteSpace(node.Tree.Source.ToString(TextSpan.FromBounds(token.Start, token.End))))
				return true;
		}

		return false;
	}

	static ScriptCall? Show(CallAt call, CallView view)
	{
		if (view.Procedure is { } procedure)
			return new([SignatureOf(procedure, call)], 0);

		var signatures = new List<ScriptSignature>();
		var chosen = -1;
		var roomy = -1;
		Add(view.Methods, isExtension: false);
		Add(view.Extensions, isExtension: true);
		return signatures.Count == 0 ? null : new(signatures, chosen >= 0 ? chosen : Math.Max(roomy, 0));

		void Add(IEnumerable<MethodBase> methods, bool isExtension)
		{
			foreach (var method in methods.OrderBy(m => m.GetParameters().Length))
			{
				var isChosen = view.Chosen is { } made && made.HasSameMetadataDefinitionAs(method);
				var parameters = method.GetParameters().AsSpan(isExtension ? 1 : 0);
				var isParams = parameters is [.., { ParameterType.IsArray: true } last] && last.IsDefined(typeof(ParamArrayAttribute));
				// The chosen one with the type arguments it was given.
				var signature = SignatureOf(isChosen ? view.Chosen! : method, isExtension, isParams, call);
				if (isChosen)
					chosen = signatures.Count;
				if (roomy < 0 && (parameters.Length >= call.Count || isParams) && (call.Count == 0 || signature.Current is not null))
					roomy = signatures.Count;
				signatures.Add(signature);
			}
		}
	}

	static ScriptSignature SignatureOf(ProcedureSymbol procedure, CallAt call)
	{
		var returns = procedure.ReturnType is { Kind: not (TypeKind.Void or TypeKind.Error) } type ? type.Name : null;
		if (procedure.IsAsync)
			returns = returns is null ? "Task" : $"Task of {returns}";
		return Write(procedure.Name, procedure.Parameters.Select(p => (p.Name, $"{p.Name} as {p.Type!.Name}{(p.Default is { Syntax: var value } ? $" = {value.Tree.Source.ToString(value.Span)}" : "")}")), returns, isParams: false, call);
	}

	static ScriptSignature SignatureOf(MethodBase method, bool isExtension, bool isParams, CallAt call)
	{
		var name = method.Name;
		if (method.IsConstructor)
			name = ReqqText.TypeName(method.DeclaringType);
		// A delegate goes by the name it is called by.
		else if (name == "Invoke" && typeof(Delegate).IsAssignableFrom(method.DeclaringType))
			name = call.Node.Children[0] switch
			{
				{ Kind: NodeKind.Name } callee => callee.Text,
				{ Kind: NodeKind.MemberAccess, Children: [.., var member] } => member.Text,
				_ => name,
			};
		var returns = method is MethodInfo { ReturnType: var type } && type != typeof(void) ? ReqqText.TypeName(type) : null;
		return Write(name, method.GetParameters().Skip(isExtension ? 1 : 0).Select(p => (p.Name ?? "", Completer.ParameterText(p))), returns, isParams, call);
	}

	static ScriptSignature Write(string name, IEnumerable<(string Name, string Text)> parameters, string? returns, bool isParams, CallAt call)
	{
		var text = new StringBuilder(name).Append('(');
		var places = new List<ScriptParameter>();
		foreach (var parameter in parameters)
		{
			if (places.Count > 0)
				text.Append(", ");
			places.Add(new(parameter.Name, text.Length, parameter.Text.Length));
			text.Append(parameter.Text);
		}

		text.Append(')');
		if (returns is not null)
			text.Append(" as ").Append(returns);
		// What is left over goes to a parameter array.
		var current = call.Name is { } named ? places.FindIndex(p => p.Name == named) : isParams ? Math.Min(call.Argument, places.Count - 1) : call.Argument;
		return new(text.ToString(), places, current >= 0 && current < places.Count ? current : null);
	}
}
