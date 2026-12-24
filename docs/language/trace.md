# Tracing: `trace`

`trace` shows each clause of a script as it runs, as Rexx does. With a `?` it also pauses, so that you can look around.

```rexx
trace results
total = 0
do n over [1, 2]
	total = total + n
end
trace off
say total
```

```output
     2 *-* total = 0
       >>>   0
     3 *-* do n over [1, 2]
       >>>   1
     4 *-*   total = total + n
       >>>   1
     3 *-* do n over [1, 2]
       >>>   2
     4 *-*   total = total + n
       >>>   3
     6 *-* trace off
3
```

A line with `*-*` is a clause about to run: its line number, then its text. A line with `>>>` is what the clause
computed. A clause written over several lines has `*,*` on the further ones. The
[design note](../design/language-design.md#tracing-trace) has the output in full.

## Settings

| Setting | Shows |
|---|---|
| `off` | nothing |
| `labels` | labels passed or jumped to, and procedures entered |
| `all` | each clause before it runs |
| `results` | each clause and its result |

A setting is written as a word: `trace all`. A bare `trace` is `off`. A letter, such as Rexx's `trace r`, or any other
word is [RQ0196](../diagnostics/RQ0196.md).

```rexx
trace labels
say double(2)

procedure double(n as int)
	return n * 2
end double
```

```output
     4 *-* procedure double(n as int)
4
```

`trace value expression` takes the word from a string when the script runs. An empty string, or null, is `off`. A string
that names no setting is [RQ1013](../diagnostics/RQ1013.md).

```rexx
level = "results"
trace value level
total = 1
trace off
```

```output
     3 *-* total = 1
       >>>   1
     4 *-* trace off
```

## Where a setting reaches

- A procedure starts with its caller's setting. The caller's comes back when it returns, after an error too. A block
	lambda does the same.
- The body of an [`async`](procedures.md#async-procedure) call starts with its caller's setting too. What either sets from
	then on is its own.
- In the REPL, a setting carries on to the entries after it.
- The code of an [`interpret`](interpret.md) shares its caller's setting. Its `trace` traces the code after it.
- It traces the caller's clauses after the `interpret` only when the script has a `trace` of its own that can turn
	tracing on, or its host started it with a setting.

## Where the lines go

The `reqq` command writes trace lines to standard error, so `reqq s.reqq > out.txt` keeps them out of the file. A host's
lines go to `ReqqEngine.TraceOutput`, or to its output when it has none.

`reqq --trace results s.reqq` starts a script with a setting, without editing it.

Tracing costs nothing while it is off. A script whose only `trace` is `trace off` runs as if it had none, and one with a
`trace` runs at full speed until tracing is turned on.

`trace intermediates`, Rexx's trace of every subexpression, is not there yet.

## Interactive tracing

`trace ?results` traces as `trace results` does, and *pauses* after each clause it shows, once its results are written.
It reads a line from the script's input, the one [`parse pull`](parsing.md#input-lines) reads (the console, for the
`reqq` command). An empty line runs on to the next pause. Any other line is Reqq, which runs right there, then the run
pauses again. It may `say` a variable, assign one to mend a value, or call .NET.

In this sample, the lines typed at the pauses are `say total`, `total = 10` and an empty one:

<!--
-- input: say total
-- input: total = 10
-- input:
-->
```rexx
total = 1
trace ?results
total = total + 1
say total
```

```output
     3 *-* total = total + 1
       >>>   2
       +++ Interactive trace: Enter runs on; a line of Reqq runs here; 'trace off' ends the trace. +++
2
     4 *-* say total
       >>>   10
10
```

### Turning pausing on and off

- `trace ?labels`, `?all` and `?results` set the setting and turn pausing on.
- A setting without `?`, `trace off` and `trace value` included, turns pausing off.
- A bare `trace ?` turns pausing on or off and keeps the setting. When the setting was `off`, it becomes `all`.
- `trace ?off` is `trace off`.
- Rexx's `=`, which runs the traced clause again, and its skip counts (`trace 5`) are not taken.

### What a typed line can do

- It sees every variable in reach at the pause, as the code of an `interpret` that listed them all would. A `do using`
	or catch variable it may read but not assign.
- A variable it makes itself is gone after the line.
- It does not see a variable first assigned further down, constants or procedures. In a lambda, it sees the lambda's own
	variables.
- It runs with tracing suspended. Neither its clauses nor a lambda or procedure it calls are traced or pause.
- A `trace` in it sets the setting from then on. `trace off` ends the trace. `trace results` runs on without pausing. A
	bare `trace ?` turns pausing off and keeps the setting.
- One that turns pausing on and calls a lambda pauses in it too.
- A `trace` in a procedure or lambda it calls is that procedure's own, given back when it returns.
- `exit` in it ends the script.
- An error in it, at compile time or as it runs, is written to the trace output after `+++`, and the run pauses again.

### When it pauses

- A loop pauses after the last clause of each pass, before it steps its variable or makes its test again.
- A procedure gives its caller's setting back, pausing included, when it returns. A pause due after its last clause is
	dropped when the caller does not pause.
- Only a thread the script's main body runs on pauses. A lambda .NET runs on another thread, or the body of an `async`
	call on a thread of its own, traces at the setting but does not pause. Each traced line is written whole.
- Where the host gives no script threads, a body runs on the main body's thread, and pauses there.
- At the end of the input pausing turns off, and the trace runs on.

### What it needs

- A run whose host gives no input is [RQ1015](../diagnostics/RQ1015.md) at the `trace ?`, or before the script starts when
	the host starts it pausing.
- Each typed line is an `interpret`, so a host that does not allow `interpret` makes `trace ?`
	[RQ0178](../diagnostics/RQ0178.md).
- The code of an `interpret` may turn pausing on only in a script with a `trace ?` of its own, or one its host starts
	pausing ([RQ0200](../diagnostics/RQ0200.md)). The code's own clauses do not pause.
- A script with a `trace ?` keeps the variables a pause can reach where a typed line can reach them. So does one its
	host starts pausing (`ReqqEngine.TracePauses`, or `reqq --trace ?results`). It is a small cost, which a script without
	`trace ?` does not pay.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0178](../diagnostics/RQ0178.md) | `trace ?` in a host that does not allow `interpret` |
| [RQ0196](../diagnostics/RQ0196.md) | a setting that is not one of the words |
| [RQ0200](../diagnostics/RQ0200.md) | `trace ?` in the code of an `interpret` whose run cannot pause |
| [RQ1013](../diagnostics/RQ1013.md) | a `trace value` that names no setting |
| [RQ1015](../diagnostics/RQ1015.md) | `trace ?` with no input |

## See also

- [When something goes wrong](../guide/start/when-it-goes-wrong.md#follow-the-script-with-trace): finding a mistake with
	`trace`.
- [The `reqq` command](command.md): `--trace`.
- [Running text as code](interpret.md): what a typed line is.
