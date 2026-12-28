namespace Reqq.Hosting.Tests;

/// <summary>
/// Deeply nested code, through a whole run (language design §12, <i>Nesting</i>). A stack overflow cannot be caught: it ends the
/// host's process, so a script a host does not trust must not be able to cause one, whatever it nests. The parser's own tests
/// (<c>RecoveryAndInvariantTests</c>) only parse; what comes after it, the binder first, takes more stack for a level.
/// </summary>
/// <remarks>
/// A failure of these tests is mostly not a failed assertion: it is the test process gone, with "Stack overflow" as its last words.
/// </remarks>
public class NestingTests
{
	static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

	/// <summary>Code of one kind, nested <paramref name="n"/> times: each kind goes through a method of its own in the binder and in both tiers.</summary>
	static string Nested(string kind, int n) => kind switch
	{
		"parentheses" => "say " + Repeat("(", n) + "1" + Repeat(")", n),
		"unary" => "x = 1\nsay " + Repeat("- ", n) + "x",
		"binary" => "x = 1\nsay " + Repeat("x + ", n) + "1",
		"calls" => "x = 1\nsay " + Repeat("Math.Abs(", n) + "x" + Repeat(")", n),
		"chain" => "s = \"a\"\nsay s" + Repeat(".Trim()", n),
		"dynamic" => "x as dynamic = 1\nsay " + Repeat("(x + ", n) + "1" + Repeat(")", n),
		"lambdas" => "f = " + Repeat("lam () to ", n) + "1",
		"block lambdas" => Repeat("f = lam () do\n", n) + "nop\n" + Repeat("end\n", n),
		"blocks" => Repeat("do\n", n) + "nop\n" + Repeat("end\n", n),
		"loops" => string.Concat(Enumerable.Range(0, n).Select(i => $"do i{i} over [1]\n")) + "nop\n" + Repeat("end\n", n),
		"if" => Repeat("if true then ", n) + "nop",
		"else if" => "x = 1\n" + string.Concat(Enumerable.Range(0, n).Select(i => $"if x = {i + 5} then nop\nelse ")) + "nop",
		"select" => Repeat("select\nwhen true then ", n) + "nop\n" + Repeat("end\n", n),
		"select values" => "x = " + Repeat("select when true to ", n) + "1" + Repeat("; end", n),
		"if values" => "x = " + Repeat("if true to 1 else ", n) + "1",
		"types" => "x as " + Repeat("List of ", n) + "int = null",
		_ => throw new ArgumentException(kind),
	};

	/// <summary>
	/// Every kind of code nested far past the limit is RQ0034, on the thread every run has, and not the end of the process.
	/// </summary>
	/// <remarks>
	/// 5,000 levels is less than the parser's own stack check stops at, so the parser took it and the binder overflowed on most of
	/// these; the fixed limit is what refuses it. Only RQ0034 is reported: the tree is not bound at all, so no error of a half
	/// bound one comes along.
	/// </remarks>
	[Test]
	[Arguments("parentheses"), Arguments("unary"), Arguments("binary"), Arguments("calls"), Arguments("chain"), Arguments("dynamic"), Arguments("lambdas")]
	[Arguments("block lambdas"), Arguments("blocks"), Arguments("loops"), Arguments("if"), Arguments("else if"), Arguments("select"), Arguments("select values"), Arguments("if values"), Arguments("types")]
	public async Task Code_nested_past_the_limit_is_an_error_not_a_crash(string kind)
	{
		var result = new ReqqEngine { Output = TextWriter.Null }.Run(Nested(kind, 5000));
		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0034");
	}

