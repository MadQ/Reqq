# Errors: `try`, `catch` and `raise`

A `try` block ends with `catch` clauses, a `finally` clause, or both, before its `end`. It needs
at least one ([RQ0035](../diagnostics/RQ0035.md)). Nothing else takes them: on a plain `do`, a
loop or a `do using` they are [RQ0028](../diagnostics/RQ0028.md).

```rexx
try
	n = int.Parse("12x")
catch e as FormatException
	say "not a number:" e.Message
catch as OverflowException
	say "too big"
catch e when e.Message.Length > 0
	say e.Message
catch
	raise
finally
	say "done"
end
```

`catch [name] [as Type] [when condition]`: a `catch` with no type takes any exception, and
one with `when` runs only when the condition is true. A type needs no name, as in
`catch as OverflowException`: at the start of a clause of a `try`'s own (its block, its `catch`
bodies and its `finally`), `catch` is always the keyword, not a variable named `catch`. In a block
nested in the `try`, and outside any `try`, it is an ordinary name. The rules for which `catch` runs,
`raise` and what a `finally` may do are in
[language design §7](../design/language-design.md#errors).

`raise value` throws an exception; `raise` alone, inside a `catch`, throws again what it caught.
