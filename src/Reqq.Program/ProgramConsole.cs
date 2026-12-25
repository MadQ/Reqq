using System.Globalization;
using System.Numerics;
using System.Text;
using Reqq.Runtime;

namespace Reqq.Programs;

/// <summary>What a script's end and its errors are to the console it runs at (language design §12, <i>The <c>reqq</c> command</i>).</summary>
public static class ProgramConsole
{
	/// <summary>The exit code of a script Ctrl+C stopped (RQ1010): 128 plus SIGINT's 2, as a shell reports an interrupted command.</summary>
	const int Interrupted = 130;

	/// <summary>
	/// Makes redirected output UTF-8 without a BOM, the encoding scripts are read in (language design §12, #22). A console is
	/// left to the platform, as <see cref="Console.OutputEncoding"/> would change its code page for the shell too.
	/// </summary>
	public static void UseUtf8()
	{
		if (Console.IsOutputRedirected)
			Console.SetOut(Utf8(Console.OpenStandardOutput()));
		if (Console.IsErrorRedirected)
			Console.SetError(Utf8(Console.OpenStandardError()));
	}

	/// <summary>
	/// A writer of UTF-8 without a BOM to <paramref name="stream"/>, flushed at every write and synchronized, as .NET's own
	/// redirected console writer is: what the script said is out when it ends or fails, and in order with standard error.
	/// </summary>
	static TextWriter Utf8(Stream stream) =>
		TextWriter.Synchronized(new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true });

	/// <summary>
	/// Writes the error that ended a script to standard error, with where it happened or else the script's <paramref name="path"/>:
	/// Reqq's own by its ID, a .NET exception by its type's name, or any by <paramref name="id"/>. Gives the exit code.
	/// </summary>
	public static int WriteError(Exception error, string path, string? id = null)
	{
		var (name, message) = Describe(error);
		Console.Error.WriteLine($"{Place(error) ?? path}: error {id ?? name}: {message}");
		return error is ReqqCanceledException ? Interrupted : 1;
	}

	/// <summary>Writes a line to standard error for an <c>async</c> call's error that nobody awaited and the script's end drops: the exit code does not show it.</summary>
	public static void WriteDropped(Exception error)
	{
		var (name, message) = Describe(error);
		Console.Error.WriteLine($"{(Place(error) is { } place ? $"{place}: " : "")}warning: an async call that nobody awaited failed: {name}: {message}");
	}

	static (string Id, string Message) Describe(Exception error) => error switch
	{
		ReqqException reqq => (reqq.Id, reqq.Description),
		ReqqCanceledException canceled => (canceled.Id, canceled.Description),
		_ => (error.GetType().Name, error.Message),
	};

	/// <summary>Where <paramref name="error"/> happened, in the form compilers use, <c>hello.reqq(3,5)</c>; null when it did not come out of a script.</summary>
	static string? Place(Exception error) =>
		ScriptErrors.TryGetPlace(error, out var path, out var line, out var column) ? $"{path}({line},{column})" : null;

	/// <summary>
	/// The process's exit code for a script's <c>exit</c> value: the value, when it is an integer that
	/// fits an <c>int</c>; otherwise 0, and the value, if any, written out as <c>say</c> writes it.
	/// </summary>
	public static int ExitCode(object? value)
	{
		if (value is null)
			return 0;
		if (AsInt(value) is { } code)
			return code;

		// say's own formatter, in the culture the engine ran in (the current one: the command sets
		// none). Once #culture lets a script pin its own, the engine has to report it for this to
		// stay in step with say.
		Console.Out.WriteLine(ReqqText.Format(ReqqValue.FromObject(value), CultureInfo.CurrentCulture));
		return 0;
	}

	/// <summary><paramref name="value"/> as an <c>int</c>, when it is an integer that fits one; otherwise null.</summary>
	static int? AsInt(object value) => value switch
	{
		int v => v,
		short v => v,
		sbyte v => v,
		byte v => v,
		ushort v => v,
		long v when v is >= int.MinValue and <= int.MaxValue => (int)v,
		uint v when v <= int.MaxValue => (int)v,
		ulong v when v <= int.MaxValue => (int)v,
		nint v when v is >= int.MinValue and <= int.MaxValue => (int)v,
		nuint v when v <= int.MaxValue => (int)v,
		Int128 v when v >= int.MinValue && v <= int.MaxValue => (int)v,
		UInt128 v when v <= int.MaxValue => (int)v,
		BigInteger v when v >= int.MinValue && v <= int.MaxValue => (int)v,
		_ => null,
	};
}

/// <summary>
/// Ctrl+C while a script runs, until it is disposed: the first one cancels <see cref="Token"/>, which stops the run at its next
/// check (RQ1010, where it stopped); a second one, for a run that waits in a .NET call and so never gets there, ends the
/// process as Ctrl+C always does.
/// </summary>
public sealed class Interrupt : IDisposable
{
	readonly CancellationTokenSource cancel = new();

	/// <summary>Starts to listen for Ctrl+C.</summary>
	public Interrupt() => Console.CancelKeyPress += Stop;

	/// <summary>Cancelled by the first Ctrl+C.</summary>
	public CancellationToken Token => cancel.Token;

	void Stop(object? sender, ConsoleCancelEventArgs e)
	{
		if (cancel.IsCancellationRequested)
			return;
		e.Cancel = true;
		cancel.Cancel();
	}

	/// <summary>Leaves Ctrl+C to the process again.</summary>
	public void Dispose() => Console.CancelKeyPress -= Stop;
}
