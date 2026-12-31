# NuGet packages: `requires package`

**Status:** agreed 2026-12-25, with four more answers on 2026-12-26. All three slices are built. It goes on from
[`requires library`](dotnet-interop.md#libraries-of-a-scripts-own-requires-library).

```text
requires package "Dapper" "2.1.35"
use Dapper
```

**[docs]** is Microsoft's documentation or source, **[tried]** was run for this note in a small program outside the repository, and **[guess]** nobody has tried.

## In short

- **A package is a library that is fetched.** Once its files are there, `use`, the errors RQ0225 and RQ0226, the grant and the editors work as they do for `requires library`.
- **NuGet's own code finds and fetches it,** as part of `reqq`, with no .NET SDK on the machine. Dapper and SQLite, eight packages in all, took 2.7 s the first time and 0.5 s after [tried].
- **After the first run NuGet isn't started at all.** `reqq` keeps what it found for these packages.

## What a script writes

- **The version is required, and exact:** `"2.1.35"` is that version and no other. *Why:* a script should do tomorrow what it did today, and *always allow* means nothing for a version that moves. *Rejected:* `*` for the
	newest, which C#'s file-based programs allow [docs]. In a project's file the same text means "this or newer"; here the difference is worth it.
- **What the package needs comes along,** in the versions NuGet picks: the lowest that suits every package [docs].
- **Its own types need a `use`,** those of the packages it needs a `requires package` of their own (RQ0226), as for libraries.
- **A module can require one.** Two versions of one package in a script and its modules are an error that names both places.
- **A version older than another package needs is an error** that names both packages. NuGet itself only warns, NU1605 [tried]. *Why:* the exact version would not be what the other package was made for, which shows as a missing
	method somewhere in the run.
- **The code of an `interpret`** may require only the packages its script requires itself, in the same version. *Why:* the question is asked before the run, so that nothing is fetched, or asked, in the middle of one.
- **All of a program's packages are found together,** so that one version of each suits all of them.

## Fetching

**NuGet's restore, `NuGet.Commands`.** It reads the user's `nuget.config` with private feeds and passwords, picks versions, checks hashes, and fills the folder that all of .NET shares
(`~/.nuget/packages`). Microsoft's Aspire does it this way in a program of its own [docs].

- *Rejected: starting `dotnet restore`.* It needs the SDK, and `reqq` is for machines that may not have it.
- *Rejected: fetching the files ourselves.* Choosing versions is the hard part, and NuGet's answer is the right one by definition.
- **The price:** 3.8 MB of DLLs beside the 5.6 MB that `reqq` is [tried], and a library whose API Microsoft doesn't promise to keep [docs]. They are loaded only when something must be fetched.
- **In a process of its own,** a small program in a folder below `reqq`'s, which ends when it has the files. NuGet brings Newtonsoft.Json 13.0.3. A script's 13.0.4 runs beside it in one process, in a load context of its own [tried],
	but that is not enough: a DLL beside `reqq` is one of `reqq`'s own to .NET, which prefers it to the copy that a `requires library` names; and a script sees the types of whatever is loaded, so what a name means would depend on
	whether this run had something to fetch.
	- *Rejected: a load context for NuGet.* It solves the first half only.
	- It also makes stopping simple: Ctrl+C ends that process. A feed that doesn't answer took 17.6 s to give up [tried], so `reqq` says that it is fetching.
- **Kept:** the list of files for these packages on this machine, in `reqq`'s own folder. The next run reads that list. When a file on it is gone, it fetches again.
- **From the script's folder a `nuget.config` gives sources, and nothing else that lasts:** where packages are kept is the user's own configuration's to say.
- **For hosts it is a library of its own,** `Reqq.Packages`, so that a program that embeds Reqq doesn't get NuGet with it. `ReqqEngine` loads no packages unless the host says how, as for libraries.

### Which files

- NuGet picks the DLLs for this .NET, and native ones for this machine: SQLite's `e_sqlite3.dll` was found so [tried]. The packages' load context
	finds one by the name its library calls it, and by what .NET would try: `e_sqlite3`, `e_sqlite3.dll`, `libe_sqlite3.so`, `libe_sqlite3.dylib`. A program that is built has them beside it, for the system it was built on, where .NET looks by itself.
- **A package with no file for this system** is no error when it is fetched, as it may need its native code elsewhere only, or never. Using that code then fails with .NET's own `DllNotFoundException`.
- **A package with no library of its own stands for those it needs,** and theirs that have none either: the script may use their types without a `requires package` for each. `Microsoft.Data.Sqlite` is such a package, for
	`Microsoft.Data.Sqlite.Core` [tried]. *Why:* its name is the one everyone knows, and with RQ0226 it would be of no use at all.
- **What .NET has itself wins** when it is as new, as in any .NET program.
- **The packages of a program share one load context,** apart from `reqq`'s own. A `requires library` DLL is not in it, and doesn't see them: it brings what it needs beside it, as always.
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
- **Without asking:** `--allow package:Dapper@2.1.35`; in the REPL `#allow package:Dapper@2.1.35`. A source that isn't the user's own is allowed by `--allow feed:https://…`, or a run that can't ask, and
	`--build`, which never does, would have no way to use one.
- **Where `reqq` can't ask** (`--no-ask`, or no console) it refuses before it fetches anything, unless the package is allowed already.
- **An elevated run** asks each time, as for libraries: the shared folder is one that any program of the user's can write to.
- **Another source than nuget.org is named.** A `nuget.config` beside a script counts, as it does for .NET, and a script from a stranger could bring one.

## In the REPL

- **No question, as for libraries.** The package is fetched first, which runs nothing of it, and the error's hint says what it brings, its known vulnerabilities, and which `#allow` lets it load. A source that isn't
	the user's own is used only after `#allow feed:…`. Completion never fetches.
- **Packages can be added at any time.** Each entry with new ones asks NuGet about all of the session's packages together. What is loaded stays where it is: a later entry's packages get a load context of their own,
	which looks in the earlier ones first, so that a type has one identity in the whole session. An earlier one looks in the last of
	them for what it lacks, native code say, once an entry was accepted. No two sessions share a context, whatever the resolver keeps.
	So a library that a package needs and does not declare can come from a later entry's package, but the entry that requires that one can't use it for the first one's types yet: it may still be refused.
- **What can't work** is another version of a package that is loaded: RQ0059 when the entry names it, RQ0057 when its package needs it. The message says to start a new session.

## In editors

- **Nothing is fetched as you type.** A package that was fetched before is known, and read as a library is, with none of its code. One that wasn't is an error that says how to get it: run the script, or
	*Reqq: Fetch Packages*, a command of the extensions.
- **The command runs `reqq --fetch main.reqq` in a terminal,** where `reqq` can ask about a source and the user sees what happens. The option allows nothing, and is of use by itself, to make a machine ready
	that has no network. *Rejected: the language server fetches.* Both editors would need a question and a display of progress for it.
- **The server learns of it from `reqq`'s own folder,** where the list of what was fetched is kept: it looks there every few seconds, as at a script's libraries, and the error goes away by itself.
- **A quick fix at the error runs the same command,** *built 2026-12-30*. Visual Studio Code runs it by its name. Visual Studio brings every command to the server [tried], which sends the extension a message,
	`reqq/fetchPackages`. An extension says which it wants (`fetchPackages` in its `initializationOptions`), so another editor is offered nothing that it can't do.
- **A type of a package that another one needs** (RQ0226) has a quick fix that adds the `requires package` and the `use`.
- **In a `.rqproj`** the packages are the project's `PackageReference`s, and NuGet in Visual Studio manages them. A `requires package` there must name the same version, or is an error.

## Slices

1. **`reqq` with packages of .NET code** (*built 2026-12-26*)**:** the clause, fetching, the question with known vulnerabilities, *always*, `--allow`, `--build`, `Reqq.Packages`, and hosts.
2. **Native libraries** (*built 2026-12-26*)**,** tried with SQLite on Windows and Linux.
3. **Editors and the REPL** (*built 2026-12-26*)**,** with `reqq --fetch`.

**Tests** use a feed in a folder, made of packages the test project builds, so no test needs the network.

## Decided

Agreed 2026-12-25, all as proposed: the version is required and exact; NuGet's own code is part of `reqq`; it fetches first and asks then; a `nuget.config` beside the script counts,
and the question names a source other than nuget.org.

Agreed 2026-12-26, all as proposed: a version older than another package needs is an error; where `reqq` can't ask, it refuses before fetching; an `interpret` may require only its script's packages; and vulnerabilities are
in slice 1, as NuGet finds them while it fetches (NU1903) [tried].

And for slice 3, as proposed: the REPL doesn't ask; packages can be added at any time; *Fetch Packages* runs `reqq --fetch` in a terminal; and no quick fix for now.

## Change log

- 2026-12-25: first version, a plan.
- 2026-12-25: agreed as proposed. The review added that a source which isn't the user's own is asked about before it is used.
- 2026-12-26: four more answers (see *Decided*), what a second trial found, and NuGet in a process of its own instead of a load context, which a trial alone would not have shown to be needed.
- 2026-12-26: slice 1 built: RQ0056 to RQ0059, `ReqqEngine.Packages`, `Reqq.Packages` and its `reqq-fetch`. New here: `--allow feed:`, native code as an error until slice 2, what a script's own `nuget.config` can't say, and
	that in a project's build the packages are looked up among its references.
- 2026-12-26: slice 2 built: native code, in runs and in programs, and `PackageFiles.NativeFiles` for hosts. SQLite works on Windows and on Linux (x64, in a container), on both tiers and built. The trial showed that a package
	without a library was of no use, so it now stands for those it needs.
- 2026-12-26: slice 3 built: packages in the REPL and in both editors, `--fetch`, and *Fetch Packages*. In a `.rqproj` an editor takes the packages from the last build's list.
- 2026-12-30: *Fetch Packages* and a missing `requires package` are quick fixes in the editors.
