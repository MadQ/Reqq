using System.Globalization;
using Reqq.Emit;
using Reqq.Hosting;
using Reqq.Interpreter;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Benchmarks;

/// <summary>
/// The stack one Reqq call takes on each tier, for each kind of call (#2): <c>--stack</c> on the
/// command line instead of a benchmark filter. Not a BenchmarkDotNet benchmark: it measures bytes,
/// not time.
/// </summary>
/// <remarks>
/// <para>
/// For each kind, <c>depth(n)</c> recurses n calls deep. The probe finds, by binary search, the most
/// stack it can take up in front of the run with <c>depth(n)</c> still finishing, for two values of
/// n; the difference of the two, over the difference of the n, is the stack of one call. Taking it
/// as a difference leaves out what does not grow with the depth (the run's own frames, and the room
/// <see cref="System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack"/> keeps),
/// and both n stay under the call limit, so RQ1003 never decides the answer.
/// </para>
/// <para>
/// Each attempt runs on a thread of its own, with the stack taken up by a <c>stackalloc</c> in the
/// frame that calls the run. The JIT matters: run it as it is for warmed-up code, with
/// <c>DOTNET_TC_CallCounting=0</c> for code that stays at tier 0 (what a script's first deep
/// recursion runs on), and with <c>DOTNET_TieredCompilation=0</c> for fully optimized code.
/// </para>
/// </remarks>
static class StackProbe
{
	enum Kind
	{
		/// <summary>A procedure calling itself: the plain case.</summary>
		Procedure,
		/// <summary>A procedure calling itself through a lambda it makes: a procedure and a lambda call per level.</summary>
		Lambda,
		/// <summary>The same through .NET code that calls the lambda: a procedure, .NET and a lambda per level.</summary>
		Callback,
		/// <summary>
		/// A procedure calling itself inside a <c>try</c>. Its <c>catch</c> does not take the stack error
		/// the probe ends on: a catch that raised it again would raise it a level at a time from on top of
		/// the frames it came from, on a stack that is nearly full by design.
		/// </summary>
		Try,
		/// <summary>A procedure calling itself eight levels deep in an expression.</summary>
		Expression,
	}

	static readonly Dictionary<Kind, string> bodies = new()
	{
		[Kind.Procedure] = """
			return 1 + depth(n - 1)
			""",
		[Kind.Lambda] = """
			next = lam (k as int) to depth(k)
			return 1 + next(n - 1)
			""",
		[Kind.Callback] = """
			return 1 + Callbacks.Apply(lam (k as int) to depth(k), n - 1)
			""",
		[Kind.Try] = """
			try
				return 1 + depth(n - 1)
			catch e as ArgumentException
				raise
			end
			""",
		[Kind.Expression] = """
			return 1 + (1 * (0 + (1 * (0 + (1 * (0 + (1 * depth(n - 1))))))))
			""",
	};

	const int ThreadStack = 16 * 1024 * 1024;
	const int Shallow = 300;
	const int Deep = 900;

	static readonly CultureInfo culture = CultureInfo.InvariantCulture;

	public static void Run()
	{
		Console.WriteLine($"Stack per level of recursion, in bytes ({Shallow} and {Deep} calls deep; a lambda level is two calls).");
		Console.WriteLine($"DOTNET_TieredCompilation={Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "(unset)"}, DOTNET_TC_CallCounting={Environment.GetEnvironmentVariable("DOTNET_TC_CallCounting") ?? "(unset)"}");
		Console.WriteLine();
		Console.WriteLine($"{"Kind",-12}{"Interpreter",12}{"Compiled",12}");
		foreach (var kind in Enum.GetValues<Kind>())
		{
			var interpreted = PerCall(kind, ExecutionTier.Interpreter);
			var compiled = PerCall(kind, ExecutionTier.Compiled);
			Console.WriteLine($"{kind,-12}{interpreted,12:N0}{compiled,12:N0}");
		}
	}

