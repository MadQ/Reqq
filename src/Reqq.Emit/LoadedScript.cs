using System.Globalization;
using System.Reflection;
using Reqq.Runtime;

namespace Reqq.Emit;

/// <summary>
/// A compiled script loaded into a collectible load context of its own, ready to run any number of
/// times: each <see cref="Run"/> is a new instance of the script's class, so runs share no state and
/// may overlap. Loading and JIT-compiling the script is paid once, by the first run (language design
/// §11, <see href="https://github.com/MadQ/Reqq/issues/3">#3</see>).
/// </summary>
/// <remarks>
/// <see cref="Dispose"/> unloads the context; a run still in progress keeps the code alive until it
/// returns, since a collectible context unloads only once nothing refers to it. A loaded script that
/// is never disposed is unloaded too, once nothing holds it: the context is then finalized, and that
/// starts the unload. <see cref="Dispose"/> only makes it sooner.
/// </remarks>
public sealed class LoadedScript : IDisposable
{
	readonly ScriptLoadContext context;
	readonly ConstructorInvoker constructor;
	readonly CompiledImage image;
	int disposed;

	internal LoadedScript(CompiledImage image, System.Collections.Immutable.ImmutableArray<Assembly> libraries)
	{
		context = new(libraries);
		this.image = image;
		var assembly = context.LoadFromStream(new MemoryStream(image.Assembly), image.Symbols is { } symbols ? new MemoryStream(symbols) : null);
		var type = assembly.GetType(ScriptBuilder.TypeName, throwOnError: true)!;
		constructor = ConstructorInvoker.Create(type.GetConstructor(Members.ScriptConstructorParameters)!);
	}

	/// <summary>
	/// A new instance of the script for an interpreted run that moves to it (language design §11, <i>Tiering</i>), with the
	/// run's <paramref name="output"/>, <paramref name="culture"/> (the run's own, its <c>#culture</c> already applied),
	/// <paramref name="arguments"/>, <paramref name="environments"/> and <paramref name="interpret"/>. The run then takes it
	/// into itself (<see cref="CompiledScript.Adopt"/>) and calls its procedures (<see cref="CompiledScript.Call"/>).
	/// </summary>
	/// <exception cref="ObjectDisposedException">The script was disposed.</exception>
	public CompiledScript Create(TextWriter output, CultureInfo culture, string[] arguments, Delegate[] environments, InterpretCode? interpret)
	{
		ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
		return (CompiledScript)constructor.Invoke([output, culture, arguments, environments, image.Paths, image.Places, image.Sites, interpret]);
	}

	/// <summary>
	/// Runs the script, writing what it says to <paramref name="output"/> and formatting with
	/// <paramref name="culture"/>, with <paramref name="arguments"/> for <c>parse arg</c> (none when
	/// null). Returns the value of its <c>exit</c> (or top-level <c>return</c>),
	/// null when it has none. A run-time error is thrown with its place: a <see cref="ReqqException"/>,
	/// or the .NET exception C# would have thrown (<see cref="ScriptErrors.TryGetPlace"/>).
	/// </summary>
	/// <remarks>
	/// <paramref name="interpret"/> runs the script's <c>interpret</c>s (language design §9); a script that
	/// has one fails there when it is null. <paramref name="cancellationToken"/> cancels the run at its
	/// next loop pass, <c>jump</c>, call or <c>interpret</c> (<see cref="CompiledScript.Execute"/>).
	/// <paramref name="tracer"/> shows its clauses when it traces (language design §7, <i>Tracing</i>); a program
	/// that can trace or interprets and gets none has one of its own, writing to <paramref name="output"/> and starting <c>off</c>.
	/// <paramref name="threads"/> are where the bodies of its <c>async</c> calls run (<see cref="ScriptRun.Threads"/>), and
	/// <paramref name="errors"/> is where its <c>warn</c> writes (<see cref="ScriptRun.ErrorOutput"/>). <paramref name="dropped"/> is given the errors
	/// of its <c>async</c> calls that do not end it (<see cref="ScriptRun.AsyncErrorDropped"/>).
	/// </remarks>
	/// <exception cref="ObjectDisposedException">The script was disposed.</exception>
	/// <exception cref="ReqqCanceledException">The run was cancelled, with the place it had got to.</exception>
	public ReqqValue Run(TextWriter output, CultureInfo culture, string[]? arguments = null, Delegate[]? environments = null, InterpretCode? interpret = null, CancellationToken cancellationToken = default, ScriptTracer? tracer = null, TextReader? input = null, ScriptThreadSource? threads = null, TextWriter? errors = null, Action<Exception>? dropped = null)
	{
		ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
		environments ??= [];
		// Checked before the run, as the interpreter checks it, rather than failing at the first command.
		if (environments.Length < image.Environments)
			throw new ArgumentException($"The program sends commands to {image.Environments} environment(s), and {environments.Length} handler(s) were given.", nameof(environments));
		// The script's #culture takes the place of the host's, as on the interpreter.
		var script = (CompiledScript)constructor.Invoke([output, image.Culture ?? culture, arguments ?? [], environments, image.Paths, image.Places, image.Sites, interpret]);
		if (tracer is null && image.NeedsTracer)
			tracer = new ScriptTracer(output, image.Culture ?? culture);
		try
		{
			return script.Execute(cancellationToken, tracer, input, threads, errors, dropped);
		}
		catch (Exception error) when (script.Unwrap(error) is { } inner)
		{
			// exit or an error in a lambda that .NET code wrapped (List.Sort): the lambda body's filter gave the error its place.
			return ScriptErrors.Finish(inner);
		}
	}

	/// <summary>Unloads the script's code, once no run is using it any more.</summary>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref disposed, 1) == 0)
			context.Unload();
	}
}
