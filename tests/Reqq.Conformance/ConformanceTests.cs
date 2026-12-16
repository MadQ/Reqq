using System.Globalization;
using System.Text.RegularExpressions;
using Reqq.Hosting;
using Reqq.Runtime;

namespace Reqq.Conformance;

/// <summary>
/// The conformance suite: Reqq programs with their expected results, run through the hosting API
/// on every execution tier. What a program writes, and the error it ends with, is what the language
/// does, stated in Reqq itself; the format is in <c>cases/README.md</c>.
/// </summary>
/// <remarks>
/// <para>
/// Each case runs once per <see cref="ExecutionTier"/>. A tier whose result differs from the
/// expected one fails the case, so two tiers that disagree with each other always fail it too.
/// They must also agree on where a run-time error happened, which the expected files leave out.
/// </para>
/// <para>
/// Everything runs with the invariant culture, so a number's text is the same on every machine,
/// and with <c>\n</c> line ends, so the expected files need no conversion.
/// </para>
/// </remarks>
public partial class ConformanceTests
{
	[GeneratedRegex(@"\A-- invalid:((?: RQ\d{4})+)")]
	private static partial Regex InvalidMarker();

	[GeneratedRegex(@"```rexx\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex RexxFence();

	/// <summary>A line <c>-- grant: System.Threading.Tasks.Task …</c>: the types the host grants the case, by full name.</summary>
	[GeneratedRegex(@"^-- grant:(.+)$", RegexOptions.Multiline)]
	private static partial Regex GrantLine();

	/// <summary>A line <c>-- argument: text</c>: one argument the host passes the case, the rest of the line after the one blank.</summary>
	[GeneratedRegex(@"^-- argument:(?: ?)(.*)$", RegexOptions.Multiline)]
	private static partial Regex ArgumentLine();

	/// <summary>A line <c>-- address: echo count …</c>: the test environments the host registers for the case (<see cref="RegisterEnvironment"/>).</summary>
	[GeneratedRegex(@"^-- address:(.+)$", RegexOptions.Multiline)]
	private static partial Regex AddressLine();

	static string CasesRoot => Path.Combine(AppContext.BaseDirectory, "cases");

	/// <summary>Every case, as its path under <c>cases/</c>.</summary>
	public static IEnumerable<string> Cases() =>
		Directory.EnumerateFiles(CasesRoot, "*.reqq", SearchOption.AllDirectories)
			.Select(file => Path.GetRelativePath(CasesRoot, file).Replace('\\', '/'))
			.Order(StringComparer.Ordinal);

	/// <summary>
	/// A case gives exactly its expected result on every tier: the output in its <c>.out</c> file
	/// (with the run-time error it ends with, if any, whose place both tiers agree on), or, for a case marked <c>-- invalid:</c>, exactly
	/// the diagnostics the marker lists and no run.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Cases))]
	public async Task Case_gives_its_expected_result(string name)
	{
		var file = Path.Combine(CasesRoot, name);
		var source = File.ReadAllText(file).Replace("\r\n", "\n");
		var outFile = Path.ChangeExtension(file, ".out");
		var expected = File.Exists(outFile) ? File.ReadAllText(outFile).Replace("\r\n", "\n") : "";

		var marker = InvalidMarker().Match(source);
		var tiers = Enum.GetValues<ExecutionTier>();
		string? firstPlace = null;
		foreach (var tier in tiers)
		{
			var actual = Run(source, name, tier, out var diagnostics, out var failed, out var place);
			// The .out file has no place for an error (it would churn with every edit above it), but every run-time error has
			// one, Reqq's own and .NET's alike (language design §7), and the tiers must agree on it.
			if (failed)
				await Assert.That(place).IsNotNull().Because($"{tier}: a run-time error says where it happened");
			if (tier == tiers[0])
				firstPlace = place;
			else
				await Assert.That(place).IsEqualTo(firstPlace).Because($"{tier}: the place of the run-time error, as {tiers[0]} gave it");
			if (marker.Success)
			{
				await Assert.That(diagnostics).IsEqualTo(marker.Groups[1].Value.Trim()).Because($"{tier}: the diagnostics the marker lists");
				await Assert.That(actual).IsEqualTo("").Because($"{tier}: a case with errors must not run");
			}
			else
			{
				await Assert.That(diagnostics).IsEqualTo("").Because($"{tier}: a case without a marker must compile");
				await Assert.That(actual).IsEqualTo(expected).Because($"{tier}: the output in {Path.GetFileName(outFile)}");
			}
		}
	}

	/// <summary>The pages of the run-time diagnostics (RQ1000 and up), whose samples are run here.</summary>
	public static IEnumerable<string> RunTimeDiagnosticPages() =>
		Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs", "diagnostics"), "RQ1*.md")
			.Select(page => Path.GetRelativePath(RepositoryRoot(), page).Replace('\\', '/'))
			.Order(StringComparer.Ordinal);

	/// <summary>
	/// Every sample of a run-time diagnostic's page runs as the page says: the invalid one, marked
	/// <c>-- invalid: RQ1nnn</c>, compiles and ends with exactly that error; the fix the page
	/// recommends runs without one. The binder's pages are bound by the Semantics tests; these can
	/// only be checked by running them.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(RunTimeDiagnosticPages))]
	public async Task Run_time_diagnostic_samples_fail_as_documented(string page)
	{
		var markdown = File.ReadAllText(Path.Combine(RepositoryRoot(), page)).Replace("\r\n", "\n");
		var samples = RexxFence().Matches(markdown);
		// A page whose fences stopped matching would otherwise pass with nothing run.
		var invalidSamples = samples.Count(sample => InvalidMarker().IsMatch(sample.Groups[1].Value));
		await Assert.That(invalidSamples).IsGreaterThanOrEqualTo(1).Because("every run-time diagnostic's page shows the error");

		foreach (System.Text.RegularExpressions.Match sample in samples)
		{
			var code = sample.Groups[1].Value;
			var marker = InvalidMarker().Match(code);
			foreach (var tier in Enum.GetValues<ExecutionTier>())
			{
				var actual = Run(code, page, tier, out var diagnostics, out var failed, out _);
				await Assert.That(diagnostics).IsEqualTo("").Because($"{tier}: a run-time error's sample must compile\n{code}");
				// The line Run adds for the error is the last; a sample that only prints a "!! " line did not fail.
				var error = failed ? actual.TrimEnd('\n').Split('\n')[^1] : null;
				await Assert.That(error).IsEqualTo(marker.Success ? "!! " + marker.Groups[1].Value.Trim() : null).Because($"{tier}\n{code}");
			}
		}
	}

	/// <summary>
	/// Runs <paramref name="source"/>, with the types its <c>-- grant:</c> lines name granted and the
	/// arguments its <c>-- argument:</c> lines give, in order, and returns what it wrote, followed by a <c>=> </c> line for the
	/// value it ended with, when it is not null, or a <c>!! </c> line for the error it ended with: the
	/// ID of a <see cref="ReqqException"/>, the type name of any other exception. The value is
	/// there so that each tier is seen to hand the host what an <c>exit</c> gave. <paramref name="diagnostics"/> gets the IDs of the compile-time diagnostics,
	/// <paramref name="failed"/> whether the run ended in an error (told by the catch, not read from the output, which a script
	/// could make look like one), and <paramref name="place"/> the line and column of the run-time error, as <see cref="ScriptPlace"/> gives it (null for none).
	/// </summary>
	static string Run(string source, string path, ExecutionTier tier, out string diagnostics, out bool failed, out string? place)
	{
		var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture, Tier = tier };
		// What the halt environment cancels: this run's own token, as a host's Ctrl+C or timeout would.
		var cancel = new CancellationTokenSource();
		foreach (System.Text.RegularExpressions.Match grant in GrantLine().Matches(source))
			foreach (var name in grant.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
				engine.Allow(Type.GetType(name, throwOnError: true)!);
		foreach (System.Text.RegularExpressions.Match address in AddressLine().Matches(source))
			foreach (var name in address.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
				RegisterEnvironment(engine, name, output, cancel);
		place = null;
		failed = false;
		try
		{
			var result = engine.Run(source, path, [.. ArgumentLine().Matches(source).Select(argument => argument.Groups[1].Value)], cancel.Token);
			diagnostics = string.Join(" ", result.Diagnostics.Select(d => d.Id));
			if (result.ExitValue is { } value)
				output.Write($"=> {Convert.ToString(value, CultureInfo.InvariantCulture)}\n");
		}
		catch (Exception e)
		{
			diagnostics = "";
			failed = true;
			place = ScriptPlace.Of(e) is { } at ? $"({at.Line},{at.Column})" : null;
			output.Write($"!! {e switch { ReqqException reqq => reqq.Id, ReqqCanceledException canceled => canceled.Id, _ => e.GetType().Name }}\n");
		}

		return output.ToString();
	}

	/// <summary>
	/// Registers the test environment <paramref name="name"/>, each showing a different part of what a
	/// handler is given, so a case's output says exactly what crossed from the script to the host:
	/// <list type="bullet">
	/// <item><c>echo</c> returns the command's format and each argument's type and text, as a string;</item>
	/// <item><c>count</c> returns how many arguments the command has, as an <c>int</c>, so a script can compute with a command's value;</item>
	/// <item><c>log</c> writes the command formatted (alignment and format applied, invariant culture) to the case's output and returns nothing (an <c>Action</c>);</item>
	/// <item><c>fail</c> throws an <see cref="InvalidOperationException"/> with the format as its message, a failed command;</item>
	/// <item><c>halt</c> cancels <paramref name="cancel"/>, the token the case's run was given, and returns: a case stops itself as
	/// a host would stop it from another thread, at its next check (language design §7, <i>Cancellation</i>), and a cancellation
	/// test needs neither a timer nor a second thread, whose timing would make it flaky.</item>
	/// </list>
	/// </summary>
	static void RegisterEnvironment(ReqqEngine engine, string name, TextWriter output, CancellationTokenSource cancel)
	{
		switch (name)
		{
			case "echo":
				engine.Address(name, command => command.Format + " <- [" + string.Join(", ", command.GetArguments().Select(Describe)) + "]");
				break;
			case "count":
				engine.Address(name, command => command.ArgumentCount);
				break;
			case "log":
				engine.Address(name, (FormattableString command) => output.Write($"log: {command.ToString(CultureInfo.InvariantCulture)}\n"));
				break;
			case "fail":
				engine.Address<string>(name, command => throw new InvalidOperationException(command.Format));
				break;
			case "halt":
				engine.Address(name, (FormattableString _) => cancel.Cancel());
				break;
			default:
				throw new ArgumentException($"'{name}' is not one of the conformance suite's environments (echo, count, log, fail, halt).", nameof(name));
		}

		static string Describe(object? argument) =>
			argument is null ? "null" : $"{argument.GetType().Name} {Convert.ToString(argument, CultureInfo.InvariantCulture)}";
	}

	static string RepositoryRoot()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
			if (File.Exists(Path.Combine(dir.FullName, "Reqq.slnx")))
				return dir.FullName;
		throw new InvalidOperationException("Reqq.slnx not found above " + AppContext.BaseDirectory);
	}
}
