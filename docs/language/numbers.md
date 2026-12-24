# Numbers

A number is written as in C#, and has the same types. This page covers number literals, the type each one gets, and what happens
when arithmetic divides by zero or runs out of room.

```rexx
count = 1_000_000
ratio = 0.5
mask = 0xFF
say count ratio mask
```

```output
1000000 0.5 255
```

## Literals

| Form | Examples |
|---|---|
| Decimal integer | `0`, `42`, `1_000_000` |
| Real | `3.14`, `.5`, `1e10`, `1.5E-3` |
| Hexadecimal | `0xFF`, `0x_FF_FF` |
| Binary | `0b1010_0101` |

```rexx
say .5 1e10 1.5E-3
say 0x_FF_FF 0b1010_0101
say 1.ToString() || "!"
```

```output
0.5 10000000000 0.0015
65535 165
1!
```

- `_` may separate digits, but not end a number. After `0x` or `0b` it may also come first.
- A `.` after an integer is part of the number only when a digit follows it: `1.ToString()` calls a method on `1`.
- A `-` in front of a number is the minus operator. `-2147483648` is still an `int`.
- Letters glued to a number that are not a suffix are [RQ0008](../diagnostics/RQ0008.md): `10px` is an error, not a
	concatenation.

`"ff"x` and `"0101"b` are not numbers but [strings of bytes](strings.md#suffixes).

## Types of literals

| Literal | Type |
|---|---|
| `42`, `0x2A` | the first of `int`, `uint`, `long`, `ulong` that holds it |
| `42u` | `uint`, or `ulong` if it does not fit |
| `42l` | `long`, or `ulong` if it does not fit |
| `42ul`, `42lu` | `ulong` |
| `1.5`, `1e3`, `1.5d` | `double` |
| `1.5f` | `float` |
| `1.5m` | `decimal` |

- Suffixes can be in either case.
- `u`, `l`, `ul` and `lu` go on integers, hexadecimal and binary ones included.
- `f`, `d` and `m` go on numbers written in decimal, whole or real, and not on hexadecimal or binary ones. In a hexadecimal
	number, `d` and `f` are digits.
- A number too large for any type of its kind is [RQ0108](../diagnostics/RQ0108.md).

A variable takes the type of its first value, so a later value must fit that type ([variables](variables.md)). To change a
value's type, see [conversions and casts](conversions.md).

```rexx
total as long = 0
total = 5
say total + 2147483647
```

```output
2147483652
```

## Division

`/` on two integers drops the fraction. `%` is the remainder, with the sign of the number on the left. With a `float`, a
`double` or a `decimal` on either side, the division keeps the fraction.

```rexx
say 7 / 2
say 7 % 2
x = -7
say x / 2
say x % 2
say 7.0 / 2
say 7 / 2m
```

```output
3
1
-3
-1
3.5
3.5
```

Dividing by zero is as in C#:

- With integers or a `decimal`, `/` and `%` by zero throw `DivideByZeroException`. Where that zero is a constant, `1 / 0`, it is
	an error before the script runs ([RQ0109](../diagnostics/RQ0109.md)).
- With a `float` or a `double` on either side, `/` gives infinity (`1 / 0.0`), or `NaN` for `0.0 / 0`, and `%` gives `NaN`.

```rexx
zero = 0
try
	say 1 / zero
catch e as DivideByZeroException
	say e.Message
end
say double.IsPositiveInfinity(1.0 / zero)
say double.IsNaN(0.0 / zero)
```

```output
Attempted to divide by zero.
True
True
```

## Overflow

Integer arithmetic is **checked**: a result that does not fit its type throws `OverflowException`. C# would wrap around by
default.

```rexx
big = 2147483647
try
	say big + 1
catch e as OverflowException
	say "too big"
end
```

```output
too big
```

To have it wrap, put [`#checked off`](source.md#directives) at the top of the file. It is for the whole file, and for
[casts](conversions.md#values-that-do-not-fit) between whole numbers too.

```rexx
#checked off
big = 2147483647
say big + 1
```

```output
-2147483648
```

- A result worked out from constants, such as `2147483647 + 1`, that does not fit is [RQ0108](../diagnostics/RQ0108.md), with or
	without `#checked off`.
- `decimal` throws on overflow either way. So does the smallest `int` or `long` divided by `-1`, with `/` or `%`.
- `**` on integers is checked like `*`. A negative power of an integer has no integer result
	([RQ1001](../diagnostics/RQ1001.md)): write `2.0 ** -1`.
- A `float` or a `double` does not throw: it becomes infinity.

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0008](../diagnostics/RQ0008.md) | A malformed number: a `_` at the end, no digits after `0x` or `0b`, a wrong digit, or letters that are no suffix. |
| [RQ0108](../diagnostics/RQ0108.md) | A number, or a result worked out from constants, that does not fit its type. |
| [RQ0109](../diagnostics/RQ0109.md) | An integer or `decimal` division by a constant zero. |
| [RQ1001](../diagnostics/RQ1001.md) | `**` with a power the type cannot give. |

## See also

- [Conversions and casts](conversions.md), for turning one type into another, text included.
- [Expressions and operators](expressions.md), for the operators.
- [Coming from C#](../guide/from/csharp.md), for what differs.
- [Numeric model](../design/numeric-model.md), for why numbers work this way.
