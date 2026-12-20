using System.Globalization;
using System.Runtime.CompilerServices;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <c>do over</c> and <c>await</c> find an extension <c>GetEnumerator()</c> and <c>GetAwaiter()</c> when the type has none
/// of its own, as C# does (.NET interop §2, decided 2026-12-19). The safe core has no such extension methods, so the
/// conformance suite cannot show it: these tests grant <see cref="Steps"/>, <see cref="Box3"/> and
/// <see cref="StepsExtensions"/>, whose methods make them walkable and awaitable.
/// </summary>
public class ExtensionPatternTests
{
	/// <summary>
	/// A class and a struct with no <c>GetEnumerator()</c> and no <see cref="IEnumerable{T}"/> are walked by the granted
	/// extension methods, on both tiers, and a class with no <c>GetAwaiter()</c> is awaited by one. <c>Steps(3)</c> gives
	/// 1, 2, 3; <c>Box3(2)</c>, a struct the extension takes as <see cref="ISized"/>, gives 1 and 2, each times 100, so
	/// a struct that was not boxed for the interface parameter, or an enumerator called on the wrong value, would print
	/// another total than 306. <c>await Steps(4)</c> gives the awaiter's 40. Before 2026-12-19 each was a compile error
	/// (RQ0146 and RQ0168: not a collection, not awaitable).
	/// </summary>
	[Test]
	public async Task Do_over_and_await_find_extension_methods_on_both_tiers()
	{
		const string script = """
			total = 0
			do n over Steps(3)
				total += n
			end
			do n over Box3(2)
				total += n * 100
			end
			say total
			say await Steps(4)
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Allow([typeof(Steps), typeof(Box3), typeof(ISized), typeof(StepsExtensions)]);
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("306\n40\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// An <c>address</c> command waits for a result <c>await</c> would wait for, including one whose <c>GetAwaiter()</c> is an
	/// extension method (.NET interop §2, built 2026-12-19, #16): the handler gives <c>Steps(2)</c>, one more than its one
	/// argument, which the granted <see cref="StepsExtensions.GetAwaiter(Steps)"/> awaits as 20, and the script adds 1.
	/// A command that did not wait would give a <see cref="Steps"/>, to which <c>+ 1</c> does not compile, so the 21
	/// shows the wait, on both tiers. Before #16 the command gave the <see cref="Steps"/> as it was.
	/// </summary>
	[Test]
	public async Task An_address_command_waits_through_an_extension_GetAwaiter_on_both_tiers()
	{
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
			engine.Allow([typeof(Steps), typeof(StepsExtensions)]);
			engine.Address("steps", command => new Steps(command.ArgumentCount + 1));
			var result = engine.Run("a = 1\nsay (address steps $\"{a}\") + 1\n");
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("21\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// A command whose result two granted extension methods would await equally well is RQ0168, with the same message
	/// <c>await</c> gives, rather than the result given unawaited: <see cref="Twice"/> has a <c>GetAwaiter()</c> in both
	/// <see cref="TwiceExtensions"/> and <see cref="TwiceAgainExtensions"/>. Quietly not waiting would hand the script
	/// a task-like value where <c>await</c> refuses one.
	/// </summary>
	[Test]
	public async Task An_address_command_whose_extension_GetAwaiter_is_ambiguous_is_RQ0168()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Allow([typeof(Twice), typeof(TwiceExtensions), typeof(TwiceAgainExtensions)]);
		engine.Address("twice", _ => new Twice());
		var result = engine.Run("say address twice \"go\"\n");
		await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0168"]);
		await Assert.That(result.Diagnostics[0].Message).Contains("equally well");
	}

	/// <summary>
	/// A command whose result has a <c>GetAwaiter()</c> of its own that gives no awaiter is RQ0168, as <c>await</c> of it
	/// is, rather than the result given unawaited: <see cref="NoAwaiter"/>'s gives an <c>int</c>. Before the review of #16
	/// the command gave the value, so <c>address</c> and <c>await</c> disagreed on what can be waited for.
	/// </summary>
	[Test]
	public async Task An_address_command_whose_own_GetAwaiter_is_no_awaiter_is_RQ0168()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Allow(typeof(NoAwaiter));
		engine.Address("none", _ => new NoAwaiter());
		var result = engine.Run("say address none \"go\"\n");
		await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0168"]);
	}

	/// <summary>
	/// The extension methods are looked for only among the granted types, as every extension method is: without
	/// <see cref="StepsExtensions"/> granted, <c>do over</c> on <see cref="Steps"/> is still not a collection, so a host
	/// that did not grant them does not get them by accident.
	/// </summary>
	[Test]
	public async Task An_extension_method_of_a_type_not_granted_is_not_used()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Allow([typeof(Steps)]);
		var result = engine.Run("do n over Steps(3)\nend\n");
		await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0146"]);
	}

	/// <summary>
	/// A nullable struct walked by an extension <c>GetEnumerator()</c> whose <c>this</c> parameter is the nullable runs no
	/// passes when it is null, on both tiers, as every null collection does in Reqq (language design §5), and is given to
	/// the extension when it has a value. <see cref="LoneExtensions.GetEnumerator(Lone?)"/> yields one item even for a
	/// null, so a tier that called it for the null would print -1: before the fix the IL tier did, and the interpreter did
	/// not. The output is the one item of the <c>Lone</c> with a value, then <c>done</c>.
	/// </summary>
	[Test]
	public async Task A_null_nullable_struct_walked_by_an_extension_runs_no_passes_on_both_tiers()
	{
		const string script = """
			empty as Lone? = null
			do n over empty
				say n
			end
			full as Lone? = Lone()
			do n over full
				say n
			end
			say "done"
			""";
		foreach (var tier in Enum.GetValues<ExecutionTier>())
		{
			var output = new StringWriter { NewLine = "\n" };
			var engine = new ReqqEngine { Output = output, Tier = tier };
			engine.Allow([typeof(Lone), typeof(LoneExtensions)]);
			var result = engine.Run(script);
			await Assert.That(result.Diagnostics).IsEmpty().Because(tier.ToString());
			await Assert.That(output.ToString()).IsEqualTo("1\ndone\n").Because(tier.ToString());
		}
	}

	/// <summary>
	/// Two granted extension methods that take the value equally well are an ambiguity, as in C#, and the error says so
	/// instead of saying the type has no method at all: <see cref="Twice"/> gets a <c>GetEnumerator()</c> and a
	/// <c>GetAwaiter()</c> from both <see cref="TwiceExtensions"/> and <see cref="TwiceAgainExtensions"/>, with the
	/// same parameter, so neither is better. <c>do over</c> is RQ0146 and <c>await</c> RQ0168, each message naming the
	/// two methods.
	/// </summary>
	[Test]
	public async Task Two_extension_methods_that_take_it_equally_well_are_ambiguous()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Allow([typeof(Twice), typeof(TwiceExtensions), typeof(TwiceAgainExtensions)]);
		var result = engine.Run("t = Twice()\ndo n over t\nend\nsay await t\n");
		await Assert.That(result.Diagnostics.Select(d => d.Id)).IsEquivalentTo(["RQ0146", "RQ0168"]);
		foreach (var diagnostic in result.Diagnostics)
			await Assert.That(diagnostic.Message).Contains("equally well");
	}
}

/// <summary>A class whose own <c>GetAwaiter()</c> gives an <c>int</c>, no awaiter: <c>await</c> refuses it, and so does a command.</summary>
public sealed class NoAwaiter
{
	/// <summary>Not an awaiter.</summary>
	public int GetAwaiter() => 0;
}

/// <summary>A struct with no <c>GetEnumerator()</c>, walked as a nullable by <see cref="LoneExtensions"/>.</summary>
public struct Lone;

/// <summary>Makes a <c>Lone?</c> walkable.</summary>
public static class LoneExtensions
{
	/// <summary>One item: 1 for a <see cref="Lone"/>, -1 for a null, which a <c>do over</c> must never ask for.</summary>
	public static IEnumerator<int> GetEnumerator(this Lone? lone)
	{
		yield return lone.HasValue ? 1 : -1;
	}
}

/// <summary>A class that two extension classes, <see cref="TwiceExtensions"/> and <see cref="TwiceAgainExtensions"/>, make walkable and awaitable alike.</summary>
public sealed class Twice;

/// <summary>One of two equal ways to walk and await a <see cref="Twice"/>.</summary>
public static class TwiceExtensions
{
	/// <summary>Nothing to walk.</summary>
	public static IEnumerator<int> GetEnumerator(this Twice twice) => Enumerable.Empty<int>().GetEnumerator();

	/// <summary>Done at once.</summary>
	public static TaskAwaiter GetAwaiter(this Twice twice) => Task.CompletedTask.GetAwaiter();
}

/// <summary>The other of two equal ways to walk and await a <see cref="Twice"/>.</summary>
public static class TwiceAgainExtensions
{
	/// <summary>Nothing to walk.</summary>
	public static IEnumerator<int> GetEnumerator(this Twice twice) => Enumerable.Empty<int>().GetEnumerator();

	/// <summary>Done at once.</summary>
	public static TaskAwaiter GetAwaiter(this Twice twice) => Task.CompletedTask.GetAwaiter();
}

/// <summary>A class with no <c>GetEnumerator()</c> or <c>GetAwaiter()</c> of its own: <see cref="StepsExtensions"/> gives both.</summary>
public sealed class Steps(int count)
{
	/// <summary>How many steps it has.</summary>
	public int Count => count;
}

/// <summary>Something with a size, which <see cref="StepsExtensions.GetEnumerator(ISized)"/> walks.</summary>
public interface ISized
{
	/// <summary>The size.</summary>
	int Size { get; }
}

/// <summary>A struct with no <c>GetEnumerator()</c>, walked as an <see cref="ISized"/>, so it is boxed for the extension.</summary>
public readonly struct Box3(int size) : ISized
{
	/// <inheritdoc/>
	public int Size => size;
}

/// <summary>Extension methods that make <see cref="Steps"/> and <see cref="ISized"/> walkable, and <see cref="Steps"/> awaitable.</summary>
public static class StepsExtensions
{
	/// <summary>1 to the steps' count.</summary>
	public static IEnumerator<int> GetEnumerator(this Steps steps)
	{
		for (var i = 1; i <= steps.Count; i++)
			yield return i;
	}

	/// <summary>1 to the size.</summary>
	public static IEnumerator<int> GetEnumerator(this ISized sized)
	{
		for (var i = 1; i <= sized.Size; i++)
			yield return i;
	}

	/// <summary>A task already done, of the steps' count times 10.</summary>
	public static TaskAwaiter<int> GetAwaiter(this Steps steps) => Task.FromResult(steps.Count * 10).GetAwaiter();
}
