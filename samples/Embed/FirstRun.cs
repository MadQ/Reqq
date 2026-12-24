using Reqq.Hosting;

namespace Reqq.Samples.Embed;

/// <summary>docs/hosting/run-a-script.md: an engine, a script, and what comes of it.</summary>
static class FirstRun
{
	public static void Run(TextWriter output)
	{
		Hello(output);
		Mistake(output);
		Result(output);
		Module(output);
	}

	static void Hello(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		engine.Run("""
			do i = 1 to 3
				say "Hello from Reqq," i
			end
			""");
	}

	static void Mistake(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		var result = engine.Run("say totl", "report.reqq");
		if (!result.Ran)
			foreach (var diagnostic in result.Diagnostics)
				output.WriteLine(diagnostic);
	}

	static void Result(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		var result = engine.Run("""
			parse arg width as int, height as int
			exit width * height
			""", arguments: ["6", "7"]);
		if (result.ExitValue is int area)
			output.WriteLine($"The area is {area}.");
	}

	static void Module(TextWriter output)
	{
		var engine = new ReqqEngine
		{
			Output = output,
			Modules = (name, requiredBy) => name == "greetings"
				? new ScriptModule("greetings", """
					procedure greet(who as string) as string
						return "Good morning, " || who
					end greet
					""")
				: null,
		};
		engine.Run("""
			requires "greetings"
			say greet("Ada")
			""");
	}
}
