# Install it, and run a first script

At the end you will have the `reqq` command and a script of your own that takes an argument, and know how Reqq asks before a
script reaches your files. The commands are for PowerShell on Windows, with notes for Linux and macOS.

## Install `reqq`

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download). Then one command gets `reqq` from nuget.org:

```powershell
dotnet tool install --global Reqq.Cli
```

Open a new window if this one doesn't know `reqq` yet, and ask for the version:

```powershell
reqq --version
```

It prints `reqq`, a version number and the commit it was built from. `dotnet tool update --global Reqq.Cli` gets a newer one. Until version 1.0,
that may break your scripts.

## Without the SDK

Where you only run scripts, the [.NET 11 runtime](https://dotnet.microsoft.com/download) is enough. Each [release](https://github.com/MadQ/Reqq/releases) after 0.1.0
has `reqq` as a file for it. Unpack the one for your machine, and put the folder `reqq` that is in it on the `PATH`:

| | x64 | Arm |
|---|---|---|
| Windows | `reqq-win-x64.zip` | `reqq-win-arm64.zip` |
| Linux | `reqq-linux-x64.tar.gz` | `reqq-linux-arm64.tar.gz` |
| macOS | `reqq-osx-x64.tar.gz` | `reqq-osx-arm64.tar.gz` |

They are not signed, so Windows and macOS may stop one that a browser downloaded. `curl -LO https://github.com/MadQ/Reqq/releases/latest/download/reqq-osx-arm64.tar.gz`
gets the newest without that mark. Projects (`.rqproj`) are built by the SDK, so they need it all the same.

## Build `reqq`

Skip this part, unless you want what is newer than the last version, or to change Reqq itself. You need [Git](https://git-scm.com) and the
.NET SDK that the repository's `global.json` names: 11.0.101 or a later 11.0 one.

```powershell
git clone https://github.com/MadQ/Reqq
cd Reqq
dotnet publish src/Reqq.Cli -c Release -r win-x64 --self-contained false -o $HOME\reqq
```

The publish ends with a line that names the folder it filled, with `reqq.exe` in it. Put that folder on the `PATH` of the window you
have open:

```powershell
$env:PATH = "$HOME\reqq;$env:PATH"
```

A new window doesn't have the folder on its `PATH`. Run the line again there, or add the folder in Windows' settings for environment variables.

On Linux and macOS, publish for your machine (`linux-x64`, `linux-arm64`, `osx-arm64` or `osx-x64`) with `-o ~/reqq`, then run
`export PATH="$HOME/reqq:$PATH"`.

## Write a script

Make a folder for your scripts. In it, save this as `hello.reqq`:

<!--
-- argument: Ada
-->
```rexx
-- Greets whoever is named on the command line.
parse arg name
if name = "" then do
	say "usage: reqq hello.reqq <name>"
	exit 1
end
say "Hello," name || "!"
say "Your name has" name.Length "characters."
```

Run it from that folder with `reqq hello.reqq Ada`:

```output
Hello, Ada!
Your name has 3 characters.
```

- `--` starts a comment.
- `say` writes a line. Values with a blank between them are joined with a blank, and `||` joins them with none.
- `parse arg name` puts the words after the script's path into `name`. With one name to fill, it gets all of them, so
	`reqq hello.reqq Ada Lovelace` greets `Ada Lovelace`. To give each argument its own variable, see
	[script arguments](../../language/parsing.md#script-arguments).
- `name` is a .NET string, so it has .NET's members, such as `Length`.

## Leave the argument out

```powershell
reqq hello.reqq
```

It prints `usage: reqq hello.reqq <name>`. An argument that wasn't passed reads as empty, so `name = ""` finds it. `exit 1` ends
the script with that exit code, which PowerShell keeps in `$LASTEXITCODE`.

## Make a mistake

In the line that says hello, change `name` to `nmae` and run `reqq hello.reqq Ada` again:

```text
hello.reqq(7,14): error RQ0100: 'nmae' has not been declared or assigned before this.
```

Nothing ran. `reqq` checks the whole script first. The message gives the file, the line and column, an ID and what is wrong. Each ID
has a page, here [RQ0100](../../diagnostics/RQ0100.md). Put `name` back.

## Read a file

A script that reads a file needs your yes, once: `reqq` asks, you press `a`, and it never asks about that again.

Save this as `lines.reqq`:

<!--
-- grant: System.IO.File
-- argument: no-such-file.txt
-->
```rexx
-- Counts the lines of a file.
use System.IO.File

parse arg path
if File.Exists(path)
then say path "has" File.ReadAllLines(path).Length "lines."
else say "There is no file" path
```

Run `reqq lines.reqq hello.reqq` at a console. Before any of the script runs, `reqq` asks:

```text
reqq: C:\Scripts\lines.reqq asks for more than a script may use by default:
  System.IO.File
Say yes only to a script you trust: with access to files, it can do anything you can.
Allow it? [o]nce, [a]lways for this script, [N]o:
```

Type `a` to allow it from now on, or `o` for this run only. Enter alone means no, and the script doesn't run. After a yes, it
does:

```text
hello.reqq has 8 lines.
```

> [!TIP]
> **Too strict for you? Turn it off.**
>
> The question is there for scripts you didn't write. For your own, you choose:
>
> | You want | Do this |
> |---|---|
> | No more questions about this script | answer `a` (it asks again only for something new) |
> | No questions for one run | `reqq --dangerously-grant-all lines.reqq` |
> | No questions, ever | `reqq --footgun-mode on` |
>
> The last two let a script do anything you can, as a bash or Python script always could. `reqq` says so in a line at each such
> run, and `reqq --footgun-mode off` brings the questions back. More in [No sandbox](../../language/command.md#no-sandbox).

What is this good for? You can run a script from a stranger and see what it wants before it touches a file. Text, numbers, dates,
collections and the like are free for every script. Files, programs and the network are yours to give, and each thing you give is
a *grant*. Be sure of a stranger's script before you say yes: with files, it can do anything you can.

**The `use` line is optional.** It names what a script needs, so that `reqq` can ask for all of it in one question. The script
works without it too.

To grant something on the command line instead, put `--allow` before the script:

```powershell
reqq --allow System.IO.File lines.reqq hello.reqq
```

Given the name of a file that isn't there, such as `no-such-file.txt`, the script prints:

```output
There is no file no-such-file.txt
```

Where there is no console to ask at, as in a scheduled task, a script that lacks a grant fails, and `reqq` prints the `--allow`
options it needs. [Grants a script asks for](../../language/command.md#grants-a-script-asks-for) has the rest, including how to take
an "always" back.

## What next

- To try one line at a time, run `reqq` with no script: that is [the REPL](../../repl/README.md).
- To run a script by its name or with a double-click, see [running a script by its name](../../language/command.md#running-a-script-by-its-name).
- [The `reqq` command](../../language/command.md) lists every option.
