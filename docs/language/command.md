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
| `--tier <tier>` | `tiered` (the default: interpreted, and compiled to IL once a run gets hot: its calls and loops then go on compiled), `interpreter` or `compiled`, the IL tier. All give the same results. |
| `--trace <setting>` | Starts the script with a [trace](trace.md) setting, `off`, `labels`, `all` or `results`, as if its first clause were `trace` with it. The trace lines go to standard error, so `reqq s.reqq > out` keeps only what the script says. With no script, the REPL's entries start with it. |
| `--allow <name>` | Lets the script use a .NET type beyond the safe core, by its full name, such as `System.IO.File`, or the public types of a namespace, when the name is no type, such as `System.IO`. A type outside the core library needs its assembly-qualified name, and a namespace outside it its assembly's name after a comma (`'Acme.Tools, Acme'`). A namespace is that namespace alone, none below it. A name that ends in `.dll` is the file of a [library the script requires](libraries.md#allowing-it). `package:Dapper@2.1.35` is a [package it requires](packages.md#allowing-it), and `feed:` with an address or a folder a [source of packages](packages.md#where-packages-come-from) that only the script's `nuget.config` names. Repeat it for more. |
| `--address shell` | Lets the script [run programs](#running-programs) with `address shell` and `address capture`. With no script, the REPL's entries may. |
| `--build` | [Makes a program of the script](#building-a-program), and does not run it. |
| `--output <folder>` | Where `--build` puts the program: a folder `bin` beside the script, unless given. |
| `--debug` | Runs the script [for a debugger](#debugging-a-script), or, with `--build`, makes the program one [for a debugger](#debugging-a-program). |
| `--name <name>` | What `--build` calls the program: as the script, unless given. |
| `--reference <dll>` | Gives the program of `--build` [a library](#libraries-from-the-command-line). |
| `--inputs <file>` | Writes the paths of the files that `--build` read, one in each line, for a build tool to know when to build again. |
| `--no-ask` | Fails when the script needs a grant it does not have, where `reqq` would [ask for it](#grants-a-script-asks-for) at a console: for a scheduled task or a build. |
| `--fetch` | Gets the NuGet [packages](packages.md#where-packages-come-from) that the script requires, and does not run it. It allows nothing: `reqq` still asks when the script runs. |
| `--forget <script>` | Forgets what was [always allowed](#grants-a-script-asks-for) to the script, and ends. |
| `--register` | Makes Windows [run `.reqq` files by their name](#running-a-script-by-its-name), and ends. |
| `--unregister` | Takes that back, and ends. |
| `--language-server` | Checks scripts for an editor as they are typed, over the Language Server Protocol on standard input and output. It runs no script. An editor starts it, such as Visual Studio Code or Visual Studio with [Reqq's extension](https://github.com/MadQ/Reqq/blob/dev/editors/README.md). |
| `--pause` | Waits for a key at the end when the window is `reqq`'s own, as after a double-click or in an editor's terminal, and would close. Not in a hidden window or a session without a desktop. |
| `--version` | Shows the version. |
| `-h`, `--help` | Shows the usage. |

Options come before the script, except with `--build`. Everything after the script's path is the script's, word for
word, even a word that looks like an option: in `reqq find.reqq --tier x`, the script gets
`--tier` and `x`, and the command runs on the default tier. Each word of the command line is one
argument, so a quoted `"two words"` stays whole for `parse arg a, b`.

## Grants a script asks for

At a console, `reqq` asks when a script needs more than its options grant it, and runs it when you
say yes. Nothing of the script has run by then.

One thing needs no grant: [`requires`](requires.md) loads Reqq files from any folder of yours that the
script names. One in code that [`interpret`](interpret.md) runs loads them from the script's own folder only.

> [!TIP]
> **Too strict for you? Turn it off.**
>
> The question is there for scripts you didn't write. For your own, you choose:
>
> | You want | Do this |
> |---|---|
> | No more questions about this script | answer `a` (it asks again only for something new) |
> | No questions for one run | `reqq --dangerously-grant-all count.reqq` |
> | No questions, ever | `reqq --footgun-mode on` |
>
> The last two let a script do anything you can, as a bash or Python script always could. `reqq` says so in a line at each such
> run, and `reqq --footgun-mode off` brings the questions back. More in [No sandbox](#no-sandbox).

```text
> reqq count.reqq
reqq: C:\Scripts\count.reqq asks for more than a script may use by default:
  System.IO.Directory
  System.IO.File
Say yes only to a script you trust: with access to files, it can do anything you can.
Allow it? [o]nce, [a]lways for this script, [N]o:
```

- **`o`** allows it for this run, and **Enter** alone does not: the script's errors follow, with the
	options that would grant what it needs.
- **`a`** allows it from now on, to the script at that path. An edited script keeps what it was
	allowed, and asks again only for something new. So does another script put in its place, so
	say `once` to a script in a folder that others can write to. `reqq --forget count.reqq` takes the
	answer back. The answers are lines of a text file, `%LOCALAPPDATA%\.reqq\grants` on Windows, and
	`$XDG_STATE_HOME/reqq/grants` elsewhere (`~/.local/state` when that is not set).
- **A script that may write files may do anything you can:** it could put a program where Windows starts it, or
	write itself an answer into that file. So a yes to `System.IO` is as much as one to running programs, for
	this run and for later ones.
- **For a [library](libraries.md#allowing-it)** `a` holds until the library changes, and for a [package](packages.md#allowing-it) for its version.
- **It may ask more than once:** what a script needs may show only when it has something else. A
	script that names every type in its [`use`](use.md) asks for them all at once.
- **Running as an administrator**, or as root, `reqq` keeps [answers of its own](#elevated-runs).
- **A script with no path of its own**, from standard input, a pipe or bash's `<(curl …)`, can be allowed for
	one run only.
- **It does not ask** when its input or its error output is not a console, when the script has other
	errors too, or with `--no-ask`. What was always allowed still counts then, so
	`Get-Content app.log | reqq summary.reqq` runs once you have allowed it.
- Code that an [`interpret`](interpret.md) runs is compiled while the script runs, so what it lacks is an
	error there ([RQ1009](../diagnostics/RQ1009.md)), not a question.

### Elevated runs

Run as an administrator, or as root, `reqq` does not use the answers you gave in other runs: any
program you run could have written them, and would get the administrator's rights with them. It asks
again, and keeps the answers where only an administrator can write, in the registry's
`HKLM\Software\Reqq` on Windows, in `/var/lib/reqq` on Linux and in `/var/db/reqq` on macOS.

- **`a` holds until the script or one of its modules changes.** Other programs may be able to edit your
	scripts too, so after any edit `reqq` asks again, and says what changed. Where it does not ask, the
	script fails as one that was never allowed does.
- **A module it had not seen** when you said `a`, as code an `interpret` runs may load one, is
	[RQ9006](../diagnostics/RQ9006.md).
- **A [library](libraries.md#allowing-it) or a [package](packages.md#allowing-it)** can be allowed for one run only, as `reqq` cannot tell whether a file it needs has changed.
- **`--forget`** in an elevated run is for these answers.
- **Only the script and its modules are watched**, not a program it runs or a file it reads. Keep
	those where only an administrator can write.

## No sandbox

`--dangerously-grant-all` runs a script with no sandbox, for one run: it may use all of .NET and run programs, so it can
do anything you can. No question is asked, as typing the option is the answer, but every such run says so on
standard error:

```text
> reqq --dangerously-grant-all tidy.reqq
reqq: warning: no sandbox: the script can do anything you can (--dangerously-grant-all)
```

- **Nothing is remembered.** The next run without it has the sandbox again.
- **A script means what it means with the exact grants.** It finds .NET's own types by their simple names, the core
	library's first. A name that two libraries have, or a type outside `System`, needs a [`use`](use.md) or its
	full name, and a static class's extension methods need a `use` of the class.
- **In the REPL** it is an option to start it with, `reqq --dangerously-grant-all`, and not a command.

### Footgun mode

`reqq --footgun-mode on` runs every script that way from then on, a double-clicked one too, and
`reqq --footgun-mode off` ends that. The warning stays, in every run, and says how to turn it off. There are two of these settings:

- **Yours**, which needs no administrator. Runs as an administrator, or as root, ignore it, as any program you run
	could have turned it on. It is the file `%LOCALAPPDATA%\.reqq\footgun-mode` on Windows and `$XDG_STATE_HOME/reqq/footgun-mode`
	elsewhere (`~/.local/state` when that is not set).
- **The machine's**, which is the one an administrator's `reqq --footgun-mode on` changes. It is for everyone's runs, elevated
	ones too. It is in the registry's `HKLM\Software\Reqq` on Windows, and the file `/etc/reqq/footgun-mode` elsewhere.

`--sandbox` keeps the sandbox for one run while the mode is on: to see what a script asks for, say.

## Running a script by its name

On Windows, `reqq --register`, or `#register` in the REPL, makes `.reqq` files run as `.cmd` files do.
It is for your user alone, so it needs no administrator:

```text
> reqq --register
Windows now runs .reqq files with C:\Tools\reqq.exe.
In a terminal you open from now on, a script runs by its name: 'tool x' runs tool.reqq.
Explorer's preview pane shows them with reqq's own previewer, in color.
```

- **In cmd and PowerShell**, `tool x` runs `tool.reqq` from the current folder (`.\tool x` in PowerShell) or
	the `PATH`, with its arguments, pipes, redirection and exit code. There is no place for `reqq`'s own
	options, so the script [asks for what it needs](#grants-a-script-asks-for).
- **A double-click** runs it too, and the window stays open until you press a key.
- **Explorer's menu** has `Run`, `Run as administrator` and `Edit with …`. When you register at a console and
	there are several editors, `reqq` asks which.
- **Explorer's preview pane** shows a script's text in color, light or dark as Windows' apps are, with a previewer of
	`reqq`'s own. It only reads the script: nothing in it runs. It is a library of its own, `reqq-preview.dll`, for x64
	Windows, and a `reqq` you build yourself has it after `dotnet publish src/Reqq.Preview -r win-x64` and another build
	(it needs Visual Studio's C++ tools). Without it, the text has no colors: PowerToys' previewer of source code shows it when that is
	installed and turned on, and Windows' own of plain text otherwise. Register again when one of these comes or goes, and
	after an update of the `dotnet` tool, which moves the library. Windows keeps the library open after a preview, for ten minutes
	and more: to replace or delete it, end `prevhost.exe` in Task Manager first. Windows starts it again when it needs it.
- **When you chose another program for `.reqq` files**, in `Open with`, Windows keeps to that, for a
	double-click and a name alike, and lets no program change it. `--register` then says how you can.
- **The `reqq` you register with is the one that runs scripts.** After moving it, or to use another, register
	again.
- **`reqq --unregister`** takes it all back, and gives `.reqq` files to the program and the previewer that had them before, if any did. A choice you made in `Open with` is yours, and stays.

What it writes is under `HKCU\Software\Classes`, for `.reqq`, `Reqq.Script` and the previewer's class, and `.REQQ` in your user's
`PATHEXT`. On Linux and macOS, a script runs by its name when it starts with `#!/usr/bin/env reqq` and is
executable, so there `--register` is an error ([RQ9007](../diagnostics/RQ9007.md)).

## Running programs

With `--address shell`, a script may run programs with [`address`](address.md): `address shell`
and a command runs the program the command names, waits for it to end, and gives its exit code,
an `int`. Running programs is the user's choice, as every grant is, so a script that uses `shell`
or `capture` without the option, or a [yes](#grants-a-script-asks-for), does not compile ([RQ0175](../diagnostics/RQ0175.md)), and the last line says
the option.

```text
> type build.reqq
parse arg target
code = address shell $"dotnet build {target} --nologo -v q"
say "dotnet build gave" code
> reqq --address shell build.reqq "My App.csproj"
Build succeeded.
    0 Warning(s)
    0 Error(s)
dotnet build gave 0
```

- **The program runs directly**, not through the platform's shell. The command is split into
	words at blanks, a word in double quotes (`\"two words\"` in a Reqq string) keeping its blanks;
	the first word is the program, and the others are its arguments.
- **A program named without a folder is found on the `PATH` alone**, in the order of its
	folders, as a POSIX shell finds it: never in the current folder or `reqq`'s own, so `git` in a
	cloned repository is the system's `git`, not one the repository holds. On Windows it is an
	`.exe` or a `.com`, which the name may leave out. A name with a folder in it, `./tool` or
	`C:\Tools\tool.exe`, is that file.
- **A value is one argument, whatever it holds.** The value of a hole, `{target}` above, is part of
	one word and is never split or read for quotes, so `My App.csproj` stays one argument, and a
	value such as `x; rm -rf ~` reaches the program as text, never as a second command. A word that
	is only a hole is an argument even when its value is empty. A value is written in the invariant
	culture, so `1.5` is `1.5` everywhere.
- **A list is an argument for each of its values**, whatever they hold, and none when it is empty. So `{args}` hands the
	script's own arguments on: `address shell $"git {args}"`. It is a word of its own: with text or quotes around it, the
	command is an `ArgumentException`.
- **A value can still look like an option.** `--upload-pack=…` as a value is one argument, which
	`git` then reads as its option. Before a value the script did not write itself, put `--` when
	the program takes it, which ends its options: `$"git clone -- {url}"`.
- **No shell, so no pipes, redirects, globs or shell built-ins**: on Windows, `dir` and `echo` are
	cmd's, and `npm` is a `.cmd` file. A script that wants them runs the shell itself, `cmd /c dir`
	or `sh -c "ls | wc -l"`, and then quoting for that shell is its own job. On Windows a `.bat` or
	`.cmd` file named as the program is refused (an `ArgumentException`), since cmd.exe would run it,
	reading its arguments, values included, as cmd's own text.
- **The exit code is the command's value**, and a nonzero one is no error: the script decides what
	it means. A program that cannot be started, as one not found, is an error the script may
	`catch`: a .NET `Win32Exception`, at the command's place.
- **`with input` gives the program its standard input**, for `capture` too, in place of the command's own:
	`address shell "clip" with input report`. A string goes as it is, a list as a line for each value
	([input](address.md#input)), in UTF-8. A Windows program that reads its input in the console's code page gets
	letters outside ASCII wrong unless that is UTF-8 (`chcp 65001`). Windows' own `sort` takes lines of a single character
	for UTF-16 and gives `?`s, as it does in any pipe with line feeds alone. A program that ends without reading it all is no error.
- **Otherwise the program shares the command's standard input, output and error**, so its output comes out
	in order with the script's `say`, and goes where the command's goes: `reqq s.reqq > log`
	catches both. A program that reads standard input gets what `reqq` has not read yet: after the
	script's `parse pull`, `reqq` may have read ahead, and a script read from standard input (`-`) has
	used it up, so the program reads the end.
- **Ctrl+C** stops the script at the command, as RQ1010 with exit code 130, and ends the program
	and every process it started. On Linux and macOS, a process that the program left running when it
	ended itself is no longer known as its own, and goes on.

### Capturing the output

`address capture` runs a program the same way and gives its output as text too. Its value is a
`(code as int, output as string)`, to take apart or to read by name:

```text
> type branch.reqq
(code, output) = address capture "git status --short"
if code = 0 and output = "" then say "nothing to commit"
say "on" (address capture "git branch --show-current").output
> reqq --address shell branch.reqq
nothing to commit
on dev
```

- **The output is there when the program has ended**, all of it, held in memory. For a program that
	shows progress or asks questions, use `shell`.
- **One line break at the end is removed**, so a program that writes one line gives that line.
	Everything else is as the program wrote it, Windows' line ends (`\r\n`) included.
- **What the program writes to standard error is not captured**: it goes to the command's own, so a
	failure is seen even when the script does not look at `code`. `sh -c "… 2>&1"` captures both.
- **The text is read as UTF-8**, or in the console's code page when it is not valid UTF-8, as the
	output of many older Windows programs is not.
- **A program that leaves another one running** with the same output keeps the command waiting until
	that one ends too, as a shell's `$(…)` does.

## Building a program

`reqq --build` makes a program of a script, which runs where .NET is and `reqq` is not:

```text
> reqq --build main.reqq --output bin
C:\Scripts\bin\main.dll
> dotnet bin\main.dll one two
```

The folder holds all that the program needs but .NET itself: copy it whole. The .NET it needs is the one `reqq` runs on, or a later patch of it.
Reqq's libraries in it are under the [MIT License](https://github.com/MadQ/Reqq/blob/dev/LICENSE): when you give the program to others, put a copy of that beside it.

| File | What it is |
|---|---|
| `main.dll` | the script, with its [modules](requires.md) |
| `main.pdb` | what a debugger needs, and .NET to name the script's lines in a stack trace: the program runs without it |
| `main.runtimeconfig.json` | the version of .NET it needs |
| `Reqq.Runtime.dll`, `Reqq.Program.dll` | what every such program uses |
| `Reqq.Semantics.dll`, `Reqq.Syntax.dll` | only for a script that does something with a [`dynamic`](types.md#dynamic) value: what decides it as the program runs |
| `Reqq.Hosting.dll`, `Reqq.Interpreter.dll`, `Reqq.Emit.dll`, and those two | only for a script with an [`interpret`](interpret.md) or a [`trace ?`](trace.md#interactive-tracing): what runs code given as text |
| others | the script's [libraries](libraries.md), and what they need that lies beside them; and those of its [packages](packages.md) |

> [!IMPORTANT]
> **A program has no sandbox.** It may do anything the user who starts it may, as any program does, and it doesn't ask.
> Building asks nothing either: it runs nothing of the script's or of a library's. It fetches the script's [packages](packages.md#in-a-program).

The program does what `reqq` does with the script: its arguments, `address shell`, the [exit code](#exit-code), errors with their place, and Ctrl+C.
One thing is different: [`script.path` and `script.folder`](parsing.md#the-scripts-own-file-script) are the program's own file and folder. So put a file that the script
finds with them beside the program.

The same goes for a file that the code of an [`interpret`](interpret.md) requires: building can't know it, so copy it to the program's folder.

A script whose libraries can't lie in one folder can't be built ([RQ0227](../diagnostics/RQ0227.md)), and nothing is written.

A program built by a `reqq` that was [published for one system](../guide/start/first-script.md#build-reqq), such as `win-x64`, runs on that system only: it gets a copy of that `reqq`'s libraries, which
are compiled for it ahead of time. For a program for another system, make a [project](projects.md).

### Libraries from the command line

`--reference` gives a program a library that its script doesn't name. The script can [`use`](use.md) it as if it had a [`requires library`](libraries.md), and the program gets a copy:

```text
> reqq --build main.reqq --reference lib\Dapper.dll --reference lib\Tools.dll
```

- Where one of them needs another, it gets that one, and not a copy that lies beside it.
- **For many,** `--reference @libraries.txt` reads their paths from a text file, one in each line. Relative ones count from the current folder.

This is how a [project](projects.md) builds, which is easier to keep. A script that runs has `requires library`.

### Debugging a program

Built with `--debug`, a program can be debugged as a C# one is: with breakpoints in `main.reqq`, a step at a time, and with a look at its variables.

```text
> reqq --build main.reqq --debug
```

Without `--debug`, .NET optimizes the program's code, and debuggers pass over it.

In Visual Studio Code, with the C# extension and [Reqq's](https://github.com/MadQ/Reqq/tree/dev/editors#readme), put this in `.vscode/launch.json`, set a breakpoint in the script and press F5:

```json
{
	"version": "0.2.0",
	"configurations": [
		{ "name": "main.reqq", "type": "coreclr", "request": "launch", "program": "${workspaceFolder}/bin/main.dll" }
	]
}
```

In Visual Studio, a C# project can start the program, with a profile in its `Properties/launchSettings.json`:

```json
{
	"profiles": {
		"main.reqq": { "commandName": "Executable", "executablePath": "dotnet", "commandLineArgs": "C:\\Scripts\\bin\\main.dll" }
	}
}
```

- **Build again after a change.** The debugger doesn't stop in a script that is not the one the program was made of.
- **A watch is written in C#.** A variable that a lambda uses too is in a box there: `total.Value`. In the list of variables, one that a procedure exposes is under `this`.
- **Code that an [`interpret`](interpret.md) runs** can't be debugged.
- **`main.pdb` has the script's full path** on your machine in it. Leave it out when you give the program to somebody who shouldn't see that.

## Debugging a script

A script need not be built to be debugged. `reqq --debug` runs it for a .NET debugger, which can stop at each clause and show each variable:

```text
> reqq --debug main.reqq
```

By itself that only runs the script, slower. A debugger has to start `reqq`, or to attach to it.

In Visual Studio Code, with [Reqq's extension](https://github.com/MadQ/Reqq/tree/dev/editors#readme) and Microsoft's C# extension, set a breakpoint in the script and press F5. That is all, unless
the script needs arguments, or `reqq` options. Then put them in `.vscode/launch.json`:

```json
{
	"version": "0.2.0",
	"configurations": [
		{
			"name": "Reqq: this script", "type": "reqq", "request": "launch", "program": "${file}",
			"args": ["first", "second one"],
			"reqqArgs": ["--address", "shell"]
		}
	]
}
```

A `cwd` there sets the folder the script runs in, which is its own unless given, and an `env` its environment variables.

In Visual Studio, with [Reqq's extension](https://github.com/MadQ/Reqq/tree/dev/editors#readme), F5 debugs the open script when no solution is open. *Debug Reqq Script*, in the menu of the right mouse button and in
*Tools*, does so always.

- **The sandbox stays,** and `reqq` asks in the terminal for [what the script needs](#grants-a-script-asks-for). But whoever debugs can run any code in `reqq`, in a watch say.
- **Modules** can be debugged too: step into a procedure of one, or set a breakpoint in its file.
- **An error that nothing catches** stops the script where it happens. Ctrl+C in the terminal is no error: it ends the script, as it does without a debugger. Only in an `async` procedure or lambda
	does the debugger stop for it first; *Continue* goes on.
- **Watches, conditions and the code of an `interpret`** are as for a [program](#debugging-a-program).
- **It needs a script's file,** and compiles it whatever `--tier` says. `--tier interpreter` is refused, as is a script from standard input ([RQ9005](../diagnostics/RQ9005.md)).

Without a debugger, there is [interactive tracing](trace.md#interactive-tracing).

## Exit code

| The script… | Exit code |
|---|---|
| ends with `exit n`, an integer that fits an `int` | `n` |
| starts with a [`main`](parsing.md#main) that returns an `int` | that `int` |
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
script that cannot be read ([RQ9003](../diagnostics/RQ9003.md), as `#load`'s), and a program that `--build`
can't write ([RQ9009](../diagnostics/RQ9009.md)). Nothing runs, and the
exit code is 1:

```text
reqq: error RQ9005: no option '--frob'; 'reqq --help' lists them
```

When a script needs types or namespaces the command did not grant, whether its `use` asks for them
([RQ0177](../diagnostics/RQ0177.md)) or it uses them ([RQ0133](../diagnostics/RQ0133.md)), and it did not
[ask for them](#grants-a-script-asks-for) or got a no, the last line says which options grant them, ready to paste:

```text
reqq: to grant what the script needs, run it with --allow System.IO.Directory --allow System.IO.File
```

A type outside the core library comes with its assembly's name, and so does a namespace the core library
has no types in. A name with a blank in it is in double quotes, which every shell takes. One with a backtick (a generic type's
`` `1 ``) is in single quotes, which PowerShell and the POSIX shells pass on as it is; in cmd, write double quotes instead.
