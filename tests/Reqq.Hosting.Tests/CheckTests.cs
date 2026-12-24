using System.Globalization;
using Reqq.Hosting;

namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ReqqEngine.Check"/>: compiling a script for an editor or a build, without running it (language design §13, <i>Editors</i>).
/// The conformance suite compares its diagnostics with a run's for every case; these are what it cannot see there.
/// </summary>
public class CheckTests
{
	/// <summary>
	/// Nothing of the script runs, and the engine is as it was: a <c>use</c> granted for a check is no grant for the run after it, which
	/// must be refused. If it were kept, an editor's check, or a build's, would open the sandbox for every script after it. The output shows
	/// that the <c>say</c> did not run, and <see cref="ReqqEngine.Warned"/> that a check does not call the host.
	/// </summary>
	[Test]
	public async Task A_check_runs_nothing_and_grants_nothing()
	{
		var output = new StringWriter();
		var warned = false;
		var engine = new ReqqEngine { Output = output, Warned = _ => warned = true };
		const string script = "use System.IO.File, System.IO.Compression\nsay File.Exists(\"x\")\nif not 1 > 2 then say 1";

		var check = engine.Check(script, grantUses: true);
		await Assert.That(check.Ran).IsFalse();
		await Assert.That(check.Diagnostics.Select(d => d.Severity)).DoesNotContain(ScriptSeverity.Error);
		await Assert.That(output.ToString()).IsEqualTo("");
		await Assert.That(warned).IsFalse();

		foreach (var after in (RunResult[])[engine.Run(script), engine.Check(script)])
		{
			await Assert.That(after.Ran).IsFalse();
			await Assert.That(after.MissingGrants).Contains(typeof(File));
			await Assert.That(after.MissingNamespaces).Contains("System.IO.Compression");
		}
	}

	/// <summary>
	/// What a host denied, no <c>use</c> gives, in a check either: the script would never run there, whatever its user granted. Both a
	/// type named itself and one that a <c>use</c> of its namespace would bring.
	/// </summary>
	[Test]
	[Arguments("use System.IO.File\nsay File.Exists(\"x\")")]
	[Arguments("use System.IO\nsay File.Exists(\"x\")")]
	public async Task A_denied_type_stays_denied(string script)
	{
		var engine = new ReqqEngine();
		engine.Deny(typeof(File));
		await Assert.That(engine.Check(script, grantUses: true).Diagnostics.Select(d => d.Severity)).Contains(ScriptSeverity.Error);
	}

	/// <summary>
	/// A diagnostic ends after its last character, in UTF-16 characters from 1: on its own line; after a character that is two in UTF-16 and
	/// four in UTF-8, where counting bytes would be off; and on a later line for a raw string that is no <c>int</c>.
	/// </summary>
	[Test]
	[Arguments("say totl", "1,5-1,9")]
	[Arguments("say \"🏴\" totl", "1,10-1,14")]
	[Arguments("n as int = \"\"\"\n\ta\n\t\"\"\"", "1,12-3,5")]
	public async Task A_diagnostic_has_an_end(string script, string expected)
	{
		var d = new ReqqEngine().Check(script).Diagnostics.Single();
		await Assert.That(string.Create(CultureInfo.InvariantCulture, $"{d.Line},{d.Column}-{d.EndLine},{d.EndColumn}")).IsEqualTo(expected);
	}

	/// <summary>
	/// An error at the end of one file ends there, not at the start of the next: a program is one text of all its modules, and
	/// an end looked up on its own could fall in the wrong one. The module ends in the name that is wrong, without a line break.
	/// </summary>
	[Test]
	public async Task An_error_at_the_end_of_a_module_ends_in_it()
	{
		var engine = new ReqqEngine { Modules = (name, _) => name == "main" ? null : new ScriptModule("m.reqq", "constant a = 1\nconstant b = totl") };
		var d = engine.Check("requires \"m.reqq\"\nsay b", "main").Diagnostics[0];
		await Assert.That(d.Path).IsEqualTo("m.reqq");
		await Assert.That((d.Line, d.Column, d.EndLine, d.EndColumn)).IsEqualTo((2, 14, 2, 18));
	}

	/// <summary>
	/// Nesting is checked on a script thread, as a run compiles, whatever the caller's stack: from a thread with 256 KB, a hundred
	/// brackets, which a run takes, are no error. On the caller's own stack the check could say RQ0034 where the run says nothing.
	/// </summary>
	[Test]
	public async Task A_check_has_a_runs_stack()
	{
		var script = $"say {new string('(', 100)}1{new string(')', 100)}";
		IReadOnlyList<ScriptDiagnostic>? found = null;
		var thread = new Thread(() => found = new ReqqEngine().Check(script).Diagnostics, 256 * 1024);
		thread.Start();
		thread.Join();
		await Assert.That(found!).IsEmpty();
	}
}
