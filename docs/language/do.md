# Loops and blocks: `do`

`do` opens a block, which runs from `do` to its `end`. What follows the `do`, its header, says how
often:

| Header | Runs |
|---|---|
| none | once, or as often as [a condition at its `end`](#conditions-at-the-bottom) says |
| `forever` | until something leaves it |
| `while condition` | while the condition is true, tested before each pass |
| `name = start [to limit] [by step]` | once for each value |
| `name over collection` | once for each item |
| `(name, name) over collection` | once for each item, taken apart |
| one of the last three, then `while condition` | the same, for as long as [the condition](#counting-while) is true |
| `using …`, `address …` | once: [not a loop](#do-address-and-do-using) |

There is no `do 5`; write `do i = 1 to 5`.

## Plain blocks

A `do` with nothing after it groups clauses, most often under an `if`. It runs once. A block does
not scope its variables: `name` is still set after the `end`.

```rexx
do
	name = "Ada"
	say "hello" name
end
say "after the block:" name
```

```output
hello Ada
after the block: Ada
```

A plain block is not a loop. A `leave` or `iterate` in it acts on the loop around the block; with no
loop around it, it is [RQ0115](../diagnostics/RQ0115.md).

## Forever and while

`do forever` runs until something leaves it: `leave`, `return`, `exit` or an error. `do while condition` tests the condition before each pass, so a
condition that is false at the start means no pass at all.

```rexx
count = 0
do forever
	count += 1
	if count = 3 then leave
	say "pass" count
end
say "left at" count
```

```output
pass 1
pass 2
left at 3
```

```rexx
left = 2
do while left > 0
	say "left" left
	left -= 1
end
```

```output
left 2
left 1
```

## Counting

`do name = start [to limit] [by step]` sets `name` to `start`, runs a pass, and steps it by `step`
(1 when there is no `by`) until it passes `limit`.

```rexx
do i = 1 to 10 by 2
	say i
end i
say "after:" i

do j = 5 to 1 by -2
	say "down" j
end j
say "after down:" j

do k = 3
	say "no limit" k
	if k = 5 then leave
end
```

```output
1
3
5
7
9
after: 11
down 5
down 3
down 1
after down: -1
no limit 3
no limit 4
no limit 5
```

- A negative `step` counts down. A `step` can be a variable, negative or not.
- `to` comes before `by`. Without `to` there is no limit, and the loop runs until something leaves it.
- A `step` of 0 would never get anywhere, so it is an error: [RQ0218](../diagnostics/RQ0218.md) for a constant,
	[RQ1020](../diagnostics/RQ1020.md) when the loop starts for any other.
- After the loop ends by its limit, the variable is one step past it: `11` above, and `-1` after
	the down loop. A `leave` keeps the value it left at.
- A loop with a limit also ends when the next step would not fit the variable's type. That step is
	not made, so the variable keeps its last value: `do i as byte = 1 to 255` leaves `i` at `255`.
	Without a limit, or with a `dynamic` variable, such a step is an `OverflowException`.
- A loop whose first pass is already past its limit runs no pass, and the variable keeps its start
	value: `do n = 1 to 3 by -1` leaves `n` at `1`.
- **The limit and the step are evaluated once,** before the first pass. Changing either inside the
	loop changes nothing:

```rexx
limit = 2
step = 2
do i = 1 to limit by step
	say "i" i
	limit = 10
	step = 1
end
say "after" i
```

```output
i 1
after 3
```

- The variable has the type of `start`, and the limit and the step must fit it. Declare it when they
	don't: `do i as long = 1 to n` for a `long` limit, `do x as double = 1 to 2 by 0.5`.
- `end i` names the loop by its control variable. `end` alone is also fine; a different name is
	[RQ0027](../diagnostics/RQ0027.md).

### Counting `while`

A `while` after the header stops the loop early. It is tested before each pass, when the variable already has its value for
that pass, and it works after `over` too:

```rexx
do i = 1 to 10 while i * i < 10
	say i
end
say "after:" i

do (name, age) over [("Ada", 36), ("Bo", 70), ("Cy", 12)] while age < 60
	say name
end
```

```output
1
2
3
after: 4
Ada
```

- The variable keeps the value the test failed for, `4` above.
- `do i = 1 while condition`, with no `to`, has only the condition to stop it.
- An `iterate` goes on to the next value and its test.
- For a test after each pass, write it [at the `end`](#conditions-at-the-bottom), where `until` can stand too. A loop may have both.

## Over a collection

`do name over collection` runs one pass per item. It takes what C#'s `foreach` takes, except spans: arrays,
strings (a character at a time), lists, and dictionaries, whose items are `KeyValuePair`s. A null
collection runs no passes.

```rexx
names = List of string()
names.Add("Ada")
names.Add("Grace")
do name over names
	say name
end

do c as char over "abc"
	say c
end

ages = Dictionary of (string, int)()
ages["Ada"] = 36
ages["Grace"] = 85
do (who, age) over ages
	say who "is" age
end
```

```output
Ada
Grace
a
b
c
Ada is 36
Grace is 85
```

- `do (key, value) over dictionary` takes each item apart at the top of each pass. With a single
	name, `do pair over dictionary` gives a `KeyValuePair`, read as `pair.Key` and `pair.Value`.
- The variable may be declared too: `do i as int over [1, 2]`.
- The loop variable is one variable for all the passes, so a lambda made in the loop sees its value at the time of the call, not
	that of its pass. To keep the pass's value, let the lambda capture a procedure's parameter; [an
	example](../guide/from/csharp.md#a-lambda-in-a-loop-sees-the-variable-not-the-value) is on the page for C#.
- A value that is not a collection is [RQ0146](../diagnostics/RQ0146.md), or an `InvalidCastException`
	at run time when its type is only known then (`dynamic`).

## Conditions at the bottom

`end while condition` and `end until condition` test at the bottom of a loop. They work on a plain
`do` and on any loop with a header. The test runs after every pass, after an `iterate` too, and
before the loop variable steps. So `do i = 1 to 5 … end until i = 2` runs two passes and leaves `i`
at 2.

```rexx
n = 0
do
	n += 1
	say "pass" n
end until n = 3
say "n is" n

do i = 1 to 5
	if i = 3 then iterate
	say "pass" i
end until i = 3
say "i is" i
```

```output
pass 1
pass 2
pass 3
n is 3
pass 1
pass 2
i is 3
```

The second loop's `iterate` goes to the test, not past it, so the loop stops there.

- `until` at the top, `do until condition` or after a header, is [RQ0033](../diagnostics/RQ0033.md). Write the test at the
	bottom.
- After `end`, `while` and `until` always start a condition, so one with nothing after it is
	[RQ0044](../diagnostics/RQ0044.md). A loop or a label named `while` or `until` cannot be named at
	its `end`.
- `do using` and `do address` run once and are not loops, so their `end` takes no condition
	([RQ0043](../diagnostics/RQ0043.md)).

## Leaving and skipping

`leave` ends the innermost loop. `iterate` ends the current pass and starts the next one. A name
after either picks an outer loop: a loop's name is the label before its `do` (`outer:`), or its
control variable.

```rexx
outer: do r = 1 to 3
	inner: do c = 1 to 3
		if c = 2 then iterate outer
		if r = 3 then leave outer
		say r c
	end inner
end outer
say "stopped at row" r
```

```output
1 1
2 1
stopped at row 3
```

With a control variable, `leave r` and `iterate r` do the same. A `do (key, value) over` loop has no
control variable, so only a label names it. A labeled block that is not a loop cannot be left. A name that no loop around the
statement has is [RQ0116](../diagnostics/RQ0116.md).

## `do address` and `do using`

`do address environment` runs a block whose clauses starting with a string are commands for that
environment: see [host commands](address.md).

`do using name = value` runs a block and disposes the value when the block ends, however it ends (`StringReader` needs a grant):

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

More on it is in [.NET interop](../design/dotnet-interop.md#disposing-do-using).

## Coming from C#, Python or bash

| Loop | C# | Python | bash | Reqq |
|---|---|---|---|---|
| counted, by 2 | `for (int i=1; i<=10; i+=2)` | `for i in range(1, 11, 2)` | `for ((i=1; i<=10; i+=2))` | `do i = 1 to 10 by 2` |
| while | `while (x > 0)` | `while x > 0:` | `while (( x > 0 ))` | `do while x > 0` |
| test at the bottom | `do { } while (x > 0);` | `while True:` with `break` | `while true` with `break` | `do` … `end while x > 0` |
| forever | `while (true)` | `while True:` | `while true` | `do forever` |
| each item | `foreach (var x in xs)` | `for x in xs:` | `for x in "${xs[@]}"` | `do x over xs` |
| key and value | `foreach (var (k, v) in d)` | `for k, v in d.items():` | `for k in "${!d[@]}"`, then `${d[$k]}` | `do (k, v) over d` |
| next pass, leave | `continue;`, `break;` | `continue`, `break` | `continue`, `break` | `iterate`, `leave` |
| leave an outer loop | `goto` a label | a flag or a function | `break 2` | `leave outer` |

Reqq has no `for`. Its counted loop is a `do` with `to`, and it ends with `end`, not with a brace.

## Errors

| Diagnostic | What it means |
|---|---|
| [RQ0019](../diagnostics/RQ0019.md) | `do 5`: a number is no header. |
| [RQ0026](../diagnostics/RQ0026.md) | A block has no `end`; reported at the keyword that opened it. |
| [RQ0027](../diagnostics/RQ0027.md) | `end` names something other than its block. |
| [RQ0028](../diagnostics/RQ0028.md) | `catch` or `finally` in a `do` block; they belong to a `try`. |
| [RQ0033](../diagnostics/RQ0033.md) | `until` at the top; write `end until`. |
| [RQ0043](../diagnostics/RQ0043.md) | `end while` or `end until` on `do using` or `do address`. |
| [RQ0044](../diagnostics/RQ0044.md) | `end while` or `end until` with no condition after it. |
| [RQ0115](../diagnostics/RQ0115.md) | `leave` or `iterate` with no loop around it. |
| [RQ0116](../diagnostics/RQ0116.md) | `leave` or `iterate` names a loop that is not around it. |
| [RQ0121](../diagnostics/RQ0121.md) | `jump` to the label of a `do`; going back is a loop. |
| [RQ0146](../diagnostics/RQ0146.md) | `do over` a value that is not a collection. |
| [RQ0218](../diagnostics/RQ0218.md), [RQ1020](../diagnostics/RQ1020.md) | A `step` of 0. |

## See also

- [Clauses](clauses.md), for clauses and the other blocks.
- [Host commands](address.md), for `do address`.
- [Language design §7](../design/language-design.md#7-control-flow), for why loops are written this way.
