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
		if (Closed(source, tree, position, at) is not { } text)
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
				if (at < start || isClosed && at > close.Span.Start)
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
	/// <paramref name="source"/> with the brackets closed that are open at the caret and that its line doesn't close, in its clause and, in an interpolated string, in its
	/// hole; null when there are none.
	/// </summary>
	static string? Closed(string source, ParseResult tree, int position, int at)
	{
		const char hole = '}';
		var line = source.IndexOf('\n', position) is var next and >= 0 ? Encoding.UTF8.GetByteCount(source.AsSpan(0, next)) : int.MaxValue;
		var open = new Stack<char>();
		// Those open at the caret that still are, once it is passed, and where to close them: after the last of them that was closed, else after the word the caret is in.
		var left = -1;
		var word = position;
		while (word < source.Length && (char.IsLetterOrDigit(source[word]) || source[word] == '_' || char.IsSurrogate(source[word])))
			word++;
		var place = Encoding.UTF8.GetByteCount(source.AsSpan(0, word));
		var isPastHole = false;
		var closers = new List<(int Place, string Text)>();
		foreach (var token in tree.Lex.Tokens)
		{
			if (token.Start >= at && left < 0)
				left = open.Count;
			if (token.Start >= line)
				break;
			switch (token.Kind)
			{
				case TokenKind.OpenParen:
					open.Push(')');
					break;
				case TokenKind.OpenBracket:
					open.Push(']');
					break;
				case TokenKind.InterpolationStart:
					open.Push(hole);
					break;
				case TokenKind.CloseParen or TokenKind.CloseBracket when open.TryPeek(out var bracket) && bracket != hole:
					open.Pop();
					if (open.Count < left)
						(left, place) = (open.Count, token.End);
					break;
				case TokenKind.InterpolationEnd:
					// Only at the end of a hole the caret is in, not of one that starts after it.
					if (open.SkipWhile(bracket => bracket != hole).Count() <= left)
						CloseLeft();
					while (open.TryPop(out var bracket) && bracket != hole) { }
					if (open.Count < left)
						(left, isPastHole) = (open.Count, true);
					break;
				// What is open around the string the caret is in is closed after the string.
				case TokenKind.InterpolatedStringEnd when isPastHole && open.Count == left:
					place = token.End;
					break;
				case TokenKind.EndOfClause when left < 0:
					open.Clear();
					break;
			}
		}

		CloseLeft();
		if (closers.Count == 0)
			return null;
		var bytes = Encoding.UTF8.GetBytes(source);
		foreach (var (start, text) in Enumerable.Reverse(closers))
			source = source.Insert(Encoding.UTF8.GetCharCount(bytes, 0, start), text);
		return source;

		// Closes those of the caret's that are open, up to the hole they are in.
		void CloseLeft()
		{
			var text = left < 0 ? "" : string.Concat(open.Skip(open.Count - left).TakeWhile(bracket => bracket != hole));
			if (text.Length > 0)
				closers.Add((place, text));
		}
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
