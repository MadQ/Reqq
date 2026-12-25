# The sandbox and grants

Why does a script ask before it reads a file, what do you give when you say yes, and how do you make it stop asking? You are in
charge of all three. This page explains how it works, so that you can choose.

## What a script can do without asking

A script starts in a sandbox. In it, it can use the part of .NET that only computes: numbers, text, dates, collections, LINQ,
regular expressions. It can write output, read its arguments and what you pipe to it.

It cannot open your files, run other programs, or use the network, environment variables or threads. For those it needs a
**grant**: your yes to one .NET type, to a namespace, to a [library](../../language/libraries.md), or to running programs. There is one exception:
[`requires`](../../language/requires.md) loads other Reqq files without asking, from any folder on your
computer that you can read. The names are in the script, where you can see them.

```rexx
-- invalid: RQ0133
say File.ReadAllText("notes.txt")
```

> [!TIP]
> **Too strict for you? Turn it off.**
>
> The question is there for scripts you didn't write. For your own, you choose:
>
> | You want | Do this |
> |---|---|
> | No more questions about this script | answer `a` (it asks again only for something new) |
> | No questions for one run | `reqq --dangerously-grant-all script.reqq` |
> | No questions, ever | `reqq --footgun-mode on` |
>
> The last two let a script do anything you can, as a bash or Python script always could. `reqq` says so in a line at each such
> run, and `reqq --footgun-mode off` brings the questions back. More in [No sandbox](../../language/command.md#no-sandbox).

## Why it asks

A script from the internet, a colleague or an AI looks harmless until it runs. In most languages, you have to read all of it to
find out what it touches. Reqq knows beforehand: it checks the whole script before the first line runs, and each .NET type it names
is known by then. (Text that it runs [as code](../../language/interpret.md) is checked later, when it is run. What that lacks is an
error, not a question.) So `reqq` can say what the script wants while nothing has happened yet:

```text
reqq: C:\Scripts\count.reqq asks for more than a script may use by default:
  System.IO.Directory
  System.IO.File
Say yes only to a script you trust: with access to files, it can do anything you can.
Allow it? [o]nce, [a]lways for this script, [N]o:
```

A script that adds up numbers and asks for `System.Net.Http.HttpClient` deserves a look.

## Who answers

- **At a console, you do.** `o` is for this run, `a` for this script from now on, and Enter alone is no. `reqq` asks
	only when grants are all the script lacks: correct its other errors first.
- **On the command line, you do too, beforehand:** `reqq --allow System.IO.File count.reqq`, and `--address shell` for programs.
- **Where nobody can answer,** the script fails before it starts, and the last lines of the error have the options to paste. That is
	so when its input is piped in or its error output goes to a file, and with `--no-ask`. Put `--no-ask` in a scheduled task: it may
	have a console that nobody looks at, and `reqq` would wait there for an answer. What you always allowed counts in all of these, if
	the script runs as you and not as an administrator.
- **In a program that runs scripts,** its author decides, in C#. See [permissions](../../hosting/permissions.md).

The script itself never decides. Its [`use`](../../language/use.md) lines say what it needs, so that `reqq` can ask for all of
it in one question, but they give it nothing.

## What a grant gives

**All of the type.** A yes to `System.IO.File` is a yes to reading, writing and deleting, for every file you can reach. You
cannot give only the reading half of a type, or one folder. A method can be reached in many ways, and a rule for each would be
easy to get wrong and hard to read.

**That type, and no other.** `File.OpenText` gives a `StreamReader`, another type. The script may hold it, but to use its own
members it needs a grant for that type too:

<!--
-- grant: System.IO.File
-->
```rexx
-- invalid: RQ0133
reader = File.OpenText("notes.txt")
say reader.ReadLine()
```

This is why a script may ask a second time. Its author can prevent that with a `use` for each type.

**A namespace gives its types, and none of the namespaces below it.** `System.IO` has `File`, `Path` and `StreamReader`, but not
what is in `System.IO.Compression`.

**Running programs is one grant,** for every program.

## What is remembered

| You gave it with | It holds for |
|---|---|
| `o` | this run |
| `a` | the script at that path, for what it asked, until you take it back |
| `--allow`, `--address shell` | this run |
| `--footgun-mode on` | every script you run, though not as an administrator, until you turn it off |

`a` goes with the path. Edit the script and it keeps its answer, so you are not asked at each save. It asks again only for
something new. Move it, and it asks again. Put another script in its place, and that one has the answer too, so say `o` to a
script in a folder where others can write. The same goes for the modules it loads with `requires`:
they have the script's grants. `reqq --forget count.reqq` takes the answer back.

Run as an administrator, `reqq` is stricter: it keeps [answers of its own](../../language/command.md#elevated-runs), which end
when the script or one of its modules changes.

## What it does not protect against

The sandbox is as strong as your answers. It is good to know where it ends:

- **A yes to files is a yes to everything.** A script that can write files can put a program where Windows starts it. So can one
	that runs programs, or that uses .NET's reflection. So a yes for one run is enough to change what later runs may do.
- **A mistake in a script you trust.** The sandbox asks whether a script may delete files, not whether these are the right ones.
	For that, let a script show what it will do first, as [rename many files](../tutorials/rename-files.md) does.
- **A script that never ends, fills the memory or crashes.** It needs no grant for that. Ctrl+C stops a loop. A long call of .NET
	goes on until it is done, and a second Ctrl+C ends `reqq` itself. Nothing limits the memory. A match of a regular
	expression ends after one second. In a program that runs scripts, a crash
	[ends that program too](../../hosting/permissions.md#what-the-sandbox-protects-and-what-it-does-not).
- **Text you run as code.** What [`interpret`](../../language/interpret.md) runs has the script's grants, so don't give it text
	from someone else in a script that may use files.

Without any grant, a script can still print something untrue, hang, or read the constants of another Reqq file. It cannot change or
delete your files, or start a program.

## Which should you use?

- **Your own scripts:** answer `a` once for each. If that is still too much, turn on footgun mode. It is for every
	script you run from then on, not only your own.
- **Scripts from others:** leave the sandbox on, and read what they ask for. While footgun mode is on,
	`reqq --sandbox script.reqq` brings it back for one run.
- **Scheduled tasks and builds:** put `--no-ask` and `--allow` in the command, so that it never waits and says what the script
	may do.

## See also

- [Grants a script asks for](../../language/command.md#grants-a-script-asks-for), for every detail.
- [Stating what a script needs: `use`](../../language/use.md).
- [Schedule a script, and use one from CI](../how-to/schedule-and-ci.md).
- [Language design §12](../../design/language-design.md#12-embedding), for the reasons.
