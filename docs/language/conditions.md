# Conditions: `if` and `select`

`if` runs a clause when a condition is true. `select` picks the first of several conditions that is true, and runs a clause. Both can
also [give a value](#if-as-a-value).

```rexx
temperature = 31
if temperature > 30 then say "hot"
else say "fine"
```

```output
hot
```

## What may be a condition

A condition is a value of type `bool`. The same rule holds for `if`, for `when`, for
[`do while` and `end until`](do.md#conditions-at-the-bottom), and for [`catch … when`](try.md).

- **A number or a string is not true or false:** `if 1 then …` is [RQ0102](../diagnostics/RQ0102.md). Write the comparison:
	`if count <> 0`.
- **A value that may be null is not a condition either:** a `bool?` is the same error. Say what null means:
	`if ready otherwise false`, or `if ready = true`.
- **A `dynamic` value** is checked as the line runs. Anything but a `bool`, null included, is an `InvalidCastException`. In
	a `catch … when`, where [an error in the condition](try.md) counts as false, that `catch` is passed over.
- **`=` compares** in a condition: in `if x = 5 then x = 6`, the first `=` asks and the second assigns.
- **`not` binds tighter than a comparison:** write `if not (x > 3)` ([precedence](expressions.md#precedence)).

[Patterns](patterns.md) compare one value with several things at once:

```rexx
n = 7
if n is 1 or 2 then say "low"
else if n is >= 3 and <= 9 then say "a digit"
else say "big"
```

```output
a digit
```

## `if`

`if condition then clause [else clause]`

```rexx
a = 5
if a > 0 then say "positive"
else say "not positive"

if a > 0
then say "positive"

if a > 0 then do
	say "positive"
end
else say "not positive"
```

```output
positive
positive
positive
```

- `then` and `else` may each start a new line, and the clause after them may too.
- `else` may follow the `then` clause on the same line.
- An `else` goes with the nearest `if`.
- `then` and `else` take one clause. For several, use a [`do` block](do.md#plain-blocks): indentation alone does not
	group them, and the second clause would run whatever the condition is.
- A missing `then` is [RQ0019](../diagnostics/RQ0019.md).

## `if` as a value

`if condition to value else value`

Where a value goes, `if` gives one of two. `to` takes the place of `then`:

```rexx
n = 3
size = if n < 10 to "small" else "big"
say size
say n if n = 1 to "file" else "files"
say if n >= 9 to "A" else if n >= 3 to "B" else "C"
```

```output
small
3 files
B
```

- **It goes anywhere a value does:** after `=`, `say` or `return`, in an argument, or in a [lambda](lambdas.md). Where a clause starts, `if` is
	the instruction, with a `then`.
- **The `else` is required,** as there is no value without it when the condition is false. That also settles which `if` an `else` belongs to: in
	`if a then x = if b to 1 else 2 else x = 3`, the first completes the value, and the second is that of the first `if`.
- **Only the value that is given is evaluated.**
- **`to` and `else` may each start a new line,** and the value after them may too. A `;` ends the clause, so none goes before the `else`.
- **Its type** is found as [that of a `select`](#select-as-a-value) is: what both values convert to, or else [RQ0229](../diagnostics/RQ0229.md).
- **The wrong word is an error** that names the right one: `then` does something, and `to` gives a value ([RQ0019](../diagnostics/RQ0019.md)).
- **`if` is still a name** where no value follows it on its line after a blank: `x = if` reads a variable, and `if(a)` calls a procedure. Write the blank:
	`if (a > b) to a else b`.

**The last value goes on to the end of the expression.** Nothing closes an `if`, so what follows belongs to the `else`. Brackets end it:

```rexx
n = 1
say if n = 1 to "file" else "files" "found"
say (if n = 1 to "file" else "files") "found"
```

```output
file
file found
```

For more than two values, or several tests of one value, a [`select`](#select-as-a-value) is easier to read.

## `select`

```text
select [value]
	when test then clause
	…
	[otherwise
		clauses]
end
```

```rexx
n = 3
select
	when n < 0 then say "negative"
	when n = 0
	then say "zero"
	otherwise
		say "positive"
end
```

```output
positive
```

- **The `when`s are tested in order,** and the first true one runs its clause. The others are not tested, and nothing falls
	through to the next.
- A `when` takes one clause, as `if` does. `otherwise` takes any number, up to the `end`, and comes last: a `when`
	after it is [RQ0025](../diagnostics/RQ0025.md).
- **Without a value after `select`,** each `when` holds a whole condition, as above.

### Testing one value

With a value after `select`, each `when` tests that value:

```rexx
n = 42
select n
	when < 0 then say "negative"
	when 0 then say "zero"
	when > 0 and < 10 then say "one digit"
	when .ToString().Length = 2 then say "two digits"
	otherwise say "more"
end
```

```output
two digits
```

- **A test is what it is in a [`change`](change.md#the-test):** a [pattern](patterns.md), as after `is`, a condition that starts with a dot, or both, joined
	with `and` and `or`. A whole comparison does not go there: `when n = 0` is [RQ0019](../diagnostics/RQ0019.md). Write `when 0`.
- **The dot is the value,** in the clauses too: `then say .ToString()`. In an argument of a call it may be a
	[terse lambda](lambdas.md#terse-lambdas)'s item instead.
- **The value is read once,** before the first test. A lambda that uses the dot shares it, as it does [a loop's variable](do.md#over-a-collection): called after
	a loop, it sees the last pass's value.

### When no `when` holds

With no `otherwise`, a `select` in which no condition is true is an error, [RQ1000](../diagnostics/RQ1000.md), as a case nobody
handled is most often a bug. Where nothing is to be done, say so with an empty `otherwise`:

```rexx
n = 0
select
	when n > 0 then say "positive"
	otherwise
end
say "done"
```

```output
done
```

## `select` as a value

Where a value goes, `select` gives one. `to` takes the place of `then`, and a value that of the clause:

```rexx
do pattern over ["", "lib", "a pattern that is far too long", "*.txt"]
	used = select pattern
		when "" to "*.cs"
		when "src" or "lib" to "*.reqq"
		when .Length > 20 to .Substring(0, 9) || "…"
		otherwise pattern
	end
	say used
end

n = 7
size = select
	when n < 10 to "small"
	otherwise "big"
end
say size
```

```output
*.cs
*.reqq
a pattern…
*.txt
small
```

- **It goes anywhere a value does:** after `=`, `say` or `return`, in an argument, or in another `select`. What follows the `end` goes on with
	the value: `end || "!"`.
- **Only the value that is given is evaluated.**
- **When no `when` holds** and there is no `otherwise`, it is [RQ1000](../diagnostics/RQ1000.md), as above.
- **Its type** is the one that all its values convert to, as for an [array literal](collections.md): `1` and `2.5` give a `double`, and `1`
	and `"a"` are [RQ0229](../diagnostics/RQ0229.md). Where a type is expected, each value converts to that instead:
	`x as object = select …`.
- **The wrong word is an error** that names the right one: `then` does something, and `to` gives a value ([RQ0019](../diagnostics/RQ0019.md)).
- **`select` is still a name** with nothing to select after it: `x = select` reads a variable. Before a `when`, or a blank and a value, it is the keyword.
- **For one of two values,** [`if`](#if-as-a-value) is shorter.

### On one line

A `;` between the parts puts it on one line. The first `when` needs none before it:

```rexx
n = 7
say select when n < 10 to "small"; otherwise "big"; end
say select n when 1 or 7 to "lucky"; otherwise "plain"; end
```

```output
small
lucky
```

**Mind the `;` before `otherwise`.** After a value on the same line, `otherwise` is [the operator](expressions.md#otherwise) that takes the place of null:
`when n < 10 to name otherwise "none"` gives `name`, or `"none"` where that is null, and leaves the `select` without an `otherwise`.

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0019](../diagnostics/RQ0019.md) | A missing `then`, `then` in place of `to` or the reverse, an `if` as a value without its `else`, or a whole comparison after the `when` of a `select` with a value. |
| [RQ0025](../diagnostics/RQ0025.md) | An `else` with no `if` before it, or a `when` outside a `select` or after its `otherwise`. |
| [RQ0102](../diagnostics/RQ0102.md) | A condition that is not a `bool`. |
| [RQ0026](../diagnostics/RQ0026.md) | A `select` or a `do` without its `end`. |
| [RQ0229](../diagnostics/RQ0229.md) | An `if` or a `select` as a value, whose values have no common type. |
| [RQ1000](../diagnostics/RQ1000.md) | No `when` is true and there is no `otherwise`. |

## See also

- [Patterns after `is`](patterns.md).
- [Changing a value: `change`](change.md), for `if x = "" then x = …`.
- [Expressions and operators](expressions.md), for comparisons, `and`, `or` and `not`.
- [Loops and blocks: `do`](do.md).
- [A tour in ten minutes](../guide/start/tour.md#conditions).
