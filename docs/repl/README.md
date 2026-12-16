# The REPL

`reqq` with no script, at a console, starts the REPL: type Reqq, and each entry runs as soon as it
is whole. Why it behaves as it does: [language design §13](../design/language-design.md#13-repl).

```text
reqq 0.1.0, the Reqq REPL: 'exit' ends it.
reqq> total = 0
reqq> do i = 1 to 3
  ...     total += i
  ... end
reqq> total
6
reqq> exit
```

## Entries

- **An entry is one or more clauses**, as a script's. It runs when it is whole: a line that leaves
	something open (a `do`, `select`, `try` or `procedure` without its `end`, a bracket, a `/*`
	comment, a raw string, a `then` with nothing after it) asks for another line, with the `...`
	prompt.
- **An expression says its value**, as `say` would: `total`, `1 + 2`, `names.Count`. So does a
	call that has a value, such as `numbers.Remove(4)`; a call with none says nothing, and so does a
	null value. An expression in a block or a branch says its value each time it runs
	(`do i = 1 to 3; i * i; end` says 1, 4 and 9); in a procedure's body it is an error, as in a
	script.
- **Variables are the session's.** A variable an entry assigns at its top level is kept for the
	entries after it. One assigned without a declaration holds any value, as `dynamic` does, so a
	later entry may give it a value of another type. One declared with a type, `n as int = 1`, keeps
	that type, and declaring it again, with another, replaces it.
- **Procedures are the session's** too: an entry that defines one lets the entries after it call
	it, and defining it again replaces it. A procedure sees the session's variables through
	`expose`, as a script's sees its top-level variables, and a lambda an entry makes keeps sharing
	them.
- **Errors.** An entry with a compile-time error runs nothing and changes nothing. A run-time error
	ends the entry, and what it assigned before the error stays. Errors are written as the `reqq`
	command writes a script's, placed in the entry: `(1,5): error RQ0100: …`. An error in a
	procedure an earlier entry defined is placed in that procedure: `<procedure bump>(2,2): error …`.
- **`#abutment off`**, on a line of its own or first in an entry, turns blank concatenation off
	for that entry and the ones after it, until `#abutment on`. A procedure keeps the mode it was
	defined in.
- **`exit` ends the REPL**, and `reqq` exits with its value as it would for a script's
	([exit code](../language/command.md#exit-code)). `return` at the top level ends only the
	entry. The end of the input (Ctrl+Z, Enter on Windows; Ctrl+D elsewhere) ends it with 0.

The command line's `--allow` options grant the REPL's entries as they grant a script; `--tier` does
not apply, as entries run on the interpreter. An entry that needs a type the command did not
grant says which options to start `reqq` with. The banner and the prompts go to standard error, so
`reqq > log` keeps only what the entries say.

## Not yet

History and line editing, syntax highlighting, tab completion, meta-commands (`#load`,
`#allow`, …), a `use` that lasts past its entry, and an interactive `trace`.
