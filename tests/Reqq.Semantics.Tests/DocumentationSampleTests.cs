using System.Text.RegularExpressions;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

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
/// <c>-- grant: System.Timers.Timer,System.ComponentModel.TypeConverter System.Threading.Timer</c>,
/// as the conformance suite reads it: the types the host is to grant, as <see cref="Type.GetType(string)"/>
/// finds them, separated by white space (so an assembly-qualified name is written with no space after
/// its comma); a name that is no type is a namespace, granted as one (<c>-- grant: System.IO</c>). The line doubles as the page's note on what the host granted. A sample that sends
	/// commands says so in a line <c>-- address: db</c>: each name is registered as an <c>address</c>
	/// environment whose commands give an <c>int</c>, which is all binding needs to know of it. One
/// whose host does not allow <c>interpret</c> (RQ0178) says so in a line <c>-- interpret: off</c>.
/// </para>
/// <para>
/// The language reference is not bound here: the conformance suite runs its samples
/// (<c>Reference_samples_run_as_documented</c>), which binds them first.
/// </para>
/// </remarks>
public partial class DocumentationSampleTests
{
	[GeneratedRegex(@"```rexx\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex RexxFence();

	/// <summary>A first line <c>-- invalid: RQ0100</c>, or <c>-- warning: RQ0205</c> for a sample that binds with a warning (<c>-- info:</c> for a hint): the diagnostic it reports, either way.</summary>
	[GeneratedRegex(@"^-- (?:invalid|warning|info): (RQ\d{4})")]
	private static partial Regex InvalidMarker();

	/// <summary>A line <c>-- grant: System.IO.Path System.IO</c>, the conformance suite's own marker (tests/Reqq.Conformance/cases/README.md).</summary>
	[GeneratedRegex(@"^-- grant:(.+)$", RegexOptions.Multiline)]
	private static partial Regex GrantMarker();

	[GeneratedRegex(@"^-- address: (.*)$", RegexOptions.Multiline)]
	private static partial Regex AddressMarker();

	/// <summary>A line <c>-- expose: name = 3</c> or <c>-- property: name = "text"</c>, as the conformance suite reads it: only the type matters to binding.</summary>
	[GeneratedRegex(@"^-- (expose|property): (\w+) = (.+)$", RegexOptions.Multiline)]
	private static partial Regex ExposeMarker();

	[GeneratedRegex(@"^-- interpret: off$", RegexOptions.Multiline)]
	private static partial Regex InterpretOffMarker();

	/// <summary>A sample's first line <c>-- module: lib/text.reqq</c>: the sample is a module the page's others may require (tests/Reqq.Conformance/cases/README.md).</summary>
	[GeneratedRegex(@"\A-- module: (\S+)\n")]
	private static partial Regex ModuleMarker();

	/// <summary>A line <c>-- modules: off</c>: the sample's host loads no modules.</summary>
	[GeneratedRegex(@"^-- modules: off$", RegexOptions.Multiline)]
	private static partial Regex ModulesOffMarker();

	/// <summary>The binder's pages: RQ0100 and up, and an earlier one that says the binder alone reports it, as RQ0030 does.</summary>
	public static IEnumerable<string> Documents() =>
		Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs", "diagnostics"), "RQ0*.md")
			.Where(page => Path.GetFileName(page).StartsWith("RQ01", StringComparison.Ordinal)
				|| File.ReadAllText(page).Contains("**Reported by:** the binder.", StringComparison.Ordinal))
			.Select(page => Path.GetRelativePath(RepositoryRoot(), page).Replace('\\', '/'));

	/// <summary>
	/// Every <c>rexx</c> sample of <paramref name="document"/> binds as its marker says: an invalid
	/// sample reports its diagnostic and nothing else, a valid one nothing. A page whose fix does not
	/// bind, or whose example shows a different error, fails here. A sample is bound with the page's modules, its samples
	/// marked <c>-- module:</c>, which it may require by name; a module sample is bound with the one that requires it, not
	/// alone.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Documents))]
	public async Task Samples_bind_as_documented(string document)
	{
		var markdown = File.ReadAllText(Path.Combine(RepositoryRoot(), document)).Replace("\r\n", "\n");
		var samples = RexxFence().Matches(markdown).Select(sample => sample.Groups[1].Value).ToArray();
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
			var expected = marker.Success ? marker.Groups[1].Value : "";
			var types = TypeScope.SafeCore;
			foreach (Match grant in GrantMarker().Matches(code))
				foreach (var name in grant.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
					types = Type.GetType(name, throwOnError: false) is { } type ? types.With([type]) : types.WithNamespace(name);
			foreach (Match address in AddressMarker().Matches(code))
				foreach (var name in address.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
					types = types.WithEnvironment(name, name == "sort"
						? new Func<FormattableString, string?, CancellationToken, string>((_, input, _) => input ?? "")
						: new Func<FormattableString, int>(command => command.ArgumentCount));
			foreach (Match exposed in ExposeMarker().Matches(code))
			{
				var setter = exposed.Groups[1].Value == "property";
				types = exposed.Groups[3].Value.TrimStart().StartsWith('"')
					? types.WithExposed(exposed.Groups[2].Value, typeof(string), new Func<string>(() => ""), setter ? new Action<string>(_ => { }) : null)
					: types.WithExposed(exposed.Groups[2].Value, typeof(int), new Func<int>(() => 0), setter ? new Action<int>(_ => { }) : null);
			}

			if (InterpretOffMarker().IsMatch(code))
				types = types.WithInterpret(false);
			var tree = Modules.Parse(SourceText.From(code), abutment: true, isChecked: true, ModulesOffMarker().IsMatch(code) ? null : lookup, out _);
			await Assert.That(string.Join(" ", Binder.Bind(tree, types).Diagnostics.Select(d => d.Id))).IsEqualTo(expected).Because(code);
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
