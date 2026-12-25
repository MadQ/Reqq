# Variables and constants

A variable is a name for a value that a script can change. A constant and a read-only variable are names for values that stay.

```rexx
total = 0                      -- declares total, an int
total += 5
rate as decimal = 0.5m         -- declares rate with a type
constant Limit = 10            -- known before the script runs
readonly Started = DateTime.Now    -- set once, while it runs

say total rate Limit (Started.Year > 2000)
```

```output
5 0.5 10 True
```

## Declarations and assignments

The forms:

- `name = value` assigns. The first assignment of a name declares it, with the value's type. `null` has none
	([RQ0119](../diagnostics/RQ0119.md)): write `name as Type = null`.
- `name as Type` declares a variable that starts at [the type's starting value](#starting-values).
- `name as Type = value` declares it with a value.

A variable [keeps its type](types.md#a-variable-keeps-its-type). One declaration names one variable.

```rexx
count as int
items as List of string
count = 3
count += 1
items.Add("rope")
say count items.Count
```

```output
4 1
```

- **An assignment's target** is a name, a member (`a.b`) or an indexer (`a[i]`). Anything else is
	[RQ0023](../diagnostics/RQ0023.md).
- **The compound assignments** are `+=`, `-=`, `*=`, `/=`, `%=`, `**=` and `||=`.
- **Inside an expression, `=` compares.** `same = (count = 4)` assigns a `bool` to `same`.
- **A name must be declared or assigned before it is read** ([RQ0100](../diagnostics/RQ0100.md)).
- **A name is declared once** ([RQ0104](../diagnostics/RQ0104.md)). The script is one scope, and so is each
	[procedure](procedures.md): an `if` or a `do` makes no scope of its own, so a variable assigned in one is there after it.
	Three names end with their block: one first assigned in a [lambda's block](lambdas.md#variables-around-a-lambda), the error
	a `catch` names, and the variable of a `do using`.
- **In the REPL,** a later entry may declare a name again, with another type or as something else. The new one replaces the old.
	One that was never declared changes its type [with its value](../repl/README.md#a-variables-type).
- **A procedure sees a variable of the script** only when it lists it with [`expose`](procedures.md#variables-and-expose).

### Starting values

A variable declared without a value starts as this:

| Type | Starts as |
|---|---|
| A number, `bool`, `char`, other value types | the type's default, such as `0` or `False` |
| `string` | `""` |
| A list, set, dictionary, array or other collection class | empty: a list is ready for `items.Add(1)` |
| `int?`, `string?`, `List? of int` and other types with `?` | `null` |
| Any other class, a delegate, `object`, `dynamic` | `null` |

A few details for collections:

- A collection interface starts as an obvious class: `IList of int` as a `List of int`, `IDictionary` as a `Dictionary`, `ISet` as a
	`HashSet`.
- A type with no parameterless constructor starts as its own `Empty`.
- A type that has neither, such as `IGrouping` or a LINQ result, starts as `null`, which every read of a sequence takes as empty
	([null and absence](null.md)).

```rexx
name as string
seen as ISet of int
count as int?
say "[" || name || "]" seen.Count (count is null)
```

```output
[] 0 True
```

A declaration that runs again, in a loop, sets the variable to its value again.

A dictionary whose missing keys read as a value, such as `words as Dictionary of (string, int) default 0`, is on
[its own section](collections.md#dictionaries-with-a-default).

## Constants

A constant names a value that is known before the script runs.

```rexx
constant MaxRetries = 3
constant Greeting = "hello"
constant Limit as byte = 200
constant Tau = 2 * 3.14159

say retry()

procedure retry(times as int = MaxRetries) as string
	return "try" times "of" MaxRetries
end retry
```

```output
try 3 of 3
```

The form is `constant Name [as Type] = value`.

- **The value** is made of literals, enum members, other constants, .NET's own among them (`Math.PI`, `int.MaxValue`), and operators
	and casts on them. Anything else is [RQ0191](../diagnostics/RQ0191.md), and so is joining text to a number, as in `"v" || 2`.
- **The value is required** ([RQ0042](../diagnostics/RQ0042.md)).
- **`null` needs a type:** `constant None as string = null`.
- **A use of a constant is its value,** as if the literal were written there: `small as byte = Limit` converts as
	`small as byte = 200` does.
- **A constant holds for its whole scope,** above its line too. Its value sees only the constants above it.
- **Every procedure sees the script's constants** without `expose`, and `expose` of one is
	[RQ0193](../diagnostics/RQ0193.md).
- **A constant in a procedure** is that procedure's, and one in a block lambda (`lam … do … end`) is that lambda's.
- **Nothing assigns a constant** ([RQ0192](../diagnostics/RQ0192.md)).
- **Its name is not declared again,** as a constant, a variable or a parameter ([RQ0104](../diagnostics/RQ0104.md)).
- **`constant` is a keyword only before a name and its `=` or `as`:** `constant = 1` assigns a variable named `constant`.

## Read-only variables

A read-only variable gets its value while the script runs, and keeps it.

```rexx
readonly Started = DateTime.Now
readonly Name as string = "report"
readonly Items = List of int()
Items.Add(4)

say Name Items.Count (Started.Year > 2000)
say first()

procedure first as int expose Items
	return Items[0]
end first
```

```output
report 1 True
4
```

The form is `readonly Name [as Type] = value`. The value can be any value, of the type given or of its own, and it is required
([RQ0042](../diagnostics/RQ0042.md)).

- **Only the declaration sets it** ([RQ0203](../diagnostics/RQ0203.md)). `=`, a compound assignment, a loop's variable, a `parse`
	target, a deconstruction and an `out` or `ref` argument may not, and neither may an assignment to a struct's field or property
	through it. The declaration run again, in a loop, sets it again.
- **It is shallow,** as C#'s `readonly`: the list in `Items` can change, the variable cannot.
- **It exists from its line** ([RQ0100](../diagnostics/RQ0100.md) above it), and its name is declared once
	([RQ0104](../diagnostics/RQ0104.md)).
- **A procedure sees it through [`expose`](procedures.md#variables-and-expose),** and a lambda as it sees any variable. Neither can assign it.
- **`interpret` gets it with `using`,** not `expose` ([RQ0181](../diagnostics/RQ0181.md); see [`interpret`](interpret.md)).
- **In the REPL,** it stays read-only in later entries, until one declares the name again.
- **`readonly` is a keyword only before a name and its `=` or `as`:** `readonly = 1` assigns a variable named `readonly`.

A value known before the script runs is better a [constant](#constants), which every procedure sees without `expose`.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0023](../diagnostics/RQ0023.md) | The target of an assignment is not a variable, a member or an indexer. |
| [RQ0042](../diagnostics/RQ0042.md) | A constant or a read-only variable has no value. |
| [RQ0100](../diagnostics/RQ0100.md) | A name is read before anything declares or assigns it. |
| [RQ0102](../diagnostics/RQ0102.md) | A value does not convert to the variable's type. |
| [RQ0104](../diagnostics/RQ0104.md) | A name is declared where it already exists. |
| [RQ0119](../diagnostics/RQ0119.md) | A first value of `null` gives no type. |
| [RQ0181](../diagnostics/RQ0181.md) | `interpret` exposes a variable that may not be assigned. |
| [RQ0191](../diagnostics/RQ0191.md) | A constant's value is not known before the script runs. |
| [RQ0192](../diagnostics/RQ0192.md) | A constant is assigned. |
| [RQ0193](../diagnostics/RQ0193.md) | A constant is exposed. |
| [RQ0203](../diagnostics/RQ0203.md) | A read-only variable is assigned. |

## See also

- [Types](types.md)
- [Procedures](procedures.md) and [`expose`](procedures.md#variables-and-expose)
- [A tour in ten minutes](../guide/start/tour.md)