	/// <summary>
	/// The limit itself: 990 levels run on both tiers, so a limit moved down by mistake, or a level that starts to count double,
	/// is seen, and 1,100 are refused.
	/// </summary>
	/// <remarks>
	/// Nested blocks and binary operators, the shapes generated code has. Each is some levels deeper in the tree than it is
	/// written (the root, the instruction, a literal), hence 990 rather than exactly 1,000.
	/// </remarks>
	[Test]
	[Arguments("blocks", ExecutionTier.Interpreter), Arguments("blocks", ExecutionTier.Compiled)]
	[Arguments("binary", ExecutionTier.Interpreter), Arguments("binary", ExecutionTier.Compiled)]
	public async Task Code_nested_just_under_the_limit_runs(string kind, ExecutionTier tier)
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, Tier = tier };
		await Assert.That(engine.Run(Nested(kind, 990)).Diagnostics).IsEmpty();
		await Assert.That(engine.Run(Nested(kind, 1100)).Diagnostics.Single().Id).IsEqualTo("RQ0034");
	}

	/// <summary>
	/// A host that runs scripts on its own thread, with a small stack, gets RQ0034 too, for code within the limit that its stack has no
	/// room for: the binder checks the stack as it goes down.
	/// </summary>
	/// <remarks>
	/// 480 levels on 256 KB: a level takes over a kilobyte in the binder, so none of these fits, and the fixed limit is not what
	/// stops them. "chain" and the others that take two levels each stay under the limit too. Lambdas are here because a lambda
	/// in a lambda is bound by a path of its own, which had no check at first. The host thread is one this test makes, for its stack size.
	/// </remarks>
	[Test]
	[Arguments("unary"), Arguments("binary"), Arguments("calls"), Arguments("chain"), Arguments("lambdas"), Arguments("blocks"), Arguments("else if"), Arguments("types")]
	public async Task A_small_stack_of_the_hosts_own_is_an_error_not_a_crash(string kind)
	{
		var ids = "";
		OnStack(256, () => ids = string.Join(" ", new ReqqEngine { Output = TextWriter.Null, ScriptThreads = false }.Run(Nested(kind, 480)).Diagnostics.Select(d => d.Id)));
		await Assert.That(ids).IsEqualTo("RQ0034");
	}

	/// <summary>
	/// A script refused for lack of stack (RQ0034) runs with the same engine once there is room: the refusal says something about
	/// the thread, not the script, so the engine does not keep it (<see href="https://github.com/MadQ/Reqq/issues/33">#33</see>).
	/// </summary>
	/// <remarks>
	/// A thread that has gone down until .NET says that its stack is short (about 128 KB left) has too little even for <c>say 1</c>; 4 MB has
	/// plenty. Going down, rather than asking for a small stack: Linux may give a new thread the larger stack of one that has ended. Without
	/// script threads, as only then does a script run on the caller's stack.
	/// </remarks>
	[Test]
	public async Task A_refusal_for_lack_of_stack_is_not_kept()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = new ReqqEngine { Output = TextWriter.Null, ScriptThreads = false, Tier = tier };
			RunResult? small = null;
			OnStack(256, () => AtTheEnd(() => small = engine.Run("say 1")));
			var large = RunOn(4096, engine, "say 1");
			await Assert.That(string.Join(" ", small!.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0034").Because($"{tier}: no room");
			await Assert.That(large.Ran).IsTrue().Because($"{tier}: room");
		}
	}

	/// <summary>
	/// The same for the code of an <c>interpret</c>: a recursion that runs out of stack interprets the same code at every
	/// level on its way back. Deep down there is no room to compile it, and nearer the top there is, so it must
	/// fail at first and work in the end; kept, the first failure was every later one's.
	/// </summary>
	/// <remarks>
	/// 512 KB, so that the stack runs out long before the 1,000 calls of RQ1003. The exit value is what each level said, the deepest first. At
	/// every level, as the deepest is the one that is sure to have no room: a few up there may be enough again, as on macOS.
	/// </remarks>
	[Test]
	public async Task Interpreted_code_refused_for_lack_of_stack_is_not_kept()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null, ScriptThreads = false, Tier = ExecutionTier.Interpreter };
		var result = RunOn(512, engine, """
			said = ""
			call down 0
			exit said
			procedure down(n as int) expose said
				try
					call down n + 1
				catch e
					nop
				end
				try
					interpret "x = 1"
					said = said || "+"
				catch e
					said = said || "-"
				end
			end
			""");
		await Assert.That(string.Join("; ", result.Diagnostics)).IsEqualTo("");
		await Assert.That((string)result.ExitValue!).StartsWith("-").And.EndsWith("+");
	}

	/// <summary>Runs <paramref name="work"/> as deep in this thread's stack as .NET still calls enough.</summary>
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	static int AtTheEnd(Action work)
	{
		if (System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
			return AtTheEnd(work) + 1; // the addition keeps this a call, not a jump
		work();
		return 0;
	}
	static RunResult RunOn(int kilobytes, ReqqEngine engine, string script)
	{
		RunResult? result = null;
		var thread = new Thread(() => result = engine.Run(script), kilobytes * 1024);
		thread.Start();
		thread.Join();
		return result!;
	}

	/// <summary>
	/// A recursion through a deep expression runs out of stack before it is 1,000 calls deep on the interpreter: an
	/// <see cref="InsufficientExecutionStackException"/>, which a script and a host can catch, not a stack overflow.
	/// </summary>
	/// <remarks>
	/// The interpreter checked the stack at each call only, which leaves some 128 KB free; the 700 closures of the nested
	/// calls then took more than that before the next call checked. Whether that overflowed depended on where the stack happened to
	/// end, so several depths are tried. The compiled tier evaluates the whole expression in one frame, and reaches the end.
	/// </remarks>
	[Test]
	[Arguments(400), Arguments(700), Arguments(950)]
	public async Task A_recursion_through_a_deep_expression_can_be_caught(int depth)
	{
		var script = $"""
			try
				say f(0)
			catch as InsufficientExecutionStackException
				say "caught"
			end
			procedure f(k as int) as int
				if k > 990 then return 0
				return {Repeat("Math.Abs(", depth)}f(k + 1){Repeat(")", depth)}
			end
			""";
		foreach (var (tier, expected) in new[] { (ExecutionTier.Interpreter, "caught"), (ExecutionTier.Compiled, "0") })
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow(typeof(InsufficientExecutionStackException));
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty();
			await Assert.That(output.ToString()).IsEqualTo(expected + "\n");
		}
	}

	/// <summary>Completion after a chain of names far past the limit offers nothing, and does not end the process.</summary>
	/// <remarks>
	/// Completion has a walk of the tree of its own, over the names left of the dot, and runs on the thread that asks: here one with 256 KB, on
	/// which 20,000 names overflowed.
	/// </remarks>
	[Test]
	public async Task Completing_a_long_chain_of_names_offers_nothing()
	{
		var text = "a" + Repeat(".a", 20_000) + ".";
		var offered = -1;
		OnStack(256, () => offered = new ReqqSession(new ReqqEngine()).Complete(text, text.Length).Items.Count);
		await Assert.That(offered).IsEqualTo(0);
	}
	/// <summary>Runs <paramref name="work"/> on a thread with a stack of <paramref name="kilobytes"/> KB; what it throws fails the test.</summary>
	static void OnStack(int kilobytes, Action work)
	{
		Exception? error = null;
		var thread = new Thread(() =>
		{
			try
			{
				work();
			}
			catch (Exception e)
			{
				error = e;
			}
		}, kilobytes * 1024);
		thread.Start();
		thread.Join();
		if (error is not null)
			throw new InvalidOperationException("The run failed.", error);
	}

	/// <summary>
	/// A chain of 6,000 procedures that say what they return, each calling the next, compiles. A procedure is
	/// bound at its first call, to check the order of what it exposes, and so within the one that calls it: without a limit on
	/// that, the chain was RQ0034, though nothing in it is nested.
	/// </summary>
	/// <remarks>
	/// 6,000 is well past the 3,700 or so that the thread of a run had room for. Each procedure stops at 5, so the run itself goes
	/// only five calls deep, far from the limit on calls (RQ1003).
	/// </remarks>
	[Test]
	public async Task A_long_chain_of_typed_procedures_is_not_nested()
	{
		var source = new System.Text.StringBuilder("result = p0(0)\n");
		for (var i = 0; i < 6000; i++)
			source.Append($"procedure p{i}(n as int) as int\n\tif n = 5 then return n\n\treturn p{i + 1}(n + 1)\nend\n");
		source.Append("procedure p6000(n as int) as int\n\treturn n\nend\n");
		var result = new ReqqEngine().Run(source.ToString());
		await Assert.That(result.Diagnostics).IsEmpty();
	}
}
