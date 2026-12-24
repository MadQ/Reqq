using Reqq.Hosting;

namespace Reqq.Samples.Embed;

/// <summary>docs/hosting/commands.md: answering a script's 'address'.</summary>
static class Commands
{
	public static async Task RunAsync(TextWriter output)
	{
		Light(output);
		Query(output);
		await StockAsync(output);
		Sort(output);
	}

	static void Light(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		engine.Address("lights", command => output.WriteLine($"[lights] {command}"));
		engine.Run("""
			room = "kitchen"
			address lights $"on {room}"
			do address lights
				"dim hall"
				"off garage"
			end
			""");
	}

	static void Query(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		engine.Address("db", command =>
		{
			// A database takes the values as parameters, apart from the text, so none can change what the command does.
			var sql = string.Format(null, command.Format, [.. Enumerable.Range(0, command.ArgumentCount).Select(i => $"@p{i}")]);
			output.WriteLine($"[db] {sql}");
			for (var i = 0; i < command.ArgumentCount; i++)
				output.WriteLine($"[db] @p{i} = {command.GetArgument(i)}");
			return 1;
		});
		engine.Run("""
			name = "x'; drop table users; --"
			rows = address db $"delete from users where name = {name}"
			say rows "row deleted"
			""");
	}

	static async Task StockAsync(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		engine.Address<Task<(int count, string place)>>("warehouse", async (command, cancellationToken) =>
		{
			await Task.Delay(10, cancellationToken); // a question to another machine, say
			return command.GetArgument(0) is "tea" ? (12, "A3") : throw new KeyNotFoundException($"No product '{command.GetArgument(0)}'.");
		});
		await engine.RunAsync("""
			do product over ["tea", "gold"]
				try
					(count, place) = address warehouse $"find {product}"
					say product || ":" count "at" place
				catch e as KeyNotFoundException
					say e.Message
				end
			end
			""");
	}

	static void Sort(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		engine.Address("sort", (command, input, cancellationToken) =>
			string.Join(' ', (input ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)));
		engine.Run("""
			names = ["pear", "fig", "apple"]
			say (address sort "ascending" with input names)
			""");
	}
}
