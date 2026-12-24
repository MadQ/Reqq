using Reqq.Hosting;

namespace Reqq.Samples.Embed;

/// <summary>Reading reports for scripts: one folder of the disk, instead of all of it.</summary>
public sealed class Reports(IReadOnlyDictionary<string, string> files)
{
	/// <summary>A report's text, by its name alone.</summary>
	public string Read(string name) => files.TryGetValue(name, out var text) ? text : throw new FileNotFoundException($"There is no report '{name}'.");
}

/// <summary>docs/hosting/permissions.md: what a script may use.</summary>
static class Permissions
{
	public static void Run(TextWriter output)
	{
		Refused(output);
		Granted(output);
		Asked(output);
		Wrapped(output);
		Denied(output);
	}

	static void Refused(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		var result = engine.Run("""
			say File.Exists("orders.csv")
			""", "check.reqq");
		output.WriteLine(result.Diagnostics[0]);
		output.WriteLine($"It needs: {string.Join(", ", result.MissingGrants)}");
	}

	static void Granted(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		engine.Allow(typeof(Path), typeof(File));
		engine.AllowNamespace("System.Text.Json", typeof(System.Text.Json.JsonDocument).Assembly);
		engine.Run("""
			use System.Text.Json
			say Path.GetExtension("orders.csv")
			do using document = JsonDocument.Parse("[1, 2, 3]")
				say document.RootElement.GetArrayLength()
			end
			""");
	}

	static void Asked(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		const string Script = """
			use System.Version
			say Version("1.10") > Version("1.9")
			""";
		HashSet<Type> harmless = [typeof(Version)];

		var result = engine.Run(Script);
		while (!result.Ran && result.MissingGrants.Count > 0 && result.MissingGrants.All(harmless.Contains))
		{
			engine.Allow([.. result.MissingGrants]);
			result = engine.Run(Script);
		}
	}

	static void Wrapped(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		engine.Allow(typeof(Reports));
		engine.Expose("reports", new Reports(new Dictionary<string, string> { ["may"] = "Sales went up." }));
		engine.Run("""
			say reports.Read("may")
			""");
	}

	static void Denied(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output, AllowInterpret = false };
		engine.Deny(typeof(System.Text.RegularExpressions.Regex));
		foreach (var script in new[] { """say Regex.IsMatch("a", "a")""", """interpret "say 1" """ })
			output.WriteLine(engine.Run(script).Diagnostics[0].Id);
	}
}
