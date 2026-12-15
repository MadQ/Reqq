using Reqq.Semantics.Binding;

namespace Reqq.Semantics.Tests;

/// <summary>
/// The rule by which the binder's hidden variables (#11) and the IL tier's own locals (#13) are
/// cleared when their statement is done (<see cref="HiddenClearing{T}"/>), driven directly, statement
/// by statement, the way the binder and the emitter drive it. What matters here, and what no script's
/// output can show, is which clears a loop adds again: one for each item a branch could have skipped
/// the clearing of, and none for the items every way out of their statement already clears. A missing
/// clear would keep an object alive (the hosting tests in <c>HiddenVariableTests</c> show those); an
/// extra one costs code in every loop. The items are strings standing for variables or locals.
/// </summary>
/// <remarks>
/// Each test builds a little statement tree with <see cref="Statement"/>: the statement's body runs
/// between <see cref="HiddenClearing{T}.Enter"/> and <see cref="HiddenClearing{T}.Exit"/>, as
/// binding or emitting a statement's code does, and what <c>Exit</c> gives back is collected under the
/// statement's name, so a test can say which statement clears what.
/// </remarks>
public class HiddenClearingTests
{
	/// <summary>
	/// A loop holding two statements: one that uses <c>a</c> and nothing leaves, and an <c>if</c> that
	/// uses <c>b</c> and whose body is a <c>leave</c> of the loop. Each clears its own item. The
	/// <c>leave</c> skips the <c>if</c>'s clearing of <c>b</c>, so the loop clears <c>b</c> again; every
	/// way out of the first statement passes its clearing of <c>a</c>, so the loop leaves <c>a</c> alone.
	/// </summary>
	/// <remarks>
	/// Before the review of #13, the loop cleared both again. Clearing <c>a</c> twice was harmless but
	/// cost a store in every loop around it, one per level of nesting.
	/// </remarks>
	[Test]
	public async Task A_loop_clears_again_only_what_a_branch_could_skip()
	{
		var run = new Run();
		var loop = new object();
		run.Statement("loop", ClearingShape.Loop, loop, () =>
		{
			run.Statement("first", ClearingShape.Ordinary, null, () => run.Use("a"));
			run.Statement("if", ClearingShape.Ordinary, null, () =>
			{
				run.Use("b");
				run.Leave("leave", loop);
			});
		});

		await Assert.That(run.Cleared).IsEqualTo("first: a; leave: -; if: b; loop: b");
	}

	/// <summary>
	/// A <c>try</c> clears again everything its statements used, whether a branch leaves them or not:
	/// any statement can throw, and an error caught by the <c>try</c> skips the rest of that statement,
	/// its clearing included.
	/// </summary>
	[Test]
	public async Task A_try_clears_again_everything_inside()
	{
		var run = new Run();
		run.Statement("try", ClearingShape.Try, null, () =>
		{
			run.Statement("first", ClearingShape.Ordinary, null, () => run.Use("a"));
			run.Statement("second", ClearingShape.Ordinary, null, () => run.Use("b"));
		});

		await Assert.That(run.Cleared).IsEqualTo("first: a; second: b; try: a, b");
	}

	/// <summary>
	/// A <c>leave</c> of an inner loop ends in that loop, and the inner loop clears what it skipped
	/// after it is done, on every way out. So the outer loop has nothing to clear again: <c>a</c> is
	/// settled once the inner loop is. A <c>leave</c> of the outer loop from the same place ends past
	/// the inner loop's clearing, so the outer loop must clear <c>a</c> itself.
	/// </summary>
	/// <remarks>
	/// The two runs differ only in which loop the <c>leave</c> names, which is what decides where the
	/// branch is resolved.
	/// </remarks>
	[Test]
	public async Task A_branch_is_settled_by_the_loop_it_ends_in()
	{
		await Assert.That(Nested(leavesOuter: false)).IsEqualTo("leave: -; if: a; inner: a; outer: -");
		await Assert.That(Nested(leavesOuter: true)).IsEqualTo("leave: -; if: a; inner: a; outer: a");

		static string Nested(bool leavesOuter)
		{
			var run = new Run();
			var outer = new object();
			var inner = new object();
			run.Statement("outer", ClearingShape.Loop, outer, () =>
				run.Statement("inner", ClearingShape.Loop, inner, () =>
					run.Statement("if", ClearingShape.Ordinary, null, () =>
					{
						run.Use("a");
						run.Leave("leave", leavesOuter ? outer : inner);
					})));
			return run.Cleared;
		}
	}

