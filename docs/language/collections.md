# Arrays, lists and dictionaries

## Array types

- **An array type** is `array of T`: `array of byte`, `array of array of int`, `array? of int`.
	Calling it with a length makes one: `array of int(5)`. `array 2d of int` has two dimensions, up to
	`32d`: `array 2d of int(3, 4)` takes a length for each, and `grid[1, 2]` an index for each. It is
	C#'s `int[,]`, and `array? 2d of int` a nullable one. `array` means this only before `of` or
	such a number.

## Literals

- **An array literal** is its elements in brackets: `[2, 3, 5]` is an `array of int`, of the type
	every element converts to (`[1, 2.5]` is an `array of double`). A declared array type gives it
	its own element type, element by element: `wide as array of long = [1, 2]`,
	`parts as array of string = []`. Other collection types take one too, as C# makes a
	collection expression of them: `names as List of string = ["a", "b"]`,
	`seen as HashSet of int = [1, 2]`, `IList of T`, `IEnumerable of T`, `ImmutableArray of T`,
	`FrozenSet of T`. A `dynamic` element makes an `array of dynamic`. A `[` glued to a term indexes it; after a blank it starts a literal
	([concatenation](expressions.md#concatenation)). RQ0188 and RQ0189 say when a literal has no type.
- **A spread**, `..xs` in a literal, stands for every item of `xs`, which is anything `do over` takes;
	a null one gives nothing. Each item converts as an element does: `[..xs, 4]`, `[0, ..xs, ..ys]`.
- **A dictionary literal** has a `key: value` for each entry: `["Ann": 41, "Bob": 7]` is a
	`Dictionary of (string, int)`, of the keys' and the values' common types. A declared dictionary
	type gives its own: `SortedDictionary`, `IReadOnlyDictionary`, `FrozenDictionary` and the like, and
	`[]` is an empty one there. A key is an expression, so `[name: 1]` uses the variable `name`. The
	last entry of a key wins, and `..` takes in another dictionary: `[..defaults, "x": 1]`. Anything
	else in one is [RQ0206](../diagnostics/RQ0206.md).

```rexx
pairs as List of (int, int)
cells = array of (int, int)(3)
names as array of string = "a b".Split(' ')
primes = [2, 3, 5, 7]
wide as array of long = [1, 2]
letters as List of string = ["a", "b"]
say primes.Length wide[1] ([5, 6][0]) letters.Count

more = [0, ..primes, ..wide]
defaults = ["width": 80, "height": 25]
size = [..defaults, "width": 132]
say more.Length size["width"] size["height"]

grid = array 2d of int(3, 4)
grid[1, 2] = 7
say grid.Length grid[1, 2]
```
