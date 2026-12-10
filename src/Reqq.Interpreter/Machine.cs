using System.Globalization;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Interpreter;

/// <summary>
/// How control leaves a statement. <c>leave</c>, <c>iterate</c>, <c>jump</c> and <c>return</c> are
/// statuses passed outward until the loop, block or call they target takes them; the
/// <see cref="Machine"/> says which loop or label that is.
/// </summary>
enum Flow : byte { Normal, Leave, Iterate, Jump, Return }

/// <summary>A compiled statement: runs it, and says how control leaves it.</summary>
delegate Flow Code(Machine m);

/// <summary>A compiled expression: evaluates it.</summary>
delegate T Eval<T>(Machine m);

/// <summary>
/// The state of one run, passed to every closure: the closures of a program hold nothing of a run,
/// so runs on several threads share them. Fields rather than properties, as every closure reads them.
/// </summary>
sealed class Machine
{
	public readonly TextWriter Output;
	public readonly CultureInfo Culture;

	/// <summary>The top level's variables, also when a procedure reads them through <c>expose</c>.</summary>
	public readonly ReqqValue[] Globals;

	/// <summary>The running procedure's variables; the top level's at the top level.</summary>
	public ReqqValue[] Locals;

	/// <summary>Where a leave or iterate is going, while its <see cref="Flow"/> travels outward.</summary>
	public LoopSymbol? FlowLoop;

	/// <summary>Where a jump is going, while its <see cref="Flow"/> travels outward.</summary>
	public LabelSymbol? FlowLabel;

	/// <summary>The value of a <c>return</c> (or top-level <c>exit</c>), on its way to the call it returns from.</summary>
	public ReqqValue ReturnValue;

	/// <summary>The statement running, for the place of a run-time error.</summary>
	public BoundStatement? Current;

	/// <summary>How many procedure calls are running, against <see cref="ReqqException.MaxCallDepth"/>.</summary>
	public int Depth;

	public Machine(TextWriter output, CultureInfo culture, int globals)
	{
		Output = output;
		Culture = culture;
		Globals = new ReqqValue[globals];
		Locals = Globals;
	}
}
