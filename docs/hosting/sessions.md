# A session, for a REPL of your own

A `ReqqSession` runs a script a piece at a time, and each piece sees what the earlier ones defined. Use it to give your program a
prompt where someone types Reqq. It also tells you when a piece is complete, and gives what you need for colors and completion.

The code is from [`samples/Embed/Session.cs`](../../samples/Embed/Session.cs). For what the `reqq` command's own prompt does, see
[the REPL](../repl/README.md).

## Run entries

Make a session from an engine, then call `Run` with each *entry*: one or more clauses of Reqq.

<!-- from: samples/Embed/Session.cs -->
```csharp
var session = new ReqqSession(new ReqqEngine { Output = output, Culture = CultureInfo.InvariantCulture });
session.Run("price = 20");
session.Run("""
	procedure withTax(n as int) as double
		return n * 1.21
	end withTax
	""");
session.Run("withTax(price)");
```

```output
24.2
```

An entry that is an expression, or a call with a value, writes the value as `say` would. A null value writes nothing.

What stays between entries:

- Variables assigned at an entry's top level. One assigned without a declaration has the type of its value, and a later entry may give it a
	value of [another type](../repl/README.md#a-variables-type). One declared with a type, such as `n as int = 1`, keeps it until it is declared again.
- Procedures and constants. An entry that defines a procedure again replaces it. As in a script, a procedure sees the
	session's variables [only through `expose`](../language/procedures.md#variables-and-expose).
- What the `#abutment`, `#checked`, `#culture`, `#dijkstra` and `#warn` directives of an entry set, until another entry sets it again.

The entries use the engine's output, culture, grants and `address` environments as they are when each one starts, so what you
[allow](permissions.md) between two entries counts for the second. Entries are interpreted, whatever `engine.Tier` is.

## Read until the entry is complete

A block takes several lines. `IsComplete` says whether what was typed so far is a whole entry. While it is not, read another line.

<!-- from: samples/Embed/Session.cs -->
```csharp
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
```

The example gets these lines as its input: `x = 6`, a three-line loop, `say 1 / y`, `x` and `exit`.

```output
> x = 6
> do i = 1 to 2
. say x * i
. end
6
12
> say 1 / y
(1,9): error RQ0100: 'y' has not been declared or assigned before this.
> x
6
> exit
```

- An entry is incomplete while something is open: a block, a bracket, a `/*` comment, a raw string, or a `then` or `else` with
	nothing after it. An entry with a mistake that more lines cannot fix is complete, so that running it reports the mistake.
- An entry with compile-time errors does not run and changes nothing.
- A run-time error is thrown to you, as by [`ReqqEngine.Run`](errors-and-cancelling.md#tell-errors-apart), and what the entry
	assigned and defined before it stays. In a procedure from an earlier entry, the place names the procedure, such as
	`<procedure q>(2,5)`.
- `exit` ends the session: `Ended` is true, the exit value is in the result, and another `Run` throws
	`InvalidOperationException`. A `return` at the top level ends only its entry.

## One entry at a time

A session runs one entry at a time. A second `Run` or `RunAsync` while one is running throws `InvalidOperationException`, so await
`RunAsync` before the next.

`Run` and `RunAsync` take a `CancellationToken`, which [stops the entry](errors-and-cancelling.md#stop-a-script) and leaves the
session ready for the next. Give each entry a new token, as one that is cancelled stops every entry it is given to. Cancel it from a
stop button, or from a `Console.CancelKeyPress` handler that also sets `e.Cancel = true`, or Ctrl+C ends your program.

A [lambda your program keeps](errors-and-cancelling.md#lambdas-you-keep) from a session stops with the entry that is running when you
call it. Between entries, make the call in a `ReqqEngine.CancelKeptCalls` scope to stop it.

## Load a script

`RunScript(text, path)`, or `RunScriptAsync`, runs a whole script in the session, so that its variables and procedures are there
afterwards. It behaves as a script does: an expression on its own is an error rather than written, errors name `path`, and its
directives and `exit` end with it. The session goes on.

## Color what is typed

`Classify` splits a text into pieces and says what each is, such as a keyword, a name or a string. It works on unfinished text and
runs nothing, so you can call it at every key.

<!-- from: samples/Embed/Session.cs -->
```csharp
var session = new ReqqSession(new ReqqEngine());
const string Entry = "say \"to\" to";
foreach (var piece in session.Classify(Entry))
	output.WriteLine($"{Entry.Substring(piece.Start, piece.Length)} is a {piece.Kind}");
```

```output
say is a Keyword
"to" is a String
to is a Name
```

Reqq's keywords are not reserved, so color by this rather than by a list of words. Here `to` is a variable's name. Blanks and
punctuation are left out. It doesn't tell a variable from a procedure or a constant, which takes compiling the text: for a whole script,
[the engine's `Classify`](errors-and-cancelling.md#check-a-script-without-running-it) does.

`Groups` gives the parts of a condition that `and` joins beside an `or`, each with its place and its `Depth` in others. `reqq` puts a
[background](../repl/README.md#editing) behind them.

## Offer completions

`Complete` takes the text and the caret's position. It gives the word to replace (`Start` and `Length`) and the `Items` it can be
replaced with, each with a `Kind`, a `Text` and a one-line `Detail`.

<!-- from: samples/Embed/Session.cs -->
```csharp
var session = new ReqqSession(new ReqqEngine());
session.Run("name = \"Ada\"");
const string Entry = "say name.ToUp";
var completions = session.Complete(Entry, Entry.Length);
foreach (var item in completions.Items)
	output.WriteLine($"{item.Kind} {item.Text}");
```

```output
Method ToUpper
Method ToUpperInvariant
Method ToUpperOrdinal
```

- After a dot it offers members, and elsewhere the session's names, keywords, and the types and namespaces a script may use.
- After a dot, a value has its extension methods too, but not a `dynamic` one.
- Where a type must stand, as after `as` and `of`, it offers only types and namespaces.
- It offers nothing inside a string or a comment, and no members of a variable that only the unfinished entry assigns.
- Members of a type the script was not granted are not offered.
- It does more work than `Classify`: call it when the user asks for completion, such as on Tab. To find only where the word
	starts, use the static `ReqqSession.WordStart`.

`DescribeCall` takes the same two, and says what the call around the caret takes and which argument is there, as
[the engine's](errors-and-cancelling.md) does for a script. It knows the session's variables and procedures, and is null outside a call.

## See also

- [The REPL](../repl/README.md): how the `reqq` command's prompt behaves.
- [Run a script from C#](run-a-script.md).
