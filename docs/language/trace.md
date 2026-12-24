# Tracing: `trace`

`trace` shows each clause as it runs, Rexx's way: its line number, `*-*` and its text, and at
`results` what it computed after `>>>`. The [design note](../design/language-design.md#tracing-trace)
has the output in full.

```rexx
trace results
total = 0
do n over [1, 2]
	total = total + n
end
trace off
say total
```

- The setting is a word: `off`, `labels` (labels passed or jumped to, and procedures entered),
	`all` (each clause before it runs) or `results` (each clause and its result). A bare `trace` is
	`off`. A letter, Rexx's `trace r`, or any other word is [RQ0196](../diagnostics/RQ0196.md).
- `trace value expression` takes the word from a string when the script runs; an empty string, or
	null, is `off`, and a string that names no setting is [RQ1013](../diagnostics/RQ1013.md).
- A procedure starts with its caller's setting, and the caller's comes back when it returns, after
	an error too; so does a block lambda. The code of an `interpret` shares its caller's setting: its
	`trace` traces the code after it, and the caller's clauses after the `interpret` only when the
	script has a `trace` of its own that can turn tracing on, or its host started it with a setting.
- Tracing costs nothing while it is off: a script whose only `trace` is `trace off` runs as if it
	had none, and one with a `trace` runs at full speed until tracing is turned on.
- Trace lines go to the host's `ReqqEngine.TraceOutput`, or its output when it has none. The
	`reqq` command writes them to standard error, and starts a script with a setting with
	`--trace results`.
- `trace intermediates`, Rexx's trace of every subexpression, is not there yet.

## Interactive tracing

`trace ?results` traces as `trace results` does, and *pauses* after each clause it shows, once its
results are written, to read a line from the script's input, the one `parse pull` reads (the
console, for the `reqq` command). An empty line runs on to the next pause. Any other line is Reqq,
which runs right there, then the run pauses again: it may `say` a variable, assign one to mend a
value, or call .NET.

```rexx
-- input: say total
-- input: total = 10
-- input:
total = 1
trace ?results
total = total + 1
say total
```

- `trace ?labels`, `?all` and `?results` set the setting and turn pausing on; a setting without
	`?`, `trace off` and `trace value` included, turns it off. A bare `trace ?` turns pausing on or
	off and keeps the setting, or makes it `all` when it was `off`. `trace ?off` is `trace off`.
- A line typed at a pause sees every variable in reach there, as the code of an `interpret` that
	listed them all would: a `do using` or catch variable it may read but not assign. Not a variable
	first assigned further down, constants or procedures; in a lambda, the lambda's own variables.
	It runs with tracing suspended, as Rexx's debug input does: neither its clauses nor a lambda or
	procedure it calls are traced or pause. A `trace` in it sets the setting from then on: `trace off`
	ends the trace, `trace results` runs on without pausing, and a bare `trace ?` turns pausing off
	and keeps the setting; one that turns pausing on and calls a lambda pauses in it too. A `trace` in
	a procedure or lambda it calls is that procedure's own, given back when it returns. `exit` in it
	ends the script.
- An error in a typed line, at compile time or as it runs, is written to the trace output after
	`+++`, and the run pauses again.
- A loop pauses after the last clause of each pass, before it steps its variable or makes its
	test again. A procedure gives its caller's setting back, pausing included, when it returns: a
	pause due after its last clause is dropped when the caller does not pause.
- At the end of the input pausing turns off, and the trace runs on. A run whose host gives no input
	is [RQ1015](../diagnostics/RQ1015.md) at the `trace ?`. Each typed line is an `interpret`, so a
	host that does not allow `interpret` makes `trace ?` [RQ0178](../diagnostics/RQ0178.md).
- The code of an `interpret` may turn pausing on only in a script with a `trace ?` of its own
	([RQ0200](../diagnostics/RQ0200.md)), and its own clauses do not pause.
- A script with a `trace ?`, or one its host starts pausing (`ReqqEngine.TracePauses`, or the `reqq`
	command's `--trace ?results`), keeps the variables a pause can reach where a typed line can reach
	them: a small cost, which a script without `trace ?` does not pay.
- Only a thread the script's main body runs on pauses. A lambda .NET runs on another thread, or the
	body of an `async` call on a thread of its own, traces at the setting but does not pause; each traced
	line is written whole. Where the host gives no script threads, a body runs on the main body's thread,
	and pauses there.
- Rexx's `=`, which runs the traced clause again, and its skip counts (`trace 5`) are not taken.
