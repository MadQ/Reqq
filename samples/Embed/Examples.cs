namespace Reqq.Samples.Embed;

/// <summary>The examples by the name of their file. Each writes to the writer it is given, the same on every machine.</summary>
public static class Examples
{
	/// <summary>Every example, in the order of the pages that show them.</summary>
	public static IReadOnlyDictionary<string, Func<TextWriter, Task>> All { get; } = new OrderedDictionary<string, Func<TextWriter, Task>>
	{
		["FirstRun"] = output => { FirstRun.Run(output); return Task.CompletedTask; },
		["Values"] = output => { Values.Run(output); return Task.CompletedTask; },
		["Permissions"] = output => { Permissions.Run(output); return Task.CompletedTask; },
		["Commands"] = Commands.RunAsync,
		["Failures"] = Failures.RunAsync,
		["Session"] = output => { Session.Run(output); return Task.CompletedTask; },
	};
}
