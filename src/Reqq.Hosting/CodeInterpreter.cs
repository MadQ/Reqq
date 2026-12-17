using Reqq.Interpreter;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Hosting;

/// <summary>
/// Runs the code of a script's <c>interpret</c>s, for one run (language design §9): compiled with the
/// scope the script was compiled with, so with its grants and <c>address</c> environments, kept in the
/// engine's cache of interpreted code, and run on the interpreter in the script's run, whatever tier
/// runs the script. Both tiers call it the same way, so they cannot disagree about the code. One is
/// made for each program that interprets code, <paramref name="program"/>, whose lists say what the
/// variables its <c>interpret</c>s give the code are.
/// </summary>
sealed class CodeInterpreter(ProgramCache cache, TypeScope types, BoundProgram program)
{
	/// <summary>
	/// An <see cref="InterpretCode"/>: RQ1009 when the code does not compile, listing its errors with
	/// their places in the code, and with the types it needs that were not granted, so a host learns
	/// what to grant as it does from <see cref="RunResult.MissingGrants"/>.
	/// </summary>
	public void Run(string code, bool abutment, bool isChecked, int list, VariableCell[] variables, InterpretContext context)
	{
		var given = list < 0 ? null : program.InterpretLists[list];
		// Always able to trace: the code shares the script's run, and its setting (language design §7, Tracing).
		var cached = cache.Get(code, "", types, abutment, given, isChecked, trace: true);
		if (cached.Program.HasErrors)
			throw ReqqErrors.InterpretedCodeErrors(string.Join(" ", cached.Diagnostics.Where(d => d.Severity == ScriptSeverity.Error).Select(d => $"({d.Line},{d.Column}) {d.Id}: {d.Message}")), cached.Program.MissingGrants);
		// The code's own interprets give their code variables by its lists, not by this program's.
		ScriptInterpreter.RunInterpreted(cached.Program, cached.Environments, context, variables, cached.Hook(cache));
	}
}
