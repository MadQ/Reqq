# Running text as code: `interpret`

`interpret code` compiles a string when the statement runs, and runs it
([language design §9](../design/language-design.md#9-interpret)).

```rexx
operation = "*"
interpret "say 6" operation "7"
```

`expose` and `using` give the code some of the script's variables: it may assign the ones
`expose` lists, and only read the ones `using` lists.

```rexx
total = 10
factor = 3
interpret "total = total * factor" expose total using factor
say total              -- 30
```

- The code is a `string`, or a `dynamic` value that holds one, which is checked when the
	`interpret` runs. Any other type is [RQ0102](../diagnostics/RQ0102.md), as a number is not text.
	A null string is empty code, which does nothing.
- The code sees none of the script's variables or procedures, except the variables its lists
	give it. Its other variables and procedures are its own, and are gone when it ends.
- `using` gives the code a constant as its value, which the code reads as a variable; `expose`
	cannot give one ([RQ0193](../diagnostics/RQ0193.md)).
- **The lists.** An `interpret` may have an `expose` list, a `using` list, or both, in either
	order.
	- A listed variable is shared with the code, not copied: what the code assigns is what the
		script reads afterwards, and a lambda the code makes keeps sharing it after the code ends.
	- Assigning a `using` variable in the code, in any way, is [RQ0179](../diagnostics/RQ0179.md).
		Only the variable is read-only: the code may still change the object it holds.
	- Each name must be a variable there ([RQ0100](../diagnostics/RQ0100.md)), listed once
		([RQ0180](../diagnostics/RQ0180.md)). One that may not be assigned there, such as a
		`do using` variable, cannot be `expose`d ([RQ0181](../diagnostics/RQ0181.md)).
	- In the code, a listed variable is a top-level variable: the code's procedures `expose` it to
		see it, and the code's own `interpret` may list it again.
- It is in the script's run: its `say` writes to the script's output, its `parse arg` reads the
	script's arguments, and it has the script's grants and `address` environments. `exit` in it
	ends the script; `return` at its top level ends the code alone.
- It takes the script's `#abutment` and `#checked` modes and its culture, unless it starts
	with directives of its own ([directives](source.md#directives)), and may
	start with `use`.
- It runs on the interpreter, whichever tier runs the script, and each `interpret` counts as a
	call: code that interprets itself without end is [RQ1003](../diagnostics/RQ1003.md).
- Code that does not compile is the run-time error [RQ1009](../diagnostics/RQ1009.md), which
	lists its errors with their places in the code; the types it needs that the host did not grant
	are in its `MissingGrants`, and the `reqq` command prints the `--allow` options for them. A run-time error in the code is that error,
	placed at the `interpret`. A `catch` handles either.
- A host can turn `interpret` off (`ReqqEngine.AllowInterpret`); then each one is
	[RQ0178](../diagnostics/RQ0178.md) and the script does not compile.
