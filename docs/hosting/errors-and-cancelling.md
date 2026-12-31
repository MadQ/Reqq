# Errors, cancelling and threads

A script you did not write can be wrong, fail halfway or never end. This page shows what your program gets in each case, how to
stop a script, and which thread runs what.

The code is from [`samples/Embed/Failures.cs`](../../samples/Embed/Failures.cs). `ReqqException` and `ReqqCanceledException` are in
the `Reqq.Runtime` namespace, the rest of Reqq's types here in `Reqq.Hosting`.

## Tell errors apart

There are two kinds, and they reach you in different ways:

- **A script that does not compile** does not run at all. `Run` returns, and `result.Diagnostics` says why. Nothing is thrown.
- **A script that fails while it runs** throws. Reqq's own errors are `ReqqException`; anything else is the .NET exception C#
	would throw, or the one your own code or the script raised.

<!-- from: samples/Embed/Failures.cs -->
```csharp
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
```

```output
did not run: job.reqq(1,5): error RQ0109: Division by a constant zero.
failed: job.reqq(2,1) DivideByZeroException: Attempted to divide by zero.
failed: job.reqq(2,2) ReqqException: RQ1003 job.reqq(2,2): More than 1,000 procedure calls deep: is a recursion missing its end?
```

- `result.Ran` is false for a script that did not compile. A script with only warnings runs, and its diagnostics have them too.
- `ScriptPlace.Of(e)` says where in the script an exception happened, a .NET exception too: the file name you gave `Run`, the
	line and the column. It is null for an exception that did not come out of a script.
- A `ReqqException`'s `Message` has the ID and the place in it already. To format your own, use `Id`, `Line`, `Column` and
	`Description`. Each ID has [a page](../diagnostics/README.md).
- What the script wrote before it failed stays written, and its `finally` blocks have run.
- A script's own `catch` comes first. You get what it did not catch.

## Check a script without running it

`Check` compiles a script and stops there: for an editor, or a build that checks the scripts it ships.

<!-- from: samples/Embed/Failures.cs -->
```csharp
var engine = new ReqqEngine();
var script = """
	use System.IO.File
	say File.ReadAllText("notes.txt")
	say Path.GetTempPath()
	say totl
	""";
foreach (var diagnostic in engine.Check(script, "job.reqq", grantUses: true).Diagnostics)
	output.WriteLine($"{diagnostic.Line},{diagnostic.Column} to {diagnostic.EndLine},{diagnostic.EndColumn}: {diagnostic.Id}");
```

```output
3,5 to 3,9: RQ0133
4,5 to 4,9: RQ0100
```

- The errors and warnings are the ones `Run` would give. A diagnostic's end is the place after its last character, so an editor can
	underline what it is about.
- `references` gives the script libraries without a [`requires library`](../language/libraries.md), as `Build` does for a project's.
- `grantUses: true` takes each [`use`](../language/use.md) for a grant, for this check alone: `File` is no error here, though the
	engine grants it to nobody. `Path` is one, as the script doesn't ask for it. Leave it out to check against what the engine grants.
- Nothing of the script runs, but its [modules](../language/requires.md) are loaded, through `engine.Modules`.

Some mistakes can be put right without guessing what was meant. A diagnostic's `Fixes` has the changes that do it, for an editor to offer:

<!-- from: samples/Embed/Failures.cs -->
```csharp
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
```

```output
RQ0100, fixes: 1
	Change 'otherwise' to 'default': 'default' at 2,10
RQ0230, fixes: 2
	Leave the quotes out: 5: '5' at 3,16
	Turn RQ0230 off here, with '#warn off': '#warn off RQ0230' at 3,1, '#warn on RQ0230' at 3,19
RQ0100, fixes: 0
```

