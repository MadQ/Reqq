# Give it values, and get results back

Your program can give a script values of its own by name, let it change some of them, and get answers back. This page shows the
ways, with the pieces of [`samples/Embed/Values.cs`](../../samples/Embed/Values.cs). What a script can do with such a name is in
[names the host exposes](../language/expose.md).

## Choose how

| You want | Use |
|---|---|
| A value the script reads, such as a configuration or an application object | [`Expose`](#give-a-script-a-value) |
| A value that changes between runs, or that the script sets | [`ExposeProperty`](#let-a-script-set-a-value) |
| A script to use part of an object, not all of it | [`Expose` with an interface](#expose-an-interface-not-the-class) |
| A rule you call later, again and again | [a lambda the script assigns](#take-a-lambda-from-a-script) |
| One answer from a run | `exit`, read from [`ExitValue`](run-a-script.md#pass-arguments-get-an-answer) |
| The script's text | [`Output`](#collect-what-a-script-says-and-give-it-input) |
| Plain words going in | [arguments](run-a-script.md#pass-arguments-get-an-answer) |

## Give a script a value

`Expose` gives a value a name. The script reads it as it reads a variable, and cannot assign it.

<!-- from: samples/Embed/Values.cs -->
```csharp
var engine = new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture };
engine.Allow(typeof(Invoice));
engine.Expose("invoice", new Invoice("Ada", 120.50m));
engine.Run("""
	say invoice.Customer "owes" invoice.Total
	""");
```

```output
Ada owes 120.50
```

`Invoice` is a record of the example: `record Invoice(string Customer, decimal Total)`.

Exposing a value does not grant its type. To use the members of a type of yours, grant it too, with `Allow`, or turn the sandbox
off with `AllowEverything` ([what a script may do](permissions.md), [No sandbox](../language/command.md#no-sandbox)). Types of the
safe core, such as `int`, `string` and `List`, need no grant.

- The type the script sees is the `T` of `Expose<T>`, which C# takes from what you pass.
- For a list or other collection of your type, grant the item type: `Allow(typeof(Invoice))` for a `List<Invoice>`.
- The script gets the object itself, not a copy. It can call the methods of a granted type and set its properties, or `Add` to a
	list you exposed.
- A script can also make objects of a granted class with its public constructors, and use its static members. Grant
	[an interface](#expose-an-interface-not-the-class) where it must not.
- `say`, `||` and `$"…"` write a value's `ToString()` whether its type is granted or not. A record's `ToString()` has all of
	its properties, so do not expose an object whose text holds a secret. The type's own
	operators and conversions are members like any other, and need its grant.
- `Culture` sets how numbers are written and read. Unset, it is the current culture of the thread that calls `Run`.

## Let a script set a value

`ExposeProperty` takes a getter, and a setter if the script may assign the name. The getter runs on every read, so one engine can
serve a different invoice each time. The setter can refuse a value by throwing.

<!-- from: samples/Embed/Values.cs -->
```csharp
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
```

```output
Ada pays 95.00
Grace pays 40.00
Alan pays 285.00
```

- Do not call `Expose` again before each run for a value that changes: every call makes the engine compile its scripts again.
	Use a getter.
- Where runs happen at the same time, have the getter find the value of the current request, for example in an `AsyncLocal<T>`.
- An exception from a getter or setter reaches the script at the line that read or assigned, and a `catch` there may handle it.
	The script can read its message, inner exception and stack trace, so keep secrets out of them.
- A script that assigns a name without a setter does not compile ([RQ0202](../diagnostics/RQ0202.md)). Neither does one that
	declares an exposed name for a variable of its own ([RQ0104](../diagnostics/RQ0104.md)). So a new name can break a script
	that already uses it.
- A name must be one a script can write: a letter or `_`, then letters, digits and `_`. Otherwise `Expose` throws an
	`ArgumentException`.

## Expose an interface, not the class

To give a script part of an object, declare an interface with that part, grant it, and expose the object as the interface.

<!-- from: samples/Embed/Values.cs -->
```csharp
/// <summary>What scripts may do with a mailbox. Only this is granted, not the class that does it.</summary>
public interface IMailbox
{
	/// <summary>How many messages wait to be sent.</summary>
	int Waiting { get; }

	/// <summary>Puts a message in line.</summary>
	void Send(string to, string text);
}
```

The class behind it also has a `Clear` method, which the script must not call.

<!-- from: samples/Embed/Values.cs -->
```csharp
var mailbox = new Mailbox();
var engine = new ReqqEngine { Output = output };
engine.Allow(typeof(IMailbox));
engine.Expose<IMailbox>("mailbox", mailbox);
engine.Run("""
	mailbox.Send("ada@example.com", "Your order is on its way")
	say mailbox.Waiting "waiting"
	""");
```

```output
1 waiting
```

`mailbox.Clear()` in the script is an error, because `IMailbox` has no such member. A `dynamic` variable does not reach it either,
as long as you do not grant the class.

> [!WARNING]
> **An interface does not hide what the class inherits from granted types.**
>
> A script can use the object as any granted base class or interface it has, and the safe core is granted. If `Mailbox` were a
> `List<string>`, `List of string(mailbox)` would give the script the whole list, `Clear` included. An `IList<string>` is reached
> through a `dynamic` variable. Expose a small class of its own that passes the calls on.

## Take a lambda from a script

A script can hand your program a function. Expose a property whose type is a delegate, and let the script assign a
[lambda](../language/lambdas.md) to it. The lambda takes its parameter types from the delegate.

<!-- from: samples/Embed/Values.cs -->
```csharp
Func<decimal, decimal>? shipping = null;
var engine = new ReqqEngine { Output = output };
engine.ExposeProperty<Func<decimal, decimal>?>("shipping", () => shipping, value => shipping = value);
engine.Run("""
	shipping = lam (total) to Math.Max(0, 5 - total * 0.05m)
	""");
output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{shipping!(20m)} and {shipping(80m)}"));
```

```output
4.00 and 1.00
```

The delegate works after the run has ended, and runs on the thread that calls it. An error in it is thrown to your call. To stop
one that runs too long, see [errors and cancelling](errors-and-cancelling.md).

The other way round, a delegate you `Expose` is called by the script by its name. `Func` and `Action` need no grant; a delegate
type of your own does.

## Collect what a script says, and give it input

`say` writes to `Output`, and `parse pull` reads a line from `Input`.

<!-- from: samples/Embed/Values.cs -->
```csharp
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
```

```output
The script said: 20
```

- `ErrorOutput` is where `warn` writes. Unset, it is the same writer as `Output`, so no warning is lost. A run-time error is not
	written anywhere: `Run` throws it.
- `Input` is `null` unless you set it, and then `parse pull` fails when it runs ([RQ1014](../diagnostics/RQ1014.md)). It is not
	the console by default, because a service or a window has none, and the script would wait forever.
- At the end of the input, `parse pull` sets its targets to `null`. A target that cannot be `null`, such as `a as int` here, is an
	error ([RQ1012](../diagnostics/RQ1012.md)); `a as int?` takes it.
- A read that is waiting is not stopped by cancelling the run.

## Next

- [What a script may do](permissions.md)
- [Answer a script's commands](commands.md), for work that the script asks your program to do
