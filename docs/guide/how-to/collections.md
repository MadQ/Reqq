# Collections

How to keep several values together, and find, sort and count them. The collections are .NET's arrays, lists and dictionaries, and
LINQ, .NET's methods for querying them, works on all of them. None of this needs a grant.

## Make a list

A literal in brackets is an array. `List of T` is a list, which can grow.

```rexx
primes = [2, 3, 5]                  -- an array: its length is fixed
names = List of string()            -- an empty list, which can grow
colors as List of string = ["red", "green"]
say primes.Length names.Count colors.Count
say colors
say string.Join(", ", colors)
```

```output
3 0 2
System.Collections.Generic.List`1[System.String]
red, green
```

`say` shows a list's type, not its items. Join them to write them out. The [reference](../../language/collections.md) has the
other kinds of collection.

## Add and remove items

```rexx
list as List of string = ["ant", "bee", "cow", "bee", "dog"]
list.Add("eel")
list.AddRange(["fox", "gnu"])
list.Insert(0, "yak")
say string.Join(" ", list)

say list.Remove("bee") list.Remove("emu")
list.RemoveAt(0)
removed = list.RemoveAll(.StartsWith('g'))
say string.Join(" ", list) "|" removed "removed"
```

```output
yak ant bee cow bee dog eel fox gnu
True False
ant cow bee dog eel fox | 1 removed
```

- `Remove` takes out the first item that equals the value, and says whether there was one.
- `.StartsWith('g')` is a [terse lambda](../../language/lambdas.md#terse-lambdas): the test is on each item's `StartsWith`.
- An array has no `Add` or `Remove`. Use a list.
- Adding to or removing from a list inside `do over` that same list is an `InvalidOperationException`. Use `RemoveAll`.

## Get the last item or a part of a list

Indexes count from 0. `Take` and `Skip` give a part.

```rexx
days = ["Mon", "Tue", "Wed", "Thu", "Fri"]
say days.Last() days[days.Length - 1]
say string.Join(" ", days.Take(2))
say string.Join(" ", days.Skip(3))
say string.Join(" ", days.Skip(1).Take(3))
say string.Join(" ", days.TakeLast(2))
```

```output
Fri Fri
Mon Tue
Thu Fri
Tue Wed Thu
Thu Fri
```

- There is no `days[^1]` or `days[1..3]`.
- `Take` and `Skip` give what there is, also when you ask for more. `Last()` on an empty list is an `InvalidOperationException`,
	where `LastOrDefault()` gives the type's default.

## Loop with an index

Count with `do i`, or let `Index()` give each item with its place.

```rexx
tasks = ["wash", "cook", "sleep"]
do i = 0 to tasks.Length - 1
	say i + 1 || "." tasks[i]
end

do (i, task) over tasks.Index()
	say i task
end
```

```output
1. wash
2. cook
3. sleep
0 wash
1 cook
2 sleep
```

## Look up a value in a dictionary

A dictionary literal has a `key: value` for each entry. Reading a key that isn't there with `[…]` is a `KeyNotFoundException`, so
ask with `TryGetValue` and `otherwise`, or make a dictionary whose missing keys read as a value.

```rexx
ages = ["Ann": 41, "Bob": 7]
ages["Cy"] = 30
say ages["Ann"] ages.Count ages.ContainsKey("Dan")

say ages.TryGetValue("Dan") otherwise -1
say ages.GetValueOrDefault("Bob") ages.GetValueOrDefault("Dan")

hits = Dictionary of (string, int) default 0
do word over "a b a c a".Split(' ')
	hits[word] += 1
end
say hits["a"] hits["zebra"]

ages.Remove("Bob")
do (name, age) over ages
	say name "is" age
