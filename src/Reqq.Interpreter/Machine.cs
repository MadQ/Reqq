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

	/// <summary>
	/// The frames of the running procedure calls, one after another: a call's variables are
	/// <c>Stack[Base + slot]</c>. Grown when a call needs more, so read it again after anything that can
	/// call. Above <see cref="Top"/> it is always cleared, so a new frame starts out null and a returned
	/// one holds on to nothing.
	/// </summary>
	public ReqqValue[] Stack = [];

	/// <summary>Where the running procedure's frame starts in <see cref="Stack"/>.</summary>
	public int Base;

	/// <summary>Where the next frame goes in <see cref="Stack"/>.</summary>
	public int Top;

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
	}

	/// <summary>Takes <paramref name="size"/> slots at <see cref="Top"/> for a frame, and returns where they start.</summary>
	public int Push(int size)
	{
		var frame = Top;
		var top = frame + size;
		if (top > Stack.Length)
			Array.Resize(ref Stack, Math.Max(top, Math.Max(Stack.Length * 2, 64)));
		Top = top;
		return frame;
	}

	/// <summary>Gives back the frame <see cref="Push"/> took, cleared.</summary>
	public void Pop(int frame, int size)
	{
		Stack.AsSpan(frame, size).Clear();
		Top = frame;
	}
}
