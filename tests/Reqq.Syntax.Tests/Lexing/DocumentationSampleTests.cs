using System.Text.RegularExpressions;
using static Reqq.Syntax.Tests.Parsing.ParserTestHelpers;

namespace Reqq.Syntax.Tests.Lexing;

/// <summary>
/// The code samples in the language reference and the diagnostic pages, lexed and parsed. Until
/// the conformance suite extracts and runs every sample, this keeps those pages honest: a sample
/// marked <c>-- invalid: RQnnnn</c> must produce exactly that diagnostic, and every other sample
/// none at all. The design notes are not included: their samples use <c>…</c> as a placeholder.
/// </summary>
/// <remarks>
/// The documents are read from the repository (found by walking up to <c>Reqq.slnx</c>), not
/// copied into the build output, so an edited page is tested without a rebuild.
/// </remarks>
public partial class DocumentationSampleTests
{
	[GeneratedRegex(@"```rexx\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex RexxFence();

	[GeneratedRegex(@"^-- invalid: (RQ\d{4})")]
	private static partial Regex InvalidMarker();

	public static IEnumerable<string> Documents()
	{
		yield return "docs/language/lexical-structure.md";
		yield return "docs/language/syntax.md";
		yield return "docs/language/parsing.md";
		yield return "docs/language/address.md";
		foreach (var page in Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs", "diagnostics"), "RQ*.md"))
			yield return Path.GetRelativePath(RepositoryRoot(), page).Replace('\\', '/');
	}

	/// <summary>
	/// Every <c>rexx</c> sample of <paramref name="document"/> parses as its marker says: an
	/// invalid sample reports its diagnostic and nothing else, so it shows the error the page is
	/// about and not some other one; a valid sample reports nothing. The samples are also the
	/// fixes the pages recommend, so a fix that does not parse cleanly fails here.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Documents))]
	public async Task Samples_parse_as_documented(string document)
	{
		var markdown = File.ReadAllText(Path.Combine(RepositoryRoot(), document)).Replace("\r\n", "\n");
		foreach (Match sample in RexxFence().Matches(markdown))
		{
			// Indented samples in list items carry the list's tab.
			var code = Regex.Replace(sample.Groups[1].Value, @"^\t", "", RegexOptions.Multiline);
			var marker = InvalidMarker().Match(code);
			// RQ0100 and up are the binder's: their samples parse cleanly, and the Semantics tests bind them.
			var expected = marker.Success && string.CompareOrdinal(marker.Groups[1].Value, "RQ0100") < 0 ? marker.Groups[1].Value : "";
			await Assert.That(DiagnosticIds(code)).IsEqualTo(expected).Because(code);
		}
	}

	static string RepositoryRoot()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
			if (File.Exists(Path.Combine(dir.FullName, "Reqq.slnx")))
				return dir.FullName;
		throw new InvalidOperationException("Reqq.slnx not found above " + AppContext.BaseDirectory);
	}
}
