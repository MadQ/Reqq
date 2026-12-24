# Clauses and blocks

A program is a sequence of **clauses**. A clause ends at a newline or `;`, except inside brackets
and before a line that starts with `.` (see [source text](source.md)). What a clause is depends on its first one or
two tokens, in this order:

| Starts with | Clause |
|---|---|
| a directive line, `#…` | directive |
| a name and `:` | label |
| a name and `as` | declaration |
| a name and `=` (or `+=`, `-=`, `*=`, `/=`, `%=`, `**=`, `\|\|=`) | assignment |
| a keyword that starts an instruction | that instruction |
| anything else | an expression: an assignment to a member or an indexer, or a call |

Keywords are not reserved. The second token decides first, so `say = 5` assigns to a variable
called `say`, while `say 5` is the instruction.

```rexx
say = 5
say say
```

A keyword in another case (`SAY`) is reported ([RQ0021](../diagnostics/RQ0021.md)) and parsed as
the keyword, unless a glued `(` or a `.` shows that it is a name: `Exit(1)` calls a method.

## Where a clause ends

A clause ends at:

- a newline, except while a `(` or `[` is open, inside an interpolation hole, or before a line that
	starts with `.` and a name;
- a `;`;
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

A line that starts with `.` goes on with the last value of the line before, as if it stood right after it:
in `say a || b` and `.Trim()`, only `b` is trimmed. Blank lines and comments may come between. In the
[REPL](../repl/README.md), end a line that goes on with Shift+Enter, as Enter runs an entry that is whole.

## Calls and commands

A call is a clause on its own, and its result is discarded. Any other expression is
[RQ0022](../diagnostics/RQ0022.md). Inside a `do address` block, a clause that starts with a
string is a command for the host instead ([host commands](address.md)).

```rexx
names = List of string()
names.Add("Ada")
call log "done"
call log("done")

procedure log(message as string)
	say message
end
```

`call` takes its arguments either without parentheses, separated by commas, or in a glued
argument list.

## Labels

`name:` labels the clause after it, which may follow on the same line. A label names a `do` or a
`select` for `leave`, `iterate` and `end`.

## Blocks

A block runs from its keyword to its `end`. A block without its `end` is
[RQ0026](../diagnostics/RQ0026.md), reported at the keyword that opened it. `end name` must name
the block: its label, its loop variable, or the procedure's name
([RQ0027](../diagnostics/RQ0027.md)).

## Errors and recovery

The parser always produces a tree, and it reports the first problem in a clause only. A missing
token is a missing node; tokens it cannot use are kept as skipped tokens, so the tree still
covers every token. Text that ends inside a block, or right after `then`, `else` or
`when … then`, is *incomplete*: the REPL then asks for another line.
