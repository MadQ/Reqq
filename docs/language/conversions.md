# Conversions and casts

A conversion makes a value of one type into a value of another. Reqq converts by itself where C# does, which is where the value
fits the new type; for anything else you write a cast, a call of the type's name. A cast also reads a number from text, which never
happens by itself.

```rexx
count = 3
total as long = count          -- happens by itself
whole = int(3.9)               -- a cast
typed = int("42")              -- reading text
say total whole typed + 1
```

```output
3 3 43
```

## Conversions that happen by themselves

These are C#'s implicit conversions. They happen when a value goes to a variable, a parameter or a `return` that has another type.
Anything that does not convert this way is an error before the script runs: [RQ0102](../diagnostics/RQ0102.md), or
[RQ0130](../diagnostics/RQ0130.md) where none of a .NET method's overloads takes the value.

### Numbers and characters

A number goes to a wider type, and not back:

| From | To, by itself |
|---|---|
| `sbyte` | `short`, `int`, `long` |
| `byte` | `short`, `ushort`, `int`, `uint`, `long`, `ulong` |
| `short` | `int`, `long` |
| `ushort` | `int`, `uint`, `long`, `ulong` |
| `char` | `ushort`, `int`, `uint`, `long`, `ulong` |
| `int` | `long` |
| `uint` | `long`, `ulong` |
| All of these, `long` and `ulong` | `float`, `double`, `decimal`, `BigInteger`, `Complex` |
| `float` | `double`, `Complex` |
| `double` | `Complex` |
| `decimal` | no other number type |

- **Digits can be lost** on the way from a whole number to a floating-point one, as in C#: a large `int`, `uint`, `long` or `ulong`
	as a `float`, and a large `long` or `ulong` as a `double`. The `long` 9007199254740993 becomes 9007199254740992.
- **A `double` and a `decimal` never go to each other.** Cast one.
- **No number goes to a `char`,** not even a `byte`, and a `bool` goes to no number.
- **`Half` goes only to `Complex`,** not to a `double`. The other types without a C# keyword, and `nint` and `nuint`, follow C# too.

```rexx
small = 5
large as long = small
real as double = large
code as int = 'A'
say large real code
```

```output
5 5 65
```

