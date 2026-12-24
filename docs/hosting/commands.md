# Answer its commands

A script can send your program a command, such as a query, a message to a device or a request to a warehouse. This page shows how
to register something that answers. The script's side of it is [host commands](../language/address.md).

A script writes `address`, the name of an *environment* that your program registered, and the command as a string:
`address db "vacuum"`. Your program's handler for `db` gets the string.

The other way to let a script reach your program is to [expose an object](values.md) to it, whose members the script then calls.
A command suits you when what you offer has a language of its own, such as SQL or a device's protocol, or when you want one
place that sees everything the script asks for. Registering an environment also needs no [grant](permissions.md): the script gets the
handler and nothing else.

The code on this page is from [`samples/Embed/Commands.cs`](../../samples/Embed/Commands.cs).
[`samples/Host/Shop.cs`](../../samples/Host/Shop.cs) is a larger example.

## Register an environment

Call `Address` with the environment's name and a handler:

<!-- from: samples/Embed/Commands.cs -->
```csharp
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
```

```output
[lights] on kitchen
[lights] dim hall
[lights] off garage
```

In a `do address` block, each clause that starts with a string is a command for that environment.

- A script can use only the environments you registered. One that names another does not run: its result has the error
	[RQ0175](../diagnostics/RQ0175.md).
- The name must be one a script can write: a letter or `_`, then letters, digits and `_`. Otherwise `Address` throws
	`ArgumentException`.
- Registering a name again replaces its handler.
- A handler that returns nothing makes a command with no value. A script that uses one as a value does not run
	([RQ0118](../diagnostics/RQ0118.md)).

## Take the values apart from the text

The handler gets the command as a `FormattableString`: a format with a hole for each value, and the values beside it. A script's
`$"… {name}"` therefore never becomes text on the way to you. Pass the values on as parameters, and no value can change what the
command does:

<!-- from: samples/Embed/Commands.cs -->
```csharp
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
```

```output
[db] delete from users where name = @p0
[db] @p0 = x'; drop table users; --
1 row deleted
```

A script cannot do otherwise by mistake. A command is a string literal or an interpolated string, so text built with `||` or held in
a variable does not run ([RQ0176](../diagnostics/RQ0176.md)). One way around it is left: a script can build a whole clause as text,
values included, and run it with [`interpret`](../language/interpret.md). The values are then part of the command's text. Set
`engine.AllowInterpret = false` to close that.

- The arguments keep their types: a script's `int` arrives as an `int`.
- A literal command has no arguments, so check `ArgumentCount` before you read one.
- The format keeps what the script wrote in a hole: `{n,10:N2}` arrives as `{0,10:N2}`. The script's own braces arrive doubled,
	as a format writes them.
- `command.ToString()`, and `{command}` in your own interpolated string, format the values in the current culture of the thread
	that called `Run`, not in `engine.Culture`. Where it matters, pass one: `command.ToString(CultureInfo.InvariantCulture)`.

## Give back a result

What the handler returns is the command's value, and its type is known when the script is compiled. In the sample above, the
handler returns an `int`, so `rows` is an `int`.

- A result of a type the script was not granted can be held and passed on, but the script cannot use its members. It sees an
	`object`, or the nearest base class it may use, so the error is that `object` has no such member
	([RQ0129](../diagnostics/RQ0129.md)), and `MissingGrants` does not list the type. Grant it with
	`engine.Allow(typeof(Product))`, or see [what a script may do](permissions.md).
- A tuple keeps its element names, so give them in the handler's type, such as `(int count, string place)`. The script can
	then read `.count` and `.place`, or take the tuple apart.

## Answer later

A handler that has to wait returns a task, or another type with a `GetAwaiter()` of its own. The script is written the same way: the command waits,
and its value is the task's result.

<!-- from: samples/Embed/Commands.cs -->
```csharp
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
```

```output
tea: 12 at A3
No product 'gold'.
```

- Take the `CancellationToken` and pass it to what you call. It is the token you gave the run, so
	[cancelling the run](errors-and-cancelling.md#stop-a-script) also stops the work. The run does not wait for a cancelled handler
	to finish.
- A handler that returns no task and throws an `OperationCanceledException` itself, as `token.ThrowIfCancellationRequested()` does,
	fails like any other: the script may catch it, and your program gets that exception, not a `ReqqCanceledException`.
- A command is done before the next clause starts. Handlers can still be called from several threads at once: by a script's
	[`async procedure`s](../language/procedures.md#async-procedure), which run on threads of their own, and by
	[scripts that run at the same time](errors-and-cancelling.md#run-several-scripts-at-once).

## Take a text as input

`with input` gives a command a text beside what it says, such as the lines a program would read. Only an environment whose
handler takes the input accepts it: the parameters are the command, the input and the token.

<!-- from: samples/Embed/Commands.cs -->
```csharp
var engine = new ReqqEngine { Output = output };
engine.Address("sort", (command, input, cancellationToken) =>
	string.Join(' ', (input ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)));
engine.Run("""
	names = ["pear", "fig", "apple"]
	say (address sort "ascending" with input names)
	""");
```

```output
apple fig pear
```

- The input is `null` for a command without `with input`.
- A string arrives as it is, and a null string as `""`. A sequence, such as the array here, arrives as a line for each value,
	each ended by `\n`, on Windows too.
- For any other environment, `with input` does not run ([RQ0209](../diagnostics/RQ0209.md)).

## Fail a command

Throw. The exception reaches the script as any .NET exception does, at the command's place, and the script's
[`catch`](../language/try.md) may handle it, as `gold` shows above. An exception the script does not catch reaches your program:
see [errors](errors-and-cancelling.md#tell-errors-apart).

There is no return code. Return a value for what the script should treat as data, and throw for what is a failure.

## See also

- [Host commands](../language/address.md): all the rules for the script.
- [Give it values and names](values.md), and [what a script may do](permissions.md).
