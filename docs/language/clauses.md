# Clauses and blocks

A program is a sequence of **clauses**: one instruction, one assignment or one call each, usually a line each. This page says where
a clause ends, how Reqq decides what it is, and how clauses are grouped into blocks and labeled.

```rexx
greeting = "hello"
do i = 1 to 2; say greeting i; end
say greeting
	.ToUpper()
```

```output
hello 1
hello 2
HELLO
```

## Where a clause ends

A clause ends at:

- a newline, except while a `(` or `[` is open, inside an interpolation hole, a `/* */` comment or a
	[string that spans lines](strings.md), or before a line that starts with `.` and a name;
- a `;`, inside brackets too;
- the end of the text.

Blank lines and repeated `;` make no empty clauses.

```rexx
say "one"; say "two"
say Math.Max(1,
	2)
say "  a chain has a line for each call  "
	.Trim()
	.ToUpper()
```

```output
one
two
2
A CHAIN HAS A LINE FOR EACH CALL
```

A line that ends with an operator goes on with the next one: a symbol such as `+`, `||` or `<`, or a word such as `and`, `or`, `not`, `is`
or `otherwise`. An empty line or a comment may come between.

```rexx
total = 1 +
	2
say total
if total > 1 and
	total < 9 then say "in between"
```

```output
3
in between
```

- The `=` of an assignment is no operator: start the value on its line.
- When the next line starts with an instruction, such as `say`, the operator lacks its operand
	([RQ0019](../diagnostics/RQ0019.md)). A `;` after the operator ends the clause too.
- The same goes for a next line such as `y = 3`, which reads as an assignment. Only after `and`, `or` and `xor` is it a comparison.
- A line cannot *start* with an operator. Put the expression in brackets for that.

A line that starts with `.` goes on with the last value of the line before, as if it stood right after it. In
`say a || b` followed by `.Trim()`, only `b` is trimmed. Blank lines and comments may come between. A `;` is not undone by it:
`say x; .Trim()` is [RQ0216](../diagnostics/RQ0216.md).

In the [REPL](../repl/README.md), end a line that goes on with Shift+Enter, as Enter runs an entry that is whole.

## What a clause is

Reqq looks at the first one or two words and symbols of a clause, in this order:

| Starts with | Clause |
|---|---|
| a directive line, `#…` | [directive](source.md#directives) |
| `use` and a name, `requires` and a string, `requires library` or `requires package` and a string | [`use`](use.md), [`requires`](requires.md), [`requires library`](libraries.md) or [`requires package`](packages.md) |
| a name and `:` | [label](#labels) |
| a name and `as` | [declaration](variables.md#declarations-and-assignments) |
| a name and `=` (or `+=`, `-=`, `*=`, `/=`, `%=`, `**=`, `\|\|=`) | assignment |
| `constant` or `readonly`, a name, and `=` or `as` | [constant or read-only variable](variables.md) |
| `change` and a name on the same line | [`change`](change.md) |
| a keyword that starts an instruction, or `async procedure` | that [instruction](instructions.md) |
| anything else | an expression: an assignment to a member or an indexer, or a [call](#calls-and-commands) |

Keywords are not reserved. The second token decides first, so `say = 5` assigns to a variable called `say`, while `say 5` is the
instruction. Five words [cannot be names](source.md#identifiers-and-keywords) all the same: `true`, `false`, `null`, `not` and `lam`.

```rexx
say = 5
say say
```

```output
5
```

A keyword in another case (`SAY`) is reported ([RQ0021](../diagnostics/RQ0021.md)) and read as the keyword, unless a `(` with no
blank before it, or a `.`, shows that it is a name: `Exit(1)` calls something named `Exit`.

## Calls and commands

A call, or an `await`, can be a clause on its own, and its result is discarded. Any other expression on its own is
[RQ0022](../diagnostics/RQ0022.md). Inside a `do address` block, a clause that starts with a string is a command for the host
instead ([host commands](address.md)).

```rexx
names = List of string()
names.Add("Ada")
call log "done"
call log("done")
log("done")
say names.Count

procedure log(message as string)
	say message
end
```

```output
done
done
done
1
```

`call` takes its arguments either without parentheses, separated by commas, or in an argument list with no blank before its `(`.
Without `call`, the brackets are needed: `log "done"` is not a call, and the error says how to make it one.

## Blocks

A block runs from its keyword to its `end`. [`do`](do.md), [`select`](conditions.md), [`try`](try.md),
[`procedure`](procedures.md) and block [lambdas](lambdas.md) are blocks.

- A block without its `end` is [RQ0026](../diagnostics/RQ0026.md), reported at the keyword that opened it.
- `end name` must name the block: its label, its loop variable, or the procedure's name
	([RQ0027](../diagnostics/RQ0027.md)). `end` alone is always fine.

```rexx
rows: do r = 1 to 2
	say "row" r
end rows
```

```output
row 1
row 2
```

## Labels

`name:` labels the clause after it, which may follow on the same line.

- A label right before a `do`, `select` or `try` names that block, for `end`. A label on a loop names it for
	[`leave` and `iterate`](do.md#leaving-and-skipping) too.
- Any other label is a place to `jump` to.

`jump label` goes on at the label. It can leave blocks, and the `finally` of each `try` it leaves runs.

```rexx
tries = 0
again:
tries += 1
try
	if tries < 3 then jump again
finally
	say "try" tries
end
say "done"
```

```output
try 1
try 2
try 3
done
```

Two labels of one name in a procedure or a block lambda, or at the top level, are [RQ0122](../diagnostics/RQ0122.md), in different
blocks too. Which labels a `jump` can reach is on [instructions](instructions.md#jump).

## Errors and recovery

Of what is wrong with the form of a clause, Reqq reports the first problem only, and goes on reading with the next clause. Names,
types and literals are checked one by one, so one run can show several errors, for one clause too. Nothing runs while there is one.

Text that ends inside a block, an open `(` or `[`, an interpolation hole, a `/*` comment or a verbatim or raw string, or right
after an operator, an `if` or `when` condition, `then` or `else`, is *incomplete*: the [REPL](../repl/README.md) then asks for another line.

| Diagnostic | What causes it |
|---|---|
| [RQ0019](../diagnostics/RQ0019.md) | Something the grammar needs is missing: an expression, a name, `)`, `then`. |
| [RQ0020](../diagnostics/RQ0020.md) | Something follows a complete clause on its line. |
| [RQ0021](../diagnostics/RQ0021.md) | A keyword in the wrong case. |
| [RQ0022](../diagnostics/RQ0022.md) | A clause that is no instruction, assignment or call. |
| [RQ0025](../diagnostics/RQ0025.md) | `else`, `end`, `when` or another part of a block, with no block for it. |
| [RQ0026](../diagnostics/RQ0026.md) | A block without its `end`. |
| [RQ0027](../diagnostics/RQ0027.md) | `end` names another block. |
| [RQ0029](../diagnostics/RQ0029.md) | A blank next to a `.`. |
| [RQ0034](../diagnostics/RQ0034.md) | Brackets, operators or blocks nested more than 1,000 levels deep. |
| [RQ0122](../diagnostics/RQ0122.md) | A label declared twice. |
| [RQ0216](../diagnostics/RQ0216.md) | A name that starts with `.` with nothing before its dot. |

## See also

- [Instructions](instructions.md), for the form of each one.
- [Loops and blocks](do.md), for `do`, `leave` and `iterate`.
- [Source text](source.md), for comments, names and keywords.
- [A tour of Reqq](../guide/start/tour.md), to see clauses in use.
