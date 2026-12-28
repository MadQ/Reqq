# Patterns after `is`

`is` tests a value. It asks whether it is of a type, whether it is null, or how it compares with one or more constants, without
writing the value again.

```rexx
do n over [3, 7, 12]
	if n is >= 5 and < 10 then say n "is in range"
	else say n "is not"
end
```

```output
3 is not
7 is in range
12 is not
```

## Forms

| Form | True when |
|---|---|
| `x is T` | `x` is of the type `T` |
| `x is null` | `x` is null |
| `x is < 10`, also `<=`, `>`, `>=`, `=`, `<>` | the comparison, with `x` as its left side, is true |
| `x is 33`, `x is "a"` | `x` equals the literal |
| `x is Limit` | `x` equals the [constant](variables.md#constants) |
| `x is Saturday` | `x` is that [enum member](enums.md) |
| `x is not …` | the pattern after `not` is false |
| `x is … and …`, `x is … or …` | both patterns match, or at least one |

The same patterns follow the `when` of a [`change`](change.md) and of a [`select`](conditions.md#testing-one-value) that tests a value, which leave out the `is` too.

For whether two values are one object, there is [`is same as`](expressions.md#same-object).

## Joining patterns

Patterns are joined with `not`, `and` and `or`:

```rexx
do n over [1, 5, 25, 27, 33]
	if n is >= 2 and < 10 or > 22 and < 30 and not 27 or 33 then say n
end

try
	raise InvalidOperationException("no such file")
catch e when e is ArgumentException or InvalidOperationException
	say e.Message
end

day = DayOfWeek.Sunday
say (day is Saturday or Sunday)
say (day is not (Saturday or Sunday))
```

```output
5
25
33
no such file
True
False
```

- **`not` binds first, then `and`, then `or`,** as everywhere. Brackets group.
- **The value is evaluated once,** and each part means what it would written out: `n is >= 2 and < 10` is
	`n >= 2 and n < 10`, and `n is 33` is `n = 33`.

## Types

`x is T` asks for the type of the value `x` holds, not the type of the variable.

```rexx
value as object = 4
say (value is int) (value is string)
if value is int and > 3 then say "a number over 3"
```

```output
True False
a number over 3
```

- **After `and`, the value has the type before it:** `x is int and > 3` compares an `int`, whatever the type of `x`.
- **That holds inside the pattern only.** The variable keeps its own type, so to use `value` as a `string` after
	`value is string`, [cast it](conversions.md): `string(value)`.
- **For a `dynamic` value or an object,** a value that cannot be compared with the constant is not it: `x is 33` is
	`False` for a text, where `x = 33` is an error.
- **For a value whose type is known,** a constant of another kind is [RQ0105](../diagnostics/RQ0105.md), as with `=`.

## Where a pattern ends

A condition of its own ends the pattern. In `x is int and y > 3` and `x is int and ready`, with a variable `ready`, the `and` joins
two conditions.

```rexx
x = 4
ready = true
if x is int and ready then say "go"
```

```output
go
```

- **Values in a pattern are constants** for that reason ([RQ0213](../diagnostics/RQ0213.md)): literals,
	[constants](variables.md#constants), enum members, and arithmetic on them: `x is < Limit + 1`. Right after `is`, one that
	starts with a name takes brackets: `x is (Limit + 1)`.
- **A name alone that is no constant** is read as a type: `x is y`, with a variable `y`, is
	[RQ0101](../diagnostics/RQ0101.md). Write `x = y`.
- **Where an `or` in the pattern meets an `and` outside it,** brackets have to say what belongs together
	([RQ0211](../diagnostics/RQ0211.md)): `a is (1 or 2) and b = 3`.
- **A part that changes no answer** is a warning ([RQ0214](../diagnostics/RQ0214.md)), as in `x is not string or int`, and so
	is a pattern that gives one answer to every value ([RQ0215](../diagnostics/RQ0215.md)), as in `n is > 5 and < 3`. It
	does not find every one: `n is > 3 or < 10` draws no warning, though it is true for every `int`.

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0101](../diagnostics/RQ0101.md) | A name after `is` that is neither a type nor a constant. |
| [RQ0105](../diagnostics/RQ0105.md) | A constant that cannot be compared with a value of this type. |
| [RQ0107](../diagnostics/RQ0107.md) | `is = null`; write `is null`. |
| [RQ0123](../diagnostics/RQ0123.md) | `is null` on a value that is never null. |
| [RQ0208](../diagnostics/RQ0208.md) | An enum member that is also a name of the script. |
| [RQ0211](../diagnostics/RQ0211.md) | A pattern that needs brackets. |
| [RQ0212](../diagnostics/RQ0212.md) | A comparison with nothing on its left and no `is` before it. |
| [RQ0213](../diagnostics/RQ0213.md) | A value in a pattern that is no constant. |
| [RQ0214](../diagnostics/RQ0214.md) | A part of a pattern that changes nothing (a warning). |
| [RQ0215](../diagnostics/RQ0215.md) | A pattern that is always true, or never (a warning). |

## See also

- [Conditions: `if` and `select`](conditions.md), where patterns are most used.
- [Expressions and operators](expressions.md), for `=`, `and`, `or` and `not`.
- [Enum members](enums.md), for names written without their enum.
- [Errors: `try`](try.md), where `when` can hold a pattern.
