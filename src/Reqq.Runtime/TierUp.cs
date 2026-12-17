using System.Globalization;

namespace Reqq.Runtime;

/// <summary>
/// How an interpreted run that gets hot moves to the IL tier (language design §11, <i>Tiering</i>): its host starts compiling
/// the program when the run is hot (<see cref="Start"/>), and the run asks at its safe points, now and then, for the compiled
/// script to move to (<see cref="Script"/>). The interpreter cannot compile itself (it does not reference the IL tier), so
/// the host, which has both, gives it one of these.
/// </summary>
public abstract class TierUp
{
	/// <summary>Called once, on the run's thread, when the run gets hot: starts compiling the program, off that thread.</summary>
	public abstract void Start();

	/// <summary>
	/// A new instance of the compiled script, for the run to move to, writing to <paramref name="output"/> and so on as the run
	/// does; null while the compile is not done, or when it cannot be (a program that cannot move, a compile that failed).
	/// Called on the run's thread; the run takes the instance into itself (<see cref="CompiledScript.Adopt"/>).
	/// </summary>
	public abstract CompiledScript? Script(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, InterpretCode? interpret);

	/// <summary>
	/// How many safe points a hot run passes between asking for the compiled script (<see cref="Script"/>) while it has none:
	/// about 0.1 ms of interpreted work, so the run moves soon after the compile is done, and asking costs nothing measurable.
	/// </summary>
	public virtual int AskEvery => 4096;
}
