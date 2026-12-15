using System.Globalization;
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
	/// expression, more procedures between the calls, a <c>catch</c> that raises again on the way
	/// out). This test holds that claim to a quarter of the stack: a change that makes some kind of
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
}

/// <summary>.NET code that calls a script's lambda back, for <see cref="CallStackTests"/>.</summary>
public static class StackCallbacks
{
	/// <summary>Calls <paramref name="f"/> with <paramref name="x"/>: a .NET frame between two of the script's calls.</summary>
	public static int Apply(Func<int, int> f, int x) => f(x);
}
