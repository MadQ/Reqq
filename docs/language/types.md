# Types

Every variable has a type, which says what it can hold. It is a .NET type, and you write it only where Reqq can't tell it from the
value, or where you want another one.

```rexx
count = 3                      -- an int, from its first value
total as long = count          -- the type you ask for
words = List of string()       -- a generic type, made by calling it
words.Add("ahoy")
limit as int? = null           -- an int that may be missing

say count total words.Count (limit otherwise 10)
```

```output
3 3 1 10
```

## Types with a keyword

These names are always known:

| Kind | Types |
|---|---|
| Whole numbers | `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `nint`, `nuint` |
| Other numbers | `float`, `double`, `decimal` |
| Text | `char`, `string` |
| Truth | `bool` |
| Any value | `object`, `dynamic` |
| Numbers C# has no keyword for | `Half`, `Int128`, `UInt128`, `BigInteger`, `Complex` |

They are C#'s types of the same names. Case counts: `Int` and `integer` are not types ([RQ0101](../diagnostics/RQ0101.md)).

## A variable keeps its type

A variable declared without `as` takes the type of its first value, and keeps it. A later value must convert to that type
without a cast, so a `long` variable takes an `int`, but an `int` variable takes no `double`.

```rexx
-- invalid: RQ0102
count = 1
count = 2.5
```

Declare the wider type from the start: `count as double = 1`. [Conversions and casts](conversions.md) says which values convert.

## `dynamic`

A `dynamic` variable holds a value of any type, and may hold another type later. What you do with it is looked up when the line
runs.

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

A mistake on a `dynamic` value is found when the line runs, not before: a member it does not have is
[RQ1005](../diagnostics/RQ1005.md), and an operator that does not fit is [RQ1002](../diagnostics/RQ1002.md). Nothing is `dynamic`
unless you say so in a script. In the REPL, a variable you give an `object` without declaring it [is too](../repl/README.md#a-variables-type).

## Nullable types: `?`

A `?` after a type's name lets a value of it be `null`, as in C#. An `int` is never `null`; an `int?` may be.

```rexx
age as int? = null
say (age is null) (age otherwise 30)
age = 41
say age + 1
```

```output
True 30
42
```

- **The `?` goes right after the name it applies to.** `List of int?` is a list of `int?`. `List? of int` is a list of `int` that
	may itself be `null`, and `List? of int?` is both.
- **A nullable tuple** is `(int, string)?`, and a nullable array `array? of int`.
- **A reference type,** such as `string` or a list, can hold `null` with or without the `?`. The `?` changes what a list or
	another collection [starts as](variables.md#starting-values).
- **Getting a plain value back** takes `otherwise`, or a cast: a variable of type `int` does not take an `int?` as it is
	([RQ0102](../diagnostics/RQ0102.md)).

[Null and absence](null.md) says what a `null` does when a script reads it.

## Generic types: `of`

`of` gives a generic type its type arguments. One stands alone, and several go in parentheses.

| Reqq | C# |
|---|---|
| `List of int` | `List<int>` |
| `Dictionary of (string, int)` | `Dictionary<string, int>` |
| `List of List of int` | `List<List<int>>` |

A generic method takes its type arguments the same way, before the parentheses that call it: `Enumerable.Empty of string()`. A
parenthesized list can also be [one tuple type](tuples.md#tuple-types).

The wrong number of type arguments, or any at all for a type that is not generic, is
[RQ0141](../diagnostics/RQ0141.md).

A type nested in a generic type takes the type arguments of both after its whole name, the outer type's first. C#'s
`Dictionary<string, int>.KeyCollection` is:

```rexx
ages = Dictionary of (string, int)()
ages["Ada"] = 36
names as Dictionary.KeyCollection of (string, int) = ages.Keys
say names.Contains("Ada")
```

```output
True
```

You seldom need such a name: `names = ages.Keys` has the same type.

To use a static member of a generic type, put the type in parentheses. Without them, `of` would take the whole of
`int.Create` as the type argument, which is [RQ0101](../diagnostics/RQ0101.md).

```rexx
downward = (Comparer of int).Create(lam (a, b) to b - a)
queue = PriorityQueue of (string, int)(downward)
queue.Enqueue("later", 1)
queue.Enqueue("first", 9)
say queue.Dequeue()
```

```output
first
```

A dictionary type can be followed by `default` and a value, which
[its missing keys read as](collections.md#dictionaries-with-a-default).

```rexx
lookup = Dictionary of (string, List of int) default null
empty = List of int()
say lookup is not null and empty is List of int
```

```output
True
```

## .NET types

Name a .NET type by its simple name, such as `StringBuilder`, or by its full name, `System.Text.StringBuilder`, with no blanks
around the dots. **Calling a type makes an object of it,** with the arguments of one of its constructors. There is no `new`.

```rexx
text = StringBuilder("ah")
text.Append("oy")
day = DateTime(2026, 3, 4)
numbers = List of int()
numbers.Add(7)
say text day.Year numbers.Count
```

```output
ahoy 2026 1
```

An interface, an abstract class, a static class or a delegate type cannot be made this way
([RQ0139](../diagnostics/RQ0139.md)).

A script may use a safe core of .NET without asking: numbers, text, dates and times, collections, `Math`, `Regex` and the like.
Any other type needs a grant ([RQ0133](../diagnostics/RQ0133.md)). At a console `reqq` asks for it, and one key settles it: `a`
allows it for this script from then on. You can also [turn the sandbox off](command.md#no-sandbox).

Two granted types with the same simple name in different namespaces need their full names
([RQ0132](../diagnostics/RQ0132.md)). With the sandbox off, [`use`](use.md#with-the-sandbox-off) chooses one.

## Other types

- [Arrays, lists and dictionaries](collections.md): `array of int`.
- [Tuples](tuples.md): `(int, string)`.
- [Enum members](enums.md).

Messages name types as they are written here, such as `array of byte` and `(int, string)`.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0101](../diagnostics/RQ0101.md) | The name after `as` is not a type Reqq knows. |
| [RQ0102](../diagnostics/RQ0102.md) | A value goes where another type is needed, and it does not convert. |
| [RQ0119](../diagnostics/RQ0119.md) | A first value of `null` gives a variable no type. |
| [RQ0132](../diagnostics/RQ0132.md) | A simple name belongs to two granted types. |
| [RQ0133](../diagnostics/RQ0133.md) | The script uses a type it has not been granted. |
| [RQ0139](../diagnostics/RQ0139.md) | A type that cannot be made is called. |
| [RQ0141](../diagnostics/RQ0141.md) | A type or method has the wrong number of type arguments. |
| [RQ1002](../diagnostics/RQ1002.md) | An operator does not fit the run-time types of `dynamic` values. |
| [RQ1005](../diagnostics/RQ1005.md) | A `dynamic` value has no usable member of that name. |

## See also

- [Variables and constants](variables.md)
- [Conversions and casts](conversions.md)
- [Null and absence](null.md)
- [Stating what a script needs: `use`](use.md)
