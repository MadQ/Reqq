using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// What the binder decides for tracing to cost nothing while it is off (language design §7, <i>Tracing</i>): which
/// programs can trace at all, and which of their bodies may change the setting. Both tiers act on these flags alone,
/// compiling a program that cannot trace with no trace points and a body that cannot change the setting a second time,
/// without tracing; the conformance cases in <c>cases/trace</c> check what the runs then show.
/// </summary>
public class TraceBindingTests
{
	/// <summary>
	/// Only a <c>trace</c> that can turn tracing on makes a program trace. A <c>trace off</c> (or a bare <c>trace</c>,
	/// which is off) cannot, so a program whose only trace it is pays nothing; an <c>interpret</c> no longer does either,
	/// since its code traces itself without the script's clauses having to. <c>trace value</c> can name any setting, so
	/// it counts, as <c>trace all</c> does in a procedure that is never called: the binder looks at the text, not the
	/// flow. Each input differs from the last in one clause, so a wrong answer names the rule that broke.
	/// </summary>
	[Test]
	public async Task Only_a_trace_that_can_turn_tracing_on_makes_a_program_trace()
	{
		await Assert.That(Bind("trace off\nsay 1").Traces).IsFalse();
		await Assert.That(Bind("trace\nsay 1").Traces).IsFalse();
		await Assert.That(Bind("interpret \"say 1\"").Traces).IsFalse();
		await Assert.That(Bind("trace value \"off\"\nsay 1").Traces).IsTrue();
		await Assert.That(Bind("say 1\nprocedure debug\ntrace all\nend").Traces).IsTrue();
	}

	/// <summary>
	/// In a program that traces, a body is marked as one that may change the setting when it holds a <c>trace</c>, its
	/// own and not one of a lambda's or another procedure's, or an <c>interpret</c>. Here <c>debug</c> holds a trace and
	/// <c>run</c> an interpret, while <c>double</c> and the top level hold neither: they are the bodies a tier compiles
	/// twice. The lambda in <c>double</c> holds a <c>trace off</c>, which marks the lambda, not <c>double</c>, as a
	/// block lambda gives its caller's setting back as a procedure does.
	/// </summary>
	[Test]
	public async Task A_body_with_a_trace_or_an_interpret_is_one_that_sets_the_setting()
	{
		var program = Bind("""
			say double(2)
			procedure debug
				trace results
			end
			procedure run(code as string)
				interpret code
			end
			procedure double(n as int) as int
				quiet = lam () do
					trace off
				end
				return n * 2
			end
			""");
		await Assert.That(program.Traces).IsTrue();
		await Assert.That(program.MainSetsTrace).IsFalse();
		await Assert.That(program.Procedures.Single(p => p.Name == "debug").SetsTrace).IsTrue();
		await Assert.That(program.Procedures.Single(p => p.Name == "run").SetsTrace).IsTrue();
		await Assert.That(program.Procedures.Single(p => p.Name == "double").SetsTrace).IsFalse();
	}

	/// <summary>A <c>trace</c> at the top level marks the top level, which then always runs traced.</summary>
	[Test]
	public async Task A_trace_at_the_top_level_marks_the_top_level() =>
		await Assert.That(Bind("trace all\nsay 1").MainSetsTrace).IsTrue();
}
