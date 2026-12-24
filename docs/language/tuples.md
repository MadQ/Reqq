# Tuples

A tuple is a few values kept together, each of which can have its own type. It is C#'s tuple.

```rexx
pair = (name: "Ada", age: 36)
say pair.name pair.age
(who, years) = pair
say who years
say pair
```

```output
Ada 36
Ada 36
(Ada, 36)
```

## Tuple types

A tuple type is its element types in parentheses: `pair as (int, string)`.

After `of`, a parenthesized list is counted against the type's parameters:

- `Dictionary of (string, int)` gives both of `Dictionary`'s.
- `List of (int, int)` is a list of pairs, since `List` takes one.
- `List of ((int, int))` is always a list of tuples.

This goes by simple names, and `List.Enumerator of (int, int)` counts as `List` does. After a full name, such as `System.Collections.Generic.List`, write the double parentheses. A generic
method's type arguments count the same way: `Enumerable.Empty of (int, int)()`.

One type in parentheses only groups it: `(int)` is an `int`.

## Tuple values

A tuple value is its elements in parentheses: `(1, "a")` is an `(int, string)`. Its elements are `Item1`, `Item2` and so on.
Parentheses around one expression only group it.

```rexx
point = (3, 4)
point.Item1 = 10
say point.Item1 point.Item2
wide as (long, string) = (1, "a")
say wide ((1, 2) = (1, 2))
```

```output
10 4
(1, a) True
```

- **Elements can have names:** `(x as int, y as int)` in a type, `(x: 1, y: 2)` in a value. A variable or member used as an element
	names it after itself, unless the name cannot be used: `(n, n)` has only `Item1` and `Item2`. A name reads and writes like a
	member, `p.x`.
- **In the REPL,** a variable without a declared type is `dynamic`, and its tuple has only `Item1`, `Item2` and so on
	([RQ1005](../diagnostics/RQ1005.md)). Declare it to keep the names: `p as (x as int, y as int) = (1, 2)`.
- **Some names cannot be used** ([RQ0186](../diagnostics/RQ0186.md)): another element's name, `ItemN` for another position, the name
	of a member every tuple has, such as `ToString`, a name on a single value or type in parentheses, or one in a list after `of`
	that is not a tuple, as in `Dictionary of (k as int, v as int)`.
- **A tuple converts to another tuple type** element by element, a variable as well as a value. A nullable tuple, `(int, int)?`,
	converts to another nullable one, and a `null` stays `null`.
- **`=` and `<>` compare element by element,** for two tuples of as many elements. Of nullable ones, two `null`s are equal, and a
	`null` equals no tuple. Tuples have no `<` ([RQ0105](../diagnostics/RQ0105.md)).
- **An element of `null` has no type** ([RQ0119](../diagnostics/RQ0119.md)). Pass a variable that has one: `none as int? = null`.
- **A `dynamic` element reads as `dynamic`:** `(d, 1)` is a `(dynamic, int)`, whose first element's members are looked up when the
	line runs.

### Names and `dynamic` after `of`

Names and `dynamic` written after `of` come back with the elements. Those of a `List of (x as int, y as int)` have an `x` and a `y`,
in a loop, in a lambda and in what a generic method makes of them. Those of a `List of dynamic` are `dynamic`.

The type itself is .NET's `List of (int, int)` or `List of object`, and either is assigned to the other.

```rexx
points as List of (x as int, y as int) = [(1, 2), (5, 6)]
do p over points
	say p.x + p.y
end
say points.Where(lam q to q.x > 1).First().y
mixed as List of dynamic = ["ahoy", 41]
say mixed[0].Length mixed[1] + 1
```

```output
3
11
6
4 42
```

## Tuples as keys

A tuple can be a dictionary's key. Where no indexer takes the arguments as written and one takes a single tuple of that many
elements, `grid[x, y]` is `grid[(x, y)]`. It is Rexx's stem `grid.x.y`, and with a
[default](collections.md#dictionaries-with-a-default) the cells never written read as the default.

```rexx
grid = Dictionary of ((int, int), char) default '.'
grid[1, 2] = '#'
say grid[1, 2] grid[2, 1] grid[(1, 2)]
```

```output
# . #
```

## Deconstruction

Deconstruction gives each element of a tuple to a target of its own.

```rexx
(n, s) = (1, "a")
(n, .) = (2, "b")
(big as long, label as string) = (3, null)
(a, (b, c)) = (1, (2, 3))
x = 1
y = 2
(x, y) = (y, x)
say n s big "[" || label || "]" a b c x y
```

```output
2 a 3 [] 1 2 3 2 1
```

- **A new name** takes its element's type.
- **`name as Type`** declares a variable of that type. The element converts to it implicitly. Elsewhere in parentheses, it is
	[RQ0194](../diagnostics/RQ0194.md).
- **An existing variable, member or element** is assigned as `=` assigns it.
- **`.` throws an element away.** Outside a deconstruction's targets it is [RQ0187](../diagnostics/RQ0187.md).
- **Targets nest:** `(a, (b, c)) = …`.
- **The right side is worked out whole** before any target is assigned, so `(x, y) = (y, x)` swaps.
- **Every element needs a target** ([RQ0184](../diagnostics/RQ0184.md)).
- **Other values** are taken apart by their type's own `Deconstruct` method, as `KeyValuePair` and `DateOnly` are. A value that has
	neither is [RQ0185](../diagnostics/RQ0185.md).
- **A `dynamic` value** is taken apart when the line runs, giving `dynamic` names
	([RQ1011](../diagnostics/RQ1011.md) where it cannot be).

`do (key, value) over items` takes each item apart at the top of each pass. Such a loop has no control variable, so give it a label
to name it in `leave` or `iterate`.

```rexx
pairs = [(1, "one"), (2, "two"), (3, "three")]
all: do (number, name) over pairs
	if number = 2 then iterate all
	say number name
end
```

```output
1 one
3 three
```

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0105](../diagnostics/RQ0105.md) | Two tuples of different sizes are compared, or ordered with `<`. |
| [RQ0119](../diagnostics/RQ0119.md) | An element of a tuple value is `null`. |
| [RQ0184](../diagnostics/RQ0184.md) | A deconstruction has more or fewer targets than the tuple has elements. |
| [RQ0185](../diagnostics/RQ0185.md) | A value cannot be taken apart. |
| [RQ0186](../diagnostics/RQ0186.md) | A name cannot name that element. |
| [RQ0187](../diagnostics/RQ0187.md) | `.` stands outside a deconstruction's targets. |
| [RQ0194](../diagnostics/RQ0194.md) | `name as Type` stands outside a deconstruction's targets. |
| [RQ1011](../diagnostics/RQ1011.md) | A `dynamic` value cannot be taken apart. |

## See also

- [Types](types.md)
- [Arrays, lists and dictionaries](collections.md)
- [Loops: `do`](do.md)
- [Parsing text](parsing.md)
