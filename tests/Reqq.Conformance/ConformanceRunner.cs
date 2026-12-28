using System.Globalization;
using System.Text.RegularExpressions;
using Reqq.Hosting;
using Reqq.Runtime;

namespace Reqq.Conformance;

/// <summary>What one way of running a case gave: what <see cref="ConformanceRunner.Run"/> returns and tells.</summary>
readonly record struct Outcome(string Output, string Diagnostics, bool Failed, string? Place);

/// <summary>
/// Reads and runs the conformance cases (<c>cases/</c>) and the samples of the run-time diagnostics' pages, and checks what
/// every way of running one gave against what it should give. The conformance suite runs them on each tier; the hosting
/// tests, which can reach the engine's internals, run them moved between the tiers in the middle of a run (language design
/// §11, <i>Tiering</i>), from this same file, linked into that project, so both read a case and judge its outcome alike.
/// </summary>
/// <remarks>
/// Everything runs with the invariant culture, so a number's text is the same on every machine, and with <c>\n</c> line
/// ends, so the expected files need no conversion.
/// </remarks>
static partial class ConformanceRunner
{
	[GeneratedRegex(@"\A-- invalid:((?: RQ\d{4})+)")]
	private static partial Regex InvalidMarker();

	/// <summary>A first line <c>-- warning: RQ0205</c>, or <c>-- info: RQ0224</c> for a hint: the warnings the case must report, in source order; unlike an invalid case's, its program runs.</summary>
	[GeneratedRegex(@"\A-- (?:warning|info):((?: RQ\d{4})+)")]
	private static partial Regex WarningMarker();

