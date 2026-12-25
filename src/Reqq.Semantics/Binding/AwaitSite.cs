using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>
/// <c>await</c> on a <c>dynamic</c> value (.NET interop §2, <i>Awaiting</i>): the awaitable pattern
/// found on its run-time type, once per type, then awaited as a value of a static type is. A null
/// value is RQ1004, one that cannot be awaited RQ1005; a <c>GetResult()</c> that returns nothing
/// gives null, as a <c>dynamic</c> call to such a method does.
/// </summary>
sealed class AwaitSite(string receiver) : DynamicSite(receiver, "await it")
{
	sealed record Plan(MethodInvoker GetAwaiter, MethodInvoker IsCompleted, MethodInvoker GetResult, bool ReturnsNothing);

	readonly ConcurrentDictionary<Type, Plan> plans = new();

	/// <summary>Writes the site down for a built program (<see cref="ProgramSites"/>).</summary>
	internal void Write(SiteWriter writer) => writer.Text(ReceiverText);

	/// <summary>Makes the site that <see cref="Write"/> wrote down.</summary>
	internal static AwaitSite Read(SiteReader reader) => new(reader.Text()!);

	/// <inheritdoc/>
	public override ReqqValue Invoke(ReqqValue receiver, ReqqValue[] arguments)
	{
		var target = Receive(receiver).ToObject()!;
		var plan = plans.GetOrAdd(target.GetType(), static type => Awaitable.Find(type, out var why) is { } found
			? new(MethodInvoker.Create(found.GetAwaiter), MethodInvoker.Create(found.IsCompleted.GetMethod!), MethodInvoker.Create(found.GetResult),
				found.GetResult.ReturnType == typeof(void))
			: throw ReqqErrors.NoUsableMember($"'{TypeSymbol.From(type).Name}' cannot be awaited: {why}."));

		// A struct awaiter stays in its box, so GetResult sees what OnCompleted saw.
		var awaiter = (INotifyCompletion)DynamicBinder.Call(plan.GetAwaiter, target, [])!;
		var isCompleted = (bool)DynamicBinder.Call(plan.IsCompleted, awaiter, [])!;
		// The binder gives the run as the one argument, so that cancelling it ends the wait.
		Awaiting.Wait(awaiter, isCompleted, (ScriptRun)arguments[0].ToObject()!, target);
		var result = DynamicBinder.Call(plan.GetResult, awaiter, []);
		return plan.ReturnsNothing ? ReqqValue.Null : ReqqValue.FromObject(result);
	}
}
