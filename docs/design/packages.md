# NuGet packages: `requires package`

**Status:** a plan, agreed 2026-12-25. Nothing of it is built yet. It goes on from
[`requires library`](dotnet-interop.md#libraries-of-a-scripts-own-requires-library).

```text
requires package "Dapper" "2.1.35"
use Dapper
```

**[docs]** is Microsoft's documentation or source, **[tried]** was run for this note in a small program outside the repository, and **[guess]** nobody has tried.

## In short

- **A package is a library that is fetched.** Once its files are there, `use`, the errors RQ0225 and RQ0226, the grant and the editors work as they do for `requires library`.
- **NuGet's own code finds and fetches it,** inside `reqq`, with no .NET SDK on the machine. Dapper and SQLite, eight packages in all, took 2.7 s the first time and 0.5 s after [tried].
- **After the first run NuGet isn't started at all.** `reqq` keeps what it found for these packages.

## What a script writes

- **The version is required, and exact:** `"2.1.35"` is that version and no other. *Why:* a script should do tomorrow what it did today, and *always allow* means nothing for a version that moves. *Rejected:* `*` for the
	newest, which C#'s file-based programs allow [docs]. In a project's file the same text means "this or newer"; here the difference is worth it.
- **What the package needs comes along,** in the versions NuGet picks: the lowest that suits every package [docs].
- **Its own types need a `use`,** those of the packages it needs a `requires package` of their own (RQ0226), as for libraries.
- **A module can require one.** Two versions of one package in a script and its modules are an error that names both places.

## Fetching

**NuGet's restore, `NuGet.Commands`.** It reads the user's `nuget.config` with private feeds and passwords, picks versions, checks hashes, and fills the folder that all of .NET shares
(`~/.nuget/packages`). Microsoft's Aspire does it this way in a program of its own [docs].

- *Rejected: starting `dotnet restore`.* It needs the SDK, and `reqq` is for machines that may not have it.
- *Rejected: fetching the files ourselves.* Choosing versions is the hard part, and NuGet's answer is the right one by definition.
- **The price:** 4.6 MB of DLLs, about as much as `reqq` is today, and a library whose API Microsoft doesn't promise to keep [docs]. They are loaded only when something must be fetched.
- **In a load context of its own.** NuGet brings Newtonsoft.Json 13.0.3. A script that requires 13.0.4 would clash with it in the same process [guess].
- **Kept:** the list of files for these packages on this machine, in `reqq`'s own folder. The next run reads that list. When a file on it is gone, it fetches again.
- **For hosts it is a package of its own,** `Reqq.Packages`, so that a program that embeds Reqq doesn't get NuGet with it. `ReqqEngine` loads no packages unless the host says how, as for libraries.

### Which files

- NuGet picks the DLLs for this .NET, and native ones for this machine: SQLite's `e_sqlite3.dll` was found so [tried]. To load it, `reqq` must answer .NET's question where native libraries are [guess: an event of the load context].
- **What .NET has itself wins** when it is as new, as in any .NET program.
- **Nothing in a package runs as it is fetched.** Build scripts, analyzers and source files are not used. A package that has only those is an error.

## Allowing it

A package is a grant of everything, as a library is. One question for each package the script names, with what it brings:

```text
reqq: C:\Scripts\people.reqq asks for more than a script may use by default:
  to load the package Microsoft.Data.Sqlite 9.0.0 from nuget.org, and 6 it needs, whose code can do anything you can
Allow it? [o]nce, [a]lways for this script, [N]o:
```

- **Fetched first, asked then.** Fetching runs nothing, and only then is it known what else comes along.
- **But a source that isn't the user's own is asked about before anything is fetched from it:** one that only a `nuget.config` beside the script names. *Why:* what is fetched goes into the
	folder all of .NET shares, and stays there after a no. A stranger's feed could so leave a false `Newtonsoft.Json` for the user's other programs. nuget.org, and what the user's own configuration has, need no such question.
- **Always holds for these packages in these versions,** by their hashes. A new version in the script asks again.
- **Known vulnerabilities are said in the question,** from the list NuGet itself uses [docs]. They are a warning, not a refusal.
- **Without asking:** `--allow package:Dapper@2.1.35`; in the REPL `#allow package:Dapper@2.1.35`.
- **An elevated run** asks each time, as for libraries: the shared folder is one that any program of the user's can write to.
- **Another source than nuget.org is named.** A `nuget.config` beside a script counts, as it does for .NET, and a script from a stranger could bring one.

## In editors

- **Nothing is fetched as you type.** A package that was fetched before is known, and read as a library is, with none of its code. One that wasn't is an error that says how to get it: run the script, or
	*Reqq: Fetch Packages*, a command of the extensions.
- **In a `.rqproj`** the packages are the project's `PackageReference`s, and NuGet in Visual Studio manages them. A `requires package` there must name the same version, or is an error.

## Slices

1. **`reqq` with packages of .NET code:** the clause, fetching, the question, *always*, `--allow`, `Reqq.Packages`, and hosts.
2. **Native libraries,** tried with SQLite on Windows and Linux.
3. **Editors and the REPL.**
4. **Vulnerabilities in the question.**

**Tests** use a feed in a folder, made of packages the test project builds, so no test needs the network.

## Decided

Agreed 2026-12-25, all as proposed: the version is required and exact; NuGet's own code is part of `reqq`; it fetches first and asks then; a `nuget.config` beside the script counts,
and the question names a source other than nuget.org.

## Change log

- 2026-12-25: first version, a plan.
- 2026-12-25: agreed as proposed. The review added that a source which isn't the user's own is asked about before it is used.
