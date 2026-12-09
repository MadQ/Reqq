using System.Globalization;

namespace Reqq.Runtime;

/// <summary>
/// The base of the class the IL tier compiles a script to. The compiled class adds the script's
/// procedures as methods and its exposed top-level variables as fields; this class holds what
/// every script needs from its host.
/// </summary>
/// <remarks>
/// Each compiled method keeps the number of the statement it is running in a local, and catches a
/// <see cref="ReqqException"/> only to call <see cref="Locate"/> and rethrow. The innermost method
/// sees the error first, and <see cref="ReqqException.Locate"/> keeps the first place, so the error
/// says where it happened, as the interpreter's does.
/// </remarks>
public abstract class CompiledScript
{
	/// <summary>Where <c>say</c> writes.</summary>
	protected readonly TextWriter Output;

	/// <summary>The culture values are formatted in (numeric model §6).</summary>
	protected readonly CultureInfo Culture;

	readonly string? path;
	readonly int[] places;

	/// <summary>
	/// A script that writes to <paramref name="output"/> and formats with <paramref name="culture"/>.
	/// <paramref name="places"/> holds a line and a column (from 1) per statement number, for
	/// <see cref="Locate"/>.
	/// </summary>
	protected CompiledScript(TextWriter output, CultureInfo culture, string? path, int[] places)
	{
		Output = output;
		Culture = culture;
		this.path = path;
		this.places = places;
	}

	/// <summary>
	/// Runs the script's top level. Returns the value of its <c>exit</c> (or top-level
	/// <c>return</c>), null when it has none.
	/// </summary>
	public abstract ReqqValue Run();

	/// <summary>Records that <paramref name="error"/> happened in statement number <paramref name="statement"/>.</summary>
	protected void Locate(ReqqException error, int statement) =>
		error.Locate(path, places[2 * statement], places[2 * statement + 1]);
}
