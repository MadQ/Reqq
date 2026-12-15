using System.Globalization;
using System.Runtime.CompilerServices;
using Reqq.Emit;
using Reqq.Interpreter;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting.Tests;

/// <summary>
/// The stack a script's calls take, against the 16 MB of the engine's script threads (language
/// design §12, <see href="https://github.com/MadQ/Reqq/issues/2">#2</see>). Nothing else notices when
/// a change makes the interpreter's call frames larger: the engine's threads hide it until a script
/// runs out of stack before RQ1003, and then only on the interpreter.
/// </summary>
public class CallStackTests
{
	/// <summary>The stack the scripts below run on: a quarter of a script thread's 16 MB.</summary>
	const int QuarterOfAScriptThread = 4 * 1024 * 1024;

	/// <summary>
	/// Each kind of deep call runs to the limit of 1,000 calls on a quarter of a script thread's stack,
	/// on both tiers: so the script thread holds the limit at least four times over, for every kind.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Language design §12 keeps the script thread at 16 MB, which reserves address space but commits
	/// only the pages a run touches, and says why: the deepest kinds measured take some 1.4 KB of stack
	/// a call on the interpreter while the JIT has not optimized them yet (<c>--stack</c> in
	/// <c>bench/</c>), and the headroom is for what a level of a real program adds (a deeper
	/// expression, more procedures between the calls; what an error takes on its way out is the next
	/// test's). This test holds that claim to a quarter of the stack: a change that makes some kind of
	/// call take more than about 4 KB, three times its measure, fails it, and whoever makes that change
	/// then decides about the thread with the numbers in front of them.
	/// </para>
	/// <para>
	/// The kinds are the stack probe's: a procedure calling itself; through a lambda it makes (a
	/// lambda's call counts against the limit too, so 500 levels are the 1,000 calls); through .NET
	/// code that calls that lambda (<see cref="StackCallbacks.Apply"/>); inside a <c>try</c>; and eight
	/// levels deep in an expression. Each returns its depth, 1000 or 500, which says every call ran;
	/// running out of stack throws <see cref="InsufficientExecutionStackException"/> instead, which the
	/// result shows by its name. The scripts run with <see cref="ScriptInterpreter"/> and
	/// <see cref="ScriptCompiler"/> on a thread of the chosen size, not through
	/// <see cref="ReqqEngine.Run"/>, which would run them on its own 16 MB thread. The test project is
	/// built for debugging, so the frames are the JIT's unoptimized ones, the largest it makes.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Every_kind_of_deep_call_reaches_the_limit_on_a_quarter_of_a_script_thread_on_both_tiers()
	{
		(string Kind, int Depth, string Body)[] kinds =
		[
			("procedure", 1000, "return 1 + depth(n - 1)"),
			("lambda", 500, "next = lam (k as int) to depth(k)\n\treturn 1 + next(n - 1)"),
			("callback", 500, "return 1 + StackCallbacks.Apply(lam (k as int) to depth(k), n - 1)"),
			("try", 1000, "try\n\t\treturn 1 + depth(n - 1)\n\tcatch e as ArgumentException\n\t\traise\n\tend"),
			("expression", 1000, "return 1 + (1 * (0 + (1 * (0 + (1 * (0 + (1 * depth(n - 1))))))))"),
		];

		List<string> outcomes = [];
		var thread = new Thread(() =>
		{
			foreach (var (kind, depth, body) in kinds)
			{
				var source = $"exit depth({depth})\n\nprocedure depth(n as int) as int\n\tif n = 1 then return 1\n\t{body}\nend\n";
				var program = Binder.Bind(Parser.Parse(SourceText.From(source)), TypeScope.SafeCore.With([typeof(StackCallbacks)]));
				foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
				{
					try
					{
						var result = tier == ExecutionTier.Interpreter
							? ScriptInterpreter.Run(program, TextWriter.Null, CultureInfo.InvariantCulture)
							: ScriptCompiler.Run(program, TextWriter.Null, CultureInfo.InvariantCulture);
						outcomes.Add($"{kind} {tier}: {result.ToObject()}");
					}
					catch (Exception error)
					{
						outcomes.Add($"{kind} {tier}: {error.GetType().Name}");
					}
				}
			}
		}, QuarterOfAScriptThread);
		thread.Start();
		thread.Join();

		await Assert.That(string.Join("\n", outcomes)).IsEqualTo("""
			procedure Interpreter: 1000
			procedure Compiled: 1000
			lambda Interpreter: 500
			lambda Compiled: 500
			callback Interpreter: 500
			callback Compiled: 500
			try Interpreter: 1000
			try Compiled: 1000
			expression Interpreter: 1000
			expression Compiled: 1000
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// An error that unwinds through a deep recursion takes no more stack for each level it passes,
	/// whatever the level does with it on the way: a <c>catch</c> that raises it again, a <c>catch</c>
	/// that raises another, a <c>finally</c>, or .NET code between the levels, called directly or with
	/// a dynamic argument. On both tiers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A .NET <c>catch</c> block runs on top of the frames it is unwinding, which are popped only when
	/// it ends. Both tiers used to run a script's <c>catch</c> body in one, so a <c>raise</c> there
	/// threw from on top of every level below, and a <c>catch</c> that raised again at every level
	/// took some 8.5 KB of stack a level on each tier: a hundred levels were enough to end the process
	/// with a stack overflow on a 1 MB thread
	/// (<see href="https://github.com/MadQ/Reqq/issues/14">#14</see>). Now the body runs after the
	/// .NET <c>catch</c>. The same holds for any .NET <c>catch</c> in the call path that throws again
	/// (the interpreter's unwrapping of a <see cref="System.Reflection.TargetInvocationException"/>
	/// is one), which is why the kinds with .NET code between the levels are here.
	/// </para>
	/// <para>
	/// How it is measured: <see cref="StackMarks"/> notes the address of a local in the script's
	/// deepest call, where the error is thrown (<see cref="StackMarks.Fail"/>), and the lowest address
	/// of a local seen while the error unwinds (<see cref="StackMarks.Mark"/>, called from each
	/// <c>catch</c> or <c>finally</c>, or from the <c>finally</c> of <see cref="StackMarks.Apply"/>).
	/// The stack grows down, so the difference is how far below the deepest call the unwinding went.
	/// That is measured at 100 and at 300 levels, and what a level adds is the difference over 200.
	/// Measuring at two depths takes out what any unwinding costs once, such as the runtime's own
	/// exception dispatch. Each script runs three times and the third run is measured, so the JIT has
	/// compiled what it runs; it runs on a 16 MB thread: before the fix, the 300 levels took about
	/// 2.5 MB, so the test fails by its numbers there rather than by ending the test process. A run in
	/// which some level did not call <see cref="StackMarks.Mark"/> fails as such: it would measure
	/// nothing, and report flat.
	/// </para>
	/// <para>
	/// The limit is 256 bytes a level, against the 8.5 KB measured before: noise from the JIT or from
	/// where the runtime happens to call a <c>finally</c> stays well under it, and anything that
	/// stacks up a frame per level does not. A level that is over it shows its figure in the result.
	/// </para>
	/// </remarks>
	[Test]
	public async Task An_error_unwinding_through_a_deep_recursion_takes_no_stack_per_level_on_both_tiers()
	{
		(string Kind, string Body)[] kinds =
		[
			("catch and raise again", "try\n\t\treturn 1 + depth(n - 1)\n\tcatch e as ArgumentException\n\t\tStackMarks.Mark()\n\t\traise\n\tend"),
			("catch and raise another", "try\n\t\treturn 1 + depth(n - 1)\n\tcatch e as ArgumentException\n\t\tStackMarks.Mark()\n\t\traise ArgumentException(e.Message)\n\tend"),
			("finally", "try\n\t\treturn 1 + depth(n - 1)\n\tfinally\n\t\tStackMarks.Mark()\n\tend"),
			("callback", "return 1 + StackMarks.Apply(lam (k as int) to depth(k), n - 1)"),
			("dynamic callback", "next = lam (k as int) to depth(k)\n\td as dynamic = n - 1\n\treturn 1 + StackMarks.Apply(next, d)"),
		];

		List<string> outcomes = [];
		var thread = new Thread(() =>
		{
			foreach (var (kind, body) in kinds)
			{
				foreach (var tier in (ExecutionTier[])[ExecutionTier.Interpreter, ExecutionTier.Compiled])
				{
					try
					{
						var perLevel = (Unwinding(kind, body, tier, 300) - Unwinding(kind, body, tier, 100)) / 200;
						outcomes.Add(perLevel <= 256 ? $"{kind} {tier}: flat" : $"{kind} {tier}: {perLevel} bytes a level");
					}
					catch (Exception error)
					{
						// Not thrown on: an exception that leaves a thread ends the test process.
						outcomes.Add($"{kind} {tier}: {error.Message}");
					}
				}
			}
		}, 16 * 1024 * 1024);
		thread.Start();
		thread.Join();

		await Assert.That(string.Join("\n", outcomes)).IsEqualTo("""
			catch and raise again Interpreter: flat
			catch and raise again Compiled: flat
			catch and raise another Interpreter: flat
			catch and raise another Compiled: flat
			finally Interpreter: flat
			finally Compiled: flat
			callback Interpreter: flat
			callback Compiled: flat
			dynamic callback Interpreter: flat
			dynamic callback Compiled: flat
			""".ReplaceLineEndings("\n"));
	}

	/// <summary>
	/// How far below the deepest call, in bytes, the stack went while the error from
	/// <see cref="StackMarks.Fail"/> unwound through <paramref name="levels"/> levels of
	/// <paramref name="body"/>, on the last of three runs. The error is expected to reach the host:
	/// anything else is a broken test.
	/// </summary>
	static long Unwinding(string kind, string body, ExecutionTier tier, int levels)
	{
		var source = $"exit depth({levels})\n\nprocedure depth(n as int) as int\n\tif n = 1 then return StackMarks.Fail()\n\t{body}\nend\n";
		var program = Binder.Bind(Parser.Parse(SourceText.From(source)), TypeScope.SafeCore.With([typeof(StackMarks)]));
		if (program.HasErrors)
			throw new InvalidOperationException($"{kind}: {string.Join("; ", program.Diagnostics)}");
		for (var run = 0; run < 3; run++)
		{
			StackMarks.Reset();
			try
			{
				_ = tier == ExecutionTier.Interpreter
					? ScriptInterpreter.Run(program, TextWriter.Null, CultureInfo.InvariantCulture)
					: ScriptCompiler.Run(program, TextWriter.Null, CultureInfo.InvariantCulture);
				throw new InvalidOperationException($"{kind} {tier}: the error did not reach the host.");
			}
			catch (ArgumentException)
			{
			}
		}

		// Fail's own mark and one from each level above it: fewer, and the measure would cover nothing.
		if (StackMarks.Marks < levels)
			throw new InvalidOperationException($"{kind} {tier}: {StackMarks.Marks} marks in {levels} levels.");
		return StackMarks.Deepest - StackMarks.Lowest;
	}
}

/// <summary>
/// Where the stack is, for <see cref="CallStackTests.An_error_unwinding_through_a_deep_recursion_takes_no_stack_per_level_on_both_tiers"/>:
/// the address of a local in a method that is never inlined, so it is in a frame of its own. Per
/// thread, as the test runs its scripts on a thread of its own.
/// </summary>
public static class StackMarks
{
	/// <summary>Where the stack was in the deepest call, where <see cref="Fail"/> threw.</summary>
	[ThreadStatic] public static long Deepest;

	/// <summary>The lowest place <see cref="Mark"/> has seen since <see cref="Reset"/>.</summary>
	[ThreadStatic] public static long Lowest;

	/// <summary>How many times <see cref="Mark"/> was called since <see cref="Reset"/>: once in <see cref="Fail"/> and once a level after, when every level marks.</summary>
	[ThreadStatic] public static int Marks;

	/// <summary>Forgets what was seen, before a run.</summary>
	public static void Reset()
	{
		Deepest = 0;
		Lowest = long.MaxValue;
		Marks = 0;
	}

	/// <summary>Notes where the stack is, if it is lower than anything seen.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void Mark()
	{
		Marks++;
		var here = Here();
		if (here < Lowest)
			Lowest = here;
	}

	/// <summary>Notes where the deepest call is and throws the error that then unwinds through every level.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static int Fail()
	{
		Deepest = Here();
		Mark();
		throw new ArgumentException("the bottom");
	}

	/// <summary>Calls <paramref name="f"/> with <paramref name="x"/>, and notes where the stack is when an error leaves it.</summary>
	public static int Apply(Func<int, int> f, int x)
	{
		try
		{
			return f(x);
		}
		finally
		{
			Mark();
		}
	}

	/// <summary>The address of a local of this frame, without <c>unsafe</c>: its distance from address 0.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	static long Here()
	{
		byte local = 0;
		return (long)Unsafe.ByteOffset(ref Unsafe.NullRef<byte>(), ref local);
	}
}

/// <summary>.NET code that calls a script's lambda back, for <see cref="CallStackTests"/>.</summary>
public static class StackCallbacks
{
	/// <summary>Calls <paramref name="f"/> with <paramref name="x"/>: a .NET frame between two of the script's calls.</summary>
	public static int Apply(Func<int, int> f, int x) => f(x);
}