	/// <summary>
	/// A statement inside a <c>try</c> that uses <c>a</c> and nothing leaves would be settled, but an
	/// error may end it before its clearing, and when the <c>catch</c> then leaves the loop, the
	/// <c>try</c>'s clearing is skipped as well. A <c>try</c> a branch leaves therefore unsettles all
	/// that is inside it, and the loop clears <c>a</c>. Without a branch out of the <c>catch</c>, the
	/// <c>try</c> clears it on every way out, and the loop has nothing to add.
	/// </summary>
	/// <remarks>
	/// The review of #13 found the first case uncleared: the loop passed over <c>a</c> as settled. The
	/// <c>catch</c>'s statements stand inside the <c>try</c> here, as they are bound there: both tiers
	/// run them after the .NET handler (#14), but still within the <c>try</c> statement and its clearing.
	/// </remarks>
	[Test]
	public async Task A_try_that_a_branch_leaves_settles_nothing_inside_it()
	{
		await Assert.That(Caught(leaves: true)).IsEqualTo("first: a; leave: -; catch: -; try: a; loop: a");
		await Assert.That(Caught(leaves: false)).IsEqualTo("first: a; catch: -; try: a; loop: -");

		static string Caught(bool leaves)
		{
			var run = new Run();
			var loop = new object();
			run.Statement("loop", ClearingShape.Loop, loop, () =>
				run.Statement("try", ClearingShape.Try, null, () =>
				{
					run.Statement("first", ClearingShape.Ordinary, null, () => run.Use("a"));
					run.Statement("catch", ClearingShape.Ordinary, null, () =>
					{
						if (leaves)
							run.Leave("leave", loop);
					});
				}));
			return run.Cleared;
		}
	}

	/// <summary>
	/// A <c>jump</c> goes to a label, which no loop resolves: what it skips is cleared again by every
	/// loop around it, as language design §11 records for a <c>jump</c>, since the rule cannot tell
	/// whether the label is inside a loop or past it.
	/// </summary>
	[Test]
	public async Task A_jump_is_never_settled()
	{
		var run = new Run();
		var outer = new object();
		var inner = new object();
		var label = new object();
		run.Statement("outer", ClearingShape.Loop, outer, () =>
			run.Statement("inner", ClearingShape.Loop, inner, () =>
				run.Statement("if", ClearingShape.Ordinary, null, () =>
				{
					run.Use("a");
					run.Leave("jump", label);
				})));

		await Assert.That(run.Cleared).IsEqualTo("jump: -; if: a; inner: a; outer: a");
	}

	/// <summary>
	/// A statement that ends the flow (a <c>return</c>, a <c>raise</c>) clears nothing after itself,
	/// since nothing after it runs; and an item used twice in one statement, as a pooled local rented
	/// twice is, is cleared once.
	/// </summary>
	[Test]
	public async Task A_statement_that_ends_the_flow_clears_nothing_and_an_item_is_cleared_once()
	{
		var run = new Run();
		run.Statement("return", ClearingShape.Ordinary, null, () => run.Use("a"), endsFlow: true);
		run.Statement("say", ClearingShape.Ordinary, null, () =>
		{
			run.Use("b");
			run.Use("b");
		});

		await Assert.That(run.Cleared).IsEqualTo("return: -; say: b");
	}

	/// <summary>
	/// Drives one <see cref="HiddenClearing{T}"/> as the binder or the emitter would, and writes down
	/// what each statement clears, in the order the statements end: <c>name: a, b</c>, or <c>-</c> for
	/// nothing, joined by <c>; </c>.
	/// </summary>
	sealed class Run
	{
		readonly HiddenClearing<string> clearing = new();
		readonly List<string> log = [];

		public string Cleared => string.Join("; ", log);

		public void Use(string item) => clearing.Use(item);

		/// <summary>A statement named <paramref name="name"/> whose code is <paramref name="body"/>.</summary>
		public void Statement(string name, ClearingShape shape, object? loop, Action body, bool endsFlow = false)
		{
			var start = clearing.Enter();
			body();
			Record(name, clearing.Exit(start, shape, endsFlow, loop));
		}

		/// <summary>A <c>leave</c>, <c>iterate</c> or <c>jump</c> to <paramref name="target"/>: a statement that ends the flow.</summary>
		public void Leave(string name, object target)
		{
			var start = clearing.Enter();
			clearing.Branch(target);
			Record(name, clearing.Exit(start, ClearingShape.Ordinary, endsFlow: true));
		}

		void Record(string name, ReadOnlySpan<string> cleared) =>
			log.Add($"{name}: {(cleared.IsEmpty ? "-" : string.Join(", ", cleared.ToArray()))}");
	}
}
