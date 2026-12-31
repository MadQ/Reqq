using Reqq.Hosting;
using Reqq.Runtime;

namespace Reqq.Samples.Embed;

/// <summary>docs/hosting/errors-and-cancelling.md: what goes wrong, stopping a script, and threads.</summary>
static class Failures
{
	public static async Task RunAsync(TextWriter output)
	{
		Thrown(output);
		Checked(output);
		Fixed(output);
		Colored(output);
		Completed(output);
		Described(output);
		DescribedCall(output);
		Referenced(output);
		Renamed(output);
		RenamedEverywhere(output);
		Warned(output);
		Dropped(output);
		await StoppedAsync(output);
		await ManyAsync(output);
	}

	static void Thrown(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		string[] scripts =
		[
			"say 1 / 0",
			"n = 0\nsay 10 / n",
			"procedure down(n as int)\n\tdown(n + 1)\nend down\n\ndown(1)",
		];
		foreach (var script in scripts)
			try
			{
				var result = engine.Run(script, "job.reqq");
				foreach (var diagnostic in result.Diagnostics)
					output.WriteLine($"did not run: {diagnostic}");
			}
			catch (Exception e)
			{
				output.WriteLine($"failed: {ScriptPlace.Of(e)} {e.GetType().Name}: {e.Message}");
			}
	}

	static void Checked(TextWriter output)
	{
		var engine = new ReqqEngine();
		var script = """
			use System.IO.File
			say File.ReadAllText("notes.txt")
			say Path.GetTempPath()
			say totl
			""";
		foreach (var diagnostic in engine.Check(script, "job.reqq", grantUses: true).Diagnostics)
			output.WriteLine($"{diagnostic.Line},{diagnostic.Column} to {diagnostic.EndLine},{diagnostic.EndColumn}: {diagnostic.Id}");
	}

	static void Fixed(TextWriter output)
	{
		var engine = new ReqqEngine();
		var script = """
			name as string? = null
			say name otherwise "nobody"
			digit as int = '5'
			say totl
			""";
		foreach (var diagnostic in engine.Check(script).Diagnostics)
		{
			output.WriteLine($"{diagnostic.Id}, fixes: {diagnostic.Fixes.Count}");
			foreach (var fix in diagnostic.Fixes)
				output.WriteLine($"\t{fix.Title}: {string.Join(", ", fix.Edits.Select(edit => $"'{edit.NewText.Trim()}' at {edit.Place.Line},{edit.Place.Column}"))}");
		}
	}
	static void Colored(TextWriter output)
	{
		var engine = new ReqqEngine();
		const string Script = """
			constant Top = 10
			say Math.Max(Top, totl)
			""";
		var pieces = engine.Classify(Script, out var check);
		output.WriteLine(string.Join("; ", pieces.Select(piece => $"{Script.Substring(piece.Start, piece.Length)}: {piece.Kind}")));
		output.WriteLine($"{check.Diagnostics.Count} error");
	}

	static void Completed(TextWriter output)
	{
		var engine = new ReqqEngine();
		const string Script = "names = [\"Ada\", \"Bob\"]\nsay names.Where(lam n to n.StartsW";
		foreach (var item in engine.Complete(Script, Script.Length).Items)
			output.WriteLine($"{item.Kind} {item.Text}: {item.Detail}");
	}

	static void Described(TextWriter output)
	{
		var engine = new ReqqEngine();
		const string Script = """
			total = 2
			say twice(total)
			procedure twice(n as int) as int
				return n * 2
			end
			""";
		var word = engine.Describe(Script, Script.IndexOf("twice"), "twice.reqq")!;
		output.WriteLine($"{word.Detail}, at {word.Definition}");
		foreach (var item in engine.Outline(Script))
			output.WriteLine($"{item.Kind} {item.Name}, lines {item.Place.Line} to {item.Place.EndLine}");
	}

	static void DescribedCall(TextWriter output)
	{
		var engine = new ReqqEngine();
		const string Script = "say \"Reqq\".Substring(1, ";
		var call = engine.DescribeCall(Script, Script.Length)!;
		var signature = call.Signatures[call.Current];
		var parameter = signature.Parameters[signature.Current!.Value];
		output.WriteLine($"{signature.Text}: {parameter.Name}");
	}
	static void Referenced(TextWriter output)
	{
		var engine = new ReqqEngine();
		const string Script = """
			n = 2
			say twice(n: n)
			procedure twice(n as int) as int
				return n * 2
			end
			""";
		var found = engine.FindReferences(Script, Script.IndexOf("n: n"), "twice.reqq")!;
		output.WriteLine($"declared at {found.Definition}, named at {string.Join(", ", found.Places)}");
	}

	static void RenamedEverywhere(TextWriter output)
	{
		ScriptFile[] files =
		[
			new("rates.reqq", "constant vat = 0.21"),
			new("bill.reqq", "requires \"rates.reqq\"\nsay 100 * vat"),
			new("offer.reqq", "requires \"rates.reqq\"\nsay vat"),
		];
		var engine = new ReqqEngine
		{
			Modules = (name, _) => files.FirstOrDefault(file => file.Path == name) is { } file ? new(file.Path, file.Source) : null,
		};
		var bill = files[1];
		var rename = engine.Rename(bill.Source, bill.Source.IndexOf("vat"), "tax", bill.Path, others: files);
		output.WriteLine(rename.Text);
		foreach (var file in rename.Files)
			output.WriteLine($"{file.Path}: {file.Source.ReplaceLineEndings(" / ")}");
	}
	static void Renamed(TextWriter output)
	{
		var engine = new ReqqEngine();
		const string Script = """
			total = 3
			pair = (total, 2)
			say pair.total
			""";
		var rename = engine.Rename(Script, Script.IndexOf("total"), "sum");
		output.WriteLine(rename.Refusal ?? rename.Text);
		output.WriteLine(engine.Rename(Script, Script.IndexOf("total"), "pair").Refusal);
	}
	static void Warned(TextWriter output)
	{
		var engine = new ReqqEngine
		{
			Output = output,
			Warned = warnings => output.WriteLine($"{warnings.Count} warning: {warnings[0].Id}"),
		};
		engine.Run("""
			count = 5
			if not count > 3 then say "few"
			""");
	}

	static void Dropped(TextWriter output)
	{
		var engine = new ReqqEngine
		{
			Output = output,
			AsyncErrorDropped = error => output.WriteLine($"dropped: {ScriptPlace.Of(error)} {error.Message}"),
		};
		var result = engine.Run("""
			call save
			exit 0

			async procedure save()
				raise InvalidOperationException("disk full")
			end
			""");
		output.WriteLine($"exit value: {result.ExitValue}");
	}

	static async Task StoppedAsync(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output };
		using var time = new CancellationTokenSource(TimeSpan.FromSeconds(1));
		try
		{
			await engine.RunAsync("""
				try
					do forever
					end
				finally
					say "cleaning up"
				end
				""", "endless.reqq", cancellationToken: time.Token);
		}
		catch (ReqqCanceledException)
		{
			output.WriteLine("It took too long.");
		}
	}

	static async Task ManyAsync(TextWriter output)
	{
		var customer = new AsyncLocal<string>();
		var engine = new ReqqEngine();
		engine.ExposeProperty("customer", () => customer.Value!);

		async Task<object?> GreetAsync(string name)
		{
			customer.Value = name;
			var result = await engine.RunAsync("""
				exit "Hello," customer
				""");
			return result.ExitValue;
		}

		foreach (var greeting in await Task.WhenAll(new[] { "Ada", "Grace", "Alan" }.Select(GreetAsync)))
			output.WriteLine(greeting);
	}
}
