# Lambdas

A lambda is a procedure with no name, written where it is used: in an argument, such as a test for `Where`, or in a variable.

```rexx
numbers = [1, 2, 3, 4]
even = numbers.Where(lam n to n % 2 = 0)
say string.Join(" ", even)
```

```output
2 4
```

## Forms

| Form | Meaning |
|---|---|
| `lam x to expression` | one parameter; the expression is the result |
| `lam (x, y) to expression` | several parameters |
| `lam () to expression` | none |
| `lam (x as int) to expression` | a parameter with its type |
| `lam x do … end` | a block of clauses, which `return`s the result |
| `lam async …` | [an asynchronous lambda](#lam-async) |
| `.name` in an argument | [a terse lambda](#terse-lambdas) |

```rexx
xs as List of int = [1, 2, 3]
squares = xs.Select(lam x to x * x)
shifted = xs.Select(lam (x, index) to x + index)
say string.Join(" ", squares)
say string.Join(" ", shifted)

logIt = lam (message as string) do
	say "log:" message
end
logIt("start")

xs.ForEach(lam x do
	say x
end)
```

```output
1 4 9
1 3 5
log: start
1
2
3
```

After `to` comes an expression, not an instruction: for `say`, write a block. Where the delegate returns nothing, the expression
must be a call ([RQ0152](../diagnostics/RQ0152.md)). A block that returns a value has to do so on every way through it
([RQ0124](../diagnostics/RQ0124.md)).

A block lambda inside brackets still ends its clauses at the ends of lines, though brackets otherwise keep a clause open.

## Parameter types

A lambda takes its parameter types from where it goes: a method's parameter, or a variable declared with a delegate type.
Assigned to a new variable there is nothing to take them from, so each parameter needs a type
([RQ0147](../diagnostics/RQ0147.md)).

```rexx
double = lam (x as int) to x * 2
label as Func of (int, string) = lam n to "#" || n
say double(21) label(3)
```

```output
42 #3
```

- A typed parameter must have exactly the delegate's type ([RQ0150](../diagnostics/RQ0150.md)).
- The number of parameters must be the delegate's ([RQ0149](../diagnostics/RQ0149.md)).
- A parameter takes no default value.

For lambdas kept as values, delegate types and events, see [delegates and events](delegates.md).

## Variables around a lambda

A lambda reads and writes the variables of the code around it. It sees their values at the time it is called, not when it was made.

```rexx
total = 0
base = 10
add = lam (n as int) do
	total += n + base
end
base = 20
add(1)
say total
```

```output
21
```

- A loop's variable is one variable for all its passes, so lambdas made in the loop all see the value it has when they are
	called ([loops](do.md#over-a-collection)). To keep a pass's value, make the lambda in a procedure that takes it as a parameter.
- A variable first assigned inside a lambda's block is the lambda's own.
- In a [procedure](procedures.md), a lambda sees the procedure's variables. The script's are seen only if the procedure exposes them.
- `return` leaves the lambda, and `exit` ends the script. `leave` and `iterate` cannot reach a loop around it ([RQ0115](../diagnostics/RQ0115.md)).

## `lam async`

```rexx
next = lam async (n as int) to n + 1
say await next(4)
```

```output
5
```

- `lam async` makes a lambda whose body runs as an [`async procedure`](procedures.md#async-procedure)'s does: called, it gives a
	`Task` of what the body gives.
- Its natural type is a `Func` of that. Given a delegate type, the type's result must be a `Task`
	([RQ0201](../diagnostics/RQ0201.md)).
- `async` is the keyword only before a parameter list or a parameter's name: `lam async to async * 2` has a parameter named
	`async`, and an async lambda with no parameters is `lam async () to …`.
- `Task` as a type argument, as in such a lambda's `Func`, needs no grant. `Task` written as a type, and its members, do: at the
	`reqq` command's question, `a` allows it for good, and [the question can be turned off](command.md#no-sandbox).

## Terse lambdas

In an argument, a name that starts with a dot is a member of the item, and makes the whole argument a lambda:

```rexx
files = [(name: "b.txt", size: 20), (name: "a.txt", size: 5), (name: "c.txt", size: 40)]
shown = files
	.Where(.size > 10 and .name <> "c.txt")
	.OrderBy(.name)
	.Select($"{.name}: {.size}")
say shown.First()
```

```output
b.txt: 20
```

`.Where(.size > 10)` is `.Where(lam f to f.size > 10)`.

- **Where:** in an argument that the call can take a lambda with one parameter for, be it of a .NET method or of a procedure of the
	script. The first argument of `call` needs its parentheses then: `call pick(.size)`. In a [`change`](change.md#the-dot), a dot outside such an argument is the value
	that is changed. Elsewhere, a dot with nothing before it is an error ([RQ0216](../diagnostics/RQ0216.md)).
- **Whose item:** the innermost lambda's. A call that takes no lambda there makes none: in
	`paths.Select(Path.GetFileName(.path))`, the `.path` is of the item of `Select`. When a method has several
	overloads, one that takes a lambda is enough.
- **To reach past the innermost,** name the item: `rows.Where(lam r to r.tags.Any(.Length = r.size))`. A lambda left with no dot of its
	own is an error ([RQ0217](../diagnostics/RQ0217.md)).
- **`lam` stays** for the item itself (`lam f to look(f)`), for more parameters or none, for a block, and for `async`.
- **Two side by side,** `.first .last`, is an error ([RQ0029](../diagnostics/RQ0029.md)), as any blank before a dot is: write
	`$"{.first} {.last}"`.

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0029](../diagnostics/RQ0029.md) | A blank before a `.`, as between two terse members. |
| [RQ0115](../diagnostics/RQ0115.md) | `leave` or `iterate` for a loop outside the lambda. |
| [RQ0124](../diagnostics/RQ0124.md) | A block that returns a value, but can reach its `end` without. |
| [RQ0147](../diagnostics/RQ0147.md) | A parameter with no type, where nothing gives it one. |
| [RQ0148](../diagnostics/RQ0148.md) | A lambda where no delegate is expected. |
| [RQ0149](../diagnostics/RQ0149.md) | The wrong number of parameters. |
| [RQ0150](../diagnostics/RQ0150.md) | A parameter of the wrong type. |
| [RQ0151](../diagnostics/RQ0151.md) | A value returned from a lambda that returns nothing. |
| [RQ0152](../diagnostics/RQ0152.md) | A value as the body of a lambda that returns nothing. |
| [RQ0153](../diagnostics/RQ0153.md) | A lambda passed to a call chosen at run time, on a `dynamic` value. |
| [RQ0201](../diagnostics/RQ0201.md) | An async lambda as a delegate that returns no `Task`. |
| [RQ0216](../diagnostics/RQ0216.md) | A dot with no item. |
| [RQ0217](../diagnostics/RQ0217.md) | A lambda that ignores its item. |

## See also

- [Delegates and events](delegates.md), for lambdas as values and method names passed as they are.
- [Procedures](procedures.md), for a body with a name.
- [A tour in ten minutes](../guide/start/tour.md#collections), with lambdas and LINQ.
