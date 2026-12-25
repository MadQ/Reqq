# Compiling to disk

**Status:** a plan, proposed 2026-12-25. Nothing of it is built, and the [questions](#questions-for-the-owner) are open.

What it takes for `reqq` to write a script as a program, a DLL that `dotnet` starts without `reqq`. Reqq projects need it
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
| `main.pdb` | which instruction is which line |
| `main.runtimeconfig.json` | the .NET it runs on: the one that `reqq` runs on |
| `Reqq.Runtime.dll`, `Reqq.Program.dll` | what every built program needs, about 0.2 MB |
| the script's libraries | copies, with what is beside them that they need |

- **`main.exe` is the SDK's work,** in a project: `reqq` alone has nothing to make one from.
- **No sandbox,** as decided for projects: it is built as with `--dangerously-grant-all`, so nothing asks when it runs. Building runs nothing of the script's or a library's.
- **What the program does outside its script is what `reqq` does:** the exit code, errors on standard error with their place, `address shell`, Ctrl+C, UTF-8 when redirected.
- **It starts a little faster:** 0.17 s against 0.23 s for `reqq` with a script of ten lines, five runs each on one machine [tried, with a debug build of the runtime].

## How

### The entry point

`Main` calls one method, with the script's class, its places and its arguments. That method is code `reqq` has today, in `Program.cs`, `ShellEnvironment` and `ScriptThreads`.

**Proposed: a project of its own, `Reqq.Program`,** that references `Reqq.Runtime` alone, and that `Reqq.Hosting` and `Reqq.Cli` use too. *Why:* the same code then runs both ways, and a built program
carries 0.2 MB and not the 3 MB of the parser, the binder and both tiers. [§14](language-design.md#14-solution-structure) gets a row for it, and Hosting may reference it.

### `dynamic`

An operation on a `dynamic` value is decided as it runs, by an object the binder makes: the member's name, the static types of the arguments, the constants among them. Compiled code gets these objects in an array.

**Proposed: the program makes them itself,** with IL that calls a factory with those facts, as C# does for its own `dynamic`. The program then needs `Reqq.Semantics` and `Reqq.Syntax` beside it, 1.8 MB more,
and only when it has such an operation. *Rejected:* binding the script's text again as it starts. That is less work, but every start would pay for a compile.

### `interpret` and `trace ?`

Both run Reqq text as the program runs, so the program carries the whole language: Hosting and all below it, 3 MB. It also needs the names and types of the variables that the text may see, which the binder knows. Plain
`trace` needs only the runtime.

### Debug information

- **With the .NET debugger, breakpoints in `main.reqq` should work** in a built program, in Visual Studio and in Code with the C# extension [guess: only the stack trace was tried]. The
	[debug adapter](visual-studio.md#running-and-debugging) would then be for scripts alone, and F5 in a project need not wait for it.
- Variables have their names; those that `expose` or a lambda shares show as the field or box they are kept in. A `dynamic` one shows its value with an attribute on `ReqqValue`.

### What it can't do yet

- **Another .NET than `reqq`'s own.** The binder looks at the types of the .NET it runs on, so a project's `TargetFramework` must be that one: `net11.0` today. Another is an error that says so.
- **A DLL for C#** (`Library`): what it offers is an [open question](visual-studio.md#open-questions). Its references also need the names C# compiles against, `System.Runtime` and not `System.Private.CoreLib`.

## Slices

1. **Programs without `dynamic` and `interpret`:** `reqq --build`, `Reqq.Program`, the four files, libraries. A script that has either gets an error at the place that says it can't be built yet.
2. **`dynamic`.**
3. **`interpret` and `trace ?`.**
4. **Debug information,** and trying breakpoints in both editors.

Then [Visual Studio's slices 5 and 6](visual-studio.md#slices): `Reqq.Sdk`, whose `CoreCompile` calls `reqq --build`, and `.rqproj`. They need slice 1 alone.

**Tests:** every conformance case that can be built is built, loaded from its file, and must say what the other tiers say: a fourth way to run the suite. A few run as real processes, for the exit code, the errors and Ctrl+C.

## Questions for the owner

1. **`reqq --build` for everyone, or only for projects?** Proposed: for everyone. It is the same code, it is how we test it, and one script that should run without `reqq` needs no project.
2. **Is slice 1 useful without `dynamic`?** Proposed: yes, with the error. The samples show that ordinary scripts are typed.
3. **`Reqq.Program` as a new project?** Proposed: yes, for the size, and so that `reqq` and a built program can't drift apart.
4. **May a built program have an `interpret` at all?** Proposed: yes, in slice 3. It costs only those programs that use it.

## Change log

- 2026-12-25: first version, a plan.