A variable [keeps the type of its first value](types.md#a-variable-keeps-its-type):

```rexx
-- invalid: RQ0102
count = 1
count = 2.5
```

What two numbers of different types give, such as `int` plus `double`, is in [numbers](numbers.md).

### Constants that fit

A [constant](variables.md#constants) `int` goes to `sbyte`, `byte`, `short`, `ushort`, `uint`, `ulong` or `nuint` when its value fits,
so `200` goes to a `byte`. One that does not fit is [RQ0102](../diagnostics/RQ0102.md). An `int` variable does not go to a `byte`,
whatever it holds: cast it.

```rexx
constant Big = 200
level as byte = Big
level += 5                     -- narrowed back to a byte, and checked
say level
```

```output
205
```

- **A constant `long`** goes to a `ulong` when it is not negative, and to nothing smaller.
- **The constant `0`** goes to any enum. Other numbers need [a cast](#casts).
- **A constant with a fraction** stays a `double`: write `1.5m` for a `decimal` and `1.5f` for a `float`.

A compound assignment, such as `+=`, converts the result back to the variable's type, when the right side goes to that type by
itself. So `level += 5` works on a `byte`. `level += n` with an `int` variable `n`, and `total += 2.5` on an `int`, are
[RQ0102](../diagnostics/RQ0102.md).

### Null

`null` goes to a type that may be null: a `string`, another class, or a type with `?`. It does not go to an `int`. A value goes
to its `?` type by itself, and an `int?` to a `long?` as an `int` to a `long`; the way back needs [a cast or
`default`](#nullable-values). See [null and absence](null.md).

### Tuples and literals

A tuple converts to another tuple type element by element. An [array literal](collections.md#literals) takes the element type of
where it goes. A variable that already holds an array does not convert so: an `array of int` goes neither to an `array of double`
nor to a `List of int`. An array of a class, such as `array of string`, does go to an array of its base type, `array of object`.

```rexx
pair = (1, 2)
wide as (long, double) = pair
prices as List of decimal = [1, 2, 3]
say wide prices.Count
```

```output
(1, 2) 3
```

### Base types and a type's own conversions

A value goes to `object`, to a base class and to an interface its type implements. A .NET type can also define implicit
conversions of its own, and Reqq uses them. The way back, from `object` or a base class, needs [a cast](#from-object).

```rexx
big as BigInteger = 5
note as object = "ahoy"
items as IEnumerable of int = List of int()
say big note (items is not null)
```

```output
5 ahoy True
```

## Casts

A cast is a call of the type's name with one value. It converts what C#'s `(int)x` converts, and it [reads
text](#reading-a-number-from-text), which C#'s does not. The parenthesis
follows the name directly: `int (3.9)` is [RQ0140](../diagnostics/RQ0140.md).

```rexx
say int(3.9) int(-3.9)         -- cut toward zero
say char(65) int('A')
say DayOfWeek(5) int(DayOfWeek.Friday)
big as BigInteger = 12345678901
say long(big) + 1
```

```output
3 -3
A 65
Friday 5
12345678902
```

- **Every type with a keyword casts this way,** and so do `Half`, `Int128`, `UInt128`, `BigInteger` and `Complex`.
	With two values, `Complex(1, 2)` makes an object instead, and so do `Int128` and `UInt128`.
- **An enum casts to and from a number,** of any type with a keyword, and to another enum. A number that names no member stays a
	number: `DayOfWeek(42)` is written `42`.
- **`bool` casts to and from no number.** Write `n <> 0`.
- **A digit in single quotes is a character,** so `int('5')` is its code, 53, and `n as int = '5'` makes `n` 53 too. That is a warning,
	[RQ0230](../diagnostics/RQ0230.md): write `5` or `int("5")` for the number. A `char` variable, or a letter, gives its code without one.
- **A type's own explicit operator counts,** such as the one from `BigInteger` to `long`.
- **A cast to a keyword type or an enum takes one value** ([RQ0111](../diagnostics/RQ0111.md)).
- **`int` cuts and does not round.** To round, call `Math.Round` or `Convert.ToInt32`, which take a half to the even neighbor.

### Values that do not fit

A cast to a whole number, a `char`, an enum or a `decimal` is checked: a value too large or too small for the type, or a `NaN`, is an
`OverflowException`. A constant is checked before the script runs ([RQ0108](../diagnostics/RQ0108.md)). A cast to a `float` or
`Half` never fails: a value too large for it becomes infinity.

```rexx
n = 300
try
	say byte(n)
catch as OverflowException
	say n "does not fit"
end
```

```output
300 does not fit
```

[`#checked off`](source.md#directives) lets whole numbers wrap, as C#'s `unchecked` does. It goes before the first clause and
holds for the whole file. A constant that does not fit is still an error, and so is a cast from a `decimal` or `BigInteger`, or to
a `decimal`, that does not.

```rexx
#checked off
n = 300
say byte(n)
```

```output
44
```

A `double`, `float` or `Half` does not wrap: a cast of one that is too large or too small gives the nearest value of the whole-number
type, and `NaN` gives 0. Under `#checked off`, `byte(300.7)` with the number in a variable is 255, and `int(1e300)` is 2147483647.

### Nullable values

A cast takes the value out of a nullable one. A null has no value to take: that is an `InvalidOperationException`. Where null is
possible, give a value for it with [`default`](null.md#default).

```rexx
age as int? = 41
missing as int? = null
say long(age) int(missing default 0)
```

```output
41 0
```

`int?` cannot be called. To get a nullable value, declare a variable with `as int?`, or write `Nullable of int(x)`.

### From `object`

A cast of an `object` takes out what it holds. It must hold that very type: an `object` that holds an `int` casts to `int`, not to
`long`. The line fails with an `InvalidCastException` otherwise. Only an enum and its underlying number type, mostly `int`, stand in
for each other. A class also casts to what it derives from.

```rexx
boxed as object = 5
say int(boxed) + 1
say long(int(boxed))           -- two steps to a long
try
	say string(boxed)
catch as InvalidCastException
	say "not a string"
end
```

```output
6
5
not a string
```

A null `object` casts to `null` for a `string` or another class. For an `int`, or another value type, it is a
`NullReferenceException`; `Nullable of int(boxed)` gives null instead.

### Other .NET types

Calling any other type [makes an object](types.md#net-types) with one of its constructors. When the call has one value that no
constructor takes, it is the type's cast.

```rexx
held as object = TimeSpan.FromMinutes(90)
say TimeSpan(held)             -- a cast: no constructor takes an object
say TimeSpan(1, 2, 3)          -- a constructor
```

```output
01:30:00
01:02:03
```

- **A constructor that takes the value wins,** so `List of int(items)` is a new list, a copy.
- **The cast is for one value by position.** With more values, a named argument, or `ref` or `out`, only constructors count.
- **A `dynamic` value** is given to constructors only ([RQ1006](../diagnostics/RQ1006.md)). To take a `TimeSpan` out of one, assign it:
	`span as TimeSpan = value`.
- **A null literal is never cast.** `Version(null)` is only a constructor call.
- **An interface cannot be called,** nor an abstract or static class or a delegate type ([RQ0139](../diagnostics/RQ0139.md)). To get an
	interface out of an `object`, put the value in a `dynamic` variable, then assign it
	to a variable of the interface's type: `loose as dynamic = o`, then `items as IEnumerable of int = loose`.

## Reading a number from text

A cast of a string reads it. This works for every number type, and for every other type that a typed [`parse`
target](parsing.md#targets-are-strings-unless-typed) reads: `bool`, `char`, enums, `DateTime`, `TimeSpan` and more.

```rexx
say int("10") + 1 decimal("2.50") * 2
say DayOfWeek("Friday") TimeSpan("1:30")
say int.TryParse("ten") default 0
```

```output
11 5.00
Friday 01:30:00
0
```

- **Text that cannot be read** is [RQ1012](../diagnostics/RQ1012.md) when the line runs: `int("ten")`, `int("1.5")`, `byte("300")`, and
	a text that is empty, blank or null. `#checked off` changes nothing here.
- **Blanks around the value are left out,** and it is read in the script's [culture](source.md#directives).
- **An enum reads a member's name,** in its own case, and not a number.
- **`Nullable of int(text)`** gives null for a text that is empty or blank. Text that is no number is still an error.
- **A `dynamic` value that holds text** is read by a cast to a type with a keyword or to an enum. An `object` is not: `int(o)` [takes
	out an `int`](#from-object).
- **A constructor that takes the text wins,** as in `Version("1.2")`.
- **Only a cast reads.** `n as int = "10"` is [RQ0102](../diagnostics/RQ0102.md), and `"10" * 2` is [RQ0105](../diagnostics/RQ0105.md).

### With .NET's methods

.NET's own `Parse` and `TryParse` take more, such as a number style:

- **`Parse` raises a `FormatException`** when the text is not a number, an `OverflowException` when the number does not fit, and an
	`ArgumentNullException` when the text is null.
- **`TryParse` without its last argument** gives the number, or null in each of those cases. `default` then gives a value for
	null. This is a [try-call](arguments.md#try-calls), which works for other .NET methods shaped like it too.
- **With `out`,** `int.TryParse(text, out n)` returns `True` or `False` and puts the number in `n`
	([arguments](arguments.md)).
- **Their culture is the thread's,** which `#culture` does not change. A cast reads in the script's.
- **A type that only has a `Parse`,** and that a cast cannot read, is [RQ0145](../diagnostics/RQ0145.md), which names it.

To split a line and convert its words at once, give [`parse`](parsing.md#targets-are-strings-unless-typed) typed targets.
A word that cannot be read as its target's type is [RQ1012](../diagnostics/RQ1012.md).

```rexx
parse value "3 4.5 rope" with count as int price as decimal name
say count * price name
```

```output
13.5 rope
```

## Turning a value into text

`say`, concatenation and [interpolation](strings.md#interpolated-strings) write any value as text. Concatenation is a blank, no
blank, or `||`. A format goes after a `:` in a hole.

```rexx
n = 7
price = 2.5
say "Items:" n
say "#" || n
say $"{n:D3} at {price:N2}"
```

```output
Items: 7
#7
007 at 2.50
```

**`+` never joins text** ([RQ0106](../diagnostics/RQ0106.md)). It is arithmetic, so `"10" + 1` cannot mean two things.
With text in a `dynamic` value, it is [RQ1002](../diagnostics/RQ1002.md) when the line runs.

```rexx
-- invalid: RQ0106
say "10" + 1
```

A number does not go to a `string` variable or parameter by itself, and `string(n)` does not convert it: both
are [RQ0102](../diagnostics/RQ0102.md). Join it with an empty
string, interpolate it, or call `ToString`.

```rexx
n = 42
first as string = "" || n
second as string = $"{n}"
third as string = n.ToString("D4")
say first second third
```

```output
42 42 0042
```

- **A null** is written as empty text.
- **A collection** writes its type's name. Join its items with `string.Join(", ", items)`.

### Culture

The decimal separator, the way a date is written and the like come from the host's culture. With the `reqq` command that is the
user's own, so `1.5` is written `1,5` on a Belgian machine. [`#culture`](source.md#directives) names another one for the file, and
`#culture invariant` makes a script write the same everywhere: `say`, concatenation, interpolation and typed `parse` targets use it.

```rexx
#culture nl-BE
x = 1.5
say x
parse value "2,5" with y as double
say x + y
```

```output
1,5
4
```

.NET's own methods, such as `x.ToString()` and `double.Parse(text)`, keep the host's culture.

## `dynamic`

A [`dynamic`](types.md#dynamic) value converts by the type it holds when the line runs.

```rexx
value as dynamic = 5
big as BigInteger = value      -- int to BigInteger, as it would be without dynamic
say big * 3
value = 3.9
say int(value)                 -- a cast
```

```output
15
3
```

- **Assigning it to a typed variable,** or passing it to a typed parameter, takes an implicit conversion only. Otherwise it is an
	`InvalidCastException`: a `dynamic` that holds `5.5` does not go to an `int` by itself, nor one that holds `5` to a `byte`, as it
	is not a constant.
- **A cast** also converts between the number types, `char` and enums, checked as above, and finds a type's own explicit operator:
	`long(value)` works with a `BigInteger` in it.
- **A null** goes to a type that may be null. For an `int` it is an `InvalidCastException`.
- **Text is never read.** A `dynamic` that holds `"5"` neither goes to an `int` nor casts to one.
- **`dynamic(x)`** makes any value `dynamic`.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0102](../diagnostics/RQ0102.md) | A value goes where another type is needed, and there is no implicit conversion. |
| [RQ0106](../diagnostics/RQ0106.md) | `+` is used to join text. |
| [RQ0108](../diagnostics/RQ0108.md) | A constant does not fit its type. |
| [RQ0111](../diagnostics/RQ0111.md) | A cast has no value, or more than one. |
| [RQ0130](../diagnostics/RQ0130.md) | No overload of a .NET method takes the value. |
| [RQ0139](../diagnostics/RQ0139.md) | An interface or another type that cannot be made is called. |
| [RQ0140](../diagnostics/RQ0140.md) | A blank stands between a type's name and its parenthesis. |
| [RQ0145](../diagnostics/RQ0145.md) | A cast is given text to read. |
| [RQ1002](../diagnostics/RQ1002.md) | `+` is given text in a `dynamic` value. |
| [RQ1006](../diagnostics/RQ1006.md) | A `dynamic` value is given to a type that has no constructor for it. |
| [RQ1012](../diagnostics/RQ1012.md) | `parse` cannot read a word as its target's type. |

A cast that fails as the script runs raises .NET's exception: `OverflowException`, `InvalidCastException`,
`InvalidOperationException` or `NullReferenceException`.

## See also

- [Types](types.md)
- [Null and absence](null.md)
- [Numbers](numbers.md)
- [Parsing text](parsing.md)
- [Coming from C#](../guide/from/csharp.md)
