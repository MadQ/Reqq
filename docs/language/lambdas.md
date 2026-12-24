# Lambdas

```rexx
xs as List of int = [1, 2, 3]
squares = xs.Select(lam x to x * x)
shifted = xs.Select(lam (x, index) to x + index)
logIt = lam (message as string) do
	say message
end
xs.ForEach(lam x do
	say x
end)
```

A block lambda inside brackets ends its clauses at line starts, since the brackets keep the
lexer from ending them.

```rexx
next = lam async (n as int) to n + 1
say await next(4)
```

`lam async` makes a lambda whose body runs as an `async procedure`'s does: called, it gives a `Task`
of what the body gives, and its natural type is a `Func` of that. Given a delegate type, the type's
result must be a `Task` ([RQ0201](../diagnostics/RQ0201.md)). `async` is the keyword only before a
parameter list or a parameter's name: `lam async to async * 2` has a parameter named `async`, and an
async lambda with no parameters is `lam async () to …`. `Task` as a type argument, as in such a
lambda's `Func`, needs no grant; `Task` written as a type, and its members, do.

## Terse lambdas

In an argument, a name that starts with a dot is a member of the item, and makes the whole argument a lambda:

```rexx
files = [(name: "b.txt", size: 20), (name: "a.txt", size: 5), (name: "c.txt", size: 40)]
shown = files
	.Where(.size > 10 and .name <> "c.txt")
	.OrderBy(.name)
	.Select($"{.name}: {.size}")
say shown.First()    -- b.txt: 20
```

`.Where(.size > 10)` is `.Where(lam f to f.size > 10)`.

- **Where:** in an argument that the call can take a lambda with one parameter for, be it of a .NET method or of a procedure of the
	script. Elsewhere, a dot with nothing before it is an error ([RQ0216](../diagnostics/RQ0216.md)).
- **Whose item:** the innermost lambda's. A call that takes no lambda there makes none: in
	`paths.Select(Path.GetFileName(.path))`, the `.path` is of the item of `Select`. When a method has several
	overloads, one that takes a lambda is enough.
- **To reach past the innermost,** name the item: `rows.Where(lam r to r.tags.Any(.Length = r.size))`. A lambda left with no dot of its
	own is an error ([RQ0217](../diagnostics/RQ0217.md)).
- **`lam` stays** for the item itself (`lam f to look(f)`), for more parameters or none, for a block, and for `async`.
- **Two side by side,** `.first .last`, is an error ([RQ0029](../diagnostics/RQ0029.md)), as any blank before a dot is: write
	`$"{.first} {.last}"`.
