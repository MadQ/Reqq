# Running text as code: `interpret`

`interpret` takes a string of Reqq code, compiles it when the statement runs, and runs it. It is for code a script does
not have until it runs, such as a formula a user typed ([language design §9](../design/language-design.md#9-interpret)).

```rexx
operation = "*"
interpret "say 6" operation "7"
```

```output
42
```

> [!IMPORTANT]
> **The text is run as code.**
>
> It can do whatever the script's grants allow, so take care with text from someone you do not trust.

## Giving the code variables

The code does not see the script's variables. `expose` and `using` give it some of them: it may assign the ones `expose`
lists, and only read the ones `using` lists.

```rexx
total = 10
factor = 3
interpret "total = total * factor" expose total using factor
say total
```

```output
30
```

An `interpret` is written `interpret code [expose names] [using names]`. It may have either list, or both, in either
order. Names are separated by commas.

- A listed variable is shared with the code, not copied. What the code assigns is what the script reads afterwards. A
	lambda the code makes keeps sharing the variable after the code ends.
- Assigning a `using` variable in the code, in any way, is [RQ0179](../diagnostics/RQ0179.md). Only the variable is
	read-only: the code may still change the object it holds.
- `using` gives the code a constant as its value, which the code reads as a variable. `expose` cannot give one
	([RQ0193](../diagnostics/RQ0193.md)).
- Each name must be a variable that can be used where the `interpret` is ([RQ0100](../diagnostics/RQ0100.md)), listed once
	([RQ0180](../diagnostics/RQ0180.md)).
- A variable that may not be assigned there, such as a `do using` or read-only variable, cannot be `expose`d
	([RQ0181](../diagnostics/RQ0181.md)).
- In the code, a listed variable is a top-level variable. The code's procedures `expose` it to see it, and the code's own
	`interpret` may list it again.

## What the code is

The code is a `string`, or a `dynamic` value that holds one, which is checked when the `interpret` runs. Any other type
is [RQ0102](../diagnostics/RQ0102.md), as a number is not text. A null string is empty code, which does nothing.

The code's other variables and procedures are its own, and are gone when it ends. It sees none of the script's
procedures, and its constants only through `using`. [Names a host exposes](expose.md) and
[`args` and `script`](parsing.md#script-arguments) it sees without a list.

It is part of the script's run:

- Its `say` writes to the script's output.
- Its `parse arg` reads the script's arguments.
- It has the script's grants and [`address`](address.md) environments.
- `exit` in it ends the script. `return` at its top level ends the code alone.
- It takes the script's `#abutment` and `#checked` modes and its culture, unless it starts with
	[directives](source.md#directives) of its own.
- It may start with [`use`](use.md) and [`requires`](requires.md#in-the-repl-and-in-interpret). The `reqq` command loads its
	modules from the script's folder only.

It runs on the interpreter, whichever tier runs the script. Each `interpret` counts as a call, so code that interprets
itself without end is [RQ1003](../diagnostics/RQ1003.md).

## When the code fails

Code that does not compile is the run-time error [RQ1009](../diagnostics/RQ1009.md). Its message lists the code's errors,
with their places in the code. A run-time error in the code is that error, placed at the `interpret`. A
[`catch`](try.md) handles either.

```rexx
try
	interpret "say total"
catch e as ReqqException
	say e.Id
end
```

```output
RQ1009
```

A type the code needs and the host did not grant is in the error's `MissingGrants`. The `reqq` command does not
ask for it, as the script is already running, but prints the `--allow` options that grant it. You can
also [turn the sandbox off](command.md#no-sandbox).

## Turning `interpret` off

A host can turn `interpret` off (`ReqqEngine.AllowInterpret`). Then each one is [RQ0178](../diagnostics/RQ0178.md), and
the script does not compile.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0100](../diagnostics/RQ0100.md) | a listed name that is not a variable |
| [RQ0102](../diagnostics/RQ0102.md) | code that is not a string |
| [RQ0178](../diagnostics/RQ0178.md) | an `interpret` the host does not allow |
| [RQ0179](../diagnostics/RQ0179.md) | the code assigns a `using` variable |
| [RQ0180](../diagnostics/RQ0180.md) | a variable listed twice |
| [RQ0181](../diagnostics/RQ0181.md) | `expose` of a variable that may not be assigned there |
| [RQ0193](../diagnostics/RQ0193.md) | `expose` of a constant |
| [RQ1003](../diagnostics/RQ1003.md) | calls, `interpret`s among them, nested too deeply |
| [RQ1009](../diagnostics/RQ1009.md) | code that does not compile |

## See also

- [Procedures](procedures.md#variables-and-expose): `expose` on a procedure.
- [Errors](try.md): catching what the code throws.
- [Coming from Rexx](../guide/from/rexx.md#interpret-sees-nothing-of-yours): how this differs.
