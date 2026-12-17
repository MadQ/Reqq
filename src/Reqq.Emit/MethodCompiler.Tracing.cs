using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Emit;

// Tracing (language design §7, Tracing), as the interpreter's ClosureCompiler.Tracing does it. Only a
// program that can trace or interprets has these nodes (BoundProgram.NeedsTracer), and a run of one
// always has a tracer (LoadedScript.Run), so the code loads CompiledScript.Tracer without a null check. The clause texts are the binder's, as
// ldstr constants, so both tiers show the same lines.
sealed partial class MethodCompiler
{
	/// <summary>
	/// Whether this method traces: false in the method of a body's copy without tracing (<see cref="ScriptBuilder.TracedTwin"/>),
	/// where trace points and <c>trace</c>s are nothing and a traced value is just its value.
	/// </summary>
	bool tracing = true;

	/// <summary>Pushes the run's tracer.</summary>
	void EmitTracer()
	{
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldfld, Members.Tracer);
	}

	/// <summary>Branches to <paramref name="skip"/> when the setting is below <paramref name="level"/>.</summary>
	void EmitSkipBelow(TraceSetting level, Label skip)
	{
		EmitTracer();
		il.Emit(OpCodes.Ldfld, Members.TraceSettingField);
		il.Emit(OpCodes.Ldc_I4, (int)level);
		il.Emit(OpCodes.Blt, skip);
	}

	/// <summary>Branches to <paramref name="skip"/> unless the setting is <c>results</c>.</summary>
	void EmitSkipUnlessResults(Label skip)
	{
		EmitTracer();
		il.Emit(OpCodes.Ldfld, Members.TraceSettingField);
		il.Emit(OpCodes.Ldc_I4, (int)TraceSetting.Results);
		il.Emit(OpCodes.Bne_Un, skip);
	}

	void EmitClause(string text)
	{
		EmitTracer();
		il.Emit(OpCodes.Ldstr, text);
		il.Emit(OpCodes.Callvirt, Members.TraceClause);
	}

	/// <summary><c>trace setting</c>, <c>trace value text</c> (RQ1013 for a word that names none), or a procedure giving its caller's setting back.</summary>
	void EmitTrace(BoundTrace trace)
	{
		if (trace.Value is null)
		{
			Mark(trace);
			EmitTracer();
			il.Emit(OpCodes.Ldc_I4, (int)trace.Setting);
			il.Emit(OpCodes.Stfld, Members.TraceSettingField);
			return;
		}

		if (trace.Value.Type == TypeSymbol.Int)
		{
			// A procedure's finally: no place of its own, as the procedure's last statement keeps it.
			EmitTracer();
			Emit(trace.Value);
			il.Emit(OpCodes.Callvirt, Members.TraceRestore);
			return;
		}

		// The text waits in a local, not on top of the tracer: an expression may open a try, which needs the stack empty.
		Mark(trace);
		var text = Spill(trace.Value);
		EmitTracer();
		il.Emit(OpCodes.Ldloc, text);
		Free(text);
		il.Emit(OpCodes.Callvirt, Members.TraceSet);
	}

	/// <summary>A clause's trace: its text from its level on, and its result, evaluated only then, at <c>trace results</c>.</summary>
	void EmitTracePoint(BoundTracePoint point)
	{
		var skip = il.DefineLabel();
		EmitSkipBelow(point.Level, skip);
		EmitClause(point.Text);
		if (point.Result is { } result)
		{
			EmitSkipUnlessResults(skip);
			var value = Spill(result);
			EmitTracer();
			il.Emit(OpCodes.Ldloc, value);
			Free(value);
			EmitToDynamic(result.Type);
			il.Emit(OpCodes.Callvirt, Members.TraceResult);
		}

		il.MarkLabel(skip);
	}

	/// <summary>A value shown at <c>trace results</c> once it is known; with a text, a test's clause shown first, from <c>trace all</c> on.</summary>
	void EmitTraced(BoundTraced traced)
	{
		if (traced.Text is { } text)
		{
			var quiet = il.DefineLabel();
			EmitSkipBelow(TraceSetting.All, quiet);
			EmitClause(text);
			il.MarkLabel(quiet);
		}

		var value = Spill(traced.Value);
		var skip = il.DefineLabel();
		EmitSkipUnlessResults(skip);
		EmitTracer();
		il.Emit(OpCodes.Ldloc, value);
		EmitToDynamic(traced.Value.Type);
		il.Emit(OpCodes.Callvirt, Members.TraceResult);
		il.MarkLabel(skip);
		il.Emit(OpCodes.Ldloc, value);
		Free(value);
	}
}
