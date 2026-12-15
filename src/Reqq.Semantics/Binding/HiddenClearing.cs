using System.Runtime.InteropServices;

namespace Reqq.Semantics.Binding;

/// <summary>What a statement is, as far as clearing what it used goes (<see cref="HiddenClearing{T}"/>).</summary>
public enum ClearingShape : byte
{
	/// <summary>Clears what it used itself.</summary>
	Ordinary,

	/// <summary>A loop: also clears what a statement inside it used, when a branch could skip that statement's own clearing.</summary>
	Loop,

	/// <summary>A <c>try</c>: also clears everything the statements inside it used, since any of them can throw.</summary>
	Try,
}

/// <summary>
/// The rule by which hidden storage is cleared when the statement that used it is done (language design
/// §11): the binder's hidden variables (#11) and the IL tier's own locals (#13), so the two keep one rule.
/// The user enters each statement, records what it uses, records each <c>leave</c>, <c>iterate</c> and
/// <c>jump</c>, and on leaving the statement clears what <see cref="Exit"/> gives back, after the
/// statement's own code.
/// </summary>
/// <remarks>
/// <para>
/// A statement clears what was used at its own level. What a statement inside it used was cleared by
/// that statement, unless control left it another way: a branch, or an error. A <c>try</c> clears it
/// all again, since any statement can throw. A loop clears again only what was used in a statement that
/// a branch leaves (an unsettled one): the ones nothing leaves were cleared on every path that gets out
/// of them but an error, so clearing them again would only cost code.
/// </para>
/// <para>
/// An error is that one other way out, and a <c>try</c> that catches it clears it all. But a branch out
/// of its <c>catch</c> skips the <c>try</c>'s clearing too, so a <c>try</c> that a branch leaves leaves
/// everything inside it unsettled, whatever the statements inside said: the loop the branch goes to, or
/// the one around a <c>jump</c>, clears it.
/// </para>
/// <para>
/// A <c>leave</c> or <c>iterate</c> of a loop is resolved by that loop, whose clearing runs after the
/// loop is done either way. A <c>jump</c> is never resolved: what it skips stays unsettled for every
/// loop around it, as it was before this was tracked.
/// </para>
/// </remarks>
public sealed class HiddenClearing<T> where T : class
{
	readonly List<(T Item, int Depth, bool Settled)> used = [];
	readonly List<object> escapes = [];
	readonly List<T> toClear = [];
	readonly HashSet<T> seen = [];
	int depth;

	/// <summary>Where a statement began: what had been used, and how many branches were open.</summary>
	public readonly record struct Start(int Used, int Escapes);

	/// <summary>Begins a statement; pass the result to <see cref="Exit"/> when its code is done.</summary>
	public Start Enter()
	{
		depth++;
		return new(used.Count, escapes.Count);
	}

	/// <summary>Records that the statement being entered uses <paramref name="item"/>; nothing outside any statement is recorded.</summary>
	public void Use(T item)
	{
		if (depth > 0)
			used.Add((item, depth, false));
	}

	/// <summary>Records a branch to <paramref name="target"/>: a <c>leave</c> or <c>iterate</c>'s loop, or a <c>jump</c>'s label.</summary>
	public void Branch(object target) => escapes.Add(target);

	/// <summary>
	/// Ends the statement begun at <paramref name="start"/> and gives back what to clear after it, each
	/// once: nothing when it <paramref name="endsFlow"/> (<c>return</c>, <c>leave</c>, <c>raise</c>, or a
	/// loop or <c>try</c> that no way out of falls through), since nothing after it runs. A loop or a
	/// <c>try</c> keeps its shape even then, for what it settles. <paramref name="loop"/> is the loop's own
	/// symbol for a <see cref="ClearingShape.Loop"/>, which resolves the branches to it. The span is valid
	/// until the next call.
	/// </summary>
	public ReadOnlySpan<T> Exit(Start start, ClearingShape shape, bool endsFlow = false, object? loop = null)
	{
		var level = depth--;
		if (loop is not null)
			Resolve(start.Escapes, loop);

		toClear.Clear();
		if (!endsFlow)
		{
			for (var i = start.Used; i < used.Count; i++)
			{
				var (item, at, settled) = used[i];
				var clears = at == level || shape == ClearingShape.Try || (shape == ClearingShape.Loop && !settled);
				if (clears && seen.Add(item))
					toClear.Add(item);
			}

			seen.Clear();
		}

		// Nothing inside leaves it by a branch: every way out but an error passes its clearing. A try a
		// branch leaves: an error it caught may have skipped any clearing inside it, and the branch its own.
		var branchesOut = escapes.Count != start.Escapes;
		if (!branchesOut || shape == ClearingShape.Try)
		{
			var span = CollectionsMarshal.AsSpan(used);
			for (var i = start.Used; i < span.Length; i++)
				span[i].Settled = !branchesOut;
		}

		if (depth == 0)
		{
			used.Clear();
			escapes.Clear();
		}

		return CollectionsMarshal.AsSpan(toClear);
	}

	/// <summary>Removes the branches to <paramref name="loop"/> opened since <paramref name="from"/>: they end in it.</summary>
	void Resolve(int from, object loop)
	{
		var kept = from;
		for (var i = from; i < escapes.Count; i++)
			if (!ReferenceEquals(escapes[i], loop))
				escapes[kept++] = escapes[i];
		escapes.RemoveRange(kept, escapes.Count - kept);
	}
}
