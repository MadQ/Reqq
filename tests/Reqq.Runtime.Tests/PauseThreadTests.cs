namespace Reqq.Runtime.Tests;

/// <summary>
/// Which threads pause under <c>trace ?</c> (language design §7, <i>Tracing</i>; .NET interop §3, slice 5b): a thread a run's
/// main body runs on, whichever run that is, and no other. The conformance suite cannot pick the thread code runs on: a REPL
/// session runs each entry on whichever script thread is idle, and an <c>async</c> call's body on one of its own, so these
/// drive <see cref="ScriptRun"/> and <see cref="ScriptTracer"/> on threads made for the test.
/// </summary>
/// <remarks>
/// Each test runs its steps one after another, each on a thread of its own started and joined in turn, so the order is fixed
/// and nothing races: what is tested is which thread a step runs on, not timing.
/// </remarks>
public class PauseThreadTests
{
	/// <summary>Runs <paramref name="step"/> on a new thread and waits for it, giving what it gave.</summary>
	static T OnThread<T>(Func<T> step)
	{
		T result = default!;
		var thread = new Thread(() => result = step());
		thread.Start();
		thread.Join();
		return result;
	}

	/// <summary>
	/// A thread may pause while a run's main body runs on it (<see cref="ScriptRun.Watch"/> to <see cref="ScriptRun.End"/>),
	/// whichever run, and a host method's nested run on it does not end that early; a thread with none never may.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The first run starts and ends on one thread, as a REPL session's first entry does. A second run then starts on another
	/// thread, as the next entry may: a lambda the first entry made, called there, must pause. Before the review of slice 5b
	/// the rule compared the thread with the one the lambda's own run had started on, so it would not have; that run's thread
	/// is long gone here. A thread that no main body runs on, as an <c>async</c> call's body's, never pauses.
	/// </para>
	/// <para>
	/// The nested case is a host method that runs another script from the main body: its run starts and ends on the same
	/// thread, and the outer main body, still running there, may still pause afterwards. A per-thread flag set and cleared by
	/// each run would wrongly say no after the inner run ended, which is why the count is a count.
	/// </para>
	/// </remarks>
	[Test]
	public async Task A_thread_pauses_while_some_runs_main_body_runs_on_it()
	{
		var first = new ScriptRun();
		var firstRan = OnThread(() =>
		{
			first.Watch(default);
			var here = ScriptRun.MainBodyHere;
			first.End();
			return here;
		});

		var second = new ScriptRun();
		var (during, afterwards) = OnThread(() =>
		{
			second.Watch(default);
			var here = ScriptRun.MainBodyHere;
			second.End();
			return (here, ScriptRun.MainBodyHere);
		});

		var bodyThread = OnThread(() => ScriptRun.MainBodyHere);

		var outer = new ScriptRun();
		var inner = new ScriptRun();
		var (afterInner, afterOuter) = OnThread(() =>
		{
			outer.Watch(default);
			inner.Watch(default);
			inner.End();
			var stillOuter = ScriptRun.MainBodyHere;
			outer.End();
			return (stillOuter, ScriptRun.MainBodyHere);
		});

		await Assert.That(firstRan).IsTrue().Because("the first run's main body ran on its thread");
		await Assert.That(during).IsTrue().Because("another run's main body runs here, where an earlier run's lambda is called");
		await Assert.That(afterwards).IsFalse().Because("that run has ended");
		await Assert.That(bodyThread).IsFalse().Because("no main body runs on an async call's thread");
		await Assert.That(afterInner).IsTrue().Because("the outer main body still runs after a nested run ends");
		await Assert.That(afterOuter).IsFalse().Because("both have ended");
	}

	/// <summary>
	/// A clause another thread traces does not make a pause due, and a pause check on another thread neither clears the one the
	/// main body's thread owes nor reads the run's input.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The tracer pauses (<see cref="ScriptTracer.Pauses"/>), as after <c>trace ?all</c>, and the run has one line of input. On
	/// the main body's thread a clause is traced, so a pause is due there. Then a thread with no main body, an <c>async</c>
	/// call's body's, traces a clause and reaches a pause check, as a body does on its own thread while the main body runs on.
	/// The pause must still be due afterwards, and the input unread: before the review of slice 5b the check cleared the flag
	/// before it saw it was on the wrong thread, so the main body skipped the pause it owed.
	/// </para>
	/// <para>
	/// The second half starts from a tracer with no pause due: a clause traced on the body's thread must leave it so, or the
	/// main body would pause after a clause of its own that showed nothing. <c>line</c> would record a typed line run at a
	/// pause; none may run on the body's thread.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Another_threads_clause_and_pause_check_leave_the_pause_the_main_body_owes()
	{
		var output = new StringWriter { NewLine = "\n" };
		var tracer = new ScriptTracer(output, null, TraceSetting.All) { Pauses = true };
		var input = new StringReader("say 1\n");
		var run = new ScriptRun { Tracer = tracer, Input = input };
		var typed = new List<string>();

		OnThread(() =>
		{
			run.Watch(default);
			tracer.Clause("     1 *-* x = 1");
			run.End();
			return 0;
		});
		var dueAfterMain = tracer.PauseDue;

		OnThread(() =>
		{
			tracer.Clause("     5 *-* y = 2");
			tracer.Pause(run, typed.Add);
			return 0;
		});

		var quiet = new ScriptTracer(TextWriter.Null, null, TraceSetting.All) { Pauses = true };
		OnThread(() =>
		{
			quiet.Clause("     5 *-* y = 2");
			return 0;
		});

		await Assert.That(dueAfterMain).IsTrue().Because("the main body's clause made a pause due");
		await Assert.That(tracer.PauseDue).IsTrue().Because("the body's thread left the pause the main body owes");
		await Assert.That(input.Peek()).IsNotEqualTo(-1).Because("the body's thread read no input");
		await Assert.That(typed).IsEmpty().Because("no line ran at a pause on the body's thread");
		await Assert.That(quiet.PauseDue).IsFalse().Because("a clause on the body's thread makes no pause due");
	}
}
