using Reqq.Runtime;
using Reqq.Semantics.Binding;

namespace Reqq.Interpreter;

// try/catch and raise (language design §7, Errors), as the binder lowered them: BoundTryCatch,
// BoundRaise. try/finally is TryFinally, beside the other statements.
sealed partial class ClosureCompiler
{
	/// <summary>How many <c>finally</c> blocks the statement being compiled is in: an <c>exit</c> there throws (see <c>Exit</c>).</summary>
	int finallyDepth;

	/// <summary>One <c>catch</c>, compiled: what <see cref="Choose"/> tests and runs in the filter, and the body.</summary>
	sealed record Catch(Type Type, bool Global, int Slot, Code? Store, Eval<bool>? Filter, Code Body);

	/// <summary>
	/// The body, and when it throws, the first <c>catch</c> that takes the exception. Choosing is
	/// an exception filter, as in compiled code (one filter per <c>catch</c>), so it runs before the
	/// frames further in are unwound and their <c>finally</c> blocks run: what a <c>when</c> sees is
	/// the same on both tiers.
	/// <para>
	/// The body of the chosen <c>catch</c> runs after the .NET <c>catch</c>, not in it: a .NET
	/// handler runs on top of the frames it is unwinding, which are popped only when it ends, so a
	/// <c>raise</c> in it throws from there, and with a <c>catch</c> that raises again at every level
	/// of a recursion the stack grew by some 8.5 KB a level, ending the process on a small stack
	/// (<see href="https://github.com/MadQ/Reqq/issues/14">#14</see>). By the time the body runs, the
	/// filters have chosen and the <c>finally</c> blocks further in have run, as they would have
	/// before a handler, so nothing a script sees changes. Compiled code does the same.
	/// </para>
	/// </summary>
	Code TryCatch(BoundTryCatch statement)
	{
		var body = Statement(statement.Body);
		var catches = new Catch[statement.Catches.Length];
		for (var i = 0; i < catches.Length; i++)
		{
			var c = statement.Catches[i];
			catches[i] = new Catch(c.ExceptionType, c.Caught.Owner is null, c.Caught.Slot,
				c.Store is { } store ? Statement(store) : null, c.Filter is { } filter ? Condition(filter) : null, Statement(c.Body));
		}

		return m =>
		{
			var frame = m.Base;
			var chosen = -1;
			try
			{
				return body(m);
			}
			catch (Exception error) when ((chosen = Choose(m, catches, error, frame)) >= 0)
			{
				// Empty on purpose: the frames further in are popped when it ends (#14).
			}

			return catches[chosen].Body(m);
		};
	}

	/// <summary>
	/// Which of <paramref name="catches"/> takes <paramref name="error"/>, or -1: in the order the
	/// binder's <see cref="BoundCatch"/> gives. Runs as a filter, while the frames of the calls
	/// further in are still on the stack, and <see cref="Machine.Base"/> still points at the
	/// innermost: it points at the catching frame (<paramref name="frame"/>) while a <c>catch</c>
	/// stores its variable and tests its <c>when</c>, and back after, for the <c>finally</c> blocks
	/// of those calls, which restore it themselves. The call depth is left as it is: compiled code
	/// counts it off in those <c>finally</c> blocks too, so a call in a <c>when</c> counts from the
	/// same depth on both tiers.
	/// </summary>
	static int Choose(Machine m, Catch[] catches, Exception error, int frame)
	{
		m.Locate(error);
		if (m.Caught(error) is not { } caught)
			return -1;

		var inner = m.Base;
		var current = m.Current;
		m.Base = frame;
		try
		{
			for (var i = 0; i < catches.Length; i++)
			{
				var c = catches[i];
				if (!c.Type.IsInstanceOfType(caught))
					continue;
				try
				{
					var held = ReqqValue.FromReference(caught);
					if (c.Global)
						m.Globals[c.Slot] = held;
					else
						m.Stack[m.Base + c.Slot] = held;
					c.Store?.Invoke(m);
					if (c.Filter is null || c.Filter(m))
						return i;
				}
				catch
				{
					// An error in a 'when' counts as false, as it does in an IL exception filter.
				}
			}

			return -1;
		}
		finally
		{
			m.Base = inner;
			m.Current = current;
		}
	}

	/// <summary><c>raise value</c>, which throws it here (RQ1007 for null), or a bare <c>raise</c>, which throws what its <c>catch</c> caught again, with its stack trace.</summary>
	Code Raise(BoundRaise raise)
	{
		if (raise.Value is { } valueNode)
		{
			var value = Expression(valueNode);
			return m =>
			{
				m.Current = raise;
				throw Raising.Raise(value(m).ToObject() as Exception);
			};
		}

		var rethrown = raise.Rethrown!;
		var slot = rethrown.Slot;
		if (rethrown.Owner is null)
		{
			return m =>
			{
				m.Current = raise;
				throw Raising.Rethrow((Exception)m.Globals[slot].ToObject()!);
			};
		}

		return m =>
		{
			m.Current = raise;
			throw Raising.Rethrow((Exception)m.Stack[m.Base + slot].ToObject()!);
		};
	}
}
