using System.Globalization;
using Reqq.Runtime;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <c>interpret</c> (language design §9), where the hosting API's contract goes beyond what a
/// conformance case can show: <see cref="ReqqEngine.AllowInterpret"/>, which a case cannot set; the
/// place an error in interpreted code gets, which a case's <c>.out</c> file leaves out; and the
/// engine's cache of interpreted code, which must not hand code compiled in one <c>#abutment</c> mode
/// to a script in the other.
/// </summary>
public class InterpretTests
{
	/// <summary>
	/// With <see cref="ReqqEngine.AllowInterpret"/> off, an <c>interpret</c> is RQ0178 at the
	/// statement, and the script does not compile, so nothing runs: not even the <c>say</c> before it.
	/// Turning it back on makes the same engine compile the same script again, now without error, and
	/// it runs: the output <c>1</c>, <c>2</c> shows both the script and the code ran. The error is
	/// placed at (2,1), the <c>interpret</c> clause. The binder reports it, so one tier is enough.
	/// </summary>
	[Test]
	public async Task AllowInterpret_off_makes_interpret_a_compile_time_error()
	{
		const string script = "say 1\ninterpret \"say 2\"";
		var engine = Engine(ExecutionTier.Interpreter, out var output);
		engine.AllowInterpret = false;

		var refused = engine.Run(script);

		await Assert.That(refused.Ran).IsFalse();
		await Assert.That(refused.Diagnostics.Count).IsEqualTo(1);
		await Assert.That(refused.Diagnostics[0] is { Id: "RQ0178", Line: 2, Column: 1 }).IsTrue();
		await Assert.That(output.ToString()).IsEqualTo("");

		engine.AllowInterpret = true;
		var allowed = engine.Run(script);

		await Assert.That(allowed.Ran).IsTrue();
		await Assert.That(output.ToString()).IsEqualTo("1\n2\n");
	}

