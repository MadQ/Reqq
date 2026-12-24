# Run scripts by name, by double-click and in the preview pane

Once a script is saved, you can run it by its path, by its name alone, or with a double-click. This page shows each way, what a
script gets as its arguments, and how another script or a scheduled task runs it.

It needs the `reqq` command: see [Install it, and run a first script](first-script.md).

## Run a script by its path

Give `reqq` the script, then the script's arguments. Save this as `show.reqq`:

<!--
-- argument: src
-- argument: two words
-->
```rexx
-- Shows the arguments it was given, one to a line.
say args.Length "arguments"
do arg over args
	say "-" arg
end
```

`reqq show.reqq src "two words"` prints:

```output
2 arguments
- src
- two words
```

Quotes keep an argument with blanks whole. Everything after the script's path belongs to the script, even words that look like
options of `reqq`; put `reqq`'s own options before the path. [Script arguments](../../language/parsing.md#script-arguments) shows
other ways to read them.

## Run it by its name (Windows)

Register once:

```powershell
reqq --register
```

In the REPL, `#register` does the same. It is for your user account alone, so it needs no administrator. If there are several
editors on your machine, it asks which one to use for editing scripts. Then open a new terminal, and a script runs by its name,
like a `.cmd` file:

```powershell
.\show src "two words"    # PowerShell: a script in the current folder
show src "two words"      # cmd; and PowerShell, for a script on the PATH
```

Pipes, redirection and the exit code work as they do with a `.cmd` file. There is no place for `reqq`'s own options in this form,
so a script that needs more than the safe core asks before it runs. Press `a` and Enter to allow it for that script from then on,
or turn the questions off for good with [`reqq --footgun-mode on`](../../language/command.md#footgun-mode). With input piped in,
`reqq` can't ask and the script fails, so answer once without the pipe first. To give options, run `reqq` with the path instead.

The `reqq` you register with is the one that runs your scripts. Build it in a folder where it will stay, and register again after
you move it.

## Double-click it

After registering, a double-click on a `.reqq` file runs it. The window stays open until you press a key, so you can read what the
script said, and its errors.

A double-click passes no arguments. A script that needs a value can ask for it instead. Save this as `greet.reqq`:

<!--
-- input: Ada
-->
```rexx
-- Greets a name, and asks for it when none was given.
parse arg name
if name = "" then do
	say "Who are you?"
	parse pull name
end
say "Hello," name || "!"
```

With `Ada` typed at the question, it prints:

```output
Who are you?
Hello, Ada!
```

A script that uses files, programs or the network asks in that window before it runs. The answer `a` works there too, and so does
[turning the questions off for good](../../language/command.md#footgun-mode).

## Use the menu

A right click on a `.reqq` file offers these; on Windows 11, look under `Show more options` too:

- `Run`;
- `Run as administrator`, which keeps [answers of its own](../../language/command.md#elevated-runs) to the questions;
- `Edit with …`, which opens the script in the editor chosen when you registered. To choose another, register again at a
	terminal.

If you chose another program for `.reqq` files in Windows' `Open with`, that choice wins, for a double-click and for a name.
`--register` tells you how to change it.

## Read it in the preview pane

Turn on Explorer's preview pane (Alt+P) and select a script. You see its text; nothing in it runs.

The colors come from a previewer of `reqq`'s own, for x64 Windows. It is a separate library, `reqq-preview.dll`, which a `reqq`
you build yourself has only after an extra step that needs Visual Studio's C++ tools. Without it, the text is shown with no colors
of Reqq's. [Running a script by its name](../../language/command.md#running-a-script-by-its-name) has the steps, and what to do when
you replace the library.

## Linux and macOS

There is nothing to register. Start the script with a shebang line, make it executable, and have `reqq` on your `PATH`:

```bash
printf '#!/usr/bin/env reqq\nsay "Ahoy"\n' > ahoy.reqq
chmod +x ahoy.reqq
./ahoy.reqq
```

Save the file with LF line endings, as for any script with a shebang line. Reqq itself
[skips that line](../../language/lexical-structure.md), so the same script also runs as `reqq ahoy.reqq`.

## Run it from another script

`exit` ends a script with an exit code. Save this as `check.reqq`:

<!--
-- argument: Ada
-->
```rexx
-- Greets a name; without one, ends with exit code 2.
if args.Length = 0 then do
	say "usage: check <name>"
	exit 2
end
say "Hello," args[0]
```

```output
Hello, Ada
```

A shell reads the code after the run: `$LASTEXITCODE` in PowerShell, `%errorlevel%` in cmd, `$?` in bash. Without an `exit` the
code is 0, or what the script's [`main`](../../language/parsing.md#main) returns, and a script that fails gives 1. See [exit code](../../language/command.md#exit-code).

A Reqq script can run another and get the code. Save this as `caller.reqq`, beside `check.reqq`:

```text
code = address shell "reqq check.reqq"
say "check gave" code
```

Running programs is a grant: `reqq caller.reqq` asks first, and `a` settles it for this script. You can also give it on the command
line, or [turn the sandbox off](../../language/command.md#no-sandbox):

```text
> reqq --address shell caller.reqq
usage: check <name>
check gave 2
```

`reqq` must be on the `PATH` here, and `check.reqq` is looked for in the folder you run this from, not in `caller.reqq`'s. Give a
full path to run it from anywhere. [Running programs](../../language/command.md#running-programs) has the rest.

## Run it from a scheduled task

A task has no one to answer a question, and shows no output. In the task's action, give full paths, `--no-ask`, and a file for the
output:

| Field | Value |
|---|---|
| Program | `cmd.exe` |
| Arguments | `/c "C:\Users\you\reqq\reqq.exe --no-ask C:\Scripts\report.reqq > C:\Scripts\report.log 2>&1"` |
| Start in | `C:\Scripts` |

A script that lacks a grant then fails, and the log says which options it needs. Without *Start in*, the script's relative file
names are looked up in Windows' own folder.

Give the grants in one of two ways:

- Put them before the script, such as `--allow System.IO.File` or `--address shell`.
- Run the script once at a terminal, by the same path, and answer `a`. The task must run as the same user. A task with *Run with
	highest privileges* needs the answer from a terminal run as administrator, and needs it again after each edit of the script
	([elevated runs](../../language/command.md#elevated-runs)).

The task gets the script's exit code from `reqq`.

## Take the registration back

```powershell
reqq --unregister
```

`#unregister` does the same in the REPL. `.reqq` files and the preview pane go back to what had them before, if anything did. A
choice you made in `Open with` stays.

## What next

- [The `reqq` command](../../language/command.md) lists every option.
- [When it goes wrong](when-it-goes-wrong.md).
