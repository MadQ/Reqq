using System.Diagnostics;
using System.Runtime.CompilerServices;

/// <summary>Runs every test project at the lowest priority, so that the computer it runs on stays usable.</summary>
/// <remarks>
/// The conformance suite keeps every processor busy, and so does the whole suite, with its projects side by side. At this priority they get what nothing else
/// wants: on a computer that does nothing else they take as long as before. A program a test starts gets the priority from it. Not on GitHub, whose
/// computers do nothing else, and not under a debugger, where somebody waits.
/// </remarks>
static class LowPriority
{
	[ModuleInitializer]
	internal static void Set()
	{
		if (Environment.GetEnvironmentVariable("CI") is not null || Debugger.IsAttached)
			return;
		using var tests = Process.GetCurrentProcess();
		tests.PriorityClass = ProcessPriorityClass.Idle;
	}
}
