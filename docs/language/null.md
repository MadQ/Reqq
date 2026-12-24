# Null and absence

Null is a value that is not there. In Reqq, a missing string or collection reads as an empty one, and writing to it is an
error.

```rexx
name as string = null
items as List? of int = null
say "[" || name || "]" name.Length items.Count
say (name is null) (name = "")
```

```output
[] 0 0
True True
```

Reading never changes the value: `name` is still null afterwards, and `is null` says so.

## Reading a null value

| What you read | What you get |
|---|---|
| A null `string`: written, joined, compared, or its methods and `Length` | as `""` |
| A character of a null string, `name[0]` | `'\0'`, the character with code 0 |
| `do x over` a null string or collection | no turns |
| LINQ on a null collection, such as `Where`, `Count()` or `Any()` | as on an empty one |
| `Count` or `Length` of a null collection | `0` |
| An element of a null array or list, or a key of a null dictionary | the element type's default; the index is not evaluated |
| Any other null object, written or joined | empty text |
| Any other member of a null collection | [RQ1004](../diagnostics/RQ1004.md) |
| A member of any other null object, such as `builder.Length`, or a call of a null delegate | [RQ1004](../diagnostics/RQ1004.md) |

```rexx
items as List? of int = null
do item over items
	say item
end
say items[3] items.Any() items.Where(lam n to n > 0).Count()
```

```output
0 False 0
```

An empty collection has no first element, so `items.First()` on a null one raises an `InvalidOperationException`, as on an empty
one.

Of a collection's own members, only `Count` and `Length` read a null one as empty, because `0` is what an empty one answers. The
others, such as `Contains`, `ToArray` or `Capacity` of a list and `Keys` or `TryGetValue` of a dictionary, are RQ1004. A type's own
member goes before LINQ's of the same name, so `items.ToArray()` is RQ1004 on a null list, and empty on a null `IEnumerable`.

An element of a null collection is more lenient than one of an empty collection: `items[3]` is `0` when `items` is null, and an
exception when `items` is there but has no such element. The same goes for `name[0]` and for a dictionary's missing key.

A null element reads the same way as any null: a null string in a list reads as `""`, and a member of a null object is RQ1004.

```rexx
names = List of string()
names.Add(null)
say names[0].Length (names[0] is null)
```

```output
0 True
```

## Writing to a null value

Writing never makes a value up. Adding to a null collection, setting an element of one, or calling a method on a null object is
[RQ1004](../diagnostics/RQ1004.md), and the method's arguments are not evaluated.

```rexx
items as List? of int = null
try
	items.Add(1)
catch
	say "cannot add to a null list"
end
items = List of int()
items.Add(1)
say items.Count
```

```output
cannot add to a null list
1
```

