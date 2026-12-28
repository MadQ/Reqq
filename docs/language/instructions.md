# Instructions

An instruction is a clause that starts with a keyword and tells Reqq to do something, such as write a line or end the script.

```rexx
say "hello"
exit
say "never written"
```

```output
hello
```

## All instructions

| Instruction | Form |
|---|---|
| [`say`](#say) | `say [expression]` |
| [`warn`](#warn) | `warn [expression]` |
| [`nop`](#nop) | `nop` |
| [`return`, `exit`](#return-and-exit) | `keyword [expression]` |
| [`raise`](try.md) | `raise [expression]` |
| [`trace`](trace.md) | `trace [[?]off \| labels \| all \| results]`<br>`trace ?`<br>`trace value expression` |
| [`leave`, `iterate`](#leave-and-iterate) | `keyword [name]` |
| [`jump`](#jump) | `jump [anyway] label` |
| [`call`](clauses.md#calls-and-commands) | `call callee [arguments]` |
| [`address`](address.md) | `address environment command` |
| [`use`](use.md) | `use type {, type}` |
| [`requires`](requires.md) | `requires "path"` |
| [`requires library`](libraries.md) | `requires library "path"` |
| [`requires package`](packages.md) | `requires package "name" "version"` |
| [`interpret`](interpret.md) | `interpret expression [expose names] [using names]` |
| [`parse`](parsing.md) | `parse [upper \| lower] [caseless] var name [template]`<br>`parse [upper \| lower] [caseless] value [expression] with [template]`<br>`parse [upper \| lower] [caseless] arg [template] {, [template]}`<br>`parse [upper \| lower] [caseless] pull [template]` |
| [`change`](change.md) | `change target when test to value`, or a block of `when test to value` |
| [`if`, `select`](conditions.md) | blocks and choices |
| [`do`](do.md) | blocks and loops |
| [`try`](try.md) | errors |
| [`procedure`](procedures.md) | blocks of their own |

- No keyword is reserved: `say = 5` assigns to a variable named `say` ([clauses](clauses.md)).
- Rexx's `arg` and `pull` alone are not Reqq ([RQ0036](../diagnostics/RQ0036.md)); followed by `(`, `[` or
	`.` with no blank between, either word is a name, as any keyword is.

## `say`

`say` writes the value of one expression on a line of its own. With no expression, it writes an empty line.

```rexx
name = "Ada"
say "hello" name
say
say 2 + 3
say string.Join(", ", [1, 2, 3])
```

```output
hello Ada

5
1, 2, 3
```

- There is no comma between parts: [join them](expressions.md#concatenation) with a blank or `||`.
- A null writes as `""`, and a `bool` as `True` or `False`.
- A collection writes as its type's name, so join its items first, as the last line does.
- Numbers are written in the run's [culture](source.md#directives).

## `warn`

`warn` writes a line as `say` does, but to the host's error output (`ReqqEngine.ErrorOutput`), or its output when
it has none. The `reqq` command's is standard error, so a message stays out of what the script says, which may be
piped on. It needs no grant, and it is no error: the script goes on. A script with a procedure called `warn` of
its own calls it with `call`, as `warn("…")` at the start of a clause is the instruction.

<!--
-- argument:
-->
```rexx
parse arg name
if name = "" then do
	warn "no name given: greeting everybody"
	name = "everybody"
end
say "hello" name
```

```output
no name given: greeting everybody
hello everybody
```

Run by `reqq`, the first line goes to standard error and the second to standard output.

## `nop`

`nop` does nothing. It goes where a clause is needed and there is nothing to do.

```rexx
n = 5
if n > 0 then nop
else say "not positive"
say "done"
```

```output
done
```

## `return` and `exit`

`return` leaves a [procedure](procedures.md), with a value if the procedure gives one. `exit` ends the whole script, from anywhere.

```rexx
say half(10)
exit
say "never written"

procedure half(n as int) as int
	return n / 2
end half
```

```output
5
```

- A `return` outside any procedure or [lambda](lambdas.md) ends the script, as `exit` does.
- `finally` blocks run on the way out.
- The value of `exit` is the script's result. In the `reqq` command, an integer that fits an `int` is the
	[exit code](command.md#exit-code), and another value is written out.
- `return` in a lambda's `do … end` block leaves the lambda.
- A `finally` cannot be left with `return` ([RQ0173](../diagnostics/RQ0173.md)); `exit` may leave it.
- A lambda that a host kept and calls after its script has ended cannot `exit` ([RQ1008](../diagnostics/RQ1008.md)).

## `leave` and `iterate`

`leave` ends a loop, and `iterate` goes on to its next pass. A name after either picks an outer loop:
[leaving and skipping](do.md#leaving-and-skipping).

```rexx
do i = 1 to 5
	if i = 2 then iterate
	if i = 4 then leave
	say i
end
```

```output
1
3
```

## `jump`

`jump label` goes on at a [label](clauses.md#labels). The label is in the block of the `jump` or in a block around it, before or
after it.

```rexx
do i = 1 to 10
	do j = 1 to 10
		if i * j = 6 then jump found
	end
end
found:
say "found" i j
```

```output
found 1 6
```

- A `jump` can leave blocks, never enter one ([RQ0120](../diagnostics/RQ0120.md)). `finally` blocks of the `try`s it leaves run.
- It stays in its procedure or lambda: a label outside is out of reach.
- The label of a `do`, a `select` or a `try` names the block, and `jump` cannot go to it ([RQ0121](../diagnostics/RQ0121.md)). Use
	[`iterate`](#leave-and-iterate) to start a loop's next pass.
- Two labels of one name in a procedure, or at the top level, are [RQ0122](../diagnostics/RQ0122.md).
- `jump` cannot leave a `finally` ([RQ0173](../diagnostics/RQ0173.md)).
- With the directive `#dijkstra on`, a `jump` is the warning [RQ0666](../diagnostics/RQ0666.md), except one written `jump anyway`. For
	those who would rather be told.

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0036](../diagnostics/RQ0036.md) | `arg` or `pull` alone. |
| [RQ0115](../diagnostics/RQ0115.md), [RQ0116](../diagnostics/RQ0116.md) | `leave` or `iterate` with no such loop around it. |
| [RQ0120](../diagnostics/RQ0120.md) | No such label in reach. |
| [RQ0121](../diagnostics/RQ0121.md) | `jump` to a block's label. |
| [RQ0666](../diagnostics/RQ0666.md) | A `jump` under `#dijkstra on` (a warning). |
| [RQ0122](../diagnostics/RQ0122.md) | A label declared twice. |
| [RQ0173](../diagnostics/RQ0173.md) | `return`, `leave`, `iterate` or `jump` out of a `finally`. |
| [RQ1008](../diagnostics/RQ1008.md) | `exit` in a lambda whose script has ended. |

## See also

- [Clauses and blocks](clauses.md), for how a clause is read.
- [Loops and blocks: `do`](do.md).
- [Procedures](procedures.md).
- [The `reqq` command](command.md#exit-code), for exit codes.
