# .NET from Reqq

Where are Reqq's functions for text, dates and files? There are none: Reqq uses .NET's. This page explains how to find what you
need there, and how to turn a C# example into Reqq.

## No library of its own

Reqq has instructions, such as `say`, `parse` and `do`. Nearly everything else is a .NET type you call directly. A string is
.NET's string, with its methods, and `Math.Round` is .NET's `Math.Round`.

```rexx
name = "Ada Lovelace"
say name.ToUpper() name.Length
say Math.Max(3, 7)
say DateOnly(2026, 3, 4).AddDays(-7).DayOfWeek
```

```output
ADA LOVELACE 12
7
Wednesday
```

So there is no second library to learn, and most answers on the web for C# are answers for Reqq too, once
translated. [Where it differs](#where-it-differs) has the exceptions.

## Find what there is

- **Search for the task with "C#":** "C# get file extension" leads to `Path.GetExtension`.
- **Read the [.NET API browser](https://learn.microsoft.com/dotnet/api/).** Each type has a page with its constructors,
	properties and methods, and many have an example in C#.
- **Ask the REPL.** Type `"".` or `Math.` in [the REPL](../start/repl.md), and the list shows the members.

A type's page also says its *namespace* and *assembly*. Those are what a grant needs. The usual types for text,
numbers, dates and collections need none. For others, such as `File`, `Random` or `CultureInfo`, `reqq` asks, and `a` settles it
for that script; or [turn the sandbox off](../../language/command.md#no-sandbox). [The sandbox and grants](sandbox.md) says why.

## Translate a call

| In C# | In Reqq | |
|---|---|---|
| `new StringBuilder("a")` | `StringBuilder("a")` | no `new` |
| `List<int>` | `List of int` | `of` for `<…>` |
| `new Dictionary<string, int>()` | `Dictionary of (string, int)()` | several types in parentheses |
| `Enumerable.Empty<string>()` | `Enumerable.Empty of string()` | generic methods too |
| `text.Length`, `list.Capacity = 9` | the same | properties |
| `Math.PI`, `string.Join(",", xs)` | the same | static members |
| `xs[0]` | the same | with no blank before the `[` |
| `int.TryParse(s, out var n)` | `int.TryParse(s, out n)` | no `var` |
| `d.TryGetValue(k, out var v) ? v : 0` | `d.TryGetValue(k) otherwise 0` | a try-call |
| `x => x * 2` | `lam x to x * 2` | a lambda |
| `(a, b) => a + b` | `lam (a, b) to a + b` | |
| `f => f.Length` | `.Length` | in an argument |
| `StringSplitOptions.TrimEntries` | `TrimEntries` | where the enum is expected |
| `A.X \| A.Y` | `X or Y` | flags |
| `(int)x` | `int(x)` | a cast |
| `using var r = …;` | `do using r = …` … `end` | |
| `watcher.Changed += (s, e) => …;` | `watcher.Changed += lam (s, e) do` … `end` | events |
| `using System.IO;` | nothing | a granted type goes by its simple name |

Semicolons and braces go. [Coming from C#](../from/csharp.md) has the statements around the calls.

## An example

A C# answer you may find for "count the words in a text":

```csharp
var counts = new Dictionary<string, int>();
foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
{
    counts.TryGetValue(word, out var n);
    counts[word] = n + 1;
}
foreach (var pair in counts.OrderByDescending(p => p.Value))
    Console.WriteLine($"{pair.Key}: {pair.Value}");
```

Line by line in Reqq:

```rexx
text = "to be or not to be or to go"
counts = Dictionary of (string, int)()
do word over text.Split(' ', RemoveEmptyEntries)
	counts[word] = (counts.TryGetValue(word) otherwise 0) + 1
end
do pair over counts.OrderByDescending(.Value)
	say $"{pair.Key}: {pair.Value}"
end
```

```output
to: 3
be: 2
or: 2
not: 1
go: 1
```

## Read a signature

The documentation gives a method as C# declares it. Take this one, of `Dictionary<TKey,TValue>`:

```csharp
public bool TryGetValue (TKey key, out TValue value);
```

- **The word before the name** is what the call gives, here a `bool`. `void` means nothing.
- **`static`** means that you call it on the type, `File.Exists(path)`. Without it, you call it on a value,
	`counts.TryGetValue(word)`.
- **`out`** is a variable the method fills. You write `out n`, and `n` need not exist yet. When it is the last parameter of a
	method that gives a `bool`, you can leave it out, and get the value or null. That is a
	[try-call](../../language/arguments.md#try-calls).
- **`params`** takes any number of values: `string.Join(", ", "a", "b", "c")`.
- **`this`** before the first parameter marks an extension method. You call it on that first value: `xs.First()`. LINQ's methods
	are these.
- **`Func<T, bool>`** wants a lambda that takes one value and answers true or false; **`Action<T>`** one that gives nothing.
- **`= value`** after a parameter means that you may leave it out.

```rexx
if int.TryParse("42", out n) then say n + 1
say int.TryParse("x") otherwise -1
say Regex.Replace("a1b22", "\\d+", lam m to $"<{m.Value}>")
```

```output
43
-1
a<1>b<22>
```

Reqq picks the overload by C#'s rules, from the types of what you pass. When none fits, [RQ0130](../../diagnostics/RQ0130.md)
says which types you gave: compare them with the page's list.

## Give back what you open

Files, connections and other things that hold something outside the script have a `Dispose` method. `do using` calls it at the
`end`, also when an error ends the block:

<!--
-- grant: System.IO.StringReader
-->
```rexx
do using reader = StringReader("first\nsecond")
	say reader.ReadLine()
end
```

```output
first
```

`StringReader` reads a text as if it were a file, and needs a grant, as the readers of files do.

## Where it differs

- **Null reads as empty** for strings and collections, so `name.Length` of a null string is 0 ([null](null.md)).
- **Methods that end in `Async`** give a task. `await` it, or use the one without `Async` where there is one, such as
	`File.ReadAllText` ([async and threads](async.md)).
- **You cannot declare a class.** So a method that wants a type of your own, or your own implementation of an interface, can't have it
	from a script. Often there is an overload that takes a lambda: `list.Sort(lam (a, b) to b.CompareTo(a))`. For a few values
	together, use a [tuple](../../language/tuples.md).
- **Libraries** beyond the .NET runtime's own have to be named, and Windows Forms, WPF and ASP.NET can't be. A NuGet package is
	[`requires package "Dapper" "2.1.35"`](../../language/packages.md), any other library its file: [`requires library "lib/Acme.dll"`](../../language/libraries.md). A C# program that [runs scripts](../../hosting/permissions.md) can give them its own libraries.

## See also

- [Types](../../language/types.md), [arguments](../../language/arguments.md), [lambdas](../../language/lambdas.md) and
	[enum members](../../language/enums.md), for the rules.
- [Collections](../how-to/collections.md) and [text](../how-to/text.md), for calls you will need often.
- [.NET interop](../../design/dotnet-interop.md), for why it works this way.
