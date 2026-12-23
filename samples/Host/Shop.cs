using System.Globalization;
using Reqq.Hosting;
using Reqq.Runtime;

namespace Reqq.Samples.Host;

/// <summary>A customer, as the rules see one.</summary>
public sealed record Customer(string Name, int Years);

/// <summary>One line of an order.</summary>
public sealed record OrderLine(string Product, int Quantity, decimal Price);

/// <summary>An order, as the rules see one.</summary>
public sealed record Order(Customer Customer, IReadOnlyList<OrderLine> Lines)
{
	/// <summary>What the order costs before any discount.</summary>
	public decimal Total => Lines.Sum(line => line.Quantity * line.Price);
}

/// <summary>
/// A shop whose price rules are Reqq scripts, so they can change without a new version of the shop. It trusts them
/// as little as it can: they see an order and may set a discount, and a rule that is wrong costs its own discount, not the order.
/// </summary>
public static class Shop
{
	static readonly Dictionary<string, int> Stock = new() { ["tea"] = 12, ["mug"] = 340, ["biscuits"] = 80 };

	/// <summary>
	/// Prices two orders by every rule in the folder <paramref name="rules"/>, in the order of their names, and writes how to
	/// <paramref name="output"/>. A rule that takes longer than <paramref name="ruleTime"/> is stopped, and not tried again.
	/// </summary>
	/// <remarks>
	/// The time is to stop a rule that never ends, not to make rules quick, so it should be generous: the first script a process
	/// runs waits for .NET to load and compile Reqq itself, which can take most of a second.
	/// </remarks>
	public static async Task RunAsync(TextWriter output, string rules, TimeSpan ruleTime)
	{
		// What the rules share with the shop. The properties below read these variables whenever a rule reads the name.
		Order order = null!;
		var discount = 0m;
		var stopped = new HashSet<string>();

		// One engine for all: it keeps each script it compiled, so the second order compiles nothing.
		var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture };

		// A rule may use the shop's own types, and the safe core every script has: no files, network or processes.
		engine.Allow(typeof(Order), typeof(OrderLine), typeof(Customer));

		// 'order' can be read. 'discount' can be set too, as far as the shop allows.
		engine.ExposeProperty("order", () => order);
		engine.ExposeProperty("discount", () => discount, value =>
		{
			ArgumentOutOfRangeException.ThrowIfNegative(value, "discount");
			ArgumentOutOfRangeException.ThrowIfGreaterThan(value, order.Total, "discount");
			discount = value;
		});

		// 'address stock $"on hand {product}"' asks the warehouse. The product comes as an argument beside the command's
		// text, as it would go to a database as a parameter. The rule waits for the answer without an 'await'.
		engine.Address<Task<int>>("stock", async (command, cancellationToken) =>
		{
			if (command.Format != "on hand {0}")
				throw new NotSupportedException($"The warehouse does not know '{command.Format}'.");
			await Task.Delay(1, cancellationToken);
			return command.GetArgument(0) is string product ? Stock.GetValueOrDefault(product) : 0;
		});

		Order[] orders =
		[
			new(new("Ada", 7), [new("tea", 20, 4.50m), new("mug", 2, 8m)]),
			new(new("Grace", 1), [new("biscuits", 3, 2.25m)]),
		];
		foreach (var next in orders)
		{
			(order, discount) = (next, 0);
			output.WriteLine($"{order.Customer.Name}'s order");
			foreach (var rule in Directory.EnumerateFiles(rules, "*.reqq").Order(StringComparer.Ordinal))
				await ApplyAsync(rule);
			output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {order.Total:N2} - {discount:N2} = {order.Total - discount:N2}"));
			output.WriteLine();
		}

		async Task ApplyAsync(string rule)
		{
			var name = Path.GetFileName(rule);
			if (stopped.Contains(name))
				return;
			var before = discount;
			using var time = new CancellationTokenSource(ruleTime);
			try
			{
				var result = await engine.RunAsync(await File.ReadAllTextAsync(rule), name, cancellationToken: time.Token);
				// A rule that does not compile is no exception: its errors are in the result, each with its place.
				foreach (var diagnostic in result.Diagnostics)
					output.WriteLine($"  ! {diagnostic}");
				return;
			}
			catch (ReqqCanceledException)
			{
				output.WriteLine($"  ! {name} was stopped after {ruleTime.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s, and is not tried again");
				stopped.Add(name);
			}
			// Whatever else a rule throws, Reqq's own errors and .NET's alike, is thrown here as it is, and knows its place in the script.
			catch (Exception e)
			{
				output.WriteLine($"  ! {ScriptPlace.Of(e)?.ToString() ?? name}: {e.Message}");
			}

			// It failed halfway: what it did until then does not count.
			discount = before;
		}
	}
}