- Most have none, as `totl` here: what it should have been would be a guess.
- Nothing is changed for you. The edits are in the order of the text, each with its place before any of them is made, so make the last one first.
- A missing `use` or `requires package` is added at the top, as lines of their own, so its place is not the diagnostic's.
- With several mistakes of a kind, there is a second fix that puts all of them right in the file.
- A warning or a hint can always be [turned off](../language/source.md#turning-a-warning-off) where it is, unless `#warn` can't be put there.
- They are worked out when you ask for them, so a check that doesn't costs nothing more.

An editor wants the script's colors too. `Classify` gives them with the same check, which it hands out as `check`:

<!-- from: samples/Embed/Failures.cs -->
```csharp
var engine = new ReqqEngine();
const string Script = """
	constant Top = 10
	say Math.Max(Top, totl)
	""";
var pieces = engine.Classify(Script, out var check);
output.WriteLine(string.Join("; ", pieces.Select(piece => $"{Script.Substring(piece.Start, piece.Length)}: {piece.Kind}")));
output.WriteLine($"{check.Diagnostics.Count} error");
```

```output
constant: Keyword; Top: Constant; =: Operator; 10: Number; say: Keyword; Math: Type; Max: Method; Top: Constant; totl: Name
1 error
```

A session's [`Classify`](sessions.md#color-what-is-typed) only parses, so it is faster, and `Math`, `Max` and `Top` are all a `Name` to it.

`Complete` gives what the word before the caret can be completed with. The script may be unfinished:

<!-- from: samples/Embed/Failures.cs -->
```csharp
var engine = new ReqqEngine();
const string Script = "names = [\"Ada\", \"Bob\"]\nsay names.Where(lam n to n.StartsW";
foreach (var item in engine.Complete(Script, Script.Length).Items)
	output.WriteLine($"{item.Kind} {item.Text}: {item.Detail}");
```

```output
Method StartsWith: StartsWith(value as string) as bool (+6 overloads)
```

- After a dot it offers members, and elsewhere the variables, constants and procedures used there, keywords, types and namespaces.
- After `as` and `of` it offers types only, and in an `expose` only variables.
- With `grantUses: true`, a `use` is offered every type there is.
- A `dynamic` value has no members to offer, as they are known only when the script runs.

A session's [`Complete`](sessions.md#offer-completions) knows the variables of the entries before, and their values.

`Describe` says what the word at a place means and where it is declared, and `Outline` which procedures and constants a script has:

<!-- from: samples/Embed/Failures.cs -->
```csharp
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
```

```output
procedure twice(n as int) as int, at twice.reqq(3,11)
Procedure twice, lines 3 to 5
```

- A variable is declared where it first gets a value.
- `Definition` is null for what no script declares, such as a type or a method of .NET. `Describe` itself is null for a keyword.
- `Outline` only parses, so it is fast. A procedure's `Items` are the procedures and constants in it.

`DescribeCall` says what the call around a place takes, and which argument is there. The call may be unfinished:

<!-- from: samples/Embed/Failures.cs -->
```csharp
var engine = new ReqqEngine();
const string Script = "say \"Reqq\".Substring(1, ";
var call = engine.DescribeCall(Script, Script.Length)!;
var signature = call.Signatures[call.Current];
var parameter = signature.Parameters[signature.Current!.Value];
output.WriteLine($"{signature.Text}: {parameter.Name}");
```

```output
Substring(startIndex as int, length as int) as string: length
```

- `Signatures` has every overload. `Current` is the one the call is of, or the first that has room for the arguments.
- A signature's `Current` is null when it has no parameter for the argument.
- It is null outside a call, for a cast such as `int(x)`, and for a method of a `dynamic` value.

`FindReferences` gives every place that names the same variable, constant, procedure, parameter or label:

<!-- from: samples/Embed/Failures.cs -->
```csharp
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
```

```output
declared at twice.reqq(3,17), named at twice.reqq(2,11), twice.reqq(3,17), twice.reqq(4,9)
```

- The script's variable `n` is another one, so it isn't among them.
- Places in the modules the script requires come after its own, with the module's path. For the scripts that require this one, pass them as `others`, as for `Rename` below.
- It is null for what no script declares, and for a keyword.

`Rename` gives it another name at all of them, or says why it can't:

<!-- from: samples/Embed/Failures.cs -->
```csharp
var engine = new ReqqEngine();
const string Script = """
	total = 3
	pair = (total, 2)
	say pair.total
	""";
var rename = engine.Rename(Script, Script.IndexOf("total"), "sum");
output.WriteLine(rename.Refusal ?? rename.Text);
output.WriteLine(engine.Rename(Script, Script.IndexOf("total"), "pair").Refusal);
```

```output
sum = 3
pair = (total: sum, 2)
say pair.total
'pair' has a meaning already: with that name, line 2 would mean something else.
```

- It compiles the script it makes. If a word would mean something else, or there would be a new error, it changes nothing.
- An element of a tuple keeps the name it had from the variable, as `pair.total` may be anywhere.
- `Edits` has the changes one by one, for an editor. Nothing is written to a file.
- Without a new name (`null`) it says only whether the word can be renamed.
- It refuses a variable an `interpret` is given, whose code may name it too, and a module's procedures and constants, which other scripts may name.

If you know those other scripts, pass them as `others`. The name then changes in all of them:

<!-- from: samples/Embed/Failures.cs -->
```csharp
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
```

```output
requires "rates.reqq"
say 100 * tax
rates.reqq: constant tax = 0.21
offer.reqq: requires "rates.reqq" / say tax
```

- Pass every script that may use the name, the modules too. A module that isn't among them keeps its names.
- Every script that loads a changed file is compiled again, and what is in the way in one of them is a refusal that names it.
- They are read only for a name that others can use, so a script's own variable costs nothing more.
- A script with libraries of its own has them in its `References`.

## Hear of warnings before the script runs

`result.Diagnostics` comes when the script has ended, and not at all if it throws. Set `Warned` to get the warnings first:

<!-- from: samples/Embed/Failures.cs -->
```csharp
var engine = new ReqqEngine
{
	Output = output,
	Warned = warnings => output.WriteLine($"{warnings.Count} warning: {warnings[0].Id}"),
};
engine.Run("""
	count = 5
	if not count > 3 then say "few"
	""");
```

```output
1 warning: RQ0222
```

It gets hints too: a `ScriptDiagnostic`'s `Severity` tells them apart. `Warned` is not called for a script without either, or for one with errors. An exception it throws ends the run before the
script starts, so it can also refuse a script that has a warning.

## Hear of errors that a run drops

A script that forgets an `await` still ends with the error of the call, so `Run` throws it. But when the script ends with an `exit`
or an error of its own, or a second call failed, that wins. Set `AsyncErrorDropped` to hear of the others:

<!-- from: samples/Embed/Failures.cs -->
```csharp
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
```

```output
dropped: (5,2) disk full
exit value: 0
```

It is called on the script's thread once the script has ended, before `Run` returns or throws.

## Stop a script

Give `Run` or `RunAsync` a `CancellationToken`. For a time limit, use a source that cancels itself:

<!-- from: samples/Embed/Failures.cs -->
```csharp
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
```

```output
cleaning up
It took too long.
```

`ReqqCanceledException` is an `OperationCanceledException` with your token. It has the place the script had got to.

The script stops at its next check: a loop pass, a `jump`, a call of a procedure or a lambda, an `interpret` or an `exit`. A wait
for `await` ends at once. No `catch` in the script catches the cancellation, so a script cannot keep you from stopping it. A token
that is cancelled already stops the run before it starts.

Between two checks the script goes on. One that has no check left runs to its end, and `Run` returns its result as if nothing had
been cancelled.

> [!WARNING]
> **A .NET call is not interrupted.**
>
> A script inside `Thread.Sleep`, a slow method of yours, or a `parse pull` waiting for a line goes on until that call returns, and
> then to its next check. Give your own handlers and methods the token where they can take one, as
> [an `address` handler](commands.md#answer-later) can. When one throws an `OperationCanceledException` because of it, you still get
> `ReqqCanceledException`. Its `InnerException` is the handler's, if that came before the script noticed the token itself.

The script's `finally` blocks run, and `do using` disposes what it holds. Keep them straight: the run stays cancelled, so a loop
or a procedure call in a `finally` is a check too, and stops it there. So is a wait: an `await` or a command that is not done.

A cancellation does not interrupt a regular expression either. It has a limit of its own, `engine.RegexTimeout`, one second
unless you set it. Past it, the script gets a `RegexMatchTimeoutException`, which it can catch. A `Regex` that your program made and
passed in keeps the timeout you made it with.

### Lambdas you keep

A script can hand your program a lambda, which you call after the run has ended. The run's token no longer reaches it. To stop
such a call, make it in a scope that carries a token: `using (ReqqEngine.CancelKeptCalls(token)) handler();`. The lambda stops at its
next check once the token is cancelled, and throws `ReqqCanceledException`. When a method it is in sees the token first, you may get
that method's own `OperationCanceledException`. In the scope means on the same thread, later in the
same `async` method, or in work started from there, such as with `Task.Run`.

A lambda from a [session](sessions.md#one-entry-at-a-time) works the same between entries. While an entry runs, that entry's token
stops it instead.

## Run several scripts at once

One engine can run scripts from many threads at the same time. Each run has its own variables. What the scripts read from your
program must be right for each of them: give a property a getter that finds the current value, for example through an
`AsyncLocal<T>`.

<!-- from: samples/Embed/Failures.cs -->
```csharp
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
```

```output
Hello, Ada
Hello, Grace
Hello, Alan
```

- Set the engine up first, then run. A run reads the engine's properties when it starts, so changing `Output` or calling
	`Expose` changes nothing for the runs that are going, only for those that start later, whoever starts them.
- `Output` belongs to the engine, so scripts that run at once write to the same writer. Each line comes out whole, to a
	`StringWriter` too, but the lines of the scripts are mixed: make an engine for each output to keep them apart. If your own code
	writes to that `StringWriter` at the same time, wrap it in `TextWriter.Synchronized`.

## Which thread runs the script

A script runs on a *script thread* of Reqq's, with a 16 MB stack, not on yours. It has your thread's cultures and `AsyncLocal`
values; one that your getter or handler sets there does not come back to you. Your handlers, your getters, `Warned` and the writes to
`Output` happen on the script's thread too, not on yours. After its first `await`, an `async` handler goes on on the thread pool.

- `Run` waits for the script. `RunAsync` frees your thread and completes when the script has run.
- **On a UI thread, use `RunAsync`.** `Run` blocks the window, and a script that awaits something that needs the UI thread never
	finishes, nor does one whose handler waits for the UI thread, such as with `Control.Invoke`. A handler or a writer that touches a
	control has to pass the work to the UI thread.
- A script's [`async procedure`s](../language/procedures.md#async-procedure) run on more script threads, and what they call of yours
	does too. A run ends only when they have, even one that nothing awaited and one that fails. A run may have 10,000
	unfinished at once ([RQ1016](../diagnostics/RQ1016.md)). Lower `engine.AsyncCallLimit` for scripts you do not trust.
- To keep a script on your own thread, set `engine.ScriptThreads` to false, as it is in a browser or under WASI. `RunAsync` then
	blocks your thread as `Run` does. An `await` of a task that is not done fails ([RQ1017](../diagnostics/RQ1017.md)), and so does a
	command whose handler returns one. Deep recursion on a small stack may throw
	`InsufficientExecutionStackException`.

## See also

- [Errors in a script](../language/try.md): `try`, `catch` and `raise`.
- [RQ1010](../diagnostics/RQ1010.md): more on cancellation.
- [What a script may do](permissions.md).
