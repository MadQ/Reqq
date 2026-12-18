using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Interpreter;

// Tracing (language design §7, Tracing). Only a program that can trace or interprets has these nodes
// (BoundProgram.NeedsTracer), and a run of one always has a tracer (Machine.Trace), so they read
// m.Tracer without a null check.
sealed partial class ClosureCompiler
{
	/// <summary>Whether the program can trace (<see cref="BoundProgram.Traces"/>).</summary>
	bool traces;

	/// <summary>Whether the body being compiled traces: false while compiling its copy without tracing (<see cref="Bodies"/>).</summary>
	bool tracing = true;

	/// <summary>
	/// The body of a procedure, a lambda or the top level. In a program that can trace, one that cannot change the
	/// setting (<see cref="ProcedureSymbol.SetsTrace"/>) is compiled twice, and runs the copy without tracing while
	/// the setting is off: nothing in it can turn tracing on, as what it calls gives the setting back, so that copy
	/// does what the traced one would, and tracing costs a test per call, not per clause. A call picks the copy itself
	/// (<see cref="Call"/>, <see cref="LambdaCode.Run"/>), so the test is not one more closure to call as well.
	/// </summary>
	(Code Traced, Code? Untraced) Bodies(BoundBlock body, bool setsTrace)
	{
		var outer = tracing;
		try
		{
			tracing = true;
			var traced = Block(body);
			if (!traces || setsTrace)
				return (traced, null);
			tracing = false;
			return (traced, Block(body));
		}
		finally
		{
			tracing = outer;
		}
	}

	/// <summary>The copy of a body that a run with <paramref name="m"/>'s setting runs (<see cref="Bodies"/>).</summary>
	static Code BodyFor(Machine m, Code traced, Code? untraced) =>
		untraced is not null && m.Tracer!.Setting == TraceSetting.Off ? untraced : traced;

	/// <summary><c>trace setting</c>, <c>trace value text</c> (RQ1013 for a word that names none), or a procedure giving its caller's setting back.</summary>
	Code Trace(BoundTrace trace)
	{
		if (trace.Value is null)
		{
			var setting = trace.Setting;
			if (trace.Pause is { } pause)
			{
				// In a program that can pause: a setting with ? turns pausing on (RQ1015 with no input), one without turns it off.
				return m =>
				{
					m.Current = trace;
					m.SetTrace(setting, pause);
					return Flow.Normal;
				};
			}

			return m =>
			{
				m.Current = trace;
				m.Tracer!.Setting = setting;
				return Flow.Normal;
			};
		}

		var value = Expression(trace.Value);
		if (trace.Value.Type == TypeSymbol.Int)
		{
			// A procedure's finally: no place of its own, as the procedure's last statement keeps it.
			return m =>
			{
				m.Tracer!.Set(value(m).AsInt32);
				return Flow.Normal;
			};
		}

		return m =>
		{
			m.Current = trace;
			m.Tracer!.Set((string?)value(m).ToObject());
			return Flow.Normal;
		};
	}

	/// <summary>
	/// A clause's trace: its text from its level on, and its result, evaluated only then, at <c>trace results</c>;
	/// then <paramref name="next"/>, the clause itself, in the same closure (<see cref="Block"/>).
	/// </summary>
	Code TracePoint(BoundTracePoint point, Code next)
	{
		var level = point.Level;
		var text = point.Text;
		if (point.Result is null)
		{
			return m =>
			{
				var tracer = m.Tracer!;
				if (tracer.Setting >= level)
					tracer.Clause(text);
				return next(m);
			};
		}

		var result = Expression(point.Result);
		return m =>
		{
			var tracer = m.Tracer!;
			if (tracer.Setting >= level)
			{
				tracer.Clause(text);
				if (tracer.Setting == TraceSetting.Results)
					tracer.Result(result(m));
			}

			return next(m);
		};
	}

	/// <summary>
	/// A pause (interactive tracing): when one is due (<see cref="ScriptTracer.PauseDue"/>), the lines typed at it, each run as the
	/// code of an <c>interpret</c> with the cells of the variables in reach (<see cref="Machine.Pause"/>); otherwise a field test.
	/// </summary>
	Code Pause(BoundPause pause)
	{
		var abutment = pause.Abutment;
		var isChecked = pause.IsChecked;
		var list = pause.List;
		var given = new Func<Machine, VariableCell>[pause.Variables.Length];
		for (var i = 0; i < given.Length; i++)
			given[i] = SharedCellOf(pause.Variables[i]);
		return m =>
		{
			if (!m.Tracer!.PauseDue)
				return Flow.Normal;
			m.Current = pause;
			VariableCell[] cells = given.Length == 0 ? [] : new VariableCell[given.Length];
			for (var i = 0; i < cells.Length; i++)
				cells[i] = given[i](m);
			m.Pause(code => RunInterpreted(m, code, abutment, isChecked, list, cells));
			return Flow.Normal;
		};
	}

	/// <summary>Whether <paramref name="statements"/> has a label, which a jump finds by its index in the block.</summary>
	static bool HasLabel(System.Collections.Immutable.ImmutableArray<BoundStatement> statements)
	{
		foreach (var statement in statements)
			if (statement is BoundLabelStatement)
				return true;
		return false;
	}

	/// <summary>A traced <c>bool</c> test, kept a <c>bool</c>, as <see cref="Bool"/> keeps the test itself: <see cref="Traced"/> without a <see cref="ReqqValue"/> unless it is shown.</summary>
	Eval<bool> TracedBool(BoundTraced traced)
	{
		if (!tracing)
			return Bool(traced.Value);
		var value = Bool(traced.Value);
		var text = traced.Text;
		return m =>
		{
			var tracer = m.Tracer!;
			if (text is not null && tracer.Setting >= TraceSetting.All)
				tracer.Clause(text);
			var result = value(m);
			if (tracer.Setting == TraceSetting.Results)
				tracer.Result(ReqqValue.From(result));
			return result;
		};
	}

	/// <summary>A value shown at <c>trace results</c> once it is known; with a text, a test's clause shown first, from <c>trace all</c> on.</summary>
	Eval<ReqqValue> Traced(BoundTraced traced)
	{
		if (!tracing)
			return Expression(traced.Value);
		var value = Expression(traced.Value);
		if (traced.Text is not { } text)
		{
			return m =>
			{
				var result = value(m);
				var tracer = m.Tracer!;
				if (tracer.Setting == TraceSetting.Results)
					tracer.Result(result);
				return result;
			};
		}

		return m =>
		{
			var tracer = m.Tracer!;
			if (tracer.Setting >= TraceSetting.All)
				tracer.Clause(text);
			var result = value(m);
			if (tracer.Setting == TraceSetting.Results)
				tracer.Result(result);
			return result;
		};
	}
}