A list, dictionary or array declared without a value [starts empty](variables.md#starting-values), so you can add to a list at
once. With a `?` after the type's name, it starts as null. A `string` starts as `""`, a `string?` as null, and any other class as null.

## Testing for null

Write `x is null` and `x is not null`. They test the value itself, so a null string is null even though it reads as `""`.
A null is of no type: `name is string` is `False` for it.

```rexx
name as string? = null
if name is null then say "no name"
if name = "" then say "nothing to show"
```

```output
no name
nothing to show
```

`x = null` and `x <> null` are [RQ0107](../diagnostics/RQ0107.md), because `=` may call a type's own `operator ==`.

```rexx
-- invalid: RQ0107
name as string? = null
if name = null then say "no name"
```

A value that can never be null, such as an `int`, cannot be tested ([RQ0123](../diagnostics/RQ0123.md)).

**Put parentheses around a test inside a longer expression.** Concatenation [binds tighter](expressions.md#precedence), so
`say "gone:" name is null` tests the joined text, which is never null. A hint, [RQ0224](../diagnostics/RQ0224.md), says so.

```rexx
-- info: RQ0224
name as string? = null
say "gone:" name is null
say "gone:" (name is null)
```

```output
False
gone: True
```

## `otherwise`

`a otherwise b` is `a`, unless `a` is null: then it is `b`. It is C#'s `??`. An empty string is not null. It binds loosest of all,
so it takes parentheses inside a longer expression too.

```rexx
name as string? = null
count as int? = null
say name otherwise "anonymous"
say "count:" (count otherwise 0)
say (count otherwise 5) + 1
```

```output
anonymous
count: 0
6
```

The rules are with the other [operators](expressions.md#otherwise).

## Nullable types

A number, a `bool`, a date and other value types can be null only with a [`?` after the type](types.md#nullable-types-).
A `string`, a list or another class can be null with or without it. A first value of `null` gives a variable no type
([RQ0119](../diagnostics/RQ0119.md)), so declare it.

```rexx
-- invalid: RQ0119
name = null
```

Operators on a nullable value work as C#'s do:

- **Arithmetic with a null gives null,** which is written as empty text.
- **`<`, `>`, `<=` and `>=` with a null number are `False`.**
- **Two nulls are equal.** A null number is not equal to any number.
- **Null strings compare as `""`,** in order too.
- **A `bool?` is not a condition** ([RQ0102](../diagnostics/RQ0102.md)). Write `ready otherwise false`.
	What `and` and `or` make of a null is with the [operators](expressions.md#and-or-xor-not).

```rexx
a as int? = 5
b as int? = null
say a + 1
say "[" || b + 1 || "]"
say (b < 1) (b >= 1) (a = b)
ready as bool? = null
if ready otherwise false then say "go"
else say "wait"
```

```output
6
[]
False False False
wait
```

A nullable value also has .NET's members: `HasValue`, `Value` and `GetValueOrDefault`. `Value` of a null one raises an
`InvalidOperationException`. The value's own members come after `Value`: `due.Value.Year` for a `DateTime?`, as `due.Year` is
[RQ0129](../diagnostics/RQ0129.md).

## A member of a value that may be null

Reqq has no `?.`. Test first, and use the member where the value is there.

```rexx
text as StringBuilder? = null
length = 0
if text is not null then length = text.Length
say length
if text is not null and text.Length > 0 then say text
else say "nothing to show"
```

```output
0
nothing to show
```

`and` stops at the first `False`, so the second test is safe. You need this less for strings and collections, which
[read as empty](#reading-a-null-value).

## Where a null stays a null

A null reads as empty where a script reads it as text or as a collection. The value itself does not change:

- **Copied or stored,** it is still null.
- **Passed to a procedure or a .NET method,** it arrives as null. Some .NET methods treat null and `""` apart, and
	`"abc".StartsWith(name)` with a null `name` raises an
	`ArgumentNullException`. So does `string.Join(", ", items)` with a null `items`, and a null string as a dictionary's key.
	`name.Equals(other)` is `False` for two null strings, where `name = other` is `True`.
- **Passed for a parameter with a default,** it is null too: the default is for an argument that is left out.

```rexx
name as string? = null
copy = name
say (copy is null) string.IsNullOrEmpty(name)
call show name

procedure show(text as string)
	say (text is null) text.Length
end
```

```output
True True
True 0
```

## Arguments and input

An argument that was not passed is null, and so are the targets of [`parse pull`](parsing.md#input-lines) at the end of the
input. Both read as empty. [`parse arg`](parsing.md#parse-arg) says which targets get an argument.
A typed target takes null only when its type may be null, as `count as int?`; with `count as int` it is
[RQ1012](../diagnostics/RQ1012.md).

```rexx
parse arg folder
say (folder is null) (folder otherwise ".")
```

```output
True .
```

```rexx
-- input: one
-- input:
-- input: three
do forever
	parse pull line
	if line is null then leave       -- an empty line is "", not null
	say "[" || line || "]"
end
```

```output
[one]
[]
[three]
```

## `dynamic` values

A null [`dynamic`](types.md#dynamic) value has no type to say what it is. It is written as empty text, and `do over` it takes no
turns. Every member and element of it is RQ1004, `Count` and `Length` too.

- **An arithmetic operator on it** is [RQ1002](../diagnostics/RQ1002.md), and so are `and`, `or`, `not`, and `<` or `>` with a number
	or another null `dynamic`.
- **Compared with a string,** it reads as `""`. `=` with any other value is `False`, and two nulls are equal.
- **As a condition,** or assigned to an `int`, it is an `InvalidCastException`.

A null list put in a `dynamic` variable is such a null too: it no longer has a `Count`. Give the value a static type to read it as
empty.

```rexx
value as dynamic = null
say "[" || value || "]" (value is null)
do item over value
	say item
end
```

```output
[] True
```

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0102](../diagnostics/RQ0102.md) | A null or a nullable value goes to a type that cannot be null, or a `bool?` is a condition. |
| [RQ0107](../diagnostics/RQ0107.md) | `= null` or `<> null` is written for a null test. |
| [RQ0119](../diagnostics/RQ0119.md) | A first value of `null` gives a variable no type. |
| [RQ0123](../diagnostics/RQ0123.md) | `is null` or `otherwise` is used on a value that is never null. |
| [RQ0129](../diagnostics/RQ0129.md) | A member of the value is used on the nullable one, without `Value`. |
| [RQ1002](../diagnostics/RQ1002.md) | An operator does not fit a null `dynamic` value. |
| [RQ1004](../diagnostics/RQ1004.md) | A member of a null value is used, or a null collection is written to. |
| [RQ1012](../diagnostics/RQ1012.md) | `parse` has no word for a typed target that cannot be null. |
| [RQ1007](../diagnostics/RQ1007.md) | `raise` is given null. |

## See also

- [Types](types.md#nullable-types-)
- [Expressions and operators](expressions.md#otherwise)
- [Conversions and casts](conversions.md)
- [Arrays, lists and dictionaries](collections.md)
- [Coming from C#](../guide/from/csharp.md#null-reads-as-empty-for-strings-and-collections)
