# Packages: `requires package`

A script can use a NuGet package. `requires package` names it and its version, and [`use`](use.md) what the script uses of it.

```text
requires package "Dapper" "2.1.35"
use Dapper
```

The first run fetches the package, with what it needs, from where your other .NET programs get theirs. You need no .NET SDK, and
nothing else to install. After that its types work as .NET's own do ([types](types.md)):

```rexx
requires package "Acme.Widgets" "1.2.0"
use Acme.Widgets

w = Widget("left", 3)
say w.Name "has size" w.Size
```

```output
left has size 3
```

## The version

The version is required, and it is that version and no other: a script does tomorrow what it did today. `*` or a range is
[RQ0057](../diagnostics/RQ0057.md). To find the newest one, look the package up on [nuget.org](https://www.nuget.org).

`1.2` and `1.2.0` are the same version. The name may be in any capitals.

- **What the package needs** comes along, in the versions NuGet picks.
- **One version of each.** A script and its [modules](requires.md) can't require two versions of one package
	([RQ0059](../diagnostics/RQ0059.md)).
- **Too old for another package.** Suppose you require version 1.0 of a package, and another of your packages needs 2.0 of it. That is
	[RQ0057](../diagnostics/RQ0057.md), which names both.

## Naming its types

As for a [library](libraries.md#naming-its-types), a type is in scope once a `use` names it or its namespace
([RQ0225](../diagnostics/RQ0225.md)). It needs no other grant.

The packages that yours needs are not the script's to use: a member of a type in one of them is
[RQ0226](../diagnostics/RQ0226.md) until the script requires that package too:

```rexx
requires package "Acme.Widgets" "1.2.0"
requires package "Acme.Gears" "1.0.0"
use Acme.Widgets, Acme.Gears

say Widget("left", 2).Gear.Teeth
```

```output
16
```

Some packages have no library of their own and only bring others, as `Microsoft.Data.Sqlite` does. The script may use the types of those as if
they were the package's.

`requires package` comes first, with `use` and `requires` ([RQ0045](../diagnostics/RQ0045.md)). `package` is a word like any other
everywhere else.

## Allowing it

A package's code is not in the sandbox: it can do anything you can. So `reqq` asks before it loads one, for each script:

```text
> reqq people.reqq
reqq: getting Dapper 2.1.35 from NuGet (Ctrl+C stops)
reqq: C:\Scripts\people.reqq asks for more than a script may use by default:
  to load the package Dapper 2.1.35 from nuget.org, whose code can do anything you can
Allow it? [o]nce, [a]lways for this script, [N]o:
```

It is fetched first, which runs nothing of it, because only then is it known what else comes along. The question says how many packages
that is, and names the known vulnerabilities in any of them.

- **`a` holds for this version.** After you change the version in the script, `reqq` asks again.
- **Without asking:** `reqq --allow package:Dapper@2.1.35 people.reqq`.
- **Where it can't ask,** in a scheduled task or with `--no-ask`, `reqq` fetches nothing that you have not allowed before
	([RQ0058](../diagnostics/RQ0058.md)).
- **As an administrator** you can allow a package for one run only.
- **With [no sandbox](command.md#no-sandbox)** every package is loaded.
- **In an [`interpret`](interpret.md)** the code can require only the packages that its script requires itself, in the same version.

## Where packages come from

`reqq` uses NuGet's own configuration, so a private feed that works for `dotnet restore` works here too, if signing in to it needs no question.
Packages land in the folder all .NET programs share, `.nuget/packages` in your home folder.

A `nuget.config` beside the script, or in a folder above it, can name more sources. You are asked about these first, before anything is fetched
from them, because what comes from there stays for your other programs. `--allow feed:https://example.com/index.json` allows one
without a question.

`reqq` remembers which files a script's packages are, so NuGet isn't started again until the packages, a `nuget.config` there or .NET itself change.

**To fetch without running,** `reqq --fetch people.reqq` gets the script's packages and ends: for an editor, or to make a machine ready that will have no network.
It allows nothing: `reqq` still asks when the script runs.

## In the REPL

An entry can require a package at any time, also after others. The REPL doesn't ask. It fetches the package, says what it is, and loads it once you have allowed it:

```text
reqq> requires package "Dapper" "2.1.35"
reqq: getting Dapper 2.1.35 from NuGet (Ctrl+C stops)
(1,18): error RQ0058: The package 'Dapper' is not loaded: its code can do anything you can, and it was not allowed to run.
reqq: the entry asks:
  to load the package Dapper 2.1.35 from nuget.org, whose code can do anything you can
reqq: if you trust that, type #allow package:Dapper@2.1.35 and then the entry again
```

What is loaded stays until the REPL ends. Another version of a package you required before is [RQ0059](../diagnostics/RQ0059.md), and a new package that needs
another version of a loaded one is [RQ0057](../diagnostics/RQ0057.md). Start `reqq` again for those.

## In an editor

An [editor](https://github.com/MadQ/Reqq/blob/dev/editors/README.md) knows the types of a package that was fetched before, and runs none of its code. It fetches nothing by itself: until then the clause is
[RQ0057](../diagnostics/RQ0057.md). Run the script, or choose *Fetch Packages* from the menu of the right mouse button, which runs `reqq --fetch` in a terminal. The light bulb at the error has it too. The error goes away a few seconds later.

Where a type is in a package that one of yours needs ([RQ0226](../diagnostics/RQ0226.md)), the light bulb adds the `requires package`, with the version that is loaded, and the `use`.

## Packages with native code

Some packages have native code beside their .NET libraries: SQLite's database engine is written in C, for one. They need nothing more
in the script:

```text
requires package "Microsoft.Data.Sqlite" "9.0.0"
use Microsoft.Data.Sqlite

db = SqliteConnection("Data Source=tea.db")
db.Open()
```

NuGet picks the files for your system. A package that has none for it fails when the script first uses that code, with .NET's
`DllNotFoundException`.

## In a program

[`reqq --build`](command.md#building-a-program) copies the packages' libraries beside the program, which needs no NuGet when it runs.
The files of native code are copied too, for the system you build on: build once on each system that the program is for.
Building asks nothing, and takes nothing from a source of the script's own unless `--allow feed:` does.

In a [project](projects.md#packages-and-other-projects) the packages are the project's. A script of it that has a `requires package` must name the version of the
project's `PackageReference`, or it is [RQ0057](../diagnostics/RQ0057.md).

## What does not work yet

A package that has only build scripts or code analyzers has nothing for a script, and is RQ0057 too.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0045](../diagnostics/RQ0045.md) | a `requires package` that does not come first |
| [RQ0056](../diagnostics/RQ0056.md) | a host that loads no packages |
| [RQ0057](../diagnostics/RQ0057.md) | a package that can't be had, or a version that is not an exact one |
| [RQ0058](../diagnostics/RQ0058.md) | a package that is not allowed |
| [RQ0059](../diagnostics/RQ0059.md) | one package in two versions |
| [RQ0225](../diagnostics/RQ0225.md) | a type of the package that no `use` names |
| [RQ0226](../diagnostics/RQ0226.md) | a type of a package that this one needs |

## See also

- [Libraries](libraries.md): `requires library`, for a DLL that is a file of yours.
- [Projects](projects.md): packages for a program that is built.
- [Packages, the design](../design/packages.md): why it works this way.