	static double PerCall(Kind kind, ExecutionTier tier)
	{
		// A lambda's call counts against the limit too, so a level of those is two calls.
		var calls = kind is Kind.Lambda or Kind.Callback ? 2 : 1;
		var shallow = Bind(kind, Shallow / calls);
		var deep = Bind(kind, Deep / calls);

		// Warm up: under tiered compilation the hot methods move up a tier after some 30 calls and a
		// short delay, and the search below should not see them change in the middle.
		for (var round = 0; round < 3; round++)
		{
			for (var i = 0; i < 40; i++)
				Finishes(deep, tier, 0);
			Thread.Sleep(250);
		}

		return (double)(Room(shallow, tier) - Room(deep, tier)) / ((Deep - Shallow) / calls);
	}

	/// <summary>The most stack, to 16 bytes, that can be taken up in front of <paramref name="program"/> with it still finishing.</summary>
	static int Room(BoundProgram program, ExecutionTier tier)
	{
		// EnsureSufficientExecutionStack throws with less than 128 KB left (64-bit), so the answer lies
		// above that. Never take more than leaves 144 KB: the frames before the run's first stack check
		// need some, and running out there is a stack overflow, which ends the process instead of
		// throwing. The warm-up has JIT-compiled them, on another thread.
		int low = 0, high = ThreadStack - 144 * 1024;
		if (!Finishes(program, tier, low))
			throw new InvalidOperationException("The program does not finish even on the whole thread stack.");
		while (high - low > 16)
		{
			var middle = low + (high - low) / 2;
			if (Finishes(program, tier, middle))
				low = middle;
			else
				high = middle;
		}
		return low;
	}

	static bool Finishes(BoundProgram program, ExecutionTier tier, int taken)
	{
		Exception? error = null;
		var thread = new Thread(() =>
		{
			try
			{
				Take(taken, () => Execute(program, tier));
			}
			catch (Exception e)
			{
				error = e;
			}
		}, ThreadStack);
		thread.Start();
		thread.Join();

		return error switch
		{
			null => true,
			_ when IsStackShort(error) => false,
			_ => throw new InvalidOperationException($"The probe's program failed: {error.Message}", error),
		};
	}

	static bool IsStackShort(Exception? error)
	{
		for (; error is not null; error = error.InnerException)
			if (error is InsufficientExecutionStackException)
				return true;
		return false;
	}

	/// <summary>Runs <paramref name="then"/> with <paramref name="bytes"/> of this thread's stack taken up.</summary>
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	static void Take(int bytes, Action then)
	{
		// The span stays on the stack until this method returns, whether or not it is read again.
		Span<byte> taken = bytes == 0 ? default : stackalloc byte[bytes];
		if (!taken.IsEmpty)
			taken[^1] = 1;
		then();
		if (!taken.IsEmpty)
			GC.KeepAlive(taken[0]);
	}

	static void Execute(BoundProgram program, ExecutionTier tier)
	{
		if (tier == ExecutionTier.Interpreter)
			ScriptInterpreter.Run(program, TextWriter.Null, culture);
		else
			ScriptCompiler.Run(program, TextWriter.Null, culture);
	}

	static BoundProgram Bind(Kind kind, int n)
	{
		var body = string.Join("\n", bodies[kind].Split('\n').Select(line => "\t" + line.TrimEnd('\r')));
		var source = $"""
			exit depth({n})

			procedure depth(n as int) as int
				if n = 1 then return 1
			{body}
			end
			""";
		var program = Binder.Bind(Parser.Parse(SourceText.From(source)), TypeScope.SafeCore.With([typeof(Callbacks)]));
		if (program.HasErrors)
			throw new InvalidOperationException($"The {kind} probe does not compile: {program.Diagnostics[0]}");
		return program;
	}
}

/// <summary>.NET code that calls a lambda back, for <see cref="StackProbe"/>.</summary>
public static class Callbacks
{
	public static int Apply(Func<int, int> f, int x) => f(x);
}
