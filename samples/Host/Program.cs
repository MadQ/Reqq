using Reqq.Samples.Host;

await Shop.RunAsync(Console.Out, Path.Combine(AppContext.BaseDirectory, "rules"), ruleTime: TimeSpan.FromSeconds(3));
