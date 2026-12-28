# Conditions: `if` and `select`

`if` runs a clause when a condition is true. `select` picks the first of several conditions that is true.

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

## `select`

```text
select
	when condition then clause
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
- **A `select` has no value of its own to test.** Each `when` holds a whole condition: `when n = 0`. A pattern keeps that short:

```rexx
n = 42
select
	when n is < 0 then say "negative"
	when n is 0 then say "zero"
	when n is > 0 and < 10 then say "one digit"
	otherwise say "more"
end
```

```output
more
```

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

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0019](../diagnostics/RQ0019.md) | A missing `then`. |
| [RQ0025](../diagnostics/RQ0025.md) | An `else` with no `if` before it, or a `when` outside a `select` or after its `otherwise`. |
| [RQ0102](../diagnostics/RQ0102.md) | A condition that is not a `bool`. |
| [RQ0026](../diagnostics/RQ0026.md) | A `select` or a `do` without its `end`. |
| [RQ1000](../diagnostics/RQ1000.md) | No `when` is true and there is no `otherwise`. |

## See also

- [Patterns after `is`](patterns.md).
- [Changing a value: `change`](change.md), for `if x = "" then x = …`.
- [Expressions and operators](expressions.md), for comparisons, `and`, `or` and `not`.
- [Loops and blocks: `do`](do.md).
- [A tour in ten minutes](../guide/start/tour.md#conditions).
