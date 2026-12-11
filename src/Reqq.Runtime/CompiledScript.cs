using System.Globalization;
using System.Runtime.CompilerServices;

namespace Reqq.Runtime;

/// <summary>
/// The base of the class the IL tier compiles a script to. The compiled class adds the script's
/// procedures as methods and its exposed top-level variables as fields; this class holds what
/// every script needs from its host.
/// </summary>
/// <remarks>
/// Each compiled method keeps the number of the statement it is running in a local, and its body
/// has an exception filter that calls <see cref="Locate"/> and never catches. The innermost
/// method's filter runs first, and <see cref="ReqqException.Locate"/> keeps the first place, so the
/// error says where it happened, as the interpreter's does; it is thrown once, not rethrown at
/// every level.
/// </remarks>
public abstract class CompiledScript
{
	/// <summary>Where <c>say</c> writes.</summary>
	protected readonly TextWriter Output;

	/// <summary>The culture values are formatted in (numeric model §6).</summary>
	protected readonly CultureInfo Culture;

	/// <summary>The script's dynamic sites, by the index the compiled code uses (.NET interop §2, <i>Members of <c>dynamic</c> values</i>).</summary>
	protected readonly DynamicSite[] Sites;

	readonly string? path;
	readonly int[] places;
	int depth;

	/// <summary>
	/// A script that writes to <paramref name="output"/> and formats with <paramref name="culture"/>.
	/// <paramref name="places"/> holds a line and a column (from 1) per statement number, for
	/// <see cref="Locate"/>; <paramref name="sites"/> the program's dynamic sites, which the
	/// interpreter's closures share.
	/// </summary>
	protected CompiledScript(TextWriter output, CultureInfo culture, string? path, int[] places, DynamicSite[] sites)
	{
		Output = output;
		Culture = culture;
		this.path = path;
		this.places = places;
		Sites = sites;
	}

	/// <summary>
	/// Runs the script's top level. Returns the value of its <c>exit</c> (or top-level
	/// <c>return</c>), null when it has none.
	/// </summary>
	public abstract ReqqValue Run();

	/// <summary>
	/// The exception filter of every compiled method: records that <paramref name="error"/>, when it
	/// is a <see cref="ReqqException"/>, happened in statement number <paramref name="statement"/>.
	/// Returns false, so the exception goes on unwinding as it was thrown.
	/// </summary>
	protected bool Locate(object error, int statement)
	{
		if (error is ReqqException reqq)
			reqq.Locate(path, places[2 * statement], places[2 * statement + 1]);
		return false;
	}

	/// <summary>
	/// The start of a procedure call: RQ1003 past <see cref="ReqqException.MaxCallDepth"/>, as the
	/// interpreter counts it. The stack check stays as a net for a host that runs a script on a
	/// small stack of its own.
	/// </summary>
	protected void Enter()
	{
		if (depth == ReqqException.MaxCallDepth)
			throw ReqqException.CallTooDeep();
		RuntimeHelpers.EnsureSufficientExecutionStack();
		depth++;
	}

	/// <summary>The end of a procedure call, however it ended.</summary>
	protected void Exit() => depth--;
}
