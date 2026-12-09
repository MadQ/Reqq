using System.Text.RegularExpressions;
using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// The samples of the binder's diagnostic pages (RQ0100 and up), bound. The Syntax tests check that
/// they parse; this checks what they are about: an invalid sample reports exactly its diagnostic,
/// and the fix the page recommends binds with none.
/// </summary>
/// <remarks>
/// The language reference is not bound here yet: its samples use .NET members and names they do not
/// declare, which this slice of the binder does not handle. The conformance suite will take over
/// once samples run.
/// </remarks>
public partial class DocumentationSampleTests
{
	[GeneratedRegex(@"```rexx\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex RexxFence();

	[GeneratedRegex(@"^-- invalid: (RQ\d{4})")]
	private static partial Regex InvalidMarker();

	public static IEnumerable<string> Documents() =>
		Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs", "diagnostics"), "RQ01*.md")
			.Select(page => Path.GetRelativePath(RepositoryRoot(), page).Replace('\\', '/'));

	/// <summary>
	/// Every <c>rexx</c> sample of <paramref name="document"/> binds as its marker says: an invalid
	/// sample reports its diagnostic and nothing else, a valid one nothing. A page whose fix does not
	/// bind, or whose example shows a different error, fails here.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Documents))]
	public async Task Samples_bind_as_documented(string document)
	{
		var markdown = File.ReadAllText(Path.Combine(RepositoryRoot(), document)).Replace("\r\n", "\n");
		foreach (Match sample in RexxFence().Matches(markdown))
		{
			var code = sample.Groups[1].Value;
			var marker = InvalidMarker().Match(code);
			var expected = marker.Success ? marker.Groups[1].Value : "";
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
