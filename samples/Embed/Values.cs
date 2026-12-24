using System.Globalization;
using Reqq.Hosting;

namespace Reqq.Samples.Embed;

/// <summary>Something for scripts to read.</summary>
public sealed record Invoice(string Customer, decimal Total);

/// <summary>What scripts may do with a mailbox. Only this is granted, not the class that does it.</summary>
public interface IMailbox
{
	/// <summary>How many messages wait to be sent.</summary>
	int Waiting { get; }

	/// <summary>Puts a message in line.</summary>
	void Send(string to, string text);
}

/// <summary>The mailbox itself, with a member that is no business of a script's.</summary>
sealed class Mailbox : IMailbox
{
	readonly List<(string To, string Text)> messages = [];

	public int Waiting => messages.Count;

	public void Send(string to, string text) => messages.Add((to, text));

	public void Clear() => messages.Clear();
}

/// <summary>docs/hosting/values.md: names for a script, and what comes back.</summary>
static class Values
{
	public static void Run(TextWriter output)
	{
		Read(output);
		Change(output);
		Interface(output);
		Lambda(output);
		InputAndOutput(output);
	}

	static void Read(TextWriter output)
	{
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture };
		engine.Allow(typeof(Invoice));
		engine.Expose("invoice", new Invoice("Ada", 120.50m));
		engine.Run("""
			say invoice.Customer "owes" invoice.Total
			""");
	}

	static void Change(TextWriter output)
	{
		var invoice = new Invoice("Ada", 100m);
		var discount = 0m;

		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture };
		engine.Allow(typeof(Invoice));
		engine.ExposeProperty("invoice", () => invoice);
		engine.ExposeProperty("discount", () => discount, value =>
		{
			ArgumentOutOfRangeException.ThrowIfNegative(value);
			ArgumentOutOfRangeException.ThrowIfGreaterThan(value, invoice.Total);
			discount = value;
		});

		const string Rule = "if invoice.Total >= 100 then discount = invoice.Total * 0.05m";
		foreach (var next in new[] { invoice, new("Grace", 40m), new("Alan", 300m) })
		{
			(invoice, discount) = (next, 0);
			engine.Run(Rule);
			output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{invoice.Customer} pays {invoice.Total - discount:N2}"));
		}
	}

	static void Interface(TextWriter output)
	{
		var mailbox = new Mailbox();
		var engine = new ReqqEngine { Output = output };
		engine.Allow(typeof(IMailbox));
		engine.Expose<IMailbox>("mailbox", mailbox);
		engine.Run("""
			mailbox.Send("ada@example.com", "Your order is on its way")
			say mailbox.Waiting "waiting"
			""");
	}

	static void Lambda(TextWriter output)
	{
		Func<decimal, decimal>? shipping = null;
		var engine = new ReqqEngine { Output = output };
		engine.ExposeProperty<Func<decimal, decimal>?>("shipping", () => shipping, value => shipping = value);
		engine.Run("""
			shipping = lam (total) to Math.Max(0, 5 - total * 0.05m)
			""");
		output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{shipping!(20m)} and {shipping(80m)}"));
	}

	static void InputAndOutput(TextWriter output)
	{
		var said = new StringWriter { NewLine = "\n" };
		var engine = new ReqqEngine
		{
			Output = said,
			ErrorOutput = TextWriter.Null,
			Input = new StringReader("4\n5\n"),
			Culture = CultureInfo.InvariantCulture,
		};
		engine.Run("""
			parse pull a as int
			parse pull b as int
			say a * b
			""");
		output.WriteLine($"The script said: {said.ToString().TrimEnd()}");
	}
}
