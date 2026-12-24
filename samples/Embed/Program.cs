using Reqq.Samples.Embed;

// All of them, or the one named: dotnet run --project samples/Embed Commands
foreach (var (name, run) in Examples.All)
	if (args.Length == 0 || args.Contains(name, StringComparer.OrdinalIgnoreCase))
	{
		Console.WriteLine($"── {name}");
		await run(Console.Out);
	}
