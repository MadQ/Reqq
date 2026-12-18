using System.Collections.Immutable;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>How a moved loop's compiled code got out of it to somewhere outside it (<see cref="LoopExit"/>).</summary>
public enum LoopExitKind : byte
{
	/// <summary>A <c>leave</c> of a loop around it.</summary>
	Leave,

	/// <summary>An <c>iterate</c> of a loop around it.</summary>
	Iterate,

	/// <summary>A <c>jump</c> to a label outside it.</summary>
	Jump,
}

/// <summary>A way out of a loop to somewhere outside it: a loop around it (<see cref="LoopSymbol"/>) or a label (<see cref="LabelSymbol"/>).</summary>
public readonly record struct LoopExit(LoopExitKind Kind, Symbol Target);

/// <summary>
/// A loop that an interpreted run can move to the IL tier at a pass (language design §11, <i>Tiering</i>, slice 3): its
/// compiled code takes the variables of the frame it is in, runs the rest of the loop, and gives them back, with how it
/// ended. Its number is its place in <see cref="BoundProgram.Loops"/>, which both tiers read, so they agree on it.
/// </summary>
/// <param name="Index">Its place in <see cref="BoundProgram.Loops"/>.</param>
/// <param name="Loop">The loop.</param>
/// <param name="Owner">The procedure it is in; null for the top level.</param>
/// <param name="Exits">
/// Where a <c>leave</c>, <c>iterate</c> or <c>jump</c> in it goes outside it, each once, in the order they come. A <c>return</c>
/// and an <c>exit</c> need no entry: every loop can return, and an <c>exit</c> throws.
/// </param>
public sealed record MovableLoop(int Index, BoundLoop Loop, ProcedureSymbol? Owner, ImmutableArray<LoopExit> Exits)
{
	/// <summary>
	/// The variables of the frame the loop is in that compiled code holds as locals: taken from their slots when the loop moves
	/// and given back when it ends, every one of them, as the frame's code from then on is the loop's. Not those in cells: the
	/// top level's are the compiled script's fields, which it took over when the run moved.
	/// </summary>
	public IEnumerable<VariableSymbol> FrameVariables(BoundProgram program) =>
		(Owner is null ? program.Variables : (IEnumerable<VariableSymbol>)Owner.Variables).Where(v => !v.IsCaptured);
}

/// <summary>
/// Finds the loops that can move (<see cref="MovableLoop"/>): every <see cref="BoundLoop"/> of the top level or of a procedure,
/// except those IL cannot enter or compiled code cannot take over.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Not one inside a <c>try</c>, <c>catch</c>, <c>finally</c> or <c>do using</c>: IL cannot branch into a <c>try</c> block.</item>
/// <item>Not one inside a <c>do over</c>, nor the <c>do over</c> itself: its enumerator lives in the interpreter.</item>
/// <item>Not one in a lambda's body, which stays interpreted (the bodies of lambdas are in expressions, which this does not walk).</item>
/// <item>
/// Not one in a procedure some of whose variables lambdas capture: the interpreter keeps those in cells of its own kind,
/// which compiled code cannot take over. Its next call is compiled once the run has moved (slice 2).
/// </item>
/// </list>
/// Such a loop waits for a loop around it that can move, or the next call.
/// </remarks>
static class MovableLoops
{
	public static ImmutableArray<MovableLoop> Find(BoundBlock main, ImmutableArray<ProcedureSymbol> procedures)
	{
		var found = new List<MovableLoop>();
		new Finder(null, found).Walk(main);
		foreach (var procedure in procedures)
			if (!procedure.Variables.Any(v => v.IsCaptured))
				new Finder(procedure, found).Walk(procedure.Body);
		return [.. found];
	}

	sealed class Finder(ProcedureSymbol? owner, List<MovableLoop> found)
	{
		/// <summary>How many <c>try</c>s and <c>do over</c>s are around the statement being walked.</summary>
		int blocked;

		public void Walk(BoundStatement statement)
		{
			switch (statement)
			{
				case BoundBlock block:
					foreach (var inner in block.Statements)
						Walk(inner);
					break;
				case BoundIf branch:
					Walk(branch.Then);
					if (branch.Else is { } otherwise)
						Walk(otherwise);
					break;
				case BoundSelect select:
					foreach (var when in select.Cases)
						Walk(when.Body);
					if (select.Otherwise is { } rest)
						Walk(rest);
					break;
				case BoundLoop loop:
					if (blocked == 0)
						found.Add(new(found.Count, loop, owner, ExitsOf(loop)));
					Walk(loop.Body);
					break;
				case BoundForEach forEach:
					blocked++;
					Walk(forEach.Body);
					blocked--;
					break;
				case BoundTryFinally tried:
					blocked++;
					Walk(tried.Body);
					Walk(tried.Finally);
					blocked--;
					break;
				case BoundTryCatch tried:
					blocked++;
					Walk(tried.Body);
					foreach (var handler in tried.Catches)
						Walk(handler.Body);
					blocked--;
					break;
			}
		}
	}

	/// <summary>Where the branches in <paramref name="loop"/> go outside it: the loops and labels they name that are not in it.</summary>
	static ImmutableArray<LoopExit> ExitsOf(BoundLoop loop)
	{
		var inside = new HashSet<Symbol> { loop.Loop };
		var branches = new List<LoopExit>();
		Collect(loop.Body);
		var exits = ImmutableArray.CreateBuilder<LoopExit>();
		foreach (var branch in branches)
			if (!inside.Contains(branch.Target) && !exits.Contains(branch))
				exits.Add(branch);
		return exits.ToImmutable();

		void Collect(BoundStatement statement)
		{
			switch (statement)
			{
				case BoundBlock block:
					foreach (var inner in block.Statements)
						Collect(inner);
					break;
				case BoundIf branch:
					Collect(branch.Then);
					if (branch.Else is { } otherwise)
						Collect(otherwise);
					break;
				case BoundSelect select:
					foreach (var when in select.Cases)
						Collect(when.Body);
					if (select.Otherwise is { } rest)
						Collect(rest);
					break;
				case BoundLoop inner:
					inside.Add(inner.Loop);
					Collect(inner.Body);
					break;
				case BoundForEach inner:
					inside.Add(inner.Loop);
					Collect(inner.Body);
					break;
				case BoundTryFinally tried:
					Collect(tried.Body);
					Collect(tried.Finally);
					break;
				case BoundTryCatch tried:
					Collect(tried.Body);
					foreach (var handler in tried.Catches)
						Collect(handler.Body);
					break;
				case BoundLabelStatement label:
					inside.Add(label.Label);
					break;
				case BoundLeave leave:
					branches.Add(new(LoopExitKind.Leave, leave.Loop));
					break;
				case BoundIterate iterate:
					branches.Add(new(LoopExitKind.Iterate, iterate.Loop));
					break;
				case BoundJump jump:
					branches.Add(new(LoopExitKind.Jump, jump.Label));
					break;
			}
		}
	}
}
