# Variables and constants

## Declarations and assignments

```rexx
count as int
rate as decimal = 0.5m
items as List? of string = null
count = 3
count += 1
words = Dictionary of (string, int) default 0
words["ahoy"] += 1
```

- A declaration declares one name: `name as Type [= value]`.
- Without a value, a variable starts at its type's default (`0`, `false`), a `string` as `""`, and
	a sequence empty: `items as List of int` holds an empty list, ready for `items.Add(1)`. A
	collection interface starts as its obvious class (`IList of int` as a `List of int`,
	`IDictionary` as a `Dictionary`, `ISet` as a `HashSet`), and a type with no parameterless
	constructor as its own `Empty`. One that has neither (`IGrouping`, a LINQ result) starts as
	null, which every read of a sequence takes as empty. A type that may be null starts as null:
	`items as List? of int`.
- **`Dictionary of (K, V) default v`** makes a dictionary whose missing keys read as `v`, as a
	Rexx stem's default does: `words["nope"]` is `0` above, where a plain dictionary throws
	`KeyNotFoundException`. Reading a missing key does not add it; writing it does. A declaration
	says the same, and starts empty: `words as Dictionary of (string, int) default 0`. The
	dictionary is a `Reqq.Runtime.DefaultDictionary`, which derives from `Dictionary`: seen as a
	plain `Dictionary` (a variable of that type, or .NET code), it has C#'s indexer. `default`
	takes one operand, as a unary operator does: write `default (limit + 1)` for more. It follows
	a dictionary type with no `?` ([RQ0182](../diagnostics/RQ0182.md)), and a declaration with
	`default` takes no value ([RQ0183](../diagnostics/RQ0183.md)).
- An assignment's target is a name, a member (`a.b`) or an indexer (`a[i]`); anything else is
	[RQ0023](../diagnostics/RQ0023.md). Inside an expression, `=` compares.

## Constants

```rexx
constant MaxRetries = 3
constant Greeting = "hello"
constant Limit as byte = 200
constant Tau = 2 * 3.14159

say retry()            -- try 3 of 3

procedure retry(times as int = MaxRetries) as string
	return "try" times "of" MaxRetries
end retry
```

- `constant Name [as Type] = value` names a value known when the script compiles: literals, enum
	members, other constants, and operators and casts on them. Anything else is
	[RQ0191](../diagnostics/RQ0191.md); the value is required ([RQ0042](../diagnostics/RQ0042.md)).
	`null` needs a type: `constant None as string = null`.
- A use of a constant is its value, as if the literal were written there: `small as byte = Limit`
	converts as `small as byte = 200` does.
- A constant holds for its whole scope, above its line too. Its value sees only the constants
	above it.
- Every procedure sees the script's constants without `expose`, which is
	[RQ0193](../diagnostics/RQ0193.md) for a constant. A constant in a procedure is that
	procedure's, and one in a block lambda (`lam … do … end`) that lambda's.
- Nothing assigns a constant ([RQ0192](../diagnostics/RQ0192.md)), and its name is not declared
	again, as a constant, a variable or a parameter ([RQ0104](../diagnostics/RQ0104.md)).
- `constant` is a keyword only before a name and its `=` or `as`: `constant = 1` assigns a variable
	named `constant`.

## Read-only variables

```rexx
readonly Started = DateTime.Now
readonly Name as string = "report"
readonly Items = List of int()
Items.Add(4)

say Name Items.Count (Started.Year > 2000)    -- report 1 True
say first()                                    -- 4

procedure first as int expose Items
	return Items[0]
end first
```

- `readonly Name [as Type] = value` declares a variable that only this clause sets: any value,
	known only when the script runs, of the type given or the value's own. The value is required
	([RQ0042](../diagnostics/RQ0042.md)).
- Nothing else assigns it ([RQ0203](../diagnostics/RQ0203.md)): not `=`, a compound assignment, a
	loop's variable, a `parse` target, a deconstruction, an `out` or `ref` argument, or a struct's
	field or property through it. The clause run again, in a loop, sets it again.
- It is shallow, as C#'s `readonly`: the list in `Items` can change, the variable cannot.
- Otherwise it is a variable: it exists from its line ([RQ0100](../diagnostics/RQ0100.md) above
	it), its name is declared once ([RQ0104](../diagnostics/RQ0104.md)), a procedure sees it through
	`expose` and a lambda as it sees any variable, both read-only. An `interpret` gives it to its code
	with `using`, not `expose` ([RQ0181](../diagnostics/RQ0181.md)). A REPL entry's stays read-only in
	later entries, until one declares the name again.
- A value known when the script compiles is better a [constant](#constants), which every procedure
	sees without `expose`.
- `readonly` is a keyword only before a name and its `=` or `as`: `readonly = 1` assigns a variable
	named `readonly`.