end
```

```output
41 3 False
-1
7 0
3 0
Ann is 41
Cy is 30
```

- `do over` a dictionary has no order you can rely on: after a removal, a new entry may come first. Sort it where the order matters:
	`ages.OrderBy(.Key)`.
- `TryGetValue(key) otherwise value` gives your value. `GetValueOrDefault` gives the type's own default, `0` here.
- `default 0` is for counting and adding up. Reading a missing key does not add it
	([dictionaries with a default](../../language/collections.md#dictionaries-with-a-default)).

## Filter a list

`Where` keeps the items that pass a test.

```rexx
files = [(name: "a.log", size: 120), (name: "b.txt", size: 8), (name: "c.log", size: 3)]
logs = files.Where(.name.EndsWith(".log"))
do f over logs
	say f.name f.size
end
say logs.Count() files.Count(.size < 10)
```

```output
a.log 120
c.log 3
2 2
```

In `.name.EndsWith(".log")`, the leading dot means a member of the item.

## Change each item

`Select` makes new values from the old ones. To change a list in place, assign by index.

```rexx
prices = [10, 25, 40]
doubled = prices.Select(lam p to p * 2)
labels = prices.Select(lam (p, i) to $"item {i + 1}: {p}")
say string.Join(" ", doubled)
do label over labels
	say label
end

stock as List of int = [5, 0, 7]
do i = 0 to stock.Count - 1
	stock[i] += 1
end
say string.Join(" ", stock)
```

```output
20 50 80
item 1: 10
item 2: 25
item 3: 40
6 1 8
```

`lam p to …` is a [lambda](../../language/lambdas.md). With two parameters, `Select` also passes the index.

## Sort

`OrderBy` and `OrderByDescending` sort by a key, and `ThenBy` and `ThenByDescending` settle ties. `Order` sorts plain values.

```rexx
people = [
	(name: "Cy", team: "blue", score: 70),
	(name: "Ann", team: "red", score: 90),
	(name: "Bob", team: "blue", score: 90),
	(name: "Dee", team: "red", score: 70),
]
do p over people.OrderByDescending(.score).ThenBy(.name)
	say p.score p.name
end

say
say string.Join(" ", people.OrderBy(.team).ThenByDescending(.score).Select(.name))
say string.Join(" ", ["b", "C", "a"].Order(StringComparer.Ordinal))
say string.Join(" ", ["b", "C", "a"].OrderDescending(StringComparer.OrdinalIgnoreCase))
```

```output
90 Ann
90 Bob
70 Cy
70 Dee

Bob Cy Ann Dee
C a b
C b a
```

- These give a new sequence and leave the list as it was. A list's own `Sort()` sorts it in place.
- Text is sorted by the rules of the culture, so `a` comes before `B`. `StringComparer.Ordinal` sorts by character codes, the
	same everywhere.

## Find the first, or ask whether any or all match

```rexx
sizes = [3, 12, 7]
say sizes.First() sizes.First(lam n to n > 5)
say sizes.FirstOrDefault(lam n to n > 50)
say sizes.Any(lam n to n > 10) sizes.All(lam n to n > 10) sizes.Contains(7)

none = sizes.Where(lam n to n > 50)
if none.Any() then say none.First()
else say "nothing that big"
```

```output
3 12
0
True False True
nothing that big
```

- `First` with nothing to give is an `InvalidOperationException`. `FirstOrDefault` gives the type's default, `0` here.
- `Any` stops at the first match, so use it rather than `Count() > 0`.

## Add up, average and find the largest

```rexx
orders = [(item: "tea", price: 3.50m, count: 4), (item: "jam", price: 6m, count: 1)]
say orders.Sum(.price * .count)
say orders.Average(.price)
say orders.Max(.price) orders.MinBy(.price).item

