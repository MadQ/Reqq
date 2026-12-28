# Changing a value: `change`

`change` gives a variable a new value when its value passes a test. It names the variable once.

```rexx
pattern = ""
change pattern when "" to "*.cs"
say pattern
```

```output
*.cs
```

That is `if pattern = "" then pattern = "*.cs"`.

## Forms

```text
change target when test to value

change target
	when test to value
	…
	[otherwise value]
end
```

```rexx
do pattern over ["", "lib", "a pattern that is far too long", "*.txt"]
	used = pattern
	change used
		when "" to "*.cs"
		when "src" or "lib" to "*.reqq"
		when .Length > 20 to "*.*"
	end
	say used
end
```

```output
*.cs
*.reqq
*.*
*.txt
```

- **The first test that is true gives the value.** The tests after it are not made, and only its value is evaluated.
- **When no test is true, nothing is assigned** and the value stays as it is. That is no error, unlike in a
	[`select`](conditions.md#when-no-when-holds). With an `otherwise`, which comes last, its value is assigned instead.
- **The one-line form has one `when`.** For more, or for an `otherwise`, use the block.
- **It is `to`, not `then`:** `then` is followed by a clause, and `to` by a value ([RQ0019](../diagnostics/RQ0019.md)).
- `to` may start the next line, and so may the value after it.

## The test

After `when` comes one of two things, or both, joined with `and` and `or`:

- **a pattern,** which is whatever may follow [`is`](patterns.md): `when null`, `when "a" or "b"`, `when < 1 or > 9`, `when not Saturday`;
- **a condition that starts with a dot,** which stands for the value: `when .Length > 20`, `when .StartsWith("#")`.

```rexx
title = "  A title that goes on and on  "
change title when "" or .Length > 12 to .Trim().Substring(0, 7) || "…"
say title

count = 12
change count when < 1 or > 9 to 5
say count
```

```output
A title…
5
```

A whole comparison does not go there: `change x when x = 1 to 2` is [RQ0019](../diagnostics/RQ0019.md). Write `when 1`.

## The dot

The dot works after `to` as well: `to .Trim()` is made from the value that was tested. In an argument of a call it may be a
[terse lambda](lambdas.md#terse-lambdas)'s item instead, as anywhere: the innermost one's.

```rexx
name = "bb"
names = ["a", "bb", "cc"]
change name when .Length = 2 to names.First(.Length = 1) || .Length
say name
```

```output
a2
```

The first `.Length` and the last are of `name`, and the one in `First` is of each item. For the value itself, write the variable's name:
`change n when > 3 to n + 1`.

## What can be changed

Whatever can be assigned to: a variable, a property or field, an element, and a [property the host exposes](../hosting/values.md).
The object and the index are evaluated once, before the test, as with `+=`.

```rexx
sizes = [5, 0, 7]
do i = 0 to sizes.Length - 1
	change sizes[i] when 0 to 1
end
say string.Join(" ", sizes)
```

```output
5 1 7
```

- **The variable must be there already,** and keeps its type: the new value converts to it as in an
	[assignment](variables.md#declarations-and-assignments), or is [RQ0102](../diagnostics/RQ0102.md).
- **`change` is still a name.** It is the instruction only before a name on the same line, so `change = 3` assigns a variable called `change`.
- For a word that a [`parse`](parsing.md#defaults) template doesn't find, a default is shorter: `parse arg dir or "."`.

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0019](../diagnostics/RQ0019.md) | No `when`, `then` in place of `to`, or a whole comparison after `when`. |
| [RQ0023](../diagnostics/RQ0023.md) | A target that cannot be assigned to, such as a call. |
| [RQ0025](../diagnostics/RQ0025.md) | A `when` or a second `otherwise` after the `otherwise`. |
| [RQ0100](../diagnostics/RQ0100.md) | A variable that is not there yet. |
| [RQ0102](../diagnostics/RQ0102.md) | A new value of another type, or a test that is not a `bool`. |
| [RQ0192](../diagnostics/RQ0192.md), [RQ0203](../diagnostics/RQ0203.md), [RQ0137](../diagnostics/RQ0137.md) | A constant, a `readonly` variable, or a member that is read-only. |

## See also

- [Patterns after `is`](patterns.md).
- [`select` as a value](conditions.md#select-as-a-value), for a new value that goes somewhere else.
- [Conditions: `if` and `select`](conditions.md), for doing something rather than changing a value.
- [Variables](variables.md).
