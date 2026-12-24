# Run programs at the same time

This tutorial builds a tool that runs a program once for each line of input, a few at a time: a ping for each server, a check for
each name. The output of each program comes out in one piece, in the order of the lines.

The finished script is [`samples/each.reqq`](../../../samples/each.reqq). This is a real run of it, in PowerShell. It asks
`git` whether each line of `names.txt` is a valid branch name:

```text
> Get-Content names.txt
main
feature/login
bad..name
> $grants = '--address', 'shell', '--allow', 'System.ComponentModel.Win32Exception', '--allow', 'System.Threading.Tasks'
> Get-Content names.txt | reqq @grants each.reqq git check-ref-format --branch '{}'
== main
main
fatal: 'bad..name' is not a valid branch name
== feature/login
feature/login
== bad..name failed with 128
3 run, 1 failed
```

You need [the `reqq` command](../start/first-script.md), and Git for this example. Any program will do in its place.

Running programs is something you allow: `--address shell` lets a script run them, and `--allow` grants .NET types. Together
these are the script's *grants*. With piped input `reqq` can't ask, so the options say it. Run once without a pipe
(`reqq each.reqq git --version`), and `reqq` asks: answer `a`, and later piped runs need no options. Ctrl+Z and Enter ends the
lines you would type.

> [!TIP]
> **Too strict for you? Turn it off.**
>
> `reqq --dangerously-grant-all` runs a script with no questions, and `reqq --footgun-mode on` does so for every run.
> Either way the script can do anything you can. See [No sandbox](../../language/command.md#no-sandbox).

## Build each command

The script's arguments are the program and what to give it. `{}` stands for the line of input. With no `{}`, the line goes last.

This step only shows the commands. Save it as `step.reqq`, and run `Get-Content step.txt | reqq step.reqq git log '{}'`, where
`step.txt` holds the two lines `main` and `two words`, with an empty line between them:

<!--
-- argument: git
-- argument: log
-- argument: {}
-- input: main
-- input:
-- input: two words
-->
```rexx
command = args
if command.Length = 0 then do
	warn "usage: each program [arguments]"
	exit 2
end
if not command.Any(.Contains("{}")) then command = [..command, "{}"]

do forever
	parse pull line
	if line is null then leave
	if line.Trim() = "" then iterate
	words = command.Select(lam word to word.Replace("{}", line))
	say String.Join(" ", words.Select(lam word to "[" || word || "]"))
end
```

```output
[git] [log] [main]
[git] [log] [two words]
```

- `parse pull line` reads a line of input. After the last one, `line` is null. `iterate` skips an empty line.
- `.Contains("{}")` is short for a [lambda](../../language/lambdas.md) that asks each word whether it contains `{}`.
- `[..command, "{}"]` is a new list: all of `command`, then `{}`.
- `two words` stays one argument. The line replaces `{}` inside a word, and is never split.

> [!IMPORTANT]
> **Put `{}` in quotes in PowerShell.**
>
> Write `'{}'`, and `'user@{}'` for a `{}` inside a word. Without quotes, PowerShell reads `{}` as a block of code of its own and
> gives the program other arguments. cmd.exe and bash take it as it is.

## Keep a few on their way

An [`async procedure`](../../language/procedures.md#async-procedure) gives a task when it is called: the promise of a value that
comes later. It runs until it has to wait, then its caller goes on. So several can be under way at once, and
[`await`](../../language/expressions.md#await) waits for one to finish.

The script keeps the tasks in a queue, which gives back first what went in first. When as many are running as may, it waits for
the oldest before it starts another. This step stands in for a program with `Task.Delay`, which waits a number of milliseconds.
Put `pelican`, `cod`, `eel` and `sturgeon` in `step.txt`, a line each, and run
`Get-Content step.txt | reqq --allow System.Threading.Tasks step.reqq`:

<!--
-- grant: System.Threading.Tasks
-- input: pelican
-- input: cod
-- input: eel
-- input: sturgeon
-->
```rexx
use System.Threading.Tasks

atOnce = 2
running = Queue of (Task of string)()
do forever
	parse pull line
	if line is null then leave
	if running.Count = atOnce then say await running.Dequeue()
	running.Enqueue(run(line))
end
do while running.Count > 0
	say await running.Dequeue()
end

async procedure run(line as string) as string
	say "  start" line
	await Task.Delay(line.Length * 20)
	return "done" line
end run
```

```output
  start pelican
  start cod
done pelican
  start eel
done cod
  start sturgeon
done eel
done sturgeon
```

- Only two run at once: `eel` starts after `pelican` is done.
- `cod` is quicker than `pelican`, but its result waits its turn. That keeps the results in the order of the lines.
- The second loop reads what is still running after the last line.

A queue that waits for its oldest task is simple, and has a price: when the oldest is slow, a place that has become free stays
empty until it is done.

## Run the program

[`address capture`](../../language/command.md#capturing-the-output) runs a program and gives its exit code and its output. The
words of the command are a list in a hole, `$"{words}"`, so each word reaches the program as one argument, whatever it holds.

<!-- from: samples/each.reqq -->
```rexx
-- It runs until the program has started, and then goes back to its caller, which starts the next one.
async procedure run(command as array of string, line as string) as (line as string, code as int, output as string)
	words = command.Select(lam word to word.Replace("{}", line))
	try
		(code, output) = address capture $"{words}" with input "" -- the lines are for this script, not for the program
		return (line, code, output)
	catch e when e is Win32Exception or ArgumentException -- not found, or a .cmd file, which only cmd can run
		return (line, -1, e.Message)
	end
end run
```

A nonzero exit code is no error: the script gets the number and decides. A program that can't start at all raises a
`Win32Exception`, which the procedure turns into the code -1 with the message as its output. A `.cmd` or `.bat` file is refused
with an `ArgumentException`, which becomes a -1 too:
[Run a shell's built-in or a .cmd file](../how-to/programs.md#run-a-shells-built-in-or-a-cmd-file) says what to do instead.

`show` writes a heading for each line, counts, and writes what the program wrote:

<!-- from: samples/each.reqq -->
```rexx
procedure show(done as (line as string, code as int, output as string)) expose runs, failures
	runs += 1
	if done.code = 0 then say "==" done.line
	else do
		failures += 1
		say "==" done.line "failed with" done.code
	end
	if done.output <> "" then say done.output
end show
```

`expose` lets the procedure change the script's `runs` and `failures`. With a program that isn't there, a run looks like this:

```text
> 'a' | reqq @grants each.reqq no-such-program
== a failed with -1
There is no program 'no-such-program' in the folders of PATH.
1 run, 1 failed
```

In the run at the top, `fatal: …` came out before its own heading. `address capture` takes only the program's normal output.
What it writes to its error output goes straight to the screen, as soon as it is written.

## Choose how many

The last part is the option `-j`, which says how many run at once. It is taken off the front of the arguments:

<!-- from: samples/each.reqq -->
```rexx
atOnce = 4
command = args
if command.Length > 0 and command[0] = "-j" then do
	if command.Length < 2 or not int.TryParse(command[1], out atOnce) or atOnce < 1 then usage()
	command = command.Skip(2).ToArray() -- its places are used below
end
if command.Length = 0 then usage()
if not command.Any(.Contains("{}")) then command = [..command, "{}"]
```

`int.TryParse(…, out atOnce)` reads a number and says whether it could. `usage`, at the end of the script, writes how to call it
and ends with `exit 2`.

More at once saves time when the programs spend it waiting. Eight lines of `127.0.0.1` for `ping -n 3` took about 17 seconds with
`-j 1`, and under 5 with `-j 4`, on the machine where this was tried:

```powershell
Get-Content servers.txt | reqq @grants each.reqq -j 4 ping -n 3 '{}'
```

## The whole script

<!-- from: samples/each.reqq -->
```rexx
-- each: runs a program once for each line of input, several at the same time.
--
--   each [-j count] program [arguments]
--
--   -j  how many run at the same time, 4 unless given
--
-- {} in an argument stands for the line. Without any, the line is the last argument:
--
--   Get-Content servers.txt | reqq each.reqq ping -n 1 '{}'
--
-- The output of each program comes out in one piece, in the order of the lines; what it writes as errors comes out
-- when it writes it. A line is one argument
-- whatever it holds, and empty lines are left out. The exit code is 1 when a program failed or couldn't start, and
-- 2 for a wrong command line.

use System.ComponentModel.Win32Exception, System.Threading.Tasks

atOnce = 4
command = args
if command.Length > 0 and command[0] = "-j" then do
	if command.Length < 2 or not int.TryParse(command[1], out atOnce) or atOnce < 1 then usage()
	command = command.Skip(2).ToArray() -- its places are used below
end
if command.Length = 0 then usage()
if not command.Any(.Contains("{}")) then command = [..command, "{}"]

running = Queue of (Task of ((line as string, code as int, output as string)))()
runs = 0
failures = 0
do forever
	parse pull line
	if line is null then leave
	if line.Trim() = "" then iterate
	-- When as many run as may, the oldest has to end before another starts.
	if running.Count = atOnce then show(await running.Dequeue())
	running.Enqueue(run(command, line))
end
do while running.Count > 0
	show(await running.Dequeue())
end
say $"{runs} run, {failures} failed"
if failures > 0 then exit 1

-- It runs until the program has started, and then goes back to its caller, which starts the next one.
async procedure run(command as array of string, line as string) as (line as string, code as int, output as string)
	words = command.Select(lam word to word.Replace("{}", line))
	try
		(code, output) = address capture $"{words}" with input "" -- the lines are for this script, not for the program
		return (line, code, output)
	catch e when e is Win32Exception or ArgumentException -- not found, or a .cmd file, which only cmd can run
		return (line, -1, e.Message)
	end
end run

procedure show(done as (line as string, code as int, output as string)) expose runs, failures
	runs += 1
	if done.code = 0 then say "==" done.line
	else do
		failures += 1
		say "==" done.line "failed with" done.code
	end
	if done.output <> "" then say done.output
end show

procedure usage()
	warn "usage: each [-j count] program [arguments]"
	exit 2
end usage
```

### What to watch

**The programs get an empty input.** Without `with input ""`, they would share the script's input. One that reads it, such as
`findstr` with no file, could then take lines that were meant for the script, and fewer programs would run than you have lines.
See [running programs](../../language/command.md#running-programs).

**A line can look like an option.** A line such as `--all` is one argument, and the program still reads it as its option. Where
the program takes `--` as the end of its options, put it before the line: `git log -- '{}'`.

**A shell reads the line as its own text.** A program gets a line as one argument. A shell such as `cmd /c` or `sh -c` then
reads that argument as commands, so a line like `x&ver` runs `ver`. Name the program itself, not a shell, when the lines come
from someone else.

## Make it your own

**Another default.** Change `atOnce = 4`. `Environment.ProcessorCount` gives the number of processors, and needs the grant
`System.Environment`.

**Only the failures.** In `show`, add `if done.code = 0 then return` after `runs += 1`.

**Another job.** Other programs work the same way, such as `reqq each.reqq git -C '{}' status --short` with a list of folders.
