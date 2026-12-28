# Null and absence

What happens when a value is not there? Reqq calls that `null`, as .NET does. A script that reads a missing text or a missing list
gets an empty one, and a script that writes to something missing gets an error.

## What null means

Null is not zero and not an empty text. It says that there is no value at all: nobody gave one, or the search found nothing. An
empty text is a value that someone gave.

You can tell them apart with `is null`. (`= null` is an error, [RQ0107](../../diagnostics/RQ0107.md).)

```rexx
given = ""
missing as string? = null
say (given is null) (missing is null)
say (given = missing)
```

```output
False True
True
```

The second line shows the other half of the idea. Compared as text, a missing string is `""`.

## Where it comes from

You meet null in a few places without writing it.

**An argument that was not passed.** [`parse arg`](../../language/parsing.md#parse-arg) leaves its variable null when the script
got no argument. [`parse pull`](../../language/parsing.md#input-lines) does so at the end of the input. A line that is there but
empty is `""`.

<!--
-- input:
-->
```rexx
parse arg folder
parse pull first
parse pull second
say (folder is null) (first is null) (second is null)
```

```output
True False True
```

A word that is missing from a line is another matter: `parse value "one" with a b` sets `b` to `""`, not to null.
[`or` in the template](../../language/parsing.md#defaults) gives a value for both: `parse arg folder or "."`.

**A try-call.** Leave out the last argument of a .NET method such as `TryParse`, and the call gives the result, or null when it
failed.

```rexx
port = int.TryParse("80x")
say (port is null)
say port otherwise 8080
```

```output
True
8080
```

**.NET.** Some methods and properties answer null. `FirstOrDefault` on a list of strings does, when nothing matches. On a list of
numbers it answers `0` instead, as an `int` cannot be null.

```rexx
names = List of string()
names.Add("Ada")
found = names.FirstOrDefault(lam n to n.StartsWith("Z"))
say (found is null) "[" || found || "]" found.Length
```

```output
True [] 0
```

## Missing reads as empty

In a script, a missing text and an empty one usually call for the same thing: write nothing, loop zero times. So Reqq reads a null
string as `""`, and a null list as an empty list. You don't have to test before you print a name or loop over a result.

```rexx
name as string? = null
items as List? of int = null
do item over items
	say item
end
say "[" || name || "]" name.Length items.Count
```

```output
[] 0 0
```

Writing is different. To add to a list that isn't there, Reqq would have to make one up, and you could not tell where it went. So
that is an error:

```rexx
-- invalid: RQ1004
items as List? of int = null
items.Add(1)
```

```text
script.reqq(3,1): error RQ1004: 'items' is null; cannot call .Add.
```

Reading does not change the value. `name` above is still null, and a .NET method that gets it gets null, which some of them refuse.
[Where a null stays a null](../../language/null.md#where-a-null-stays-a-null) lists where that shows.

## Give a value instead

`a otherwise b` is `a`, or `b` when `a` is null. An empty text is not null, so `otherwise` leaves it alone.

```rexx
name as string? = null
say name otherwise "stranger"
say "Hello," (name otherwise "stranger")
```

```output
stranger
Hello, stranger
```

Keep the parentheses in the last line. `otherwise` binds loosest of all, so without them it would apply to the whole of
`"Hello," name`, which is never null. Reqq [warns about that](../../diagnostics/RQ0223.md).

## `?` in a type

A number, a `bool` or a date cannot be null. Put `?` after the type to allow it.

```rexx
limit as int? = null
say (limit is null) (limit otherwise 10)
limit = 3
say limit + 1
```

```output
True 10
4
```

A plain `int` does not take an `int?` without `otherwise` or a cast, so a missing number cannot slip into a sum's variable.
Arithmetic on a null number gives null, and `<` or `>` with it is `False`.

A `string`, a list and other classes can hold null with or without the `?`. For a string or a collection, the `?` changes what a
variable starts as when you give no value. A variable of any other class, such as `StringBuilder`, starts as null either way.

| Declaration | Starts as |
|---|---|
| `name as string` | `""` |
| `name as string?` | null |
| `items as List of int` | an empty list |
| `items as List? of int` | null |

So `string?` says "not set yet", and `string` says "empty for now".

```rexx
name as string
nickname as string?
say (name is null) (nickname is null)
```

```output
False True
```

## A member of a null value

The reading rule covers text and collections. A string's `Length` and methods, a list's `Count` and LINQ's methods answer as for an
empty one. A list's other members, such as `Contains`, are an error on null, and so is every member of a null `dynamic` value.
Any other object has no empty form, so reading its member is an error too:

```rexx
-- invalid: RQ1004
text as StringBuilder? = null
say text.Length
```

```text
script.reqq(3,1): error RQ1004: 'text' is null; cannot read .Length.
```

Reqq has no `?.`. Test first. `and` stops at the first `False`, so both tests fit in one condition:

```rexx
text as StringBuilder? = null
if text is not null and text.Length > 0 then say text
else say "nothing to show"
```

```output
nothing to show
```

## See also

- [Null and absence](../../language/null.md) in the reference, for every rule.
- [Values and types](values-and-types.md)
- [Coming from C#](../from/csharp.md#null-reads-as-empty-for-strings-and-collections)
