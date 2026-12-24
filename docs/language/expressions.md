# Expressions and operators

Operators from tightest to loosest:

| Level | Operators |
|---|---|
| 1 | member access `.`, call `f()`, index `[ ]`, generic type `of`, nullable `?`, `default` |
| 2 | unary `-` `+` `not`, `await` |
| 3 | `**` (right-associative) |
| 4 | `* / %` |
| 5 | `+ -` |
| 6 | `shl shr ushr` |
| 7 | concatenation: a blank, abuttal, `\|\|` |
| 8 | `< > <= >= = <>`, `is`, `is same as` |
| 9 | `and` |
| 10 | `xor` |
| 11 | `or` |
| 12 | `otherwise` |

All binary operators but `**` are left-associative.

`await value` blocks until a task, or any value with C#'s awaitable pattern, is done, and gives
its result ([.NET interop §2](../design/dotnet-interop.md#awaiting)). It can also stand as a clause
of its own. It is the operator only where a value follows it on the line; elsewhere `await` is a
name. A `(` starts a value, so `await(t)` awaits `t`, as in C#, and is never a call of something
named `await`. A run its host cancels while it waits stops at the `await`, with RQ1010; the task
goes on.

## Concatenation

With `#abutment on` (the default), two terms with a blank between them and no operator
concatenate with a blank, and two glued terms concatenate without one. A call needs a glued
`(`: `f (x)` is `f` concatenated with `(x)`. An index needs a glued `[` the same way: `xs[1]`
indexes `xs`, and `xs [1]` is `xs` concatenated with the array literal `[1]`, which the binder
warns about where `xs` is a value a script would index ([RQ0205](../diagnostics/RQ0205.md)). With
`#abutment off`, blanks are only whitespace: `f (x)` is a call and `xs [1]` an index. `#abutment`
must come before the first clause ([RQ0031](../diagnostics/RQ0031.md)).

```rexx
name = "Ada"
say "Hello," name || "!"
say name"!"
say "count:" [2, 3, 5].Length
```

Two strings with nothing between them, `"a""b"`, are joined too. As that is how other languages write a quote in a string, it
is a warning ([RQ0049](../diagnostics/RQ0049.md)): write `\"` for the quote, or `||` to join.

A word that separates the parts of a clause (`then`, `else`, `to`, `by`, `over`, `while`,
`until`, `when`, `expose`, `using`, `as`, `catch`, `finally`, `end`) or that is an operator never
starts a concatenated term, so it ends the expression before it. Where it starts an expression,
it is an ordinary name.

## Same object

`a is same as b` asks whether two values are one object, and `a is not same as b` the opposite
([numeric model §5](../design/numeric-model.md#same-object-is-same-as)). It is C#'s
`object.ReferenceEquals`: it never calls an `operator ==`, as `=` does when a type defines one. Two
nulls are the same object, and null is not the same as any object.

```rexx
first = List of int()
second = first
say (second is same as first) (List of int() is same as first)    -- True False
```

A value type or a string has no identity to compare, so either is
[RQ0204](../diagnostics/RQ0204.md): use `=`. Where a side's type could hold one (`dynamic`,
`object`, an interface, `Enum`, `ValueType`), it is checked as the line runs, and a value type or a
string there is [RQ1018](../diagnostics/RQ1018.md). `same` is a keyword only after `is` and before
`as`; elsewhere it is an ordinary name.