scores = [7, 8, 8]
say scores.Sum() scores.Average()
```

```output
20.00
4.75
6 tea
23 7.666666666666667
```

`Sum` of nothing is 0. `Average`, `Max` and `MinBy` of an empty list of numbers or of tuples are an `InvalidOperationException`,
so ask `Any()` first. `m` makes a [`decimal`](../../language/numbers.md), for money.

## Remove duplicates

```rexx
visits = ["ann", "bob", "ann", "Bob"]
say string.Join(" ", visits.Distinct())
say string.Join(" ", visits.Distinct(StringComparer.OrdinalIgnoreCase))

mail = [(to: "ann", text: "hi"), (to: "bob", text: "yo"), (to: "ann", text: "again")]
do m over mail.DistinctBy(.to)
	say m.to m.text
end
```

```output
ann bob Bob
ann bob
ann hi
bob yo
```

`Distinct` compares whole items. `DistinctBy` compares one thing about them, and keeps the first of each.

## Join two lists

`..` in a literal puts all of one list into another. `Union`, `Intersect` and `Except` treat them as sets, so each
value comes out once. To match items by a key, look each up in a dictionary.

```rexx
front = ["ann", "bob"]
back = ["bob", "cy"]
say string.Join(" ", [..front, ..back])
say string.Join(" ", front.Union(back))
say string.Join(" ", front.Intersect(back))
say string.Join(" ", front.Except(back))

phones = ["ann": "555-1", "cy": "555-3"]
do name over back
	say name (phones.TryGetValue(name) otherwise "no number")
end
```

```output
ann bob bob cy
ann bob cy
bob
ann
bob no number
cy 555-3
```

## Group and count

`GroupBy` gives a group for each key, with the items in it. When you want only how many, use `CountBy`.

```rexx
pets = [(name: "Rex", kind: "dog"), (name: "Tom", kind: "cat"), (name: "Fido", kind: "dog")]
do g over pets.GroupBy(.kind)
	say g.Key || ":" g.Count() || "," string.Join(" and ", g.Select(.name))
end

say
words = "to be or not to be".Split(' ')
do (word, count) over words.CountBy(lam w to w).OrderByDescending(.Value)
	say word count
end
```

```output
dog: 2, Rex and Fido
cat: 1, Tom

to 2
be 2
or 1
not 1
```

## Keep a table of rows

A list of [tuples](../../language/tuples.md) with names makes a small table.

```rexx
stock as List of (name as string, count as int) = []
stock.Add(("nails", 200))
stock.Add((name: "saws", count: 3))

do row over stock
	say row.name.PadRight(6) || $"{row.count,5}"
end

do i = 0 to stock.Count - 1
	row = stock[i]
	if row.name = "saws" then stock[i] = (row.name, row.count + 1)
end
do (name, count) over stock.Where(.count < 10)
	say "low:" name count
end
```

```output
nails   200
saws      3
low: saws 4
```

A tuple read from a list is a copy, so `stock[i].count = 4` does not compile
([RQ0138](../../diagnostics/RQ0138.md)). Put a new tuple in its place.

## Decide when to use `ToArray`

A LINQ query is lazy: it runs each time you use it, on the list as it is then. Mostly that is what you want.

```rexx
numbers as List of int = [1, 2]
big = numbers.Where(lam n to n > 1)
numbers.Add(3)
say string.Join(" ", big)

kept = numbers.Where(lam n to n > 1).ToArray() -- fixed now, before the list changes
numbers.Add(4)
say string.Join(" ", kept)
```

```output
2 3
2 3
```

`ToArray` runs the query once and keeps the result. Use it when the result is used several times and is costly to work out again,
when it must be fixed or started now, or when you need an index or an API asks for an array. Otherwise leave the query as it is.
Use `ToList` when you need a list to add to.

## Not covered here

- Every form of an array, list and dictionary: [arrays, lists and dictionaries](../../language/collections.md).
- A dictionary keyed by two values: [tuples as keys](../../language/tuples.md#tuples-as-keys).
- What a `null` collection does: [null and absence](../../language/null.md).
- Splitting text into values: [Text](text.md). Reading lines from files: [Files](files.md).
