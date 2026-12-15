using System.Text.RegularExpressions;
using Reqq.Semantics.Symbols;
using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// The samples of the binder's diagnostic pages (RQ0100 and up), bound. The Syntax tests check that
/// they parse; this checks what they are about: an invalid sample reports exactly its diagnostic,
/// and the fix the page recommends binds with none.
/// </summary>
/// <remarks>
/// <para>
/// A sample binds with the safe core of .NET types every script has. One that needs more, as the
/// page on two granted types of one name (RQ0132) does, says so in a line
/// <c>-- grants: System.Timers.Timer, System.ComponentModel.TypeConverter; System.Threading.Timer</c>:
/// the types the host is to grant, as <see cref="Type.GetType(string)"/> finds them, separated by
/// semicolons. The line doubles as the page's note on what the host granted. A sample that sends
	/// commands says so in a line <c>-- address: db</c>: each name is registered as an <c>address</c>
	/// environment whose commands give an <c>int</c>, which is all binding needs to know of it. One
/// whose host does not allow <c>interpret</c> (RQ0178) says so in a line <c>-- interpret: off</c>.
/// </para>
/// <para>
/// The language reference is not bound here yet: its samples use .NET members and names they do not
/// declare, which this slice of the binder does not handle. The conformance suite will take over
/// once samples run.
/// </para>
/// </remarks>
public partial class DocumentationSampleTests
{
	[GeneratedRegex(@"```rexx\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex RexxFence();

	[GeneratedRegex(@"^-- invalid: (RQ\d{4})")]
	private static partial Regex InvalidMarker();

	[GeneratedRegex(@"^-- grants: (.*)$", RegexOptions.Multiline)]
	private static partial Regex GrantsMarker();

	[GeneratedRegex(@"^-- address: (.*)$", RegexOptions.Multiline)]
	private static partial Regex AddressMarker();

	[GeneratedRegex(@"^-- interpret: off$", RegexOptions.Multiline)]
	private static partial Regex InterpretOffMarker();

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
			var types = TypeScope.SafeCore;
			foreach (Match grants in GrantsMarker().Matches(code))
				types = types.With(grants.Groups[1].Value.Split(';', StringSplitOptions.TrimEntries).Select(name => Type.GetType(name, throwOnError: true)!));
			foreach (Match address in AddressMarker().Matches(code))
				foreach (var name in address.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
					types = types.WithEnvironment(name, new Func<FormattableString, int>(command => command.ArgumentCount));
			if (InterpretOffMarker().IsMatch(code))
				types = types.WithInterpret(false);
			await Assert.That(DiagnosticIds(code, types)).IsEqualTo(expected).Because(code);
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
