# Compiling to disk

**Status:** agreed 2026-12-25. All four slices are built: `reqq --build`, for every script that `reqq` runs, with debug information.

How `reqq` writes a script as a program, a DLL that `dotnet` starts without `reqq`. Reqq projects need it
([Visual Studio](visual-studio.md#projects)): the .NET SDK does the rest once something makes an assembly.

**[tried]** was run for this note, in a program of a few dozen lines outside the repository. **[guess]** nobody has tried.

## In short

- **Most of it exists.** The IL tier already builds a whole assembly, saves it to bytes and loads it from them
	([language design §11](language-design.md#11-execution-architecture)). Those bytes, written to a file, ran in another process and said what `reqq` says [tried].
- **What is missing is what the assembly gets from outside:** an entry point, the places of its statements, and for some scripts the code that decides a `dynamic` operation or runs an `interpret`.
- **Most scripts need neither.** Of 398 conformance programs that compile this way, 266 need nothing but their assembly, 74 have `dynamic` operations and 59 an `interpret` [tried].
	The 14 samples that need no host of their own need neither [tried].
- **Debugging comes nearly for free.** .NET can write debug information for `.reqq` lines beside the assembly, and a stack trace then says `main.reqq:line 3` [tried].

## What it makes

```text
> reqq --build main.reqq --output bin
> dotnet bin/main.dll
```

| File | What |
|---|---|
| `main.dll` | the script and its modules, with an entry point |
| `main.pdb` | [debug information](#debug-information): which code is which line, and what the variables are called |
| `main.runtimeconfig.json` | the .NET it runs on: the one that `reqq` runs on |
| `Reqq.Runtime.dll`, `Reqq.Program.dll` | what every built program needs, about 0.2 MB |
| `Reqq.Semantics.dll`, `Reqq.Syntax.dll` | what decides a `dynamic` operation, 1.8 MB more, and only for a script that has one |
| `Reqq.Hosting.dll`, `Reqq.Interpreter.dll`, `Reqq.Emit.dll` | with those two, what runs code given as text: only for a script with an `interpret` or a `trace ?`, 3 MB in all |
| the script's libraries | copies, with what is beside them that they need |

- **`main.exe` is the SDK's work,** in a project: `reqq` alone has nothing to make one from.
- **No sandbox,** as decided for projects: it is built as with `--dangerously-grant-all`, so nothing asks when it runs. Building runs nothing of the script's or a library's.
- **`script.path` and `script.folder` are the program's own file and folder** ([§7](language-design.md#7-control-flow)), as the script's need not be there.
- **The .NET it runs on** is `reqq`'s or a later patch of it; for a preview of .NET, that preview or later. There is no `main.deps.json`: .NET finds every DLL beside the program.
- **Of a library's needs,** these are copied when they are beside it: the libraries it refers to that .NET does not have, theirs in turn, the native ones its methods import, and its translated texts.
	One it loads by a name made as it runs is not found, and has to be copied by hand. A library with the program's own name, or two versions of one, is RQ0227. Of two releases with one assembly version, as packages often have, the one with the higher file version is copied.
- **An `address` environment of a host's own,** or a name it exposes, is RQ0227 too: the program has `shell` and `capture`, as `reqq` has. This is for hosts that call `ReqqEngine.Build`. A type such a host grants from a library of its own
	is no problem: the program refers to the library, so it is copied as well.
- **What the program does outside its script is what `reqq` does:** the exit code, errors on standard error with their place, `address shell`, Ctrl+C, UTF-8 when redirected.
- **It starts a little faster:** 0.17 s against 0.23 s for `reqq` with a script of ten lines, five runs each on one machine [tried, with a debug build of the runtime].

## How

### The entry point

`Main` calls one method, with the script's class, its places and its arguments. That method is code `reqq` has today, in `Program.cs`, `ShellEnvironment` and `ScriptThreads`.

**a project of its own, `Reqq.Program`,** that references `Reqq.Runtime` alone, and that `Reqq.Hosting` and `Reqq.Cli` use too. *Why:* the same code then runs both ways, and a built program
carries 0.2 MB and not the 3 MB of the parser, the binder and both tiers. [§14](language-design.md#14-solution-structure) gets a row for it, and Hosting may reference it.

### `dynamic`

An operation on a `dynamic` value is decided as it runs, by an object the binder makes: the member's name, the static types of the arguments, the constants among them. Compiled code gets these objects in an array.

**the program makes them itself,** with IL that calls a factory with those facts, as C# does for its own `dynamic`. The program then needs `Reqq.Semantics` and `Reqq.Syntax` beside it, 1.8 MB more,
and only when it has such an operation. *Rejected:* binding the script's text again as it starts. That is less work, but every start would pay for a compile.

As built (`ProgramSites`), one call makes them all, from two things:

- **Data,** a few bytes for each operation: names, flags, and what each argument is. Of an argument only what the choice of an overload looks at is there: its type, with `dynamic` and the names in a tuple, the value of
	an integer constant, and what a tuple or a literal is made of. The library that reads the data is a copy of the one that wrote it, so the data has no version.
- **The .NET types and methods in it,** which the program's code refers to as any code does. .NET then finds them, and a library that is needed for them is copied, with nothing more to do.

**The engine's grants and denials go along,** as they decide how a value of a type the script may not use is seen. `reqq --build` allows everything, but a host that calls `ReqqEngine.Build` need not. They are
written by name, so a library is not copied only because the script might have used it.

### `interpret` and `trace ?`

Both run Reqq text as the program runs, so the program carries the whole language: Hosting and all below it, 3 MB. It also needs the names and types of the variables that the text may see, which the binder knows. Plain
`trace` needs only the runtime.

As built (`ProgramCode`, `ProgramInterpreter`), the program calls one method of Hosting's with data as `dynamic`'s is, and that is read the first time some code runs:

- **The variables** that each `interpret` lists, and that each clause of a script that can pause has in reach, with their types.
- **What the code may use:** every grant, by name, as a `use` of the script's gives a simple name its meaning in the code too; what is denied; the script's libraries; `shell` and `capture`.
	A type that a host granted from a library of its own is there only if the program has that library, which it has when the script itself uses it.
- **`requires` in the code counts from the program's folder,** as `script.folder` is that. The code of a module that was in a folder below the script's counts from that folder below the program's.
	Building can't copy such files: only the run knows the code. The libraries that the script requires itself are found by their file's name, as they all lie beside the program.
- **A host's own resolvers can't come along.** Where the script was built with everything allowed, as `reqq` does it, the code may require any file. Else it gets modules from the program's folder only, and no library but the script's own:
	an engine that grants little must not make a program whose code can load anything.
	The same holds with everything allowed when the host denied a type of a library that the program lacks: the program can't deny what it can't find, and a file could bring it back.
- **An environment or a name of the host's own is no RQ0227 here,** as nothing knows it before the code runs: it is RQ1009, as any other name that the code has wrong.

### Debug information

*Built 2026-12-25.* `main.pdb` is a portable PDB, as C#'s compiler writes one. **Breakpoints in `main.reqq` work in a built program,** in Visual Studio 2026 and in Code with the C# extension, with stepping (into a
lambda too, and over an `await`), the variables, and the calls that led there [tried in both, the `await` in Code alone]. F5 in a project needs nothing more.

- **`--debug` makes a program for a debugger.** With it the JIT compiles the code as it was written, so each clause can be stopped at and each variable seen, and it runs slower. Without it a debugger takes the program for
	somebody else's: with *Just My Code* on, as it is by default, breakpoints aren't hit [tried]. The PDB is written either way, for the lines in a stack trace. *Rejected:* `--debug` as the default. A program is mostly built to be
	used, and one built to be debugged is slower for everybody.
- **A clause is a place to stop,** and so are the two parts of `when … then …`. A block is one with its header alone. What the compiler adds (the disposing of a `do using`, the code that continues after an `await`) is hidden, and
	a debugger steps over it.
- **A loop's header has two points with one place:** what runs before the first pass, and each pass. Debuggers set a breakpoint at every point with the place it is set at, so one on the `do` line stops at each pass [tried]. With a place of its own for
	`i = 1 to 3`, Visual Studio stopped once, and Code at each pass. The price is a second stop as the loop starts.
- **Variables have their names.** One that a lambda shares is kept in a box, which shows its value: in an expression it is `kept.Value`. A global that a procedure uses is a field of the script's object, `this`.
	A `dynamic` one shows its value by an attribute on `ReqqValue`.
- **The language in the PDB is C#'s.** A debugger picks by it what evaluates expressions, so a watch is written in C#. An ID of our own would need an evaluator of our own.
- **The script is named by its full path** on the machine that built it, as C# does, with the hash of its bytes: a debugger refuses breakpoints in a file that has changed since. So a PDB tells whoever gets it that path. The program runs without it.
- **What an `interpret` runs can't be debugged,** as it is compiled in memory as the program runs.
- **A script to run gets none of this,** so `reqq main.reqq` is as fast as before. With `--debug` it does, in memory, for [debugging it](visual-studio.md#running-and-debugging) without building it (2026-12-26).
	`ReqqEngine.Debug` is the same for a host.

### Libraries given from outside

*Agreed and built 2026-12-25, for [`Reqq.Sdk`](visual-studio.md#reqqsdk-as-built).* `--reference <dll>`, `references` of `ReqqEngine.Build`, gives a script a library that it has no `requires library` for. Everything else is as if it
had one: a `use` brings its types into scope, and the program gets a copy. It is for a build alone: a script that runs says itself what it needs.

- **Of a library's copies, the one referenced counts,** to look at and to copy. A C# project's folder has copies of the packages it uses, and the project that references it can have newer ones.
- **`--reference @file`** reads the paths from a file, as a project can have more libraries than a command line holds.
- **`--name`** names the program, and **`--inputs`** lists the files that were read.

### What it can't do yet

- **Another .NET than `reqq`'s own.** The binder looks at the types of the .NET it runs on, so a project's `TargetFramework` must be that one: `net11.0` today. Another is an error that says so.
- **A DLL for C#** (`Library`): what it offers is an [open question](visual-studio.md#open-questions). Its references also need the names C# compiles against, `System.Runtime` and not `System.Private.CoreLib`.

## Slices

1. **Programs without `dynamic` and `interpret`** (*built 2026-12-25*): `reqq --build`, `Reqq.Program`, the four files, libraries. A script that had either got an error at the place that says it can't be built yet ([RQ0227](../diagnostics/RQ0227.md)).
2. **`dynamic`** (*built 2026-12-25*).
3. **`interpret` and `trace ?`** (*built 2026-12-25*).
4. **Debug information,** and trying breakpoints in both editors (*built 2026-12-25*).

Then [Visual Studio's slices 5 and 6](visual-studio.md#slices): `Reqq.Sdk`, whose `CoreCompile` calls `reqq --build`, and `.rqproj`. They need slice 1, and a way in for what the project references: a
`--reference` for each DLL, which `CoreCompile` fills from its `PackageReference`s and `ProjectReference`s, and whose types a `use` then finds. That comes with `Reqq.Sdk`.

**Tests:** every conformance case that can be built is built, loaded from its file, and must say what the other tiers say: a fourth way to run the suite, inside the test's process. A few run as real processes, for the exit code, the errors and Ctrl+C.

## Decided

Agreed 2026-12-25, all as proposed, and before packages: `--build` is for everyone; the first slice leaves out `dynamic` and `interpret`, with an error; `Reqq.Program` is a project of its own;
a built program may have an `interpret`, from slice 3 on.

## Change log

- 2026-12-25: first version, a plan.
- 2026-12-25: agreed as proposed.
- 2026-12-25: slice 1 built. New here: what `script.path` is in a program, which files of a library are copied, `bin` beside the script without `--output`, and the environments a program has.
- 2026-12-25: slice 2 built: `dynamic`. New here: what is written of each operation, and that the engine's grants go along.
- 2026-12-25: slice 3 built: `interpret` and `trace ?`. New here: what the code may use, and where it finds modules and libraries.
- 2026-12-25: slice 4 built: debug information. New here: `--debug`, what a debugger can stop at, and what it shows.
- 2026-12-25: `--debug` stays an option, off by default: confirmed by the owner.
- 2026-12-25: `--reference`, `--name` and `--inputs`, for `Reqq.Sdk`. New here: which copy of a library counts. A program built by a `reqq` that was published for one system runs on that system only.
