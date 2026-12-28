# Expressions and operators

An expression is code that gives a value: a number, a name, a call, or values joined by operators. Operators are those of C#, spelled
as words where C# has symbols for logic and shifts, plus `**` for powers and two ways to join text.

```rexx
price = 40
count = 3
total = price * count
say "total:" total
say total > 100 and count <> 0
say total % 7 2 ** 10
```

```output
total: 120
True
1 1024
```

## Precedence

Operators from tightest to loosest. An operator on a higher row is applied first; parentheses group as usual.

| Level | Operators |
|---|---|
| 1 | member access `.`, call `f()`, index `[ ]`, generic type `of`, nullable `?`, [`default`](collections.md#dictionaries-with-a-default) |
| 2 | unary `-` `+` `not`, `await` |
| 3 | `**` (right-associative) |
| 4 | `* / %` |
| 5 | `+ -` |
| 6 | `shl shr ushr` |
| 7 | concatenation: a blank, abuttal, `\|\|` |
| 8 | `< > <= >= = <>`, `is`, `is same as` |
| 9 | `and` |
| 10 | `xor` |
| 11 | `or` |
| 12 | `default` |

All binary operators but `**` are left-associative: `10 - 4 - 3` is `3`, and `2 ** 3 ** 2` is `2 ** 9`.

**`not` and unary `-` bind tighter than every operator that is written between two values,** `**` and comparisons included. So
`not x > 3` is `(not x) > 3`: put the comparison in parentheses. `-2 ** 2` is `(-2) ** 2`.

```rexx
-- warning: RQ0222
x = 0
say not x > 3
say not (x > 3)
say -2 ** 2
```

```output
False
True
4
```

With whole numbers this is the warning [RQ0222](../diagnostics/RQ0222.md): `not x` turns over the [bits](#and-or-xor-not) of `x`, so
`not x = 3` compares another number with 3. With a string on the left, it is [RQ0105](../diagnostics/RQ0105.md).

## Arithmetic

| Operator | What it gives |
|---|---|
| `+` `-` `*` | sum, difference, product |
| `/` | quotient. Between two integers it is an integer, cut toward zero: `-7 / 2` is `-3` |
| `%` | remainder, with the sign of the left side: `-7 % 3` is `-1` |
| `**` | power |

```rexx
say 7 / 2 7 / 2.0
say (-7 / 2) (-7 % 3)
say 2 ** 0.5
```

```output
3 3.5
-3 -1
1.4142135623730951
```

- The two sides become one type as in C#: an `int` with a `double` gives a `double`. A `decimal` and a `double` do not mix
	([RQ0105](../diagnostics/RQ0105.md)); [convert one](conversions.md).
- `+` never joins text: with a string on either side it is [RQ0106](../diagnostics/RQ0106.md). See [concatenation](#concatenation).
	Two `char`s add as numbers: `'a' + 'b'` is `195`.
- An integer or `decimal` divided by zero is a `DivideByZeroException`, or [RQ0109](../diagnostics/RQ0109.md) when the zero is a
	constant. A `double` or `float` gives infinity, and `0.0 / 0`, or a remainder by zero, gives `NaN`.
- A result that does not fit its integer type is an `OverflowException`. When the file says
	[`#checked off`](source.md#directives), it wraps around instead; only `/` and `%` of the lowest number by `-1` are still an error.
	Between constants it is [RQ0108](../diagnostics/RQ0108.md), whatever `#checked` says.
- A `decimal` result that does not fit is always an `OverflowException`; a `double` becomes infinity.
- An integer to a negative power, or a `decimal` to a fractional one, is [RQ1001](../diagnostics/RQ1001.md). Write `2.0 ** -1`.
- `x += 1`, `-=`, `*=`, `/=`, `%=`, `**=` and `||=` are [assignments](variables.md#declarations-and-assignments), not operators
	inside an expression.

## Comparison

`=` compares for equality and `<>` for inequality; `<`, `>`, `<=` and `>=` order. Each gives a `bool`. There is no `==`
([RQ0024](../diagnostics/RQ0024.md)).

```rexx
say (1 = 1.0) (1 <> 2)
say ("abc" = "ABC") ("a" < "B") ("10" < "9")
```

```output
True True
False False True
```

- **Strings compare character code by character code.** Case counts, blanks count, and digits are characters: `"10" < "9"`, and
	`"Z" < "a"`, as the capitals A to Z come before a to z. Letters with accents come after both.
- A null string compares as `""`.
- **Values of different kinds are not compared:** `1 = "1"` is [RQ0105](../diagnostics/RQ0105.md). So is a `char` with a
	string: compare `s[0]` with `'a'`, not `"a"`. Numbers of different types do compare, except a `decimal` with a `double`.
- **Comparisons do not chain:** `1 < 2 < 3` is the same error, as `1 < 2` is a `bool`. Write `1 < x and x < 3`, or
	[`x is > 1 and < 3`](patterns.md).
- `x = null` is [RQ0107](../diagnostics/RQ0107.md): write [`x is null`](patterns.md).
- Two objects, such as two lists, are equal when they are one object, unless their type defines `=`. That holds for what an
	`object` variable holds too, a number or a string included: cast it first, `string(a) = string(b)`. [Tuples](tuples.md)
	compare element by element.

## `and`, `or`, `xor`, `not`

On `bool`s these are logic. On integers, and on two values of one [enum](enums.md), they work bit by bit.

| Operator | On `bool` | On integers |
|---|---|---|
| `a and b` | both are true | the bits set in both |
| `a or b` | at least one is true | the bits set in either |
| `a xor b` | exactly one is true | the bits set in one of them only |
| `not a` | the other value | every bit turned over |

```rexx
say (true xor false) (not true)
say (6 and 3) (6 or 3) (6 xor 3) (not 6)
```

```output
True False
2 7 5 -7
```

**On `bool`s, `and` and `or` stop as soon as the answer is known.** The right side of `and` is not run when the left is false, and
that of `or` not when the left is true. So a test can guard the one after it. `xor`, and all three on integers, always run both
sides.

```rexx
count = 0
if count <> 0 and 100 / count > 5 then say "many"
else say "none"
```

```output
none
```

Both sides must be `bool`, both integers, or both of one enum: `true and 1` is [RQ0105](../diagnostics/RQ0105.md). A number or a
string is not true or false ([what may be a condition](conditions.md#what-may-be-a-condition)). With a `bool?`, null means "not known": `and` is
still `False` when one side is false, `or` is `True` when one side is true, and otherwise the result is null.

## Shifts

`shl`, `shr` and `ushr` are C#'s `<<`, `>>` and `>>>`: they move an integer's bits left, right keeping the sign, or right filling
with zeros.

```rexx
say (1 shl 4) (-16 shr 2) (-16 ushr 28)
```

```output
16 -4 15
```

The number of places is an `int`. Bits that are moved out are lost, with no overflow error. As in C#, only the number of places
modulo the size counts: for an `int`, `1 shl 33` is `1 shl 1`.

## Concatenation

With `#abutment on` (the default), two terms with a blank between them and no operator
concatenate with a blank, and two glued terms concatenate without one. `||` concatenates without a blank, whatever stands around it.

```rexx
name = "Ada"
say "Hello," name || "!"
say name"!"
say "count:" [2, 3, 5].Length
```

```output
Hello, Ada!
Ada!
count: 3
```

- Any two values become text: a null is `""`, and a `bool` is `True` or `False`.
- **Arithmetic is done first, comparisons last:** `say "sum:" 1 + 2` writes `sum: 3`, and `"big:" n > 1` compares the joined text
	with `n`. Write `"big:" (n > 1)`.
- **A `-` after a blank subtracts:** `say 5 -1` writes `4`. Write `5 (-1)` to join.
- **A call needs a glued `(`:** `f (x)` is `f` concatenated with `(x)`.
- **An index needs a glued `[`** the same way: `xs[1]` indexes `xs`, and `xs [1]` is `xs` concatenated with the array literal
	`[1]`. The binder warns about that where `xs` is a value a script would index ([RQ0205](../diagnostics/RQ0205.md)).
- With `#abutment off`, blanks are only whitespace: `f (x)` is a call and `xs [1]` an index, and only `||` joins. `#abutment` must come before the first
	clause ([RQ0031](../diagnostics/RQ0031.md)).
- Two strings with nothing between them, `"a""b"`, are joined too. As that is how other languages write a quote in a string, it
	is a warning ([RQ0049](../diagnostics/RQ0049.md)): write `\"` for the quote, or `||` to join.
- A word that separates the parts of a clause (`then`, `else`, `to`, `by`, `over`, `while`, `until`, `when`, `expose`, `using`,
	`as`, `catch`, `finally`, `end`, `anyway`), that is an operator, or `lam`, never starts a concatenated term, so it ends the
	expression before it. Where a word that separates starts an expression, it is an ordinary name.

## `default`

`a default b` is `a`, unless `a` is null: then it is `b`. It is C#'s `??`: `b` is evaluated only when `a` is null. An
empty string is not null.

```rexx
-- warning: RQ0223
name as string? = null
say "name:" (name default "none")
say "name:" name default "none"
```

```output
name: none
name: 
```

**It binds loosest of all,** so the second line above joins `"name:"` and `name` first, and that is never null: the warning
[RQ0223](../diagnostics/RQ0223.md). Put parentheses around it inside a longer expression. A left side that can never be null, such as an `int`, is
[RQ0123](../diagnostics/RQ0123.md). See [null and absence](null.md).

Right after the type `Dictionary of (K, V)`, `default` is the [dictionary's](collections.md#dictionaries-with-a-default) instead, and takes one operand.
A type is never null, so the two never meet.

## `await`

`await value` blocks until a task, or any value with C#'s awaitable pattern, is done, and gives its result
([.NET interop §2](../design/dotnet-interop.md#awaiting)).

```rexx
say await twice(21)

async procedure twice(x as int)
	return x * 2
end
```

```output
42
```

- It can also stand as a clause of its own.
- It is the operator only where a value follows it on the line. Elsewhere `await` is a name, also before a sign: `await -1`
	subtracts.
- A `(` starts a value, so `await(t)` awaits `t`, as in C#, and is never a call of something named `await`.
- When what it waits for failed, the `await` raises that exception, and a [`try`](try.md) around it can catch it.
- A value that cannot be awaited is [RQ0168](../diagnostics/RQ0168.md), or [RQ1005](../diagnostics/RQ1005.md) when it is
	`dynamic`. A null task is [RQ1004](../diagnostics/RQ1004.md).
- A task with no result can be awaited as a clause, but gives no value to use ([RQ0118](../diagnostics/RQ0118.md)).
- A run its host cancels while it waits stops at the `await`, with [RQ1010](../diagnostics/RQ1010.md). A task of
	.NET's goes on; a call of the script's own `async procedure` stops too, at its next check.
- [`async procedure`](procedures.md#async-procedure) says where tasks come from.

## Same object

`a is same as b` asks whether two values are one object, and `a is not same as b` the opposite
([numeric model §5](../design/numeric-model.md#same-object-is-same-as)). It is C#'s `object.ReferenceEquals`: it never calls an
`operator ==`, as `=` does when a type defines one. Two nulls are the same object, and null is not the same as any object.

```rexx
first = List of int()
second = first
say (second is same as first) (List of int() is same as first)
```

```output
True False
```

A value type or a string has no identity to compare, so either is [RQ0204](../diagnostics/RQ0204.md): use `=`. Where a side's type
could hold one (`dynamic`, `object`, an interface, `Enum`, `ValueType`), it is checked as the line runs, and a value type or a
string there is [RQ1018](../diagnostics/RQ1018.md). `same` is a keyword only after `is` and before `as`. Elsewhere it is an
ordinary name.

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0024](../diagnostics/RQ0024.md) | `==`; Reqq compares with `=`. |
| [RQ0031](../diagnostics/RQ0031.md) | `#abutment` after the first clause. |
| [RQ0049](../diagnostics/RQ0049.md) | Two strings that touch (a warning). |
| [RQ0105](../diagnostics/RQ0105.md) | An operator is not defined for these types. |
| [RQ0106](../diagnostics/RQ0106.md) | `+` with a string. |
| [RQ0107](../diagnostics/RQ0107.md) | `= null` or `<> null`. |
| [RQ0108](../diagnostics/RQ0108.md) | A constant result that does not fit its type. |
| [RQ0109](../diagnostics/RQ0109.md) | Division by a constant zero. |
| [RQ0118](../diagnostics/RQ0118.md) | The value of an `await` that gives none. |
| [RQ0123](../diagnostics/RQ0123.md) | `default` after a value that is never null. |
| [RQ0127](../diagnostics/RQ0127.md) | Several operators fit, none better than the rest, as for `ulong + int`. |
| [RQ0168](../diagnostics/RQ0168.md) | `await` of a value that cannot be awaited. |
| [RQ0204](../diagnostics/RQ0204.md), [RQ1018](../diagnostics/RQ1018.md) | `is same as` with a value type or a string. |
| [RQ0205](../diagnostics/RQ0205.md) | A blank before `[` after a value that can be indexed (a warning). |
| [RQ0221](../diagnostics/RQ0221.md) | An `object` compared with a string (a warning). |
| [RQ0222](../diagnostics/RQ0222.md) | `not` before a comparison of whole numbers (a warning). |
| [RQ0223](../diagnostics/RQ0223.md) | `default` after joined text (a warning). |
| [RQ0224](../diagnostics/RQ0224.md) | A comparison after joined text that starts with a string (a hint). |
| [RQ1001](../diagnostics/RQ1001.md) | A power with no result of the type. |
| [RQ1002](../diagnostics/RQ1002.md) | An operator is not defined for the types `dynamic` values have at run time. |
| [RQ1004](../diagnostics/RQ1004.md) | `await` of a null task. |
| [RQ1005](../diagnostics/RQ1005.md) | `await` of a `dynamic` value that cannot be awaited. |
| [RQ1010](../diagnostics/RQ1010.md) | The host cancels the run while it waits at an `await`. |

## See also

- [Patterns after `is`](patterns.md), to compare one value with several.
- [`if` as a value](conditions.md#if-as-a-value), for one of two values, and [`select`](conditions.md#select-as-a-value), for one of several.
- [Null and absence](null.md), for `default` and what null does.
- [Conversions and casts](conversions.md), when two types do not mix.
- [Conditions](conditions.md), where comparisons are used.
- [A tour in ten minutes](../guide/start/tour.md), with operators in use.
