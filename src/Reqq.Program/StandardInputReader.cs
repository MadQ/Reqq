using System.Text;

namespace Reqq.Programs;

/// <summary>
/// Standard input for a script's <c>parse pull</c>, opened at its first read: a script that pulls nothing costs nothing
/// for it, which matters to the command's cold start. Redirected, it is read as UTF-8, as a script's source is, since
/// <see cref="Console.In"/> would decode it in the console's code page; typed at a console, it is <see cref="Console.In"/>.
/// One read at a time, as <see cref="Console.In"/> is: a script's lambdas may pull from other threads, and a
/// <see cref="StreamReader"/> is not safe to share between them, nor is opening it twice.
/// </summary>
/// <param name="shared">The reader to read with, where something else reads the same input too, as the REPL does.</param>
public sealed class StandardInputReader(TextReader? shared = null) : TextReader
{
	/// <summary>How long a console's read that ended with nothing waits for a Ctrl+C: it comes within a few milliseconds, and only Ctrl+Z waits this long.</summary>
	static readonly TimeSpan InterruptTime = TimeSpan.FromMilliseconds(500);

	readonly Lock gate = new();
	TextReader? reader = shared;

	TextReader Reader => reader ??= Console.IsInputRedirected ? new StreamReader(Console.OpenStandardInput(), Encoding.UTF8) : Console.In;

	/// <summary>
	/// The next line, or null at the end. At a Windows console Ctrl+C ends the read with null too, often before the handlers of
	/// <see cref="Console.CancelKeyPress"/> have run: the caller would find its run not cancelled, and take it for the end of
	/// the input. So a null waits for them. The handler here is the last added, so it is called after the one that cancels the run.
	/// </summary>
	public override string? ReadLine()
	{
		lock (gate)
		{
			if (Console.IsInputRedirected)
				return Reader.ReadLine();
			// Not disposed, as the handler may still be running when the wait is over.
			var interrupted = new ManualResetEventSlim();
			ConsoleCancelEventHandler signal = (_, _) => interrupted.Set();
			Console.CancelKeyPress += signal;
			try
			{
				var line = Reader.ReadLine();
				if (line is null)
					interrupted.Wait(InterruptTime);
				return line;
			}
			finally
			{
				Console.CancelKeyPress -= signal;
			}
		}
	}

	/// <inheritdoc/>
	public override int Read() { lock (gate) return Reader.Read(); }

	/// <inheritdoc/>
	public override int Peek() { lock (gate) return Reader.Peek(); }
}
