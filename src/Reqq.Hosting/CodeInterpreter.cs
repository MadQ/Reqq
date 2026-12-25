using System.Collections.Immutable;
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
/// made for each program that interprets code, whose <paramref name="sites"/> say what the variables its
/// <c>interpret</c>s give the code are, and whose run may pause, <paramref name="canPause"/>, or is a line
/// typed at a pause, <paramref name="isTypedLine"/>. The code's <c>requires</c> are resolved by
/// <paramref name="modules"/>, the script's resolver, from the file each <c>interpret</c> is in, or
/// from <paramref name="from"/> where that has no path: the code of an <c>interpret</c> has none, so
/// code it interprets in turn counts from where its own counted. <paramref name="fromName"/> is that
/// file's name as a trace shows a module's (<see cref="InterpretSite.FromName"/>), so the code's modules
/// are named from the script's folder too.
/// </summary>
sealed class CodeInterpreter(ProgramCache cache, TypeScope types, ImmutableArray<InterpretSite> sites, bool canPause, bool isTypedLine, ModuleResolver? modules, string from, string fromName)
{
	/// <summary>
	/// An <see cref="InterpretCode"/>: RQ1009 when the code does not compile, listing its errors with
	/// their places in the code, and with the types it needs that were not granted, so a host learns
	/// what to grant as it does from <see cref="RunResult.MissingGrants"/>.
	/// </summary>
	public void Run(string code, bool abutment, bool isChecked, int list, VariableCell[] variables, InterpretContext context)
	{
		var site = sites[list];
		// The code shares the script's run, and its setting (language design §7, Tracing), so it is able to trace; it may turn
		// pausing on only in a run that can pause. A line typed at a pause, and the code of an interpret in one, which is the line's
		// own code, run with tracing suspended and are bound untraced.
		var trace = site.IsPause || isTypedLine ? TraceBinding.Untraced : canPause ? TraceBinding.Pauses : TraceBinding.Traces;
		var cached = cache.Get(code, "", types, abutment, site.Given, isChecked, trace: trace, modules: modules,
			from: site.From.Length > 0 ? site.From : from, fromName: site.From.Length > 0 ? site.FromName : fromName);
		if (cached.Program.HasErrors)
			throw ReqqErrors.InterpretedCodeErrors(string.Join(" ", cached.Diagnostics.Where(d => d.Severity == ScriptSeverity.Error).Select(d => $"({d.Line},{d.Column}) {d.Id}: {d.Message}")), cached.Program.MissingGrants, cached.Program.MissingNamespaces, typed: site.IsPause);
		// The code's own interprets give their code variables by its lists, not by this program's.
		ScriptInterpreter.RunInterpreted(cached.Program, cached.Environments, context, variables, cached.Hook(cache));
	}
}
