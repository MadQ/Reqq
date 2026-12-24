# A tour in ten minutes

The language in a dozen short programs, for someone who already writes scripts and has [run a first one](first-script.md) in
Reqq. Save any of them as `tour.reqq` and run `reqq tour.reqq`.

## Values and text

```rexx
name = "Ada"   -- a comment
born = 1815
say "Hello," name || "!"
say name "was born in" born"."
say $"{name} has {name.Length} letters, and {born + 100} is a century on."
```

```output
Hello, Ada!
Ada was born in 1815.
Ada has 3 letters, and 1915 is a century on.
```

`say` writes a line. Values with a blank between them are joined with one blank; `||` joins them with none,
and so does a string right after a name, as in `born"."`. The other way round, `"Hello"name` is an error: use `||`. A string that starts with `$` fills in the braces. More on
[concatenation](../../language/syntax.md#concatenation) and [strings](../../language/lexical-structure.md#strings).

## Numbers

```rexx
say 7 / 2
say 7 / 2.0
say 0.1 + 0.2
say 0.1m + 0.2m
```

```output
3
3.5
0.30000000000000004
0.3
```

Numbers follow C#: two integers divide to an integer, `0.1` is a `double`, and the `m` makes a `decimal`, the type for money.
Reqq converts a number by itself only where C# does. It never cuts off a fraction for you, and it does not mix `decimal` and
`double`:

```rexx
-- invalid: RQ0105
price = 9.95m
say price * 1.21
```

Write `1.21m`. The rules are in the [numeric model](../../design/numeric-model.md).

## Variables and types

```rexx
count = 3
count += 1
price as decimal = 5
items as List of string
items.Add("rope")
say count price items.Count
```

```output
4 5 1
```

A variable gets its type from its first value, or from `as`. A declared list starts empty, ready to add to. The type then stays:

```rexx
-- invalid: RQ0102
count = 3
count = "three"
```

See [declarations](../../language/syntax.md#declarations-and-assignments).

## Conditions

```rexx
do word over ["start", "halt", "dance"]
	select
		when word is "start" or "run" then say word "-> go"
		when word = "halt" then say word "-> stop"
		otherwise say word "-> what?"
	end
end
```

```output
start -> go
halt -> stop
dance -> what?
```

`=` compares, and the words are `and`, `or` and `not`. `if condition then … else …` handles one test, and
[`select`](../../language/syntax.md#select) several. After `is` you can put
[a pattern](../../language/syntax.md#patterns-after-is).

## Loops

```rexx
do i = 1 to 10 by 3
	if i = 4 then iterate
	say "count" i
end

do (name, age) over [("Ada", 36), ("Alan", 41)]
	say name "is" age
end
```

```output
count 1
count 7
count 10
Ada is 36
Alan is 41
```

Every loop is a `do`. `iterate` goes to the next pass and `leave` ends the loop. A pair such as `("Ada", 36)` is a tuple, and
the loop takes it apart. See [`do`](../../language/do.md).

## Procedures

```rexx
total = 0
say describe("apple", 3)
say describe("pear")
say "described:" total

procedure describe(fruit as string, count = 1) as string expose total
	total += 1
	if count = 1 then return count fruit
	return count fruit || "s"
end describe
```

```output
3 apples
1 pear
described: 2
```

A parameter can have a default. A procedure sees none of the script's variables except those listed after `expose`; a `constant` needs
no `expose`. See
[procedures](../../language/syntax.md#procedure).

## Taking text apart

```rexx
parse value "2026-12-15 ERROR disk full" with date level message
say level "|" message

parse value "user=ada;id=42" with "user=" user ";id=" id as int
say user (id + 1)
```

```output
ERROR | disk full
ada 43
```

`parse` reads its template from left to right: names take words, the last one takes the
rest, and strings say where to cut. `as int` reads a number.
[Parsing text](../../language/parsing.md) also covers columns, lines of input and the script's arguments.

## Collections

```rexx
words = ["pear", "fig", "banana", "kiwi"]
long = words.Where(.Length > 3).OrderBy(.Length)
say string.Join(", ", long)

seen = Dictionary of (string, int) default 0
do name over ["ada", "alan", "ada"]
	seen[name] += 1
end
say seen["ada"] seen["bob"]
```

```output
pear, kiwi, banana
2 0
```

Brackets make an array, and LINQ's methods work on it. Where a method takes a function, `.Length > 3` means "the item's length
is over 3": [terse lambdas](../../language/syntax.md#terse-lambdas).

## A value that is not there

This one is run with one argument, `Ada`:

<!--
-- argument: Ada
-->
```rexx
parse arg first, second
say first
say "[" || second || "]"
say second is null
say second otherwise "nobody"

items as List? of string = null
say items.Count
```

```output
Ada
[]
True
nobody
0
```

An argument that was not passed is null. A null string reads as empty, and a null list counts 0.
`is null` tells a missing value from an empty one, and `otherwise` gives it a value. See
[script arguments](../../language/parsing.md#script-arguments).

## Errors

```rexx
do text over ["21", "4x2"]
	try
		say int.Parse(text) * 2
	catch e as FormatException
		say "not a number:" text
	finally
		say "done with" text
	end
end
```

```output
42
done with 21
not a number: 4x2
done with 4x2
```

Errors are .NET exceptions. One that no `catch` takes ends the script. [`try`](../../language/syntax.md#try-catch-and-finally)
has the rest.

## Calling .NET

```rexx
due = DateTime(2026, 12, 15).AddDays(20)
say due.ToString("yyyy-MM-dd") due.DayOfWeek
say Regex.Match("order 1234 failed", @"\d+").Value
```

```output
2027-01-04 Monday
1234
```

Make an object by calling its type, with no `new`. Dates, regular expressions and much else are there from the start. Files and
other parts need your permission: at a console `reqq` asks, and `a` allows it from then on. The network needs it too, but `reqq`
can't ask for it yet: [allow it by name](../../language/command.md#types-reqq-cant-ask-for). For your own scripts you can
[turn the sandbox off](../../language/command.md#no-sandbox).

## Running a program

A program is run with `address`, followed by the command in a string. This takes its exit code and its output:

```text
> type version.reqq
(code, output) = address capture "git --version"
say "exit code" code
say output
> reqq --address shell version.reqq
exit code 0
git version 2.56.1.windows.1
```

`address shell` does the same but lets the output through, and gives the exit code alone. No shell is involved, so there are no
pipes or globs, and a value you put in braces stays within one argument. `--address shell` permits it on the command line; without
it, `reqq` asks at a console, where `a` settles it, and [no sandbox](../../language/command.md#no-sandbox) turns the question off.
See [running programs](../../language/command.md#running-programs).

## What next

- Try single lines in [the REPL](../../repl/README.md).
- Compare with what you know: [PowerShell](../from/powershell.md), [C#](../from/csharp.md), [Rexx](../from/rexx.md),
	[cmd.exe](../from/cmd.md) or [bash](../from/bash.md).
- Build something: [a guessing game](../tutorials/guessing-game.md) or [renaming files](../tutorials/rename-files.md).
