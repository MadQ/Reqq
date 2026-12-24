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
/// ended. Its number is its place in <see cref="BoundProgram.Loops"/>, or for a loop of a lambda the one
/// <see cref="BoundProgram.Movable"/> gave it: both tiers read it there, so they agree on it.
/// </summary>
/// <param name="Index">Its number in the program.</param>
/// <param name="Loop">The loop: a <see cref="BoundLoop"/>, or a <see cref="BoundForEach"/> over an array or a string (slice 3b).</param>
/// <param name="Owner">The procedure or lambda it is in; null for the top level.</param>
/// <param name="Exits">
/// Where a <c>leave</c>, <c>iterate</c> or <c>jump</c> in it goes outside it, each once, in the order they come. A <c>return</c>
/// and an <c>exit</c> need no entry: every loop can return, and an <c>exit</c> throws.
/// </param>
public sealed record MovableLoop(int Index, BoundStatement Loop, ProcedureSymbol? Owner, ImmutableArray<LoopExit> Exits)
{
	/// <summary>The loop's symbol, which its <c>leave</c>s and <c>iterate</c>s name.</summary>
	public LoopSymbol Symbol => SymbolOf(Loop);

	/// <summary>
	/// The variables of the procedure or lambda the loop is in that lambdas share, which live in cells of the IL tier's kind when the
	/// program may move (slice 3b): compiled code takes each cell from its slot as it is, so a lambda made before the move and
	/// the moved loop share the variable. None at the top level, whose cells are the compiled script's fields. The cells a lambda
	/// was made with (<see cref="LambdaSymbol.Captures"/>) are not among them: they are in its frame's last slot.
	/// </summary>
	public IEnumerable<VariableSymbol> Cells => Owner is null ? [] : Owner.Variables.Where(v => v.IsCaptured);

	/// <summary>How many slots of the interpreter's stack the frame it is in takes: a lambda's has one after its variables, for the cells it was made with. 0 at the top level.</summary>
	public int FrameSize => Owner is null ? 0 : Owner.Variables.Count + (Owner is LambdaSymbol ? 1 : 0);

	internal static LoopSymbol SymbolOf(BoundStatement loop) => loop switch
	{
		BoundLoop l => l.Loop,
		BoundForEach f => f.Loop,
		_ => throw new ArgumentException($"{loop.GetType().Name} is not a loop.", nameof(loop)),
	};

	/// <summary>
	/// The variables of the frame the loop is in that compiled code holds as locals: taken from their slots when the loop moves
	/// and given back when it ends, every one of them, as the frame's code from then on is the loop's. Not those in cells: the
	/// top level's are the compiled script's fields, which it took over when the run moved.
	/// </summary>
	public IEnumerable<VariableSymbol> FrameVariables(BoundProgram program) =>
		(Owner is null ? program.Variables : (IEnumerable<VariableSymbol>)Owner.Variables).Where(v => !v.IsCaptured);
}

/// <summary>
/// What a run that moves to the IL tier knows a lambda by (<see cref="BoundProgram.Movable"/>): its number, by which it asks for the
/// compiled code of one the interpreter made, and its loops that can move.
/// </summary>
public sealed record MovableLambda(int Index, ImmutableArray<MovableLoop> Loops);

/// <summary>
/// Finds the loops that can move (<see cref="MovableLoop"/>): every <see cref="BoundLoop"/> of the top level, of a procedure or of a lambda,
/// and every <c>do over</c> an array or a string (whose walk the binder keeps in variables, <see cref="BoundForEach.Items"/>),
/// except those IL cannot enter or compiled code cannot take over.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Not one inside a <c>try</c>, <c>catch</c>, <c>finally</c> or <c>do using</c>: IL cannot branch into a <c>try</c> block.</item>
/// <item>
/// Not a <c>do over</c> that an enumerator walks (a list, a <c>dynamic</c> value), nor one inside it: the enumerator lives in the
/// interpreter, and walking on by index would lose its check that the collection was not changed.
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
			new Finder(procedure, found).Walk(procedure.Body);
		return [.. found];
	}

	/// <summary>The loops in the body of <paramref name="lambda"/>, numbered from <paramref name="first"/>; not those of the lambdas in it.</summary>
	public static ImmutableArray<MovableLoop> Find(LambdaSymbol lambda, int first)
	{
		var found = new List<MovableLoop>();
		new Finder(lambda, found, first).Walk(lambda.Body);
		return [.. found];
	}

	sealed class Finder(ProcedureSymbol? owner, List<MovableLoop> found, int first = 0)
	{
		/// <summary>How many <c>try</c>s and enumerated <c>do over</c>s are around the statement being walked.</summary>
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
						found.Add(new(first + found.Count, loop, owner, ExitsOf(loop, loop.Body)));
					Walk(loop.Body);
					break;
				case BoundForEach { Items: not null } walk:
					if (blocked == 0)
						found.Add(new(first + found.Count, walk, owner, ExitsOf(walk, walk.Body)));
					Walk(walk.Body);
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

	/// <summary>
	/// Where the branches in <paramref name="body"/> go outside it: the loops and labels they name that are not in it. The IL
	/// tier's <c>finally</c> that awaits runs after its block, so these go through it there.
	/// </summary>
	public static ImmutableArray<LoopExit> ExitsOf(BoundStatement body) => ExitsOf(null, body);

	/// <summary>Where the branches in <paramref name="loop"/> go outside it: the loops and labels they name that are not in it.</summary>
	static ImmutableArray<LoopExit> ExitsOf(BoundStatement? loop, BoundStatement body)
	{
		var inside = new HashSet<Symbol>();
		if (loop is not null)
			inside.Add(MovableLoop.SymbolOf(loop));
		var branches = new List<LoopExit>();
		Collect(body);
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
