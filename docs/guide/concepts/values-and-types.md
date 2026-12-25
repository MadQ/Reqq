# Values and types

Why can a variable hold a number and then refuse a text? Because every variable in Reqq has a type, although you seldom write it.
This page shows where the type comes from, when to write one, and what you give up when you don't want one.

## The first value decides

The first assignment of a name declares the variable, and the value's type becomes the variable's type. The types are .NET's:
`int`, `string`, `double`, `bool`, `DateTime`, `List of string` and so on.

```rexx
count = 3                          -- an int
weight = 2.5                       -- a double
name = "Ada"                       -- a string
names = List of string()           -- a list of string
names.Add(name)
say count weight name names.Count
```

```output
3 2.5 Ada 1
```

The samples show a decimal point. `say` writes a decimal comma where the machine's [culture](../../language/conversions.md#culture)
has one.

A later assignment can give another value, but not another kind of value:

```rexx
-- invalid: RQ0102
count = 1
count = "none"
```

```text
script.reqq(3,9): error RQ0102: Cannot convert string to int.
```

The message comes before anything runs. A script that changes files is not stopped halfway by a number that turned into a text.

"First" means first as the script is written, not first to run. In this sample the first branch never runs, and it still makes `x`
an `int`:

```rexx
-- invalid: RQ0102
if 1 > 2 then x = 1
else x = "one"
```

## The type decides what happens

The type also picks what an operator does. Two whole numbers divide to a whole number, as in C#.

```rexx
apples = 7
say apples / 2
share as double = apples
say share / 2
```

```output
3
3.5
```

## Write `as` to say more

`name as Type` declares a variable, with or without a value. Write it where the first value says less than you mean:

| Write `as` when | Such as |
|---|---|
| A whole number will later hold a fraction | `total as double = 0` |
| A sum can grow past what an `int` holds | `bytes as long = 0` |
| The value may be missing | `limit as int? = null` |
| The first value is `null` or `[]` | `tags as array of string = []` |

```rexx
total as double = 0
total += 2.5
bytes as long = 0
bytes += 3000000000
say total bytes
```

```output
2.5 3000000000
```

A value goes to a wider type by itself, such as an `int` to a `long` or a `double`. The other way takes a
[cast](../../language/conversions.md#casts), so that nothing is cut off without your saying so.

A name is declared once. `count as long = 2` after `count = 1` is an error, and so a type is settled where the variable first
appears.

## `dynamic` holds anything

Declare a variable `as dynamic` when its values really are of different kinds.

```rexx
value as dynamic = 41
say value + 1
value = "ahoy"
say value.Length
```

```output
42
4
```

You pay for it in three ways:

- **Mistakes show up late.** A misspelled member of a `string` is an error before the script runs. On a `dynamic` value it is an
	error at the line, when that line runs, after everything above it has happened.
- **Some things don't work.** LINQ's methods, such as `Sum` and `Where`, can't be called on a `dynamic` value. Assign it to a variable with a
	type first, such as `numbers as List of int = value`.
- **It is slower,** because each operation is looked up as it runs. That shows in a long loop.

```rexx
-- invalid: RQ1005
value as dynamic = "ahoy"
say "checking"
say value.Lenght
```

```text
checking
script.reqq(4,1): error RQ1005: A dynamic value of type string has no member 'Lenght'.
```

In a script, `dynamic` comes only from something `dynamic`. A variable whose first value is a `dynamic` one, or is worked out from
one, is `dynamic` too, so write its type with `as` where you know it. In [the REPL](../../repl/README.md#a-variables-type), a later line may
give a variable that you didn't declare a value of another type, so that you can try things.

## Text and numbers stay apart

Reqq does not guess that a text is a number, or turn a number into a text when you assign it. `+` is only arithmetic:

```rexx
-- invalid: RQ0106
quantity = "5"
say quantity + 1
```

```text
script.reqq(3,5): error RQ0106: '+' does not concatenate; use '||' or a blank.
```

Joining is where a number becomes text: with a blank, with `||`, with no blank between, or in a
[`$"…"` string](../../language/strings.md#interpolated-strings). Each of those says that you want text. To go the other way, ask for
the number with `Parse`.

```rexx
quantity = "5"
say quantity || 1
say int.Parse(quantity) + 1
label as string = "" || 42
say label.Length
```

```output
51
6
2
```

Where scripting languages guess, `"5" + 1` is `6` in one and `51` in another. Here you choose, and the line shows which you chose.

`Parse` raises an error for a text that is no number. For input you don't trust, leave the last argument of `TryParse` out, and
give a value to use instead, as [null and absence](null.md) shows.

## Parameters need a type

A procedure's parameter must have a type, or a default value that gives it one.

```rexx
say twice(21)
say box("Ada")

procedure twice(n as int)
	return n * 2
end

procedure box(text as string, edge = "*")
	return edge text edge
end
```

```output
42
* Ada *
```

A variable learns its type from the line that first assigns it. A parameter has no such line: its values come from the calls, which
may differ. Reqq does not pick one of them, and it does not quietly make the parameter `dynamic`. The header says what the
procedure takes, and every call is checked against it.

```rexx
-- invalid: RQ0103
procedure twice(n)
	return n * 2
end
```

```text
script.reqq(2,17): error RQ0103: Parameter 'n' needs a type or a default value: 'n as Type', or 'n as dynamic' to take any value.
```

What a procedure returns is inferred from its `return`, so that needs `as` less often.

## See also

- [Types](../../language/types.md) and [variables and constants](../../language/variables.md), for the rules.
- [Conversions and casts](../../language/conversions.md), for which values convert.
- [Null and absence](null.md), for a value that is not there.
