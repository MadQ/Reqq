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
	/// Whether a procedure exposes it, or a lambda of the top level uses it, so it must live where
	/// both the top level and that procedure or lambda reach it, not in a top-level slot (§7: shared
	/// storage, not a copy).
	/// </summary>
	public bool IsHoisted { get; internal set; }

	/// <summary>
	/// Whether it lives in a cell, shared with code that runs apart from its owner: a variable of a
	/// procedure or of a lambda that a lambda written in its owner uses (.NET interop §2, <i>Lambdas
	/// and delegates</i>), or any variable an <c>interpret</c> lists (language design §9). Its owner
	/// makes the cell when it starts; a top-level variable's is in its slot or field, which it is
	/// <see cref="IsHoisted"/> to. A lambda's use alone does not put a top-level variable in a cell:
	/// hoisting it is enough.
	/// </summary>
	public bool IsCaptured { get; internal set; }

	/// <summary>The cell a captured variable lives in, on the IL tier and in an interpreted run that may move to it: <see cref="VariableCell{T}"/> of its <see cref="TypeSymbol.StorageType"/>.</summary>
	public Type CellType => typeof(VariableCell<>).MakeGenericType(Type!.StorageType);

	/// <summary>
	/// Whether the script may not assign it: the variable of a <c>do using</c> header, which holds
	/// what the block disposes (.NET interop §2, <i>Disposing: do using</i>), one an
	/// <c>interpret</c> gives its code with <c>using</c> (<see cref="IsGiven"/>), or one declared
	/// <c>readonly</c> (<see cref="IsDeclaredReadOnly"/>).
	/// </summary>
	public bool IsReadOnly { get; internal set; }

	/// <summary>
	/// Whether it is declared <c>readonly Name = value</c> (language design §4, <i>Read-only variables</i>): only
	/// that declaration sets it, wherever the variable is seen, through <c>expose</c> or in a later REPL entry.
	/// </summary>
	public bool IsDeclaredReadOnly { get; internal set; }

	/// <summary>
	/// Whether it is a variable of an <c>interpret</c>'s code that the <c>interpret</c> gives it
	/// (language design §9): a top-level variable of the code whose cell is the one the run that
	/// interprets it hands over, so the code and that run share it. It starts with no default of its own.
	/// </summary>
	public bool IsGiven { get; internal set; }

	/// <summary>
	/// Whether it is a REPL session's variable that no entry declared with a type: a later entry's assignment may give it a
	/// value of another type, which makes a new variable (<see cref="Replaces"/>; language design §13).
	/// </summary>
	public bool MayChangeType { get; internal set; }

	/// <summary>
	/// Whether a REPL entry makes it in place of a session variable of its name, of another type (language design §13). An entry
	/// that never assigns it, as one that fails first, leaves the session the variable it had.
	/// </summary>
	public bool Replaces { get; internal set; }
}

/// <summary>A parameter of a procedure.</summary>
public sealed class ParameterSymbol : VariableSymbol
{
	internal ParameterSymbol(string name, TypeSymbol type, ProcedureSymbol owner, int slot, BoundLiteral? defaultValue)
		: base(name, type, VariableKind.Parameter, owner, slot) => Default = defaultValue;

	/// <summary>The value a call that leaves the parameter out passes; <see langword="null"/> for a required parameter.</summary>
	public BoundLiteral? Default { get; }
}

/// <summary>
/// A constant: <c>constant Name [as Type] = value</c> (language design §4, <i>Constants</i>). It has no
/// storage: each use is its value, folded where it stands, so neither tier sees it. One of the script's
/// top level is seen by every procedure and lambda; one of a procedure by that procedure.
/// </summary>
public sealed class ConstantSymbol : Symbol
{
	internal ConstantSymbol(string name, TypeSymbol type, object? value, SyntaxNode declaration, ProcedureSymbol? owner)
		: base(name)
	{
		Type = type;
		Value = value;
		Declaration = declaration;
		Owner = owner;
	}

