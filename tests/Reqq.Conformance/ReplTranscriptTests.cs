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
	/// <summary>A line <c>-- grant: System.IO.File …</c>: the types the host grants the session, by full name.</summary>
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
	[Test]
	[MethodDataSource(nameof(Transcripts))]
	public async Task Transcript_gives_its_expected_output(string name)
	{
		var file = Path.Combine(CasesRoot, name);
		var input = File.ReadAllText(file).Replace("\r\n", "\n");
		var outFile = Path.ChangeExtension(file, ".out");
		var expected = File.Exists(outFile) ? File.ReadAllText(outFile).Replace("\r\n", "\n") : "";

		var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture };
		foreach (Match grant in GrantLine().Matches(input))
			foreach (var type in grant.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
				engine.Allow(Type.GetType(type, throwOnError: true)!);

		// Errors go to the same writer as the output, so the two stay in the order they happened.
		var session = new ReqqSession(engine);
		var value = new ReplLoop(session, new StringReader(input), output, prompts: null).Run();
		if (session.Ended && value is not null)
			output.Write($"=> {Convert.ToString(value, CultureInfo.InvariantCulture)}\n");

		var actual = ErrorLine().Replace(output.ToString(), error =>
			error.Groups[1].Success ? $"!! {error.Groups[1].Value} {error.Groups[2].Value}" : $"!! {error.Groups[2].Value}");
		await Assert.That(actual).IsEqualTo(expected).Because($"the output in {Path.GetFileName(outFile)}");
	}
}
