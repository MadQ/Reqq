using System.Text.RegularExpressions;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Tests.Lexing;

/// <summary>
/// The code samples in the language reference and the diagnostic pages, lexed and parsed: a sample
/// marked <c>-- invalid: RQnnnn</c> must produce exactly that diagnostic, and every other sample
/// none at all. The Semantics tests bind the binder's pages, and the conformance suite runs the
/// reference and the run-time diagnostics' pages; this catches a parse error nearest its cause. The
/// design notes are not included: their samples use <c>…</c> as a placeholder.
/// </summary>
/// <remarks>
/// The documents are read from the repository (found by walking up to <c>Reqq.slnx</c>), not
/// copied into the build output, so an edited page is tested without a rebuild.
/// </remarks>
public partial class DocumentationSampleTests
{
	[GeneratedRegex(@"```rexx\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex RexxFence();

	/// <summary>A first line <c>-- invalid: RQ0019</c>, or <c>-- warning: RQ0049</c> for a sample that parses with a warning (<c>-- info:</c> for a hint).</summary>
	[GeneratedRegex(@"^-- (?:invalid|warning|info): (RQ\d{4})")]
	private static partial Regex InvalidMarker();

	/// <summary>A sample's first line <c>-- module: lib/text.reqq</c>: the sample is a module the page's others may require (tests/Reqq.Conformance/cases/README.md).</summary>
	[GeneratedRegex(@"\A-- module: (\S+)\n")]
	private static partial Regex ModuleMarker();

	/// <summary>A line <c>-- modules: off</c>: the sample's host loads no modules, so its <c>requires</c> are RQ0046.</summary>
	[GeneratedRegex(@"^-- modules: off$", RegexOptions.Multiline)]
	private static partial Regex ModulesOffMarker();

	/// <summary>What a diagnostic's page says when the binder alone reports it.</summary>
	internal const string BinderPage = "**Reported by:** the binder.";

	public static IEnumerable<string> Documents()
	{
		foreach (var page in Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs", "language"), "*.md"))
			yield return Path.GetRelativePath(RepositoryRoot(), page).Replace('\\', '/');
		foreach (var page in Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs", "diagnostics"), "RQ*.md"))
			yield return Path.GetRelativePath(RepositoryRoot(), page).Replace('\\', '/');
	}

	/// <summary>
	/// Every <c>rexx</c> sample of <paramref name="document"/> parses as its marker says: an
	/// invalid sample reports its diagnostic and nothing else, so it shows the error the page is
	/// about and not some other one; a valid sample reports nothing. The samples are also the
	/// fixes the pages recommend, so a fix that does not parse cleanly fails here.
	/// </summary>
	/// <remarks>
	/// A sample is parsed with the page's modules, its samples marked <c>-- module:</c>, which it may require by name, as the
	/// conformance suite runs it; a module sample is parsed with the one that requires it, not alone. A sample with a line
	/// <c>-- modules: off</c> is parsed as a host that loads no modules would.
	/// </remarks>
	[Test]
	[MethodDataSource(nameof(Documents))]
	public async Task Samples_parse_as_documented(string document)
	{
		var markdown = File.ReadAllText(Path.Combine(RepositoryRoot(), document)).Replace("\r\n", "\n");
		var byBinder = markdown.Contains(BinderPage, StringComparison.Ordinal);
		// Indented samples in list items carry the list's tab, on every line; a tab on some lines alone is the sample's own.
		var samples = RexxFence().Matches(markdown).Select(sample => sample.Groups[1].Value)
			.Select(code => code.Split('\n').All(line => line is "" or ['\t', ..]) ? Regex.Replace(code, @"^\t", "", RegexOptions.Multiline) : code).ToArray();
		var modules = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var sample in samples)
			if (ModuleMarker().Match(sample) is { Success: true } module)
				modules[module.Groups[1].Value] = sample;
		ModuleLookup lookup = (name, _) => modules.TryGetValue(name, out var text) ? new ModuleText(name, text) : null;

		foreach (var code in samples)
		{
			if (ModuleMarker().IsMatch(code))
				continue;
			var marker = InvalidMarker().Match(code);
			// RQ0100 and up are the binder's: their samples parse cleanly, and the Semantics tests bind them. So are those of an
			// earlier page that the binder reports alone, as RQ0030 now is. RQ0666 is the parser's, for the number's sake.
			var expected = marker.Success && (string.CompareOrdinal(marker.Groups[1].Value, "RQ0100") < 0 || marker.Groups[1].Value == "RQ0666") && !byBinder ? marker.Groups[1].Value : "";
			var tree = Modules.Parse(SourceText.From(code), abutment: true, isChecked: true, ModulesOffMarker().IsMatch(code) ? null : lookup, out _);
			await Assert.That(string.Join(" ", tree.Diagnostics.Select(d => d.Id))).IsEqualTo(expected).Because(code);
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
