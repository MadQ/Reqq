# Arrays, lists and dictionaries

Arrays, lists and dictionaries hold several values. They are .NET's own, so they have .NET's members, and LINQ works on them.

```rexx
primes = [2, 3, 5]                  -- an array
names = List of string()            -- a list, which can grow
names.Add("Ada")
ages = ["Ann": 41, "Bob": 7]        -- a dictionary

say primes[0] primes.Length names.Count ages["Bob"]
say primes.Sum()
```

```output
2 3 1 7
10
```

## Array types

An array type is `array of T`: `array of byte`, `array of array of int`, or `array? of int`, which may be `null`. Calling it with a
length makes one, filled with the type's default, which is `null` for a string. Indexes start at 0.

```rexx
squares = array of int(4)
do i = 0 to 3
	squares[i] = i * i
end
say squares.Length squares[3]

rows as array of array of int = array of array of int(2)
rows[0] = array of int(3)
say rows.Length rows[0].Length (rows[1] is null)
```

```output
4 9
2 3 True
```

- **An array's length is fixed.** It has no `Add`; use a `List of T` for that.
- **An index out of range** raises `IndexOutOfRangeException`.
- **`array` means an array type only before `of`** or a [number of dimensions](#arrays-with-several-dimensions). Elsewhere it is
	an ordinary name.

## Literals

An array literal is its elements in brackets. `[2, 3, 5]` is an `array of int`.

```rexx
names as array of string = "a b".Split(' ')
wide as array of long = [1, 2]
mixed = [1, 2.5]
letters as List of string = ["a", "b"]
seen as HashSet of int = [1, 2, 2]

say names.Length wide[1] (mixed is array of double) letters.Count seen.Count
say ([5, 6][0])
```

```output
2 2 True 2 2
5
```

- **Its type** is an array of the type every element converts to, so `[1, 2.5]` is an `array of double`. Elements with no such type
	are [RQ0188](../diagnostics/RQ0188.md).
- **A `dynamic` element** makes it an `array of dynamic`.
- **`[]` and `[null]` have no type of their own** ([RQ0189](../diagnostics/RQ0189.md)). Declare one:
	`parts as array of string = []`.
- **A declared array type** gives the literal its element type, element by element, as in `wide` above.
- **A comma may follow the last element,** and a literal may span lines.
- **A `[` glued to a term indexes it.** After a blank it starts a literal, which is then
	[concatenated](expressions.md#concatenation) to the term. Where the term is an array, a list, a dictionary or a `dynamic` value,
	which a script would index, that is a warning ([RQ0205](../diagnostics/RQ0205.md)).

A literal also makes other collections, where the type is declared, as a C# collection expression does:

| Declared type | What you get |
|---|---|
| `List of T`, `HashSet of T` and other classes with `Add` | the class, given each element |
| `IList of T`, `ICollection of T` | a `List of T` |
| `IEnumerable of T`, `IReadOnlyList of T`, `IReadOnlyCollection of T` | an array |
| `ImmutableArray of T`, `FrozenSet of T` and the like | the type |

Only a literal becomes another collection: a variable that holds an array stays an array ([RQ0102](../diagnostics/RQ0102.md)). So
is a literal for a type that none of these fits, such as `ISet of T`, or `LinkedList of T`, which has no `Add`. Where a call could take either an
`array of T` or a `List of T`, a literal is ambiguous ([RQ0131](../diagnostics/RQ0131.md)): pass a
variable declared with the type you mean.

The immutable and frozen types need a grant. At a console `reqq` asks, and `a` allows it for the script from then on; you can also
[turn the sandbox off](command.md#no-sandbox). Read a `FrozenDictionary` with `TryGetValue(key) default value`, as it cannot be
indexed ([RQ0030](../diagnostics/RQ0030.md)).

## Spreads

`..xs` in a literal stands for every item of `xs`.

```rexx
primes = [2, 3, 5]
more = [0, ..primes, 7]
none as array? of int = null
say String.Join(" ", more) ([..none].Length)
```

```output
0 2 3 5 7 0
```

- `xs` is anything [`do over`](do.md) takes. A `null` one gives nothing.
- Each item converts as an element does.
- Elements and spreads run in the order written.

## Dictionaries

A dictionary literal has a `key: value` for each entry. `["Ann": 41, "Bob": 7]` is a `Dictionary of (string, int)`, of the types
that all the keys and all the values convert to.

```rexx
defaults = ["width": 80, "height": 25]
size = [..defaults, "width": 132]
size["depth"] = 8

do (key, value) over size
	say key value
end
```

```output
width 132
height 25
depth 8
```

- **A key is an expression,** so `[name: 1]` uses the value of the variable `name`.
- **The last entry of a key wins.**
- **`..` takes in another dictionary.** A literal of spreads alone is an array of the pairs unless its type is declared:
	`copy as Dictionary of (string, int) = [..defaults]`.
- **Every element must give entries:** `key: value`, a `KeyValuePair`, or `..` before a dictionary or a collection of them.
	Anything else is [RQ0206](../diagnostics/RQ0206.md).
- **A declared dictionary type** gives its own types: `SortedDictionary`, `IReadOnlyDictionary`, `FrozenDictionary` and the like.
	`[]` is an empty one there.
- **Reading a key that is not there** raises `KeyNotFoundException`. Ask with `ContainsKey`, or give the dictionary a default.

`do (key, value)` takes each entry apart, which is [deconstruction](tuples.md#deconstruction).

## Dictionaries with a default

`Dictionary of (K, V) default v` makes a dictionary whose missing keys read as `v`, as a Rexx stem's default does.

```rexx
words = Dictionary of (string, int) default 0
words["ahoy"] += 1
words["ahoy"] += 1
say words["ahoy"] words["nope"] words.Count

seen as Dictionary of (string, bool) default false
say seen["x"] seen.Count
```

```output
2 0 1
False 0
```

- **Reading a missing key does not add it.** Writing it does.
- **A declaration says the same,** and starts empty: `seen` above.
- **The value is worked out once,** when the dictionary is made. Every missing key reads as that one value, so an object given as
	the default, such as a list, is shared by all of them.
- **`default` takes one operand,** as a unary operator does: write `default (limit + 1)` for more. After a value it is
	[the operator](expressions.md#default) that takes the place of null, with the whole expression on its right.
- **It follows `Dictionary of (K, V)` alone:** not another dictionary type, nor one with a `?` ([RQ0182](../diagnostics/RQ0182.md)).
- **A declaration with `default` takes no value** ([RQ0183](../diagnostics/RQ0183.md)).
- **The dictionary is a `Reqq.Runtime.DefaultDictionary`,** which derives from `Dictionary`. Seen as a plain `Dictionary`, by a
	variable of that type or by .NET code, it has C#'s indexer, and a missing key raises `KeyNotFoundException` there.

For a key of two values, such as a cell of a grid, see [tuples as keys](tuples.md#tuples-as-keys).

## Arrays with several dimensions

`array 2d of T` is C#'s `T[,]`, with up to `32d`. A length is given for each dimension, and an index for each.

```rexx
grid = array 2d of int(3, 4)
grid[1, 2] = 7
say grid.Length grid[1, 2] grid.GetLength(0) grid.GetLength(1)
```

```output
12 7 3 4
```

- `array 1d of T` is `array of T`.
- `array? 2d of int` is one that may be `null`, and a declared one starts with no elements.
- `do over` walks it row by row.
- No literal makes one: `[[1, 2], [3, 4]]` is an array of arrays.
- A number that is no number of dimensions, such as `array 2 of int`, is [RQ0207](../diagnostics/RQ0207.md).

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0102](../diagnostics/RQ0102.md) | A literal or value does not convert to the declared type. |
| [RQ0131](../diagnostics/RQ0131.md) | A literal fits an array and a list equally well. |
| [RQ0182](../diagnostics/RQ0182.md) | `default` follows something other than `Dictionary of (K, V)`. |
| [RQ0183](../diagnostics/RQ0183.md) | A declaration with `default` also gives a value. |
| [RQ0188](../diagnostics/RQ0188.md) | A literal's elements, keys or values have no common type. |
| [RQ0189](../diagnostics/RQ0189.md) | A literal has no element with a type. |
| [RQ0205](../diagnostics/RQ0205.md) | A warning: a blank before `[` after a value that can be indexed. |
| [RQ0206](../diagnostics/RQ0206.md) | An element of a dictionary literal is no entry. |
| [RQ0207](../diagnostics/RQ0207.md) | A number before `of` is no number of dimensions. |

## See also

- [Tuples](tuples.md)
- [Loops: `do`](do.md)
- [Null and absence](null.md)
- [Find the largest files](../guide/tutorials/largest-files.md)
