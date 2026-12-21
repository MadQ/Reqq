# The `reqq` command

`reqq` runs a Reqq script, or starts the [REPL](../repl/README.md). Why it behaves as it does: [language design §12](../design/language-design.md#the-reqq-command).

```text
reqq [options] [<script> [arguments]]
```

With no script, `reqq` starts the REPL when it is run at a console. When its input is piped in,
it runs the input as a script, as `reqq -` does: `reqq < hello.reqq` runs `hello.reqq`.

| Argument | Meaning |
|---|---|
| `<script>` | The script's path, or `-` to read it from standard input. |
| `[arguments]` | The script's arguments, which it reads with [`parse arg`](parsing.md#script-arguments). |
| `--tier <tier>` | `tiered` (the default: interpreted, and compiled to IL once a run gets hot: its calls, and the runs after it, then run compiled), `interpreter` or `compiled`, the IL tier. All give the same results. |
| `--trace <setting>` | Starts the script with a [trace](syntax.md#trace) setting, `off`, `labels`, `all` or `results`, as if its first clause were `trace` with it. The trace lines go to standard error, so `reqq s.reqq > out` keeps only what the script says. With no script, the REPL's entries start with it. |
| `--allow <name>` | Lets the script use a .NET type beyond the safe core, by its full name, such as `System.IO.File`, or the public types of a namespace, when the name is no type, such as `System.IO`. A type outside the core library needs its assembly-qualified name, and a namespace outside it its assembly's name after a comma (`'Acme.Tools, Acme'`). A namespace is that namespace alone, none below it. Repeat it for more. |
| `--version` | Shows the version. |
| `-h`, `--help` | Shows the usage. |

Options come before the script. Everything after the script's path is the script's, word for
word, even a word that looks like an option: in `reqq find.reqq --tier x`, the script gets
`--tier` and `x`, and the command runs on the default tier. Each word of the command line is one
argument, so a quoted `"two words"` stays whole for `parse arg a, b`.

## Exit code

| The script… | Exit code |
|---|---|
| ends with `exit n`, an integer that fits an `int` | `n` |
| ends with `exit` and another value, such as `exit "done"` | 0, and the value is written to standard output as `say` writes it |
| ends without a value | 0 |
| has a compile-time error (it does not run) | 1 |
| ends with a run-time error | 1 |
| is stopped with Ctrl+C (RQ1010) | 130 |
| cannot be run: an unknown option, a missing file | 1 |

Ctrl+C stops a script at its next loop pass, `jump`, call or `interpret`, reports RQ1010 where it
stopped, and runs its `finally` blocks on the way out
([language design §7, Cancellation](../design/language-design.md#cancellation)). A second Ctrl+C,
for a script waiting in a .NET call that has not stopped yet, ends `reqq` at once.

On Linux and macOS the shell sees only the low 8 bits of the exit code, from 0 to 255: `exit 256`
reads as 0 there, and `exit -1` as 255. Windows passes the whole `int` on.

## Input and output

A script's `parse pull` reads standard input, a line at a time ([parsing](parsing.md#input-lines)):
piped in, it is read as UTF-8, as a script's source is; at a console, what its user types. A script
read from standard input with `-` has used it up, so its `parse pull` reads the end at once.

Output that is redirected, to a file or a pipe, is UTF-8 without a BOM, on standard output and
standard error alike, so `reqq s.reqq > out.txt` keeps every character the script says. At a
console, output is in the console's own encoding, which `reqq` leaves as it is: on Windows, a
console that is not UTF-8 shows a character it lacks as `?`.

What the script says goes to standard output. Diagnostics and run-time errors go to standard
error, one per line, in the form compilers use, which editors and build logs link to the place:

```text
hello.reqq(2,5): error RQ0100: 'nope' has not been declared or assigned before this.
deep.reqq(2,3): error RQ1003: More than 1,000 procedure calls deep: is a recursion missing its end?
divide.reqq(3,1): error DivideByZeroException: Attempted to divide by zero.
```

Lines count from 1, and columns count characters (UTF-16, as editors do) from 1. A script read
from standard input is called `<stdin>`. Reqq's own errors show their ID; a .NET exception shows
its type's name, at the statement that threw it or called the .NET code that did.

The command's own errors, about its command line or the script's file, have IDs too, from RQ9000
up, which it shares with the REPL: an option written wrong ([RQ9005](../diagnostics/RQ9005.md)), a
type or namespace `--allow` cannot grant ([RQ9002](../diagnostics/RQ9002.md), as `#allow`'s), and a
script that cannot be read ([RQ9003](../diagnostics/RQ9003.md), as `#load`'s). Nothing runs, and the
exit code is 1:

```text
reqq: error RQ9005: no option '--frob'; 'reqq --help' lists them
```

When a script needs types or namespaces the command did not grant, whether its `use` asks for them
([RQ0177](../diagnostics/RQ0177.md)) or it uses them ([RQ0133](../diagnostics/RQ0133.md)), the
last line says which options grant them, ready to paste:

```text
reqq: to grant what the script needs, run it with --allow System.IO.Directory --allow System.IO.File
```

A type outside the core library comes with its assembly's name, and so does a namespace the core library
has no types in, and a name with a blank or a
backtick (a generic type's `` `1 ``) is in single quotes, which PowerShell and the POSIX shells pass on as it is.
