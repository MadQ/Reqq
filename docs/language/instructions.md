# Instructions

| Instruction | Form |
|---|---|
| `say` | `say [expression]` |
| `warn` | `warn [expression]`: as `say`, to the [error output](#warn) |
| `nop` | `nop` |
| `return`, `exit`, `raise` | `keyword [expression]` |
| `trace` | `trace [[?]off \| labels \| all \| results]`<br>`trace ?`<br>`trace value expression` |
| `leave`, `iterate` | `keyword [name]` |
| `jump` | `jump [anyway] label` |
| `call` | `call callee [arguments]` |
| `address` | `address environment command` |
| `use` | `use type {, type}` |
| `interpret` | `interpret expression [expose names] [using names]` |
| `parse` | `parse [upper \| lower] [caseless] var name [template]`<br>`parse [upper \| lower] [caseless] value [expression] with [template]`<br>`parse [upper \| lower] [caseless] arg [template] {, [template]}`<br>`parse [upper \| lower] [caseless] pull [template]` |
| `if`, `do`, `select`, `procedure` | blocks, below |

Rexx's `arg` and `pull` alone are not Reqq ([RQ0036](../diagnostics/RQ0036.md)); followed by `(`, `[` or
`.` with no blank between, either word is a name, as any keyword is.

## `warn`

`warn` writes a line as `say` does, but to the host's error output (`ReqqEngine.ErrorOutput`), or its output when
it has none. The `reqq` command's is standard error, so a message stays out of what the script says, which may be
piped on. It needs no grant, and it is no error: the script goes on. A script with a procedure called `warn` of
its own calls it with `call`, as `warn("…")` at the start of a clause is the instruction.

```rexx
parse arg name
if name is null then do
	warn "no name given: greeting everybody"
	name = "everybody"
end
say "hello" name
```
