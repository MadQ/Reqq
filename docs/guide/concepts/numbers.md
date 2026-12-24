# Numbers

Why does `7 / 2` give 3, why is `0.1 + 0.2` not `0.3`, and why does a script stop where another language would go on with a
wrong number? This page explains how Reqq thinks about numbers, so that you can tell beforehand what a line gives. The full
rules are in the [reference](../../language/numbers.md).

## A number has a type, and keeps it

Reqq has no "number" that is whatever is needed. It has .NET's types, and how you write a number decides which one you get:

| You write | Type | Good for |
|---|---|---|
| `42` | `int` | counting, up to about 2 billion |
| `42L` | `long` | sizes of files, up to about 9 quintillion |
| `1.5` | `double` | measurements, averages, science |
| `1.5m` | `decimal` | money, and whatever people write in decimals |

Write the `L` for a large number, too. Without it, a number that is too large for an `int` gets the next type that holds it, and
from 2,147,483,648 to 4,294,967,295 that is a `uint`, as in C#. A `uint` goes no further than that, and never below zero: with
`x = 3000000000`, `x * 2` is an error.

A variable takes the type of its first value. So a total that starts as `0` holds whole numbers, and adding `2.5` to it is an
error, not a rounded result:

```rexx
-- invalid: RQ0102
total = 0
total += 2.5
```

Start it as `total = 0.0`, or declare it: `total as decimal = 0`.

This is the rule behind most of the errors you will see. Reqq turns a whole number into one with a fraction by itself, but never
the other way, and a `double` and a `decimal` never mix. Where digits could be cut off, you say so: `int(2.9)` cuts to 2.
`Math.Round(2.9)` rounds, but gives a `double` still, so for an `int` write `int(Math.Round(2.9))`.

> [!NOTE]
> **A loss that is silent**
>
> A `double` holds about 16 digits. A `long` with more than that loses its last ones when it becomes a `double`, as in C#.
> A `float` holds about 7, so there it happens to an `int` too.

## Dividing whole numbers gives a whole number

`/` between two whole numbers drops the fraction. The type of the two sides decides, not where the result goes:

```rexx
used = 3
size = 8
say used / size * 100
say 100.0 * used / size
say used % size
```

```output
0
37.5
3
```

The first line works out `3 / 8`, which is 0, and then multiplies that. One side with a fraction, here `100.0`, is enough to
keep it. For a variable, write `double(used) / size`.

`%` gives the remainder. There is no operator `//`, which Rexx has for the remainder and Python for whole division. In Reqq,
`//` starts a comment, so this line says 7 and gives no error:

```rexx
say 7 // 2
```

```output
7
```

## Too large is an error

An `int` ends at 2,147,483,647. In many languages one more gives a negative number. In Reqq the script stops, or your `catch`
runs:

```rexx
gigabytes = 3
try
	say gigabytes * 1024 * 1024 * 1024
catch as OverflowException
	say "too large for an int"
end
say long(gigabytes) * 1024 * 1024 * 1024
```

```output
too large for an int
3221225472
```

The reason is that a wrong number is worse than none: a script that works out a negative size may go on to act on it. The cost
of the check is small.

The `long` has to be there before the first multiplication, as each step has the type of its two sides. With numbers alone, such
as `3 * 1024 * 1024 * 1024`, `reqq` finds the overflow before the script runs. For whole numbers without a limit there is
`BigInteger`.

You can turn the check off for a file with [`#checked off`](../../language/numbers.md#overflow), which some code, such as a
hash, needs. A `double` never overflows: it becomes infinity.

## Why 0.1 + 0.2 is not 0.3

```rexx
say 0.1 + 0.2
say (0.1 + 0.2 = 0.3)
say 0.1m + 0.2m
say (0.1m + 0.2m = 0.3m)
```

```output
0.30000000000000004
False
0.3
True
```

A `double` is stored in binary, and 0.1 has no exact binary form, as 1/3 has no exact decimal one. What is stored is very close
to it, and the small differences add up. This is so in every language that uses these numbers. Reqq shows it instead of hiding
it.

What to do depends on what you count:

- **Money, prices, hours:** use `decimal`. Put an `m` behind the literals, and read text with `parse` and `as decimal`
	([below](#text-is-not-a-number)). It counts in tenths, so what people write is what it holds. It still has an end, at 28 digits:
	`1m / 3 * 3` is not quite 1.
- **Measurements:** keep `double`, and round only what you show: `$"{x:N2}"` writes two decimals, and separators of thousands.
	`F2` leaves those out.
- **Comparing two `double`s:** ask whether they are close, not equal.

```rexx
sum = 0.0
do i = 1 to 10
	sum += 0.1
end
say (sum = 1.0) (Math.Abs(sum - 1.0) < 0.000001)
say $"{sum:N2}"
```

```output
False True
1.00
```

`1.5` is not a `decimal` from the start because .NET's own methods, such as `Math.Sqrt`, work with `double`, and `double` is
much faster.

One more surprise is .NET's: `Math.Round` takes a half to the even neighbor, so `Math.Round(2.5)` is 2. For the rounding you
learned at school, write `Math.Round(2.5, AwayFromZero)`.

## Text is not a number

`"3" + 1` is an error, because it could mean 4 or 31. You say which: `int.Parse("3") + 1`, or `"3" || 1`.

Reading and writing also depend on the culture, the habits of a country. On a Belgian machine `1.5` is written `1,5`. Reading is
where it goes wrong, as the other culture's decimal sign may count as a separator of thousands, and is then skipped:

```rexx
#culture nl-BE
parse value "3.50 3,50" with wrong as decimal right as decimal
say wrong
say right
```

```output
350
3,50
```

No error, and a price a hundred times too high. So decide it for the script. When your script reads or writes files that other
programs use, start it with `#culture invariant`, which uses a point everywhere:

```rexx
#culture invariant
parse value "rope 3.50" with name price as decimal
say name price * 2
```

```output
rope 7.00
```

`#culture` is for what Reqq does itself: `say`, joining, `$"…"` and `parse`. .NET's own methods, such as `decimal.Parse(text)`
and `price.ToString()`, keep the machine's culture. For text with a fixed format, prefer `parse`. The other way is to pass a
culture, `decimal.Parse(text, CultureInfo.InvariantCulture)`. That needs a grant of `System.Globalization.CultureInfo`: `reqq`
asks, and `a` settles it for that script, or [turn the sandbox off](../../language/command.md#no-sandbox).

## See also

- [Dates and numbers](../how-to/dates-and-numbers.md), for short answers.
- [Values and types](values-and-types.md), for how a variable gets its type.
- [Numbers](../../language/numbers.md) and [conversions and casts](../../language/conversions.md), for the rules.
- [Numeric model](../../design/numeric-model.md), for what was considered and rejected.
