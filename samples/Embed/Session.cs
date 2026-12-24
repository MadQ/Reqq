using System.Globalization;
using Reqq.Hosting;

namespace Reqq.Samples.Embed;

/// <summary>docs/hosting/sessions.md: a REPL of one's own.</summary>
static class Session
{
	public static void Run(TextWriter output)
	{
		Entries(output);
		Loop(new StringReader("x = 6\ndo i = 1 to 2\nsay x * i\nend\nsay 1 / y\nx\nexit\n"), output);
		Colors(output);
		Completions(output);
	}

	static void Entries(TextWriter output)
	{
		var session = new ReqqSession(new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture });
		session.Run("price = 20");
		session.Run("""
			procedure withTax(n as int) as double
				return n * 1.21
			end withTax
			""");
		session.Run("withTax(price)");
	}

	static void Loop(TextReader input, TextWriter output)
	{
		var session = new ReqqSession(new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture });
		var entry = "";
		while (!session.Ended)
		{
			output.Write(entry == "" ? "> " : ". ");
			if (input.ReadLine() is not { } line)
				break;
			output.WriteLine(line); // what was typed, as this example has no console
			entry += line + "\n";
			if (!session.IsComplete(entry))
				continue;
			try
			{
				foreach (var diagnostic in session.Run(entry).Diagnostics)
					output.WriteLine(diagnostic);
			}
			catch (Exception e)
			{
				output.WriteLine($"{ScriptPlace.Of(e)} {e.Message}");
			}
			entry = "";
		}
	}

	static void Colors(TextWriter output)
	{
		var session = new ReqqSession(new ReqqEngine());
		const string Entry = "say \"to\" to";
		foreach (var piece in session.Classify(Entry))
			output.WriteLine($"{Entry.Substring(piece.Start, piece.Length)} is a {piece.Kind}");
	}

	static void Completions(TextWriter output)
	{
		var session = new ReqqSession(new ReqqEngine());
		session.Run("name = \"Ada\"");
		const string Entry = "say name.ToUp";
		var completions = session.Complete(Entry, Entry.Length);
		foreach (var item in completions.Items)
			output.WriteLine($"{item.Kind} {item.Text}");
	}
}
