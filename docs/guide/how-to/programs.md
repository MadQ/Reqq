# Programs

How to run other programs from a script, give them arguments and input, and read what they write. The command examples are for
Windows. They run `git`, `dotnet` and what cmd.exe has.

Scripts and runs are shown together here: first the script, then what a real run of it wrote.
Save the script under the name in the run.

## Run a program

`address shell` runs a program and waits for it to end. Start `reqq` with `--address shell`, which lets the script run programs.

```text
address shell "git --version"
say "git has run"
```

```text
> reqq --address shell version.reqq
git version 2.56.1.windows.1
git has run
```

The command's first word is the program, and the others are its arguments. The program is looked for on the `PATH` alone, not in the
current folder. Name one that is elsewhere with its folder: `.\\tool`, or `\"C:\\My Tools\\tool.exe\"` in quotes when there is a
blank. In a Reqq string, `\\` is one backslash.

No shell reads the command: `|`, `>` and `*` reach the program as plain text, and a built-in such as `dir` is not found. For those,
see [a built-in or a `.cmd` file](#run-a-shells-built-in-or-a-cmd-file).

> [!TIP]
> **One key, or no sandbox at all.**
>
> Running programs is yours to allow. Without the option, `reqq` asks at a console: answer `a` and it asks about this script
> again only for something new. Where it cannot ask, as in a scheduled task, the script does not run, and the last line names the option. Too
> strict for you? [Turn the sandbox off](../../language/command.md#no-sandbox).

## Check the exit code

The value of `address shell` is the program's exit code, an `int`.

```text
code = address shell "git rev-parse --verify no-such-branch"
say "exit code:" code
```

```text
> reqq --address shell code.reqq
fatal: Needed a single revision
exit code: 128
```

A code other than 0 is no error to Reqq, so the script goes on. Decide what it means, or [stop there](#stop-when-a-program-fails).

## Capture what a program writes

`address capture` gives a tuple of the exit code and the output, as `(code, output)`.

```text
(code, output) = address capture "git --version"
say "exit code:" code
say "version:" output.Substring("git version ".Length)
```

```text
> reqq --address shell capture.reqq
exit code: 0
version: 2.56.1.windows.1
```

- One line break at the end of the output is removed. All else is as the program wrote it.
- The output arrives when the program has ended. For one that shows progress or asks questions, use `shell`.
- **Error output is not captured.** It goes to the same place as the script's own error output. To capture it,
	go through cmd.exe, which joins it to the output with `2>&1`. Put no value there that you did not write:
	[cmd.exe reads it as commands](#run-a-shells-built-in-or-a-cmd-file).

```text
(code, output) = address capture "git rev-parse --verify no-such-branch"
say "captured:" output.Length "characters"
(code, output) = address capture "cmd /c git rev-parse --verify no-such-branch 2>&1"
say "captured:" output
```

```text
> reqq --address shell err.reqq
fatal: Needed a single revision
captured: 0 characters
captured: fatal: Needed a single revision
```

## Read the output line by line

Split the output at line feeds. `TrimEntries` takes off the `\r` that Windows programs put before them.

```text
(code, output) = address capture "cmd /c dir /b Photos"
do line over output.Split('\n', RemoveEmptyEntries or TrimEntries)
	if line.EndsWith(".jpg") then say "picture:" line
end
```

```text
> reqq --address shell lines.reqq
picture: beach.jpg
picture: cat.jpg
```

`TrimEntries` also takes blanks off the start of each line. Where they matter, as in `git status --short`, use
`output.ReplaceLineEndings("\n").Split('\n', RemoveEmptyEntries)`.

## Give a program input

`with input` gives the program its standard input: a string as it is, or a list as a line for each value.

```text
names = ["pear", "fig", "apple"]
address shell "findstr p" with input names
```

```text
> reqq --address shell input.reqq
pear
apple
```

It works with `capture` too. The text is sent as UTF-8, which some older Windows programs don't expect; see
[running programs](../../language/command.md#running-programs).

## Pass arguments with blanks, or a list of them

A value in `{…}` is one argument, whatever it holds. A list is an argument for each of its values. For an argument written out in
the command, put it in `\"` quotes.

`git rev-parse --sq-quote` writes back the arguments it got, each in single quotes, so it shows what arrives:

```text
name = "Summer 2026"
address shell $"git rev-parse --sq-quote {name} \"two words\" plain words"
files = ["a.txt", "old notes.txt"]
address shell $"git rev-parse --sq-quote {files}"
```

```text
> reqq --address shell blanks.reqq
 'Summer 2026' 'two words' 'plain' 'words'
 'a.txt' 'old notes.txt'
```

- A list stands alone, with blanks around it. Text or quotes against it are an `ArgumentException`.
- A value that starts with `-` may be read as an option. Put `--` before it where the program takes that, as in
	`$"git clone -- {url}"`.
- The command must be written as a string, not built with `||` or held in a variable
	([RQ0176](../../diagnostics/RQ0176.md)).

## Hand on the script's own arguments

`{args}` passes what the script was given. With `exit` before the command, the script also ends with the program's exit code.

```text
exit address shell $"git {args}"
```

```text
> reqq --address shell pass.reqq --version
git version 2.56.1.windows.1
> reqq --address shell pass.reqq rev-parse --verify no-such-branch
fatal: Needed a single revision
> $LASTEXITCODE
128
```

## Run a shell's built-in or a .cmd file

Run the shell and give it the command: `cmd /c` on Windows, `sh -c "…"` on Linux and macOS. A `.cmd` or `.bat` file named as the
program is refused, and without its ending it is not found. `npm` on Windows is usually such a file: write `cmd /c npm …`.

```text
address shell "cmd /c echo hello from cmd"
address shell "cmd /c .\\greet.cmd \"Ada Lovelace\""
```

```text
> type greet.cmd
@echo off
echo Hello, %~1!
> reqq --address shell cmd.reqq
hello from cmd
Hello, Ada Lovelace!
```

Write `.\` before a file in the current folder: some setups stop cmd.exe from looking there.

> [!WARNING]
> **cmd.exe reads your values as commands.**
>
> After `cmd /c`, a value with `&` or `|` in it can run another command, one with `>` can overwrite a file, and `%NAME%` is
> replaced. Quotes around the value don't make it safe. Don't put text there that you did not write: run the program itself,
> without cmd.exe. The same goes for a value inside the command of `sh -c`.

This runs `ver`, which the value should not be able to do:

```text
value = "x&ver"
address shell $"cmd /c echo {value}"
```

```text
> reqq --address shell inject.reqq
x

Microsoft Windows [Version 10.0.26300.10251]
```

## Run in another folder

A command has no setting for this. Many programs take the folder as an argument, which is the easiest way:
`$"git -C {folder} status"`.

For other programs, change the current folder of `reqq`, which programs start in. It stays changed for the rest of the script, and
relative paths in the script follow it. It needs a grant for `System.IO.Directory`: answer `a` when `reqq` asks, or
[turn the sandbox off](../../language/command.md#no-sandbox).

```text
use System.IO.Directory

Directory.SetCurrentDirectory("Photos")
address shell "cmd /c dir /b"
```

```text
> reqq --address shell --allow System.IO.Directory folder.reqq
beach.jpg
cat.jpg
notes.txt
```

## Set an environment variable for a program

This too is a detour: set the variable in `reqq`, and the programs it starts after that get it. It needs a grant for
`System.Environment`.

```text
use System.Environment

Environment.SetEnvironmentVariable("GREETING", "ahoy")
address shell "cmd /c set GREETING"
```

```text
> reqq --address shell --allow System.Environment env.reqq
GREETING=ahoy
```

Set it to `null` to take it away again. The window you started `reqq` from is not changed.

## Stop when a program fails

Put the command in a procedure that checks the exit code. It takes the program and its arguments as one list.

```text
run(["git", "--version"])
run(["git", "rev-parse", "--verify", "no-such-branch"])
say "not reached"

procedure run(words as array of string)
	code = address shell $"{words}"
	if code <> 0 then do
		warn "failed with exit code" code
		exit code
	end
end run
```

```text
> reqq --address shell stop.reqq
git version 2.56.1.windows.1
fatal: Needed a single revision
failed with exit code 128
```

## Handle a program that isn't there

A program that cannot be started is an error at the command, which ends the script unless you catch it.

```text
try
	address shell "no-such-program --version"
catch e
	say "could not start:" e.Message
end
```

```text
> reqq --address shell missing.reqq
could not start: There is no program 'no-such-program' in the folders of PATH.
```

That `catch` takes any error. To take only this one, write `catch e as Win32Exception`, with
`use System.ComponentModel.Win32Exception` at the top. It is one more grant, settled with the same `a`, or by
[turning the sandbox off](../../language/command.md#no-sandbox).

## Run several programs at once

Start each command from an `async procedure`, then `await` the results.

```text
programs = ["git", "dotnet", "no-such-program"]
started = programs.Select(lam p to version(p)).ToArray() -- starts them all now, not one by one below
do task over started
	say await task
end

async procedure version(program as string)
	try
		(code, output) = address capture $"{program} --version"
		return program || ":" output
	catch e
		return program || ": not found"
	end
end version
```

```text
> reqq --address shell several.reqq
git: git version 2.56.1.windows.1
dotnet: 11.0.100
no-such-program: not found
```

[Run programs at the same time](../tutorials/programs-at-once.md) builds this up step by step.

## Not covered here

- Every rule of `shell` and `capture`, Ctrl+C included: [running programs](../../language/command.md#running-programs).
- `do address`, and commands a host adds: [host commands](../../language/address.md).
- Catching and cleaning up: [Errors](errors.md).
- Running a script from a scheduled task or a build: [Schedule a script and use it from CI](schedule-and-ci.md).
