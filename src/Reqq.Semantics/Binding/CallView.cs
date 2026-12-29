using System.Reflection;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// What one call of a program may be of, for an editor's help with its arguments (language design §13, <i>Editors</i>). Whoever asks makes one, and the
/// binder fills it as it comes to the call (<see cref="Binder.BindInterpreted"/>), before it looks at the arguments: a call that is still being written has it too.
/// </summary>
/// <remarks>The binder comes to a call in a lambda once per overload that could take the lambda. The last time that it found anything to call counts.</remarks>
/// <param name="call">The index of the call's node.</param>
public sealed class CallView(int call)
{
	/// <summary>The procedure it calls; null when it calls none, or nothing that is known.</summary>
	public ProcedureSymbol? Procedure { get; private set; }

	/// <summary>The methods or constructors it may be of. A delegate's is its <c>Invoke</c>.</summary>
	public IReadOnlyList<MethodBase> Methods { get; private set; } = [];

	/// <summary>The extension methods it may be of, whose first parameter is what is left of the dot.</summary>
	public IReadOnlyList<MethodInfo> Extensions { get; private set; } = [];

	/// <summary>The one of them that takes the arguments, a generic one with its type arguments; null while none does.</summary>
	public MethodBase? Chosen { get; private set; }

	internal bool Asks(SyntaxNode node) => node.Index == call;

	internal void Offers(ProcedureSymbol procedure) => (Procedure, Methods, Extensions, Chosen) = (procedure, [], [], null);

	internal void Offers(IReadOnlyList<MethodBase> methods, IReadOnlyList<MethodInfo> extensions) => (Procedure, Methods, Extensions, Chosen) = (null, methods, extensions, null);

	internal void Chose(MethodBase method) => Chosen = method;
}
