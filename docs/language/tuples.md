# Tuples

## Tuple types

- **A tuple type** is its element types in parentheses: `pair as (int, string)`. After `of`, a
	parenthesized list counts against the type's parameters: `Dictionary of (string, int)` gives
	both of `Dictionary`'s, and `List of (int, int)` is a list of pairs, since `List` takes one.
	`List of ((int, int))` is always a tuple. The rule goes by simple names; after a qualified one
	(`System.Collections.Generic.List`), write the double parentheses. A generic method's type
	arguments count the same way: `Enumerable.Empty of (int, int)()`. One type in parentheses only
	groups it: `(int)` is an `int`.

## Tuple values

- **A tuple value** is its elements in parentheses: `(1, "a")` is an `(int, string)`, whose
	elements are `Item1`, `Item2`, …. It converts to another tuple type element by element, so
	`wide as (long, string) = (1, "a")` takes it, and so does a variable of a tuple type. A nullable
	tuple, `(int, int)?`, converts to another nullable one, a null staying null. `=` and
	`<>` compare two tuples of as many elements element by element; of nullable ones, two nulls are
	equal, and a null equals no tuple. Parentheses around one expression only group it.
	Elements can have names: `(x as int, y as int)` in a type, `(x: 1, y: 2)` in a value, and a
	variable or member names the element it gives after itself. A name reads like a member, `p.x`.
	An element of `null` is RQ0119: pass a variable that has a type, `none as int? = null`. A
	`dynamic` element reads as `dynamic`: `(d, 1)` is a `(dynamic, int)`, whose first element's
	members are looked up when the line runs.
- **Names and `dynamic` after `of`** come back with the elements: those of a
	`List of (x as int, y as int)` have an `x` and a `y`, in a loop, in a lambda and in what a
	generic method makes of them, and those of a `List of dynamic` are `dynamic`. The type itself is
	.NET's `List of (int, int)` or `List of object`, and either is assigned to the other.

```rexx
points as List of (x as int, y as int) = [(1, 2), (5, 6)]
do p over points
	say p.x + p.y
end
say points.Where(lam q to q.x > 1).First().y
mixed as List of dynamic = ["ahoy", 41]
say mixed[0].Length mixed[1] + 1
```

## Tuples as keys

- **`grid[x, y]` on a tuple key** is `grid[(x, y)]`: where no indexer takes the arguments as
	written and some take a single tuple of that many elements, the arguments are made into one,
	and overload resolution chooses among those indexers as it would for `grid[(x, y)]`.
	It is Rexx's stem `grid.x.y`, and with `default` the cells never written read as the default.

```rexx
grid = Dictionary of ((int, int), char) default '.'
grid[1, 2] = '#'
say grid[1, 2] grid[2, 1] grid[(1, 2)]
```

## Deconstruction

- **Deconstruction** gives each element of a tuple to a target of its own: `(n, s) = pair`. A new
	name takes its element's type, `name as Type` declares one of that type (the element converts
	to it implicitly; RQ0194 elsewhere in parentheses), an existing variable, member or element is
	assigned as `=` assigns it, and `.` throws an element away. Targets nest, `(a, (b, c)) = …`. The right side is
	evaluated whole before any target is assigned, so `(x, y) = (y, x)` swaps. A value that is not
	a tuple is taken apart by its type's own `Deconstruct` method (`KeyValuePair`, `DateOnly`), and
	a `dynamic` value when the line runs, giving `dynamic` names. Each target needs its element:
	RQ0184 for a tuple with another number of elements, RQ0185 for a value that cannot be taken
	apart.
- **`do (key, value) over items`** takes each item apart at the top of each pass.

```rexx
(n, s) = (1, "a")
(n, .) = (2, "b")
(big as long, label as string) = (3, null)
counts = Dictionary of (string, int)()
counts["a"] = 1
do (key, value) over counts
	say key value n s
end
```
