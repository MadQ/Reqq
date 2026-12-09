using System.Collections.Immutable;
using Reqq.Semantics.Binding;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Symbols;

/// <summary>Where a variable lives.</summary>
public enum VariableKind : byte
{
	/// <summary>A variable of the script's top level.</summary>
	TopLevel,

	/// <summary>A variable of a procedure.</summary>
	Local,

	/// <summary>A parameter of a procedure.</summary>
	Parameter,

	/// <summary>A variable the binder made up, such as a loop's limit, evaluated once.</summary>
	Temporary,
}

/// <summary>Something the binder named: a variable, a procedure, a loop, a label.</summary>
public abstract class Symbol(string name)
{
	/// <summary>The name, as written.</summary>
	public string Name { get; } = name;

	/// <inheritdoc/>
	public override string ToString() => Name;
}

/// <summary>A variable: a top-level variable, a local, a parameter or a temporary.</summary>
public class VariableSymbol : Symbol
{
	internal VariableSymbol(string name, TypeSymbol? type, VariableKind kind, ProcedureSymbol? owner, int slot)
		: base(name)
	{
		Type = type;
		Kind = kind;
		Owner = owner;
		Slot = slot;
	}

	/// <summary>
	/// The type. <see langword="null"/> only while binding, for a variable a procedure exposes
	/// before anything has assigned it; once binding is done every variable has a type.
	/// </summary>
	public TypeSymbol? Type { get; internal set; }

	/// <summary>Where it lives.</summary>
	public VariableKind Kind { get; }

	/// <summary>The procedure it belongs to; <see langword="null"/> for the top level.</summary>
	public ProcedureSymbol? Owner { get; }

	/// <summary>
	/// Its index among the variables of its owner (the top level, or a procedure), in the order
	/// they were declared: a slot number for the tiers.
	/// </summary>
	public int Slot { get; }

	/// <summary>
	/// Whether a procedure exposes it, so it must live where both the top level and that procedure
	/// reach it, not in a top-level slot (§7: shared storage, not a copy).
	/// </summary>
	public bool IsHoisted { get; internal set; }
}

/// <summary>A parameter of a procedure.</summary>
public sealed class ParameterSymbol : VariableSymbol
{
	internal ParameterSymbol(string name, TypeSymbol type, ProcedureSymbol owner, int slot, BoundLiteral? defaultValue)
		: base(name, type, VariableKind.Parameter, owner, slot) => Default = defaultValue;

	/// <summary>The value a call that leaves the parameter out passes; <see langword="null"/> for a required parameter.</summary>
	public BoundLiteral? Default { get; }
}

/// <summary>A procedure: <c>procedure name(parameters) … end</c>.</summary>
public sealed class ProcedureSymbol : Symbol
{
	internal ProcedureSymbol(string name, SyntaxNode declaration)
		: base(name) => Declaration = declaration;

	/// <summary>The <see cref="NodeKind.Procedure"/> node.</summary>
	public SyntaxNode Declaration { get; }

	/// <summary>The parameters, in order.</summary>
	public ImmutableArray<ParameterSymbol> Parameters { get; internal set; } = [];

	/// <summary>
	/// What it returns: the type written after its parameters, or the type its first
	/// <c>return value</c> gives it, or <see cref="TypeSymbol.Void"/>. <see langword="null"/> only
	/// while binding, before that is known.
	/// </summary>
	public TypeSymbol? ReturnType { get; internal set; }

	/// <summary>Whether the return type was written rather than inferred.</summary>
	public bool HasDeclaredReturnType { get; internal set; }

	/// <summary>The body.</summary>
	public BoundBlock Body { get; internal set; } = BoundBlock.Empty;

	/// <summary>Every variable of the procedure, parameters first, in slot order. Exposed top-level variables are not among them.</summary>
	public List<VariableSymbol> Variables { get; } = [];

	/// <summary>The top-level variables it exposes.</summary>
	public List<VariableSymbol> Exposed { get; } = [];

	/// <summary>The smallest number of arguments a call passes.</summary>
	public int RequiredParameters
	{
		get
		{
			var n = 0;
			foreach (var p in Parameters)
				if (p.Default is null)
					n++;
			return n;
		}
	}
}

/// <summary>
/// A loop, the target of <c>leave</c> and <c>iterate</c>. A loop can be named by a label in front
/// of its <c>do</c> and by its control variable.
/// </summary>
public sealed class LoopSymbol(string? label, string? controlVariable) : Symbol(label ?? controlVariable ?? "loop")
{
	/// <summary>The label in front of the <c>do</c>, if any.</summary>
	public string? Label { get; } = label;

	/// <summary>The control variable's name (<c>do i = …</c>, <c>do x over …</c>), if any.</summary>
	public string? ControlVariable { get; } = controlVariable;

	/// <summary>Whether <paramref name="name"/> names the loop.</summary>
	public bool IsNamed(string name) => name == Label || name == ControlVariable;
}

/// <summary>A label, the target of <c>jump</c>.</summary>
public sealed class LabelSymbol(string name) : Symbol(name)
{
	/// <summary>Whether a <c>do</c> or <c>select</c> follows the label, so it names that block.</summary>
	public bool NamesBlock { get; internal set; }
}