	/// <summary>
	/// A <c>rexx</c> fence (group 3), with the setup a reader need not see (group 1): <c>-- </c> lines in an HTML comment right
	/// above it, which a rendered page hides, as the README's sample has its grants; and the fence's own indentation (group 2),
	/// which a fence in a Markdown list item has on every line.
	/// </summary>
	[GeneratedRegex(@"(?:<!--\n((?:-- [^\n]*\n)+)-->\n)?(?<![^\n])([ \t]*)```rexx\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex RexxFence();

	/// <summary>An <c>output</c> fence: what the page says the nearest sample above it writes (group 1), with text or other fences between them or not.</summary>
	[GeneratedRegex(@"(?<![^\n])[ \t]*```output\n(.*?)```", RegexOptions.Singleline)]
	private static partial Regex OutputFence();

	/// <summary>
	/// A <c>rexx</c> fence (group 2) under the comment <c>&lt;!-- from: samples/rename.reqq --&gt;</c>: a piece of that file (group 1), which
	/// a tutorial shows. It is no program of its own, so it is not run; that the file has it is checked (<see cref="DocumentationTests"/>).
	/// </summary>
	[GeneratedRegex(@"<!-- from: (\S+) -->\n```rexx\n(.*?)```", RegexOptions.Singleline)]
	public static partial Regex Excerpt();

	/// <summary>
	/// A <c>csharp</c> fence (group 3) under the comment <c>&lt;!-- from: samples/Embed/Values.cs --&gt;</c>: a piece of that file (group 1), an example
	/// (group 2) that <see cref="DocumentationTests"/> runs, with the <c>output</c> fence below it, if the next fence is one (group 4). It is no Reqq sample's output.
	/// </summary>
	[GeneratedRegex(@"<!-- from: (samples/Embed/(\w+)\.cs) -->\n```csharp\n(.*?)```(?:(?:(?!\n```).)*\n```output\n(.*?)```)?", RegexOptions.Singleline)]
	public static partial Regex CSharpPiece();

	/// <summary>A sample's first line <c>-- module: lib/text.reqq</c>: the sample is that module, which the page's other samples may require.</summary>
	[GeneratedRegex(@"\A-- module: (\S+)\n")]
	private static partial Regex ModuleMarker();

	/// <summary>A line <c>-- modules: off</c>: the host loads no modules, so every <c>requires</c> is RQ0046.</summary>
	[GeneratedRegex(@"^-- modules: off$", RegexOptions.Multiline)]
	private static partial Regex ModulesOffLine();

	/// <summary>
	/// A line <c>-- threads: off</c>: the host gives no script threads (<see cref="ReqqEngine.ScriptThreads"/>), as a browser or
	/// WASI has none, so the case runs on the test's thread and an <c>await</c> of a task that is not done is RQ1017.
	/// </summary>
	[GeneratedRegex(@"^-- threads: off$", RegexOptions.Multiline)]
	private static partial Regex ThreadsOffLine();

	/// <summary>
	/// A line <c>-- call-limit: 3</c>: the host's limit on unfinished async calls (<see cref="ReqqEngine.AsyncCallLimit"/>), so a case
	/// or a page can show RQ1016 with a few calls rather than 10,000.
	/// </summary>
	[GeneratedRegex(@"^-- call-limit: (\d+)$", RegexOptions.Multiline)]
	private static partial Regex CallLimitLine();

	/// <summary>The modules of the page being checked (<see cref="CheckPage"/>), by name, which <see cref="Run"/> loads in place of files.</summary>
	static readonly AsyncLocal<Dictionary<string, string>?> pageModules = new();

	/// <summary>A line <c>-- grant: System.Threading.Tasks.Task …</c>: the types the host grants the case, by full name, or the namespaces, a name that is no type.</summary>
	[GeneratedRegex(@"^-- grant:(.+)$", RegexOptions.Multiline)]
	private static partial Regex GrantLine();

	/// <summary>A line <c>-- deny: System.IO.File …</c>: the types the host takes away from the case, by full name.</summary>
	[GeneratedRegex(@"^-- deny:(.+)$", RegexOptions.Multiline)]
	private static partial Regex DenyLine();

	/// <summary>A line <c>-- argument: text</c>: one argument the host passes the case, the rest of the line after the one blank.</summary>
	[GeneratedRegex(@"^-- argument:(?: ?)(.*)$", RegexOptions.Multiline)]
	private static partial Regex ArgumentLine();

	/// <summary>
	/// A line <c>-- input: text</c>: one line of the input the host gives the case, which its <c>parse pull</c> reads, the rest
	/// of the line after the one blank. A case with none is given no input, so its <c>parse pull</c> is RQ1014.
	/// </summary>
	[GeneratedRegex(@"^-- input:(?: ?)(.*)$", RegexOptions.Multiline)]
	private static partial Regex InputLine();

	/// <summary>A line <c>-- address: echo count …</c>: the test environments the host registers for the case (<see cref="RegisterEnvironment"/>).</summary>
	[GeneratedRegex(@"^-- address:(.+)$", RegexOptions.Multiline)]
	private static partial Regex AddressLine();

	/// <summary>
	/// A line <c>-- expose: name = 3</c> or <c>-- property: name = "text"</c>: a value the host exposes to the case, or a
	/// property, which a case may assign too (<see cref="Expose"/>).
	/// </summary>
	[GeneratedRegex(@"^-- (expose|property): (\w+) = (.+)$", RegexOptions.Multiline)]
	private static partial Regex ExposeLine();

	public static string CasesRoot => Path.Combine(AppContext.BaseDirectory, "cases");

	/// <summary>Every case, as its path under <c>cases/</c>; a module in a <c>lib/</c> folder, which cases require, is none.</summary>
	public static IEnumerable<string> Cases() =>
		Directory.EnumerateFiles(CasesRoot, "*.reqq", SearchOption.AllDirectories)
			.Select(file => Path.GetRelativePath(CasesRoot, file).Replace('\\', '/'))
			.Where(name => !name.StartsWith("lib/", StringComparison.Ordinal) && !name.Contains("/lib/", StringComparison.Ordinal))
			.Order(StringComparer.Ordinal);

	/// <summary>The pages of the run-time diagnostics (RQ1000 and up), whose samples are run.</summary>
	public static IEnumerable<string> RunTimeDiagnosticPages() =>
		Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs", "diagnostics"), "RQ1*.md")
			.Select(page => Path.GetRelativePath(RepositoryRoot(), page).Replace('\\', '/'))
			.Order(StringComparer.Ordinal);

	/// <summary>
	/// Checks that case <paramref name="name"/> gives exactly its expected result every way <paramref name="ways"/> runs it
	/// (given its source and path): the output in its <c>.out</c> file, with the run-time error it ends with, if any, whose
	/// place every way agrees on; or, for a case marked <c>-- invalid:</c>, exactly the diagnostics the marker lists and no run.
	/// A way whose result differs fails the case, so two ways that disagree with each other always fail it too.
	/// </summary>
	public static async Task CheckCase(string name, Func<string, string, List<(string Way, Outcome Outcome)>> ways)
	{
		var file = Path.Combine(CasesRoot, name);
		var source = File.ReadAllText(file).Replace("\r\n", "\n");
		var outFile = Path.ChangeExtension(file, ".out");
		var expected = File.Exists(outFile) ? File.ReadAllText(outFile).Replace("\r\n", "\n") : "";

		var marker = InvalidMarker().Match(source);
		var warnings = WarningMarker().Match(source) is { Success: true } warning ? warning.Groups[1].Value.Trim() : "";
		var results = ways(source, name);
		string? firstPlace = null;
		foreach (var (way, (actual, diagnostics, failed, place)) in results)
		{
			// The .out file has no place for an error (it would churn with every edit above it), but every run-time error has
			// one, Reqq's own and .NET's alike (language design §7), and the tiers must agree on it.
			if (failed)
				await Assert.That(place).IsNotNull().Because($"{way}: a run-time error says where it happened");
			if (way == results[0].Way)
				firstPlace = place;
			else
				await Assert.That(place).IsEqualTo(firstPlace).Because($"{way}: the place of the run-time error, as {results[0].Way} gave it");
			if (marker.Success)
			{
				await Assert.That(diagnostics).IsEqualTo(marker.Groups[1].Value.Trim())
					// Whole, as the assertion's own text cuts a long one short (#41).
					.Because($"{way}: the diagnostics the marker lists, not [{diagnostics}]");
				await Assert.That(actual).IsEqualTo("").Because($"{way}: a case with errors must not run");
			}
			else
			{
				await Assert.That(diagnostics).IsEqualTo(warnings).Because($"{way}: a case without an invalid marker must compile, with the warnings its warning marker lists");
				await Assert.That(actual).IsEqualTo(expected).Because($"{way}: the output in {Path.GetFileName(outFile)}");
			}
		}
	}

	/// <summary>
	/// Checks that every sample of the run-time diagnostic's <paramref name="page"/> runs as the page says, every way
	/// <paramref name="ways"/> runs it: the invalid one, marked <c>-- invalid: RQ1nnn</c>, compiles and ends with exactly that
	/// error; the fix the page recommends runs without one. A sample marked <c>-- module: name</c> is no program but a module,
	/// which the others may require by that name (cases/README.md).
	/// </summary>
	public static async Task CheckPage(string page, Func<string, string, List<(string Way, Outcome Outcome)>> ways)
	{
		var samples = ReadSamples(page);
		// A page whose fences stopped matching would otherwise pass with nothing run.
		var invalidSamples = samples.Count(sample => InvalidMarker().IsMatch(sample));
		await Assert.That(invalidSamples).IsGreaterThanOrEqualTo(1).Because("every run-time diagnostic's page shows the error");

		foreach (var code in samples)
		{
			if (ModuleMarker().IsMatch(code))
				continue;
			var marker = InvalidMarker().Match(code);
			foreach (var (way, (actual, diagnostics, failed, _)) in ways(code, page))
			{
				await Assert.That(diagnostics).IsEqualTo("").Because($"{way}: a run-time error's sample must compile\n{code}");
				// The line Run adds for the error is the last; a sample that only prints a "!! " line did not fail.
				var error = failed ? actual.TrimEnd('\n').Split('\n')[^1] : null;
				await Assert.That(error).IsEqualTo(marker.Success ? "!! " + marker.Groups[1].Value.Trim() : null).Because($"{way}\n{code}");
			}
		}
	}

	/// <summary>The pages of the language reference (<c>docs/language/</c>), the guides, the README and those of the packages that are for scripts, whose samples are run.</summary>
	public static IEnumerable<string> ReferencePages() =>
		new[] { "language", "guide", "hosting", "repl" }.Select(folder => Path.Combine(RepositoryRoot(), "docs", folder)).Where(Directory.Exists)
			.SelectMany(folder => Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories))
			.Select(page => Path.GetRelativePath(RepositoryRoot(), page).Replace('\\', '/'))
			.Concat(["README.md", "src/Reqq.Cli/README.md", "src/Reqq.Sdk/README.md"])
			.Order(StringComparer.Ordinal);

	/// <summary>
	/// Checks that every sample of the reference page <paramref name="page"/> does what the page shows, every way
	/// <paramref name="ways"/> runs it, and that every way writes the same: a sample with no marker compiles and runs without an
	/// error; one marked <c>-- invalid:</c> reports exactly the diagnostics it lists and does not run, or, when it lists one
	/// run-time error (RQ1000 and up), compiles and ends with that error; one marked <c>-- warning:</c> reports the warnings it
	/// lists, and runs. A sample marked <c>-- module:</c> is a module the
	/// others may require. The samples take the lines a case takes (cases/README.md), so one that needs a grant, an argument
	/// or input says so.
	/// </summary>
	/// <remarks>
	/// What a sample writes is checked against the <c>output</c> fence below it, when it has one; without one, only that every way
	/// writes the same.
	/// The design notes are not run: their samples are proposals, some not built yet.
	/// </remarks>
	public static async Task CheckReferencePage(string page, Func<string, string, List<(string Way, Outcome Outcome)>> ways)
	{
		// Every broken sample of the page is reported, not just the first: a change to the language often breaks several.
		var broken = new List<string>();
		foreach (var (code, shown) in ReadSamplesAndOutput(page))
		{
			if (ModuleMarker().IsMatch(code))
				continue;
			var marker = InvalidMarker().Match(code);
			var listed = marker.Success ? marker.Groups[1].Value.Trim() : "";
			// A sample may show what Reqq warns about: it runs, so its output is checked as any other's is.
			if (WarningMarker().Match(code) is { Success: true } warning)
				listed = warning.Groups[1].Value.Trim();
			var runTime = listed is ['R', 'Q', '1', _, _, _];
			string? first = null;
			foreach (var (way, (actual, diagnostics, failed, _)) in ways(code, page))
			{
				var error = failed ? actual.TrimEnd('\n').Split('\n')[^1] : null;
				string? wrong =
					diagnostics != (runTime ? "" : listed) ? $"diagnostics [{diagnostics}], the sample shows [{(runTime ? "" : listed)}]"
					: error != (runTime ? "!! " + listed : null) ? $"ended with {error ?? "no error"}, the sample shows {(runTime ? listed : "none")}"
					: first is not null && actual != first ? "wrote other output than the first way"
					: shown is not null && !Shows(shown, actual) ? $"wrote other output than the page shows, which is\n{shown}"
					: null;
				first ??= actual;
				if (wrong is not null)
				{
					broken.Add($"{way}: {wrong}\n{code}{(actual.Length > 0 ? "-- wrote:\n" + actual : "")}");
					break;
				}
			}
		}

		await Assert.That(broken).IsEmpty();

		// The runner ends the output with a line of its own for an exit's value or an error, which a reader does not see.
		static bool Shows(string shown, string actual)
		{
			shown = shown.TrimEnd('\n');
			actual = actual.TrimEnd('\n');
			var last = actual.LastIndexOf('\n') + 1;
			return actual == shown || (actual.AsSpan(last).StartsWith("=> ") || actual.AsSpan(last).StartsWith("!! ")) && actual[..last].TrimEnd('\n') == shown;
		}
	}

	static string[] ReadSamples(string page) => [.. ReadSamplesAndOutput(page).Select(sample => sample.Code)];

	/// <summary>
	/// The <c>rexx</c> samples of <paramref name="page"/>, each followed by the hidden setup above it (<see cref="RexxFence"/>), with
	/// the page's modules (its samples marked <c>-- module:</c>) made the ones <see cref="Run"/> loads. A sample indented in a
	/// list item has the fence's indentation taken off each line. With each comes the text of the <c>output</c> fence between it and the next sample, null
	/// for none; a fence that is no sample's would never be compared, so it fails the page. A piece of a file (<see cref="Excerpt"/>) is no sample.
	/// </summary>
	static (string Code, string? Output)[] ReadSamplesAndOutput(string page)
	{
		var markdown = CSharpPiece().Replace(Excerpt().Replace(File.ReadAllText(Path.Combine(RepositoryRoot(), page)).Replace("\r\n", "\n"), ""), "");
		// The hidden setup goes after the sample, not before: '-- invalid:' and '-- module:' must stay its first line, and its
		// errors keep the lines the page shows. Every other marker may be on any line.
		var fences = RexxFence().Matches(markdown);
		var outputs = OutputFence().Matches(markdown).ToLookup(output => fences.LastOrDefault(sample => sample.Index < output.Index));
		if (outputs.FirstOrDefault(sample => sample.Key is null || sample.Count() > 1) is { } stray)
			throw new InvalidOperationException($"{page} has an output fence that is no sample's, or a second one for a sample:\n{stray.Last().Value}");
		var samples = fences.Select(sample => (
			Code: Unindent(sample.Groups[3].Value, sample.Groups[2].Value) + sample.Groups[1].Value,
			Output: outputs[sample].FirstOrDefault() is { } output ? Unindent(output.Groups[1].Value, sample.Groups[2].Value) : null)).ToArray();
		Dictionary<string, string>? modules = null;
		foreach (var (sample, _) in samples)
			if (ModuleMarker().Match(sample) is { Success: true } module)
				(modules ??= new(StringComparer.Ordinal))[module.Groups[1].Value] = sample;
		pageModules.Value = modules;
		return samples;

		// Only a fence's own indentation is taken off, so a sample at the margin keeps every character of a string that spans lines.
		static string Unindent(string code, string indent) =>
			indent.Length == 0 ? code : Regex.Replace(code, "^" + Regex.Escape(indent), "", RegexOptions.Multiline);
	}

	/// <summary>
	/// Runs <paramref name="source"/> on <paramref name="tier"/>, with the types and namespaces its <c>-- grant:</c> lines name
	/// granted, those its <c>-- deny:</c> lines name taken away, and
	/// the arguments its <c>-- argument:</c> lines give, in order, and the input its <c>-- input:</c> lines give, one line each
	/// (none without them), on an engine <paramref name="configure"/> may set up
	/// further. Its output is what the script wrote, followed by a <c>=> </c> line for the value it ended with, when it is not
	/// null, or a <c>!! </c> line for the error it ended with: the ID of a <see cref="ReqqException"/>, the type name of any
	/// other exception. The value is there so that each tier is seen to hand the host what an <c>exit</c> gave. The outcome
	/// also has the IDs of the compile-time diagnostics, whether the run ended in an error (told by the catch, not read from
	/// the output, which a script could make look like one), and the line and column of the run-time error, as
	/// <see cref="ScriptPlace"/> gives it (null for none).
	/// </summary>
	public static Outcome Run(string source, string path, ExecutionTier tier, Action<ReqqEngine>? configure = null)
	{
		var engine = Engine(source, tier, configure, out var output, out var cancel);
		string? place = null;
		var failed = false;
		string diagnostics;
		// An editor checks a script without running it, and must say what a run would (language design §13): so for every case here.
		var check = engine.Check(source, path).Diagnostics;
		try
		{
			var result = engine.Run(source, path, Arguments(source), cancel.Token);
			diagnostics = string.Join(" ", result.Diagnostics.Select(d => d.Id));
			if (!check.Select(d => d.ToString()).SequenceEqual(result.Diagnostics.Select(d => d.ToString())))
				diagnostics += $" but Check: {string.Join("; ", check)}";
			WriteExit(output, result.ExitValue);
		}
		catch (Exception e)
		{
			diagnostics = "";
			failed = true;
			place = WriteFailure(output, e);
			if (check.Any(d => d.Severity == ScriptSeverity.Error))
				diagnostics = $"it ran, but Check: {string.Join("; ", check)}";
		}

		return new(output.ToString(), diagnostics, failed, place);
	}

	/// <summary>The arguments the <c>-- argument:</c> lines of <paramref name="source"/> give, in order.</summary>
	public static string[] Arguments(string source) => [.. ArgumentLine().Matches(source).Select(argument => argument.Groups[1].Value)];

	/// <summary>Writes the last line of a case that ended with a value, <c>=> 2</c>; nothing for null.</summary>
	public static void WriteExit(TextWriter output, object? value)
	{
		if (value is not null)
			output.Write($"=> {Convert.ToString(value, CultureInfo.InvariantCulture)}\n");
	}

	/// <summary>Writes the last line of a case that ended with <paramref name="error"/>, <c>!! RQ1000</c>, and gives its place, null for none.</summary>
	public static string? WriteFailure(TextWriter output, Exception error)
	{
		output.Write($"!! {error switch { ReqqException reqq => reqq.Id, ReqqCanceledException canceled => canceled.Id, _ => error.GetType().Name }}\n");
		return ScriptPlace.Of(error) is { } at ? $"({at.Line},{at.Column})" : null;
	}

	/// <summary>
	/// The engine for <paramref name="source"/>, as its lines ask (<see cref="Run"/>), writing to <paramref name="output"/>, with
	/// <paramref name="cancel"/> for its run.
	/// </summary>
	public static ReqqEngine Engine(string source, ExecutionTier tier, Action<ReqqEngine>? configure, out StringWriter output, out CancellationTokenSource cancel)
	{
		var written = output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		// A case's modules are files beside it (cases/README.md), found as the reqq command finds them: path is the case's, under cases/.
		// A page's are its samples marked '-- module:' (CheckPage).
		// A line '-- modules: off' is a host that loads none.
		var modules = pageModules.Value;
		var input = InputLine().Matches(source);
		var engine = new ReqqEngine
		{
			Output = written, Culture = CultureInfo.InvariantCulture, Tier = tier, ScriptThreads = !ThreadsOffLine().IsMatch(source),
			AsyncCallLimit = CallLimitLine().Match(source) is { Success: true } limit ? int.Parse(limit.Groups[1].Value, CultureInfo.InvariantCulture) : Runtime.AsyncCalls.Limit,
			Input = input.Count == 0 ? null : new StringReader(string.Concat(input.Select(line => line.Groups[1].Value + "\n"))),
			Modules = ModulesOffLine().IsMatch(source) ? null
				: modules is null ? ModuleResolvers.Files(CasesRoot)
				: (name, _) => modules.TryGetValue(name, out var text) ? new ScriptModule(name, text) : null,
			// A case's libraries are files beside it too; a page's, which has none, are those of cases/libraries/lib.
			Libraries = (name, requiredBy) => LibraryResolvers.Files(CasesRoot)(name, requiredBy) ?? LibraryResolvers.Files(Path.Combine(CasesRoot, "libraries"))(name, ""),
			Packages = Packages,
		};
		configure?.Invoke(engine);
		// What the halt environment cancels: this run's own token, as a host's Ctrl+C or timeout would.
		cancel = new CancellationTokenSource();
		foreach (Match grant in GrantLine().Matches(source))
			foreach (var name in grant.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
				if (Type.GetType(name, throwOnError: false) is { } type)
					engine.Allow(type);
				else
					engine.AllowNamespace(name);
		foreach (Match deny in DenyLine().Matches(source))
			foreach (var name in deny.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
				engine.Deny(Type.GetType(name, throwOnError: true)!);
		foreach (Match address in AddressLine().Matches(source))
			foreach (var name in address.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
				RegisterEnvironment(engine, name, output, cancel);
		foreach (Match exposed in ExposeLine().Matches(source))
			Expose(engine, exposed.Groups[1].Value == "property", exposed.Groups[2].Value, exposed.Groups[3].Value.Trim());
		return engine;
	}

	/// <summary>
	/// The packages there are for a case and for a page's sample (cases/README.md): <c>Acme.Widgets</c> 1.2.0, which needs <c>Acme.Gears</c>, and <c>Acme.Gears</c> 1.0.0,
	/// made of the libraries of <c>cases/libraries/lib</c>. Fetching is what <c>Reqq.Packages.Tests</c> are for.
	/// </summary>
	/// <remarks>The same answer for the same packages, as each new one is loaded again and stays.</remarks>
	internal static ScriptPackages Packages(IReadOnlyList<RequiredPackage> packages)
	{
		var missing = packages.Where(p => $"{p.Id}@{p.Version}".ToLowerInvariant() is not ("acme.widgets@1.2.0" or "acme.gears@1.0.0")).ToArray();
		if (missing.Length > 0)
			return new(missing.Select(p => PackageProblem.NotFound(p.Id, "no source has a package of that name")));
		return foundPackages.GetOrAdd(string.Join(' ', packages.Select(p => p.Id.ToLowerInvariant()).Order()), static _ =>
			new([new PackageFiles("Acme.Widgets", "1.2.0", [PackageLibrary("Acme.Widgets")]), new PackageFiles("Acme.Gears", "1.0.0", [PackageLibrary("Acme.Gears")])]));
	}

	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ScriptPackages> foundPackages = new();

	static string PackageLibrary(string name) => Path.Combine(CasesRoot, "libraries", "lib", name + ".dll");

	/// <summary>
	/// Exposes <paramref name="name"/> to the case as <paramref name="literal"/> says (language design §12): a string in
	/// double quotes, its quotes taken off, or an <c>int</c>. A <paramref name="property"/> keeps its value in a variable
	/// of this run that its getter reads and its setter assigns, so a case that assigns it reads back what it gave.
	/// </summary>
	static void Expose(ReqqEngine engine, bool property, string name, string literal)
	{
		if (literal is ['"', .., '"'])
		{
			var text = literal[1..^1];
			if (property)
				engine.ExposeProperty(name, () => text, value => text = value);
			else
				engine.Expose(name, text);
			return;
		}

		var number = int.Parse(literal, CultureInfo.InvariantCulture);
		if (property)
			engine.ExposeProperty(name, () => number, value => number = value);
		else
			engine.Expose(name, number);
	}

	/// <summary>
	/// Registers the test environment <paramref name="name"/>, each showing a different part of what a
	/// handler is given, so a case's output says exactly what crossed from the script to the host:
	/// <list type="bullet">
	/// <item><c>echo</c> returns the command's format and each argument's type and text, as a string;</item>
	/// <item><c>count</c> returns how many arguments the command has, as an <c>int</c>, so a script can compute with a command's value;
	/// <c>db</c> is the same handler under the name the language reference's samples give the database they talk to;</item>
	/// <item><c>log</c> writes the command formatted (alignment and format applied, invariant culture) to the case's output and returns nothing (an <c>Action</c>);</item>
	/// <item><c>fail</c> throws an <see cref="InvalidOperationException"/> with the format as its message, a failed command;</item>
	/// <item><c>haltfirst</c> does as <c>halt</c>, and throws for it itself, as a handler that sees the token before the run does;</item>
	/// <item><c>halt</c> cancels <paramref name="cancel"/>, the token the case's run was given, and returns: a case stops itself as
	/// a host would stop it from another thread, at its next check (language design §7, <i>Cancellation</i>), and a cancellation
	/// test needs neither a timer nor a second thread, whose timing would make it flaky.</item>
	/// <item><c>later</c>, <c>laterlog</c> and <c>laterfail</c> are <c>echo</c>-, <c>log</c>- and <c>fail</c>-like handlers that answer
	/// through a task, done a millisecond later, so the script really waits for it (language design §8): <c>later</c> gives
	/// <c>"later: "</c> and the format, <c>laterlog</c> writes the command (a <c>Task</c>, no value), and <c>laterfail</c>'s task
	/// fails with the format as its message;</item>
	/// <item><c>token</c> takes the token that stops the run, and its task gives whether it is the token the case's run was
	/// given, <paramref name="cancel"/>'s;</item>
	/// <item><c>feed</c> takes an input, and returns the command's format and the input, or that there is none; <c>feedlog</c>
	/// writes the same to the output and returns nothing; <c>sort</c> returns the input's lines, sorted.</item>
	/// </list>
	/// </summary>
	static void RegisterEnvironment(ReqqEngine engine, string name, TextWriter output, CancellationTokenSource cancel)
	{
		switch (name)
		{
			case "echo":
				engine.Address(name, command => command.Format + " <- [" + string.Join(", ", command.GetArguments().Select(Describe)) + "]");
				break;
			case "count" or "db":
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
			case "haltfirst":
				engine.Address(name, (FormattableString _, CancellationToken token) =>
				{
					cancel.Cancel();
					token.ThrowIfCancellationRequested();
				});
				break;
			case "later":
				engine.Address(name, async command =>
				{
					await Task.Delay(1);
					return "later: " + command.Format;
				});
				break;
			case "laterlog":
				engine.Address(name, async (FormattableString command) =>
				{
					await Task.Delay(1);
					output.Write($"laterlog: {command.ToString(CultureInfo.InvariantCulture)}\n");
				});
				break;
			case "laterfail":
				engine.Address<Task<string>>(name, async command =>
				{
					await Task.Delay(1);
					throw new InvalidOperationException(command.Format);
				});
				break;
			case "token":
				engine.Address(name, async (FormattableString _, CancellationToken token) =>
				{
					await Task.Delay(1, token);
					return token == cancel.Token;
				});
				break;
			case "feed":
				engine.Address(name, (FormattableString command, string? input, CancellationToken _) => $"{command.Format} <- {Shown(input)}");
				break;
			case "feedlog":
				engine.Address(name, (FormattableString command, string? input, CancellationToken _) => output.Write($"feedlog: {command.ToString(CultureInfo.InvariantCulture)} <- {Shown(input)}\n"));
				break;
			case "sort":
				engine.Address(name, (FormattableString _, string? input, CancellationToken _) => string.Concat((input ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).Select(line => line + "\n")));
				break;
			default:
				throw new ArgumentException($"'{name}' is not one of the conformance suite's environments (echo, count, db, log, fail, halt, later, laterlog, laterfail, token, feed, feedlog, sort).", nameof(name));
		}

		static string Shown(string? input) => input is null ? "no input" : "[" + input.Replace("\n", "\\n") + "]";

		static string Describe(object? argument) =>
			argument is null ? "null" : $"{argument.GetType().Name} {Convert.ToString(argument, CultureInfo.InvariantCulture)}";
	}

	public static string RepositoryRoot()
	{
		for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
			if (File.Exists(Path.Combine(dir.FullName, "Reqq.slnx")))
				return dir.FullName;
		throw new InvalidOperationException("Reqq.slnx not found above " + AppContext.BaseDirectory);
	}
}
