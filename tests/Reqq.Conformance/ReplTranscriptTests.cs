using System.Globalization;
using System.Text.RegularExpressions;
using Reqq.Hosting;
using Reqq.Repl;

namespace Reqq.Conformance;

/// <summary>
/// REPL transcripts (language design §13): the lines of a <c>cases/repl/*.repl</c> file, typed into
/// the REPL's loop one at a time, and what the session writes, compared with its <c>.out</c> file.
/// The format is in <c>cases/README.md</c>.
/// </summary>
/// <remarks>
/// <para>
/// A transcript says what the REPL does as a user meets it: which entries keep which variables and
/// procedures, when a line is taken as more of the entry, what an expression says, what an error
/// leaves behind. It goes through <see cref="ReplLoop"/> and <see cref="ReqqSession"/> as the
/// <c>reqq</c> command does, with no prompts, so only what the entries and their errors write is
/// compared. Entries run on the interpreter alone, as every session's do, so there is one run.
/// </para>
/// <para>
/// An error line the loop writes, <c>(2,5): error RQ0100: message</c>, becomes <c>!! (2,5) RQ0100</c>:
/// its place in the entry and its ID, without the message, which would make every transcript churn
/// with every rewording. A place in a procedure an earlier entry defined keeps its name:
/// <c>!! &lt;procedure q&gt;(2,5) RQ0106</c>.
/// </para>
/// </remarks>
public partial class ReplTranscriptTests
{
	/// <summary>A line <c>-- grant: System.IO.File …</c>: the types the host grants the session, by full name, or the namespaces, a name that is no type.</summary>
	[GeneratedRegex(@"^-- grant:(.+)$", RegexOptions.Multiline)]
	private static partial Regex GrantLine();

	/// <summary>An error line as the loop writes it: an optional place (a path, which may hold blanks, and a line and column), <c>error</c>, the ID, the message.</summary>
	[GeneratedRegex(@"^(?:(.*?\(\d+,\d+\)): )?error (\S+): .*$", RegexOptions.Multiline)]
	private static partial Regex ErrorLine();

	static string CasesRoot => Path.Combine(AppContext.BaseDirectory, "cases");

	/// <summary>Every transcript, as its path under <c>cases/</c>.</summary>
	public static IEnumerable<string> Transcripts() =>
		Directory.EnumerateFiles(CasesRoot, "*.repl", SearchOption.AllDirectories)
			.Select(file => Path.GetRelativePath(CasesRoot, file).Replace('\\', '/'))
			.Order(StringComparer.Ordinal);

