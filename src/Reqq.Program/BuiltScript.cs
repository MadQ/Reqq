using System.Globalization;
using Reqq.Runtime;

namespace Reqq.Programs;

/// <summary>Makes a new instance of a built script, for one run of it: the program's own code, as it knows the script's places and paths.</summary>
/// <param name="output">Where its <c>say</c> writes.</param>
/// <param name="culture">What it formats and parses numbers in.</param>
/// <param name="arguments">Its arguments.</param>
/// <param name="environments">The handlers of the <c>address</c> environments it uses, in its order.</param>
public delegate CompiledScript ScriptFactory(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments);

/// <summary>
/// The script of a program that <c>reqq --build</c> made, and how it runs (docs/design/compiler.md): the program's <c>Main</c>
/// makes one and calls <see cref="Main"/>. What it does around the script is what the <c>reqq</c> command does, with the same code.
/// </summary>
/// <param name="create">Makes an instance of the script.</param>
/// <param name="path">The script's path as it was built, for an error that has no place.</param>
/// <param name="pinned">The name of the culture its <c>#culture</c> pins, empty for the invariant one; null for none.</param>
/// <param name="traces">Whether it can trace.</param>
/// <param name="environments">The names of the <c>address</c> environments it uses, in its order.</param>
public sealed class BuiltScript(ScriptFactory create, string path, string? pinned, bool traces, string[] environments)
{
	/// <summary>Runs the script as a program, with the console's input and output, and gives the exit code.</summary>
	public int Main(string[] arguments)
	{
		ProgramConsole.UseUtf8();
		try
		{
			using var interrupt = new Interrupt();
			var token = interrupt.Token;
			var exit = ReqqValue.Null;
			ScriptThreads.Run(() => exit = AsyncErrors.Telling(ProgramConsole.WriteDropped, dropped =>
				Run(arguments, Console.Out, Console.Error, new StandardInputReader(), CultureInfo.CurrentCulture, Console.Error, ScriptThreads.ForAsyncCalls, dropped, token)));
			return ProgramConsole.ExitCode(exit.ToObject());
		}
		catch (Exception error)
		{
			return ProgramConsole.WriteError(error, path);
		}
	}

	/// <summary>Runs the script once, with what it is given, on the caller's thread: what it ended with, or the error it ended with, thrown.</summary>
	public ReqqValue Run(string[] arguments, TextWriter output, TextWriter? errors, TextReader? input, CultureInfo culture, TextWriter traceOutput, ScriptThreadSource? threads, Action<Exception>? dropped, CancellationToken cancellationToken)
	{
		if (pinned is not null)
			culture = CultureInfo.GetCultureInfo(pinned);
		// One that is not there is of a command that no code sends: the build refuses any other.
		var handlers = Array.ConvertAll(environments, name => ShellEnvironment.Find(name)!);
		var script = create(output, culture, arguments, handlers);
		var tracer = traces ? new ScriptTracer(traceOutput, culture) : null;
		try
		{
			return script.Execute(cancellationToken, tracer, input, threads, errors, dropped);
		}
		catch (Exception error) when (script.Unwrap(error) is { } inner)
		{
			// As on the IL tier: exit, or an error in a lambda that .NET code wrapped.
			return ScriptErrors.Finish(inner);
		}
	}

}