	/// <summary>The type: the one written after <c>as</c>, or the value's. <see cref="TypeSymbol.Error"/> after an error in the declaration.</summary>
	public TypeSymbol Type { get; }

	/// <summary>The value, of <see cref="Type"/>, as a <see cref="BoundLiteral"/> holds one.</summary>
	public object? Value { get; }

	/// <summary>The <see cref="NodeKind.Constant"/> node.</summary>
	public SyntaxNode Declaration { get; }

	/// <summary>The procedure it belongs to; <see langword="null"/> for the script's top level.</summary>
	public ProcedureSymbol? Owner { get; }
}

/// <summary>A procedure: <c>procedure name(parameters) … end</c>. A lambda is one too (<see cref="LambdaSymbol"/>).</summary>
public class ProcedureSymbol : Symbol
{
	internal ProcedureSymbol(string name, SyntaxNode declaration)
		: base(name) => Declaration = declaration;

	/// <summary>The <see cref="NodeKind.Procedure"/> node, or a lambda's <see cref="NodeKind.Lambda"/> node.</summary>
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

	/// <summary>
	/// Whether it is an <c>async procedure</c> (.NET interop §3, slice 5b): a call starts its body and gives a <c>Task</c> of
	/// <see cref="ReturnType"/>, which stays what its <c>return</c> gives; for a nested one see <see cref="LambdaSymbol.AsyncBody"/>.
	/// </summary>
	public bool IsAsync { get; internal set; }

	/// <summary>The body.</summary>
	public BoundBlock Body { get; internal set; } = BoundBlock.Empty;

	/// <summary>
	/// Whether its body may change the trace setting (language design §7, <i>Tracing</i>): it has a <c>trace</c>, or an
	/// <c>interpret</c>, whose code shares the run's setting. In a program that traces, such a body always runs traced
	/// and gives its caller's setting back; any other is compiled a second time without tracing, which it runs while
	/// the setting is off, as nothing in it can change it.
	/// </summary>
	public bool SetsTrace { get; internal set; }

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
/// A lambda bound to one delegate type (.NET interop §2, <i>Lambdas and delegates</i>): a
/// procedure with no name, whose body may use the variables of the body it is written in.
/// </summary>
public sealed class LambdaSymbol : ProcedureSymbol
{
	internal LambdaSymbol(SyntaxNode declaration, ProcedureSymbol? enclosing, string name = "lambda")
		: base(name, declaration) => Enclosing = enclosing;

	/// <summary>The procedure or lambda it is written in; <see langword="null"/> for the top level.</summary>
	public ProcedureSymbol? Enclosing { get; }

	/// <summary>
	/// For a nested procedure, which is lowered to a lambda (language design §7, <i>Nested procedures</i>): the hidden
	/// variable of the procedure around it that holds its delegate, made when that procedure starts. A call of it is a
	/// call of that delegate. <see langword="null"/> for a lambda.
	/// </summary>
	public VariableSymbol? Holder { get; internal init; }

	/// <summary>
	/// For an async nested procedure, the lambda of no parameters that is its body, which this one, the lambda its
	/// <see cref="Holder"/> holds, starts and returns as a task. The body's <see cref="ProcedureSymbol.ReturnType"/> is what the
	/// procedure's <c>return</c> gives; this one's is the <c>Task</c> of it. <see langword="null"/> for any other.
	/// </summary>
	internal LambdaSymbol? AsyncBody { get; init; }

	/// <summary>The delegate type it makes.</summary>
	public TypeSymbol DelegateType { get; internal set; } = TypeSymbol.Error;

	/// <summary>
	/// The variables of the procedures and lambdas around it that it uses, its nested lambdas'
	/// included, in the order it first used them: a lambda's value carries their cells, in this
	/// order. Top-level variables are not among them: they are <see cref="VariableSymbol.IsHoisted"/>.
	/// </summary>
	public List<VariableSymbol> Captures { get; } = [];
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