	/// <summary>
	/// A transcript writes exactly its <c>.out</c> file: each entry's output and errors in the order
	/// the lines were typed, then <c>=> value</c> when an entry ended the session with <c>exit</c> and a
	/// value. The input is the file as it is, comments included, as a user would type them: a comment
	/// on its own is an entry that does nothing.
	/// </summary>
	/// <remarks>
	/// The session's host lets <c>#allow</c> grant, by <see cref="Type.GetType(string)"/>, as the <c>reqq</c>
	/// command does: a transcript of <c>#allow</c> then shows what it leads to. The user is in the
	/// transcript's folder, where a <c>#load</c> path counts from, until a <c>#cd</c>: which the test only remembers, as the process's folder is every
	/// test's. The transcript's folder is taken out of the output, and a place has <c>/</c> between folders on Windows too, so one in a script loaded after one
	/// reads <c>loaded/tools.rq(2,1)</c> on every machine. An entry's <c>requires</c> count from the transcript's folder too
	/// (language design §7, <i>Modules</i>). An entry's <c>parse pull</c> reads the line typed after it, from the same input. The <c>halt</c> environment stops the entry or
	/// <c>#load</c> that sends it a command, with <see cref="ReplLoop.CancelEntry"/>, as the command's
	/// Ctrl+C does: the run stops at its next check. <c>#address echo</c> adds an environment <c>echo</c>, whose
	/// command gives its own text, as the command's <c>#address shell</c> adds <c>shell</c>; any other name is refused.
	/// The same <c>#address echo</c> allows <c>!</c>, whose commands write themselves instead of running: <c>!fail</c> gives exit code 3, and <c>!halt</c> is stopped.
	/// <c>#register</c> and <c>#unregister</c> write that they were called: what the command does for them is its own. A library is
	/// refused until <c>#allow</c> names its file; an entry that fails for that has <c>a library is not allowed</c> after its errors, from
	/// <see cref="ReplLoop.Failed"/>.
	/// </remarks>
	[Test]
	[MethodDataSource(nameof(Transcripts))]
	public async Task Transcript_gives_its_expected_output(string name)
	{
		var file = Path.Combine(CasesRoot, name);
		var input = File.ReadAllText(file).Replace("\r\n", "\n");
		var outFile = Path.ChangeExtension(file, ".out");
		var expected = File.Exists(outFile) ? File.ReadAllText(outFile).Replace("\r\n", "\n") : "";

		var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		// An entry's requires count from the transcript's folder, as the reqq command's count from the folder it started in.
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Modules = ModuleResolvers.Files(Path.GetDirectoryName(file)) };
		// A library is refused until '#allow' names its file, as by the reqq command.
		var libraries = new HashSet<string>();
		engine.Libraries = LibraryResolvers.Files(Path.GetDirectoryName(file), refuse: path => libraries.Contains(path) ? null : "#allow it");
		// And a package until '#allow package:Acme.Widgets' names it.
		engine.Packages = asked => asked.Where(package => !libraries.Contains("package:" + package.Id)).Select(package => PackageProblem.Refuse(package.Id, "#allow the package")).ToArray() is { Length: > 0 } refused
			? new(refused) : ConformanceRunner.Packages(asked);
		foreach (Match grant in GrantLine().Matches(input))
			foreach (var granted in grant.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
				if (Type.GetType(granted, throwOnError: false) is { } type)
					engine.Allow(type);
				else
					engine.AllowNamespace(granted);

		// Errors go to the same writer as the output, so the two stay in the order they happened.
		var session = new ReqqSession(engine);
		var folder = Path.GetDirectoryName(file)! + Path.DirectorySeparatorChar;
		var userFolder = Path.GetDirectoryName(file)!;
		// One reader for the entries and their 'parse pull', as the reqq command's REPL reads both from the console: an
		// entry's pull takes the line typed after it.
		var lines = new StringReader(input);
		engine.Input = lines;
		var runsCommands = false;
		ReplLoop loop = null!;
		loop = new ReplLoop(session, lines, output, prompts: null)
		{
			Folder = () => userFolder,
			ChangeFolder = path =>
			{
				path = Path.GetFullPath(path, userFolder);
				if (!Directory.Exists(path))
					return "no such folder";
				userFolder = path;
				return null;
			},
			Shell = (command, cancellationToken) =>
			{
				if (!runsCommands)
					return null;
				output.Write($"[{command}]\n");
				if (command == "halt")
					loop.CancelEntry();
				cancellationToken.ThrowIfCancellationRequested();
				return command == "fail" ? 3 : 0;
			},
			Failed = errors =>
			{
				if (errors.Contains("#allow it"))
					output.Write("a library is not allowed\n");
				if (errors.Contains("#allow the package"))
					output.Write("a package is not allowed\n");
			},
			Allow = name =>
			{
				if (name.EndsWith(".dll", StringComparison.Ordinal))
				{
					libraries.Add(Path.GetFullPath(name, Path.GetDirectoryName(file)!));
					return null;
				}

				if (name.StartsWith("package:", StringComparison.Ordinal))
				{
					libraries.Add(name);
					return null;
				}

				// A type, or else a namespace, as the reqq command's #allow takes it.
				if (Type.GetType(name, throwOnError: false) is { } type)
				{
					engine.Allow(type);
					return null;
				}

				try
				{
					engine.AllowNamespace(name);
					return null;
				}
				catch (ArgumentException)
				{
					return $"no type or namespace '{name}'";
				}
			},
			// '#address echo' adds an environment that gives its command's text, as the reqq command's '#address shell'
			// adds 'shell': a transcript shows what '#address' leads to without running programs.
			Address = name =>
			{
				if (name != "echo")
					return $"No address environment '{name}'.";
				engine.Address("echo", (FormattableString command) => command.ToString(CultureInfo.InvariantCulture));
				runsCommands = true;
				return null;
			},
			Register = on => output.Write(on ? "registered\n" : "unregistered\n"),
		};
		// The key press of the reqq command's Ctrl+C, which stops a running entry through the same call: a
		// transcript stops its own entry with 'address halt "now"', at a line it chooses, with no timing involved.
		engine.Address("halt", (FormattableString _) => loop.CancelEntry());
		var value = loop.Run();
		if (session.Ended && value is not null)
			output.Write($"=> {Convert.ToString(value, CultureInfo.InvariantCulture)}\n");

		var actual = ErrorLine().Replace(output.ToString().Replace(folder, ""), error =>
			error.Groups[1].Success ? $"!! {error.Groups[1].Value.Replace('\\', '/')} {error.Groups[2].Value}" : $"!! {error.Groups[2].Value}");
		await Assert.That(actual).IsEqualTo(expected).Because($"the output in {Path.GetFileName(outFile)}");
	}
}
