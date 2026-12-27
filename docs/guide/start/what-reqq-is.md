# What Reqq is, and when to use something else

Reqq is a scripting language for .NET. This page is for deciding whether to try it.

Its syntax comes from Rexx: words such as `say`, `do` and `end`, and no braces around blocks. Its types and libraries are .NET's,
so a string has C#'s methods, and you can call .NET directly. The name is pronounced "reck", and rhymes with "check".

## A script

This one reads a log, shows the errors, and counts the lines of each level:

<!--
-- input: 2026-12-15 10:32:07 ERROR card declined
-- input: 2026-12-15 10:32:09 INFO retrying
-- input: 2026-12-15 10:32:15 INFO payment taken
-- input: 2026-12-15 10:40:00 ERROR disk full
-->
```rexx
-- What a log says: its errors, and how many lines of each level.
count = Dictionary of (string, int) default 0

do forever
	parse pull line
	if line is null then leave
	parse var line date time level message
	count[level] += 1
	if level = "ERROR" then say time message
end

say
do (level, n) over count.OrderByDescending(.Value)
	say $"{n,3}  {level}"
end
```

For a log of four lines, two of them errors, it prints:

```output
10:32:07 card declined
10:40:00 disk full

  2  ERROR
  2  INFO
```

Saved as `log.reqq`, it reads a file that you pipe to it: `Get-Content app.log | reqq log.reqq` in PowerShell 7, or
`reqq log.reqq < app.log` in bash and cmd.

- `parse` takes a line apart into variables, by words or by a template.
- `default 0` makes a missing key read as 0, so the first line of a level needs no special case.
- `.Value` is a short way to write a function: here, of one entry of the dictionary, giving its value.
- No type is written out, but each variable has one, and `reqq` checks them all before the first line runs.

## What it is good at

**Scripts for files, text and programs.** You get .NET's files, regular expressions, dates, collections and LINQ, and you can
run programs and take their output apart with `parse`.

**Catching mistakes early.** A misspelled variable or text added to a number stops the script before it does anything. By
default, an integer that overflows is an error, not a wrong number.

**Knowing what a script may touch.** By default a script can work with text, numbers and collections, but not with files,
programs or the network. When it needs more, `reqq` asks at a console. Answer `a`, and it does not ask again for that script and
that need. For your own scripts you can [turn the sandbox off](../../language/command.md#no-sandbox).

**Scripting inside a .NET program.** Your program hands a script its objects, answers its commands, decides what it may use and
can stop it. The [example host](../../../samples/README.md#an-example-host) is a shop whose price rules are Reqq scripts.

## When to use something else

**When you need something stable.** Reqq has not reached 1.0. Much of the language is still to come, and what is there can
change in ways that break your scripts.

**When a script comes from someone you do not trust.** The sandbox keeps honest scripts to what you granted. Nobody but its author has
reviewed it, and it limits neither time nor memory. Run such a script in a process of its own, with limits set by the operating
system, or not at all.

**When you cannot build it yourself.** There is no package to download. You build `reqq` from its source with the .NET 11 SDK,
and the repository is private for now, so you need access to it. [The first script](first-script.md) has the steps.

**When the job is one pipeline of programs.** `git log --oneline | head` is shorter in a shell. Reqq starts a program directly,
with no pipes, redirects or globs: you capture the output of one program and give it to the next.

**When the program is large.** Use C#. A Reqq script can be split into procedures and modules, but it cannot declare classes,
records or enums of its own.

**When you depend on many packages.** Reqq has no packages of its own. A script can use a NuGet package with [`requires package`](../../language/packages.md), one
clause for each, but with many of them a C# project is the better place.

**When you work on Linux or macOS.** Reqq is developed on Windows. Its tests pass on Linux and macOS too, but it has hardly been used there, so
expect rough edges. On Linux the `reqq` command, the REPL and NuGet packages were tried by hand as well, on macOS nothing was, and the extension for
Visual Studio Code was tried on neither. Running a script by its name through `--register`, and running it with
a double-click, are for Windows. So is the colored preview in Explorer, which you
[build separately](../../language/command.md#running-a-script-by-its-name). On Linux and macOS a script can start with
`#!/usr/bin/env reqq`, as [the reqq command](../../language/command.md#running-a-script-by-its-name) says.

**When you have Rexx programs to run.** Reqq is inspired by Rexx, not compatible with it, and not a project of the Rexx community. For Rexx itself there are
[Open Object Rexx](https://www.oorexx.org) and [Regina](https://regina-rexx.sourceforge.io), and [ooRexx/.NET](https://github.com/JosepMariaBlasco/oorexxnet), a young project too, lets Open Object Rexx and
.NET programs use each other. [The credits](../../../README.md#credits) say what Reqq owes to whom.

## Where to go next

| You are | Read |
|---|---|
| Ready to try it | [Install it, and run a first script](first-script.md) |
| Past your first script | [A tour in ten minutes](tour.md) |
| A PowerShell user | [Coming from PowerShell](../from/powershell.md) |
| A C# programmer | [Coming from C#](../from/csharp.md) |
| A Rexx or ARexx programmer | [Coming from Rexx and ARexx](../from/rexx.md) |
| A writer of batch files | [Coming from cmd.exe](../from/cmd.md) |
| A bash user | [Coming from bash](../from/bash.md) |
| Looking for something to build | [A guessing game](../tutorials/guessing-game.md), then [rename many files](../tutorials/rename-files.md) |