	/// <summary>
	/// A run-time error in interpreted code is placed at the <c>interpret</c> that ran the code, on
	/// both tiers: the host sees the place in the script it gave, not a line of code it never saw. The
	/// division by zero is on the code's second line; the <c>interpret</c> is at (3,1) of
	/// <c>main.reqq</c>, which is where <see cref="ScriptPlace.Of"/> says it happened. The error is the
	/// <see cref="DivideByZeroException"/> itself, as C# would throw it.
	/// </summary>
	[Test]
	public async Task An_error_in_interpreted_code_is_placed_at_the_interpret()
	{
		const string script = """
			say "start"
			code = "n = 0\nsay 1 / n"
			interpret code
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out _);
			var caught = await Assert.That(() => engine.Run(script, "main.reqq")).Throws<DivideByZeroException>().Because(tier.ToString());
			await Assert.That(ScriptPlace.Of(caught!)?.ToString()).IsEqualTo("main.reqq(3,1)").Because(tier.ToString());
		}
	}

	/// <summary>
	/// Code that does not compile is RQ1009, placed at the <c>interpret</c> as any run-time error is,
	/// on both tiers, and its message lists the code's own errors with their places in the code, which
	/// is all the host and the script's author have to find them by: <c>x = </c> lacks its value at
	/// (1,5) of the code, while the <c>interpret</c> is at (2,2) of the script, inside a block.
	/// </summary>
	[Test]
	public async Task Code_that_does_not_compile_is_RQ1009_at_the_interpret_listing_its_errors()
	{
		const string script = """
			do
				interpret "x = "
			end
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out _);
			var caught = await Assert.That(() => engine.Run(script, "main.reqq")).Throws<ReqqException>().Because(tier.ToString());
			await Assert.That(caught!.Id).IsEqualTo("RQ1009").Because(tier.ToString());
			await Assert.That(caught.Line == 2 && caught.Column == 2).IsTrue().Because(tier.ToString());
			await Assert.That(caught.Description).Contains("(1,5) RQ0019").Because(tier.ToString());
		}
	}

	/// <summary>
	/// The code of an <c>interpret</c> is compiled as it runs, so the types it needs that the engine did
	/// not grant are found then, not in <see cref="RunResult.MissingGrants"/>: RQ1009 carries them in
	/// <see cref="ReqqException.MissingGrants"/>, in the code's order and as <see cref="ReqqEngine.Allow"/>
	/// takes them. The code uses <c>Path</c> and then <c>File</c>; neither is in the safe core. Granting
	/// the list lets the same script run, on both tiers: its output is the extension <c>.txt</c>.
	/// </summary>
	[Test]
	public async Task RQ1009_carries_the_grants_the_code_needs()
	{
		const string script = "interpret \"\"\"say Path.GetExtension(\"a.txt\"); x = File.Exists(\"a.txt\")\"\"\"";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var engine = Engine(tier, out var output);
			var caught = await Assert.That(() => engine.Run(script)).Throws<ReqqException>().Because(tier.ToString());
			await Assert.That(caught!.Id).IsEqualTo("RQ1009").Because(tier.ToString());
			await Assert.That(caught.MissingGrants).IsEquivalentTo(new[] { typeof(Path), typeof(File) }).Because(tier.ToString());

			engine.Allow([.. caught.MissingGrants]);
			engine.Run(script);
			await Assert.That(output.ToString()).IsEqualTo(".txt\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// The engine keeps interpreted code by its text and by the <c>#abutment</c> mode it was compiled
	/// in, since one text means different things in the two. <c>say "a" "b"</c> is a blank
	/// concatenation with abutment on, <c>a b</c>, and an error with it off (RQ0020, so RQ1009). Two
	/// scripts on one engine interpret that same text, one in each mode: run in either order, each
	/// gets its own mode's result. A cache keyed by the text alone would hand the second script the
	/// first one's program, and print <c>a b</c> where RQ1009 belongs, or the other way round.
	/// </summary>
	[Test]
	public async Task The_cache_of_interpreted_code_tells_abutment_modes_apart()
	{
		const string on = "interpret \"\"\"say \"a\" \"b\" \"\"\"";
		const string off = "#abutment off\n" + on;
		var engine = Engine(ExecutionTier.Interpreter, out var output);

		engine.Run(on);
		var first = await Assert.That(() => engine.Run(off)).Throws<ReqqException>();
		engine.Run(on);
		var second = await Assert.That(() => engine.Run(off)).Throws<ReqqException>();

		await Assert.That(output.ToString()).IsEqualTo("a b\na b\n");
		await Assert.That(first!.Id).IsEqualTo("RQ1009");
		await Assert.That(second!.Id).IsEqualTo("RQ1009");
	}

	/// <summary>
	/// The engine also keeps interpreted code by the <c>#checked</c> mode it takes from its script
	/// (numeric model §6), since the mode is bound into every operator: one program can only be
	/// checked or not. Two scripts on one engine interpret the same <c>say i + 1</c> on an
	/// <c>int.MaxValue</c>, one with <c>#checked off</c>, which wraps to <c>int.MinValue</c>, and one
	/// with the default, which throws <see cref="OverflowException"/>. Run alternately, each gets its
	/// own mode's result, on both tiers. A cache keyed without the mode would hand the second script
	/// the first one's program: the wrap where the overflow belongs, or the other way round.
	/// </summary>
	[Test]
	public async Task The_cache_of_interpreted_code_tells_checked_modes_apart()
	{
		const string on = "interpret \"i = 2147483647; say i + 1\"";
		const string off = "#checked off\n" + on;
		foreach (var tier in new[] { ExecutionTier.Interpreter, ExecutionTier.Compiled })
		{
			var engine = Engine(tier, out var output);

			engine.Run(off);
			await Assert.That(() => engine.Run(on)).Throws<OverflowException>().Because(tier.ToString());
			engine.Run(off);
			await Assert.That(() => engine.Run(on)).Throws<OverflowException>().Because(tier.ToString());

			await Assert.That(output.ToString()).IsEqualTo("-2147483648\n-2147483648\n").Because(tier.ToString());
		}
	}

	static ReqqEngine Engine(ExecutionTier tier, out StringWriter output)
	{
		output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		return new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
	}
}
