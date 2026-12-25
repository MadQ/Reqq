using System.Collections.Immutable;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>
/// A variable an <c>interpret</c> gives its code (language design §9): its name, its type, and whether
/// the code may assign it (<c>expose</c>) or only read it (<c>using</c>). A REPL session gives an entry the
/// variables earlier entries kept the same way (§13), one declared <c>readonly</c> with <paramref name="IsDeclaredReadOnly"/>, and
/// one that no entry declared with a type with <paramref name="MayChangeType"/>.
/// </summary>
public readonly record struct GivenVariable(string Name, TypeSymbol Type, bool Writable, bool IsDeclaredReadOnly = false, bool MayChangeType = false);

/// <summary>
/// The variables an <c>interpret</c>'s <c>expose</c> and <c>using</c> lists give its code, in the order
/// the lists name them (language design §9): what the code is bound with, so code compiled for one list
/// is never run with another.
/// </summary>
/// <remarks>
/// Equal when they name the same variables, of the same types, assignable alike, in the same order:
/// code bound for one is bound for the other, so two <c>interpret</c>s of the same text with such lists
/// share one compiled program. Types compare by reference, as <see cref="TypeSymbol"/>s are one per type.
/// </remarks>
public sealed class GivenVariables(ImmutableArray<GivenVariable> variables) : IEquatable<GivenVariables>
{
	/// <summary>The variables, in the order the lists name them: the order of the cells the code gets.</summary>
	public ImmutableArray<GivenVariable> Variables { get; } = variables;

	/// <inheritdoc/>
	public bool Equals(GivenVariables? other) => other is not null && Variables.AsSpan().SequenceEqual(other.Variables.AsSpan());

	/// <inheritdoc/>
	public override bool Equals(object? obj) => Equals(obj as GivenVariables);

	/// <inheritdoc/>
	public override int GetHashCode()
	{
		var hash = new HashCode();
		foreach (var variable in Variables)
			hash.Add(variable);
		return hash.ToHashCode();
	}
}

/// <summary>What an <c>interpret</c> gives its code (language design §9), by <see cref="BoundInterpret.List"/>.</summary>
/// <param name="Given">The variables its <c>expose</c> and <c>using</c> lists give the code; null for none.</param>
/// <param name="From">The file the <c>interpret</c> is in, which the code's <c>requires</c> count from (§7, <i>Modules</i>): a module's path, or the program's own.</param>
/// <param name="IsPause">
/// Whether it is a <see cref="BoundPause"/>, whose code is a line typed at a pause: bound with no trace of its own
/// (<see cref="TraceBinding.Untraced"/>), as Rexx does not trace what is typed at a pause.
/// </param>
/// <param name="FromName">
/// <paramref name="From"/>'s name as a trace shows a module's (<see cref="Reqq.Syntax.Parsing.ParseResult.ModuleName"/>), empty for
/// the program's own file: the code's modules are named from it, so from the script's folder too.
/// </param>
public sealed record InterpretSite(GivenVariables? Given, string From, bool IsPause = false, string FromName = "");
