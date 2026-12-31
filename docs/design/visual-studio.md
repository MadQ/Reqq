# Visual Studio

**Status:** the model and the slices are agreed (2026-12-24). The first six are built: colors and brackets, the language server, exact colors, and running the open script, in `editors/visualstudio`
([how to install it](../../editors/README.md#visual-studio)); `Reqq.Sdk`, so that `dotnet build` builds a `.rqproj`; and such projects in Visual Studio, with F5. Both editors debug a script with F5.

What it would take to have Reqq in Visual Studio, the IDE, as it is in Visual Studio Code: colors, errors as you type, completion, hover, go to
definition, and one day Reqq projects. It is written for somebody who has made extensions for Visual Studio, but not one that adds a language.

Where a fact comes from is marked: **[docs]** is Microsoft's documentation or source, **[local]** was read from the files of Visual Studio 17.14 and 18.12, **[others]** is
what another project's extension found, and **[guess]** follows from the rest and nobody has tried it.
**[tried]** was run for this note, in Visual Studio 18.12, from its command line and by the owner in its windows.

## In short

- **Most of it exists.** Visual Studio reads the TextMate grammar and speaks the Language Server Protocol. What `reqq --language-server` does for Code
	is what Visual Studio needs too. The extension is a thin one.
- **Use the classic model,** a VSSDK package in the IDE's process, not the new out-of-process one.
- **`.rqproj` files are SDK-style MSBuild projects.** `dotnet build` builds one, and Visual Studio 2026 opens, builds and debugs one
	with a small registration and no code of ours.

## What adding a language means

There is no "language" to register as one thing. A language is a set of parts that meet at a *content type*, the editor's name for a kind of text:

| Part | What gives it | Code of ours |
|---|---|---|
| `.reqq` is a content type | a MEF export that ties the extension to it, derived from the one for language servers (`CodeRemoteContentTypeName`) | a few lines |
| Colors by patterns | the TextMate grammar, named in a `.pkgdef` | none: the file we have |
| Brackets, comments, indenting | a language configuration file | none: nearly the file we have |
| Errors, completion, hover, definition, outline | an `ILanguageClient`, which starts the server | about one class |
| Exact colors | the server's semantic tokens | a mapping of names |
| Projects | a project type, registered in a `.pkgdef` | see [Projects](#projects) |

A *language service* in the old sense (`IVsLanguageInfo`, `LanguageService`) is what these replace. A new language needs none of it.

## Which extension model

| | In process: VSSDK, `ILanguageClient` | Out of process: VisualStudio.Extensibility |
|---|---|---|
| Language server | documented, with no preview label [docs][lsp] | `LanguageServerProvider`, still experimental [docs][experimental] |
| Grammar | `.pkgdef` [docs][lsp] | not offered as of 2024 [docs][vsext366] |
| Project types | yes | not offered as of 2024 [docs][vsext422] |

*Agreed 2026-12-24:* **in process.** The grammar and a project type need a VSSDK package anyway. For the new model, reports disagree: one project's provider never started
on 18.9, not even with Microsoft's own sample [others][cerneala], and another one's works, hosted in process and with workarounds [others][reqnroll]. A package can
[hold both][mixed], so the choice can change later.

## The language server in Visual Studio

The [official table][lsp] lists completion, hover, definition, document symbols and pushed diagnostics as supported: all that Reqq's server has but one thing.
Semantic tokens, our exact colors, are missing from the table, yet they work: one project traced Visual Studio 18.9 asking for them [others][cerneala], and the
client's own libraries have the calls [local].

What to expect to differ from Code:

- **Colors.** 18.12 takes the protocol's names for keywords and types, but shows a variable, a constant, a member and a call of a procedure all in the text's color, and does
	nothing for a modifier [tried]. So the server calls the kinds by Visual Studio's own names there, such as `method name`, as another project does [others][rls], and they
	have the colors of C#: `if`, `do` and `return` are purple, `say` and `and` are blue, methods and procedures are yellow. A constant and a member are in the text's color, as
	C#'s are. The extension asks for the names in its `initializationOptions` (`colorNames`), as Visual Studio doesn't tell a server its name. The numbers the
	server sends are the same for every editor, and only the list of what they mean differs. Tried in the dark and the light theme.
- **Hover.** Visual Studio was said to want plain text [docs][vsext271]. 18.12 names Markdown first in its `contentFormat`, and colors the Reqq in it by our grammar [tried]. The server sends plain
	text to an editor that names that first.
- **A refused rename.** Visual Studio doesn't show the error [tried], and shows the protocol's `window/showMessage` in a bar over the editor, which has to be closed [tried].
	So the server sends the reason in a message of its own, `reqq/status`, and the extension puts it in the status bar (`StatusMessages.cs`). It asks for that with the option
	`statusBar`, so an extension that doesn't know the message never gets it.
- **Quick fixes.** Visual Studio asks for them for the whole line of the caret, shows the server's titles in the light bulb and makes the change that is picked [tried]. Nothing of ours is needed
	for those. The command of a fix comes to the server as `workspace/executeCommand` [tried], so for *Fetch Packages* the server sends the extension `reqq/fetchPackages` (`StatusMessages.cs`).
- **Completion.** Visual Studio announces no snippets, and puts their marks into the text as they are [tried]. So the extension asks for them with an option, `callCaret`, and picks a call itself
	(`CompletionPick.cs`): it puts in the name and then *types* the `(`. The editor closes the bracket, lets `)` be typed over and shows what the call takes, which it does for no text that is
	put in [tried]. With *Automatic brace completion* off there is no `)`, as when one types. A blank picks a member after a dot, as in C#. Elsewhere it doesn't: `t = 1` may name a new variable, and must not become
	`total = 1`. A typed `(` picks whatever can be called, as in C# and in the REPL. The extension types that one itself too, since Visual Studio shows no parameters after a bracket that picked [tried].
	Enter after a word typed in full starts the next line, where C# only closes the menu: there a line ends in `;`, here often in a name.
- **Closing pairs.** Visual Studio closes a pair only before a blank or at the end of a line, unless `language-configuration.json` says before what else (`autoCloseBefore`) [tried]. Without it a `"`
	between a call's brackets, and a `{` between quotes, stayed alone. The file is the one Visual Studio Code uses.
- **A menu nobody asked for.** Visual Studio asks for completions when a character is deleted, too (`_vs_invokeKind` 2), so Backspace in an empty line listed everything there is [tried]. The server answers that
	with nothing, and the extension closes the menu when the last letter before the caret is deleted, except after a dot.
- **Options.** A script had the options of plain text, with brackets that don't close themselves, and so no `$` for a `{` either [tried]. The extension registers Reqq as a language
	(`ReqqLanguage.cs`), which does nothing but give it a page in *Tools > Options > Languages*. Visual Studio's client for language servers doesn't look at *Auto list members* and *Parameter information*
	[tried], so the extension does (`ReqqPreferences.cs`): off, the menus open only by their keys.
- **The path of `reqq`** is on the same page in 2026, under *Program* (`registration.json`), with the `reqq` that is in use [tried]. It is an *external* setting: Visual Studio asks the extension for the value
	and for that line's text (`ReqqSettings.cs`). So the value stays where the page of 2022 keeps it, both show the same one, and nothing had to be moved. *The price:* it isn't in *Edit user settings as JSON*
	and isn't synced, which a path on one machine shouldn't be. Visual Studio puts such a line above its settings, not below.
	When no path is set, the box shows the `reqq` found on the `PATH`, since its *[…]* opens in the folder of what the box holds [tried], and nothing else can say where. Emptying the box, or choosing
	that same file, leaves the path unset, so that the `PATH` is still followed.
- **Errors.** A server that offers them both pushed and pulled gets each twice [others][cerneala]. Ours only pushes: keep it so.
- **An error's page.** Visual Studio keeps the link that comes with an error (`codeDescription`) and opens it for F1 in the error list, but doesn't announce that it takes one [local]. So the server
	sends it there unasked, by the same option as the colors' names. An error of a build has no link: MSBuild reads it from what `reqq` writes, and that form has no place for one. So the
	extension lists those itself, with the link (below).
- **One mistake, one row.** Visual Studio lists what a build says and what the language server says each by itself, and `Reqq.targets` adds that the script could not be built: three rows for one mistake
	([#40](https://github.com/MadQ/Reqq/issues/40)). So the extension takes a Reqq project's errors before the error list gets them, through the project system's `IVsErrorListProvider`, as C#'s did (`ErrorRows.cs`)
	[tried]. Which ones it lists is decided in `BuildErrors.cs`, which the solution's tests have too:
	- An error of the build is hidden while the server says the same: file, line, column and code. It is back when the script is closed, unless it was
		corrected and saved, which the time of the file tells: the server isn't told of saves.
	- That the script could not be built is left out when `reqq` said why. When it said nothing, it has crashed, and the row stays. The command line and the Output window always have it.
	- The extension sees what the server says through the protocol client's middle layer. That can't be an export: Visual Studio fails to compose a part with a `JToken` in its type, and the whole language client with it [tried].

	*Rejected:* a task in `Reqq.Sdk` that reports the errors with their links, which Visual Studio would take [local]. It would be a DLL to build, load and lock for that alone. *Also rejected:* no last error in
	`Reqq.targets`. A build that fails without one passes, or gets a worse line from MSBuild [tried].
- **Symbols** fill the navigation bar above the text, but not the Document Outline window [others][reqnroll].
- **When it starts.** By the content type alone: when a `.reqq` file is opened. Microsoft says the protocol was made for *Open Folder*, and that some of it, settings for
	one, does not work under a project system of one's own [docs][lsp]. Ours works in a `.rqproj` all the same, exact colors included [tried].
	It starts for a loose file, a folder, a script in a C# project and a tab that Visual Studio restores [tried].
- **Files that change on disk** are told to the server through the client's `FilesToWatch`, with a folder open, and not at all with a project open [tried]. So the server looks itself: see
	[How an editor knows a project](#how-an-editor-knows-a-project).
- **When it is no server at all,** Visual Studio shows a notice of a lost connection, not the message a client gives it [tried]. Ours turns the notice off and shows a bar of its own.
- **When it stops,** the errors it had found stay on the screen [tried].
- **When it crashes,** Visual Studio starts it again, up to five times in a row, by one project's reading of 18.12 [others][reqnroll].

The path to `reqq` comes from an options page, else from the `PATH`, as in Code. **It starts whether a folder is trusted or not** (2026-12-24). Code asks because a folder's
settings can name the program to start. Here only the user's own options can, and the server runs nothing of a script.

**An update needs a push.** Installing a newer version over an older one leaves Visual Studio 18.12 with its old list of MEF components, so the client is not found: colors, and nothing
else. `devenv /updateconfiguration` puts that right [tried]. A first installation has no such trouble. Whether an update from the marketplace has it is not known.

## The grammar and the configuration

- **To try the grammar, no extension is needed.** Visual Studio reads grammars from `%USERPROFILE%\.vs\Extensions\<language>\Syntaxes` [docs][grammar]: copy
	`editors/vscode/syntaxes` there and open a script.
- **In an extension** it is a `Grammars` folder and a line under `[$RootKey$\TextMate\Repositories]` in the `.pkgdef`. A `.tmTheme` file can map its scopes to Visual Studio's colors [docs][lsp].
- **The language configuration** is Code's format, `onEnterRules` and `indentationRules` included, for a file whose name ends in `language-configuration.json` [docs][langconfig].
	Microsoft has a [sample of an extension][sample] with only that, and no code at all. The `.pkgdef` names the file twice: for the grammar's scope, `source.reqq`, and for the
	content type. That is `reqq`, ours. Without one it is what Visual Studio makes of the grammar's name, `code++.Reqq`, as it does for its own languages [local].
- **It works in Visual Studio 2026** [tried]: colors, nested comments and the holes in strings among them, *Comment Selection*, and the indent after a `do`. Until the
	server answers, two shades are off: `and` and `is not` are gray, as operators are, and a procedure's name has the color of a type.

## Running the open script

*Built 2026-12-25.* *Run Reqq Script* is in the menu of the editor's text and in *Tools*, only while a script is the active document. It saves the script and starts
`reqq --pause` in the script's folder.

- **In a console window of its own,** as C#'s *Start Without Debugging* does: the terminal that Windows is set to use. `reqq` asks there for what the script needs, and
	`--pause` waits for a key at the end.
	*Rejected:* Visual Studio's own terminal pane. An extension has no documented way to run something in it.
- **Ctrl+F5 runs the script too, but not when a solution is open.** Then it starts the solution's program, as it does from any other file: somebody who edits a script of
	a C# program expects that. An open folder is no solution. All of this was [tried].
- **The command is `Reqq.Run`,** for a key of the user's own.
- **F5 debugs it,** by the same rule, and *Debug Reqq Script* (`Reqq.Debug`) in the same menus: [below](#running-and-debugging).

## Projects

*Decided 2026-12-24:* a `.rqproj` file is a real SDK-style MSBuild project, not a format of Reqq's own, so that Visual Studio, `dotnet build`,
`PackageReference` and `ProjectReference` can work with it. It comes later. Until then a script names its libraries itself
([`requires library`](dotnet-interop.md#libraries-of-a-scripts-own-requires-library)), and most scripts will never need a project.

### Building one

- MSBuild takes any file whose extension ends in `proj` [docs][msbuild].
- `Microsoft.NET.Sdk` imports only its common targets for an extension it does not know, and says in a comment that a language can bring its own through an SDK or a package that sets
	`LanguageTargets` [docs][sdktargets]. So a small MSBuild SDK of ours, `Reqq.Sdk`, on top of it makes `dotnet build tools.rqproj` work, a
	`PackageReference` included [tried]. It lists the scripts as its `Compile` items, imports `Microsoft.Common.targets`, and has a `CoreCompile` target of its own.
- `dotnet sln add` needs to know the project's type, a GUID. It takes it from the project's `DefaultProjectTypeGuid` [docs][slnadd], which `Reqq.Sdk` would set [tried].

*Decided 2026-12-24:* **a console program first,** which is also what a project makes when it does not say. The rest of the table comes later. **The project says what it makes,** as a C# one does, with `OutputType`:

| Project | What a build makes |
|---|---|
| Scripts | nothing: it checks them, and restores what they need |
| `Library` | a DLL |
| `Exe` | a console program |
| `WinExe` | a Windows app, which starts with no console window |

The last three come out of the .NET SDK's own targets once `CoreCompile` makes an assembly [tried, with a stub for the compiler]. What Reqq lacks for them is a compiler
that writes a DLL to disk: today the IL tier compiles into memory.

- **The program is `main.reqq`,** unless the project names another script. It starts as any script does: at its first instruction, or with its `main` procedure when it has none
	([language design §7](language-design.md)).
- **A program that was built has no sandbox.** Its user starts it like any other program.

### `Reqq.Sdk`, as built

*Agreed and built 2026-12-25.* What a user sees is in [projects](../language/projects.md). `src/Reqq.Sdk` has no code, only MSBuild files:

- **The compiler is in the package,** as portable DLLs, 0.9 MB in all. The version in a project's first line then says which compiler builds it, on every machine alike, and nobody needs `reqq` installed.
	*Rejected:* the `reqq` on the `PATH`, as two machines can have two. The DLLs must be portable, as a program gets copies of them: those of a `reqq` published for Windows are compiled ahead of time, and don't
	load on Linux [tried].
- **`CoreCompile` runs `reqq --build`** into `obj`, and reads the errors from its output, which has MSBuild's form. The build ends with one more error of its own, that the script could not be built: `Exec` can't stop a build
	without one. A task in C# could, and would be a DLL to build, load and lock for that alone.
- **What `reqq` wrote there becomes references** like any others: Reqq's own libraries, how many depends on the script, and those of a `requires library`. They must be in `main.deps.json`, or .NET finds none of
	them. The .NET SDK writes that file again only when a project file changed, so the target counts the compiled program as one.
- **`--reference` gets the libraries that are copied beside the program,** not MSBuild's `ReferencePath`: that has a package's reference assemblies, which have no code.
- **`--inputs` says when to compile again.** MSBuild compares the times of files, and only the scripts say which modules they require, which can lie outside the project.
- **The program is called as the project is,** as in C#, and `--name` tells `reqq` so. `MainScript` names another script than `main.reqq`. `--debug` is given where `Optimize` is not on, so in `Debug`.
- **Another `TargetFramework` or `OutputType` is RQ9010,** said before a restore could fail on it.
- **The tests** build projects outside the repository, from a folder with the package as this build packed it, without the network. MSBuild's nodes must not be reused there: one remembers a package's files by their path, and so
	builds with those of an earlier package of the same version [tried].

### Opening one

Visual Studio does not open a project whose extension it does not know, and Microsoft says it has no project system for any language [docs][msbuild]. But it has one, for
`.msbuildproj` files alone: the *Common Project System*, registered by a small `msbuildproj.pkgdef` with the type `{13B669BE-BB05-4DDF-9536-439F39A36129}` [local].

**An entry of the same shape for `.rqproj`, with a GUID of its own, is enough** [tried]. With it, Visual Studio 2026 opens a `.rqproj`, restores its packages and builds it;
without it, it does not. The extension that carries the entry has no code. The project system's documentation speaks of "as little as one small .pkgdef file"
[docs][cpsnew], though nobody promises that using Microsoft's package so stays supported.

- **`Reqq.Sdk` must import Visual Studio's .NET design-time targets,** `Microsoft.Managed.DesignTime.targets`, as C# and F# do. Without them the project is refused:
	"it is missing some critical imports" [tried].
- **It must also declare what a script is,** in an XAML file of a few lines (`PropertyPageSchema`), as each of Visual Studio's languages does: that `Compile` items exist, and that `.reqq`
	files are such. Without it, scripts are built but Solution Explorer does not show them. With it, they show without a line in the project, and so does a file added on
	disk [tried].
- **And that its configurations are declared,** with the capability `ProjectConfigurationsDeclaredDimensions`, as C# does. Otherwise Visual Studio infers them from the conditions
	in the project: adding `x64` makes `AnyCPU`, which nothing mentions, disappear, and the solution then names a configuration that is gone. With it, adding one writes
	`<Platforms>AnyCPU;x64</Platforms>` [tried].
- **F5 runs an `Exe`,** files can be added, renamed and deleted in Solution Explorer, and the NuGet package manager works, with nothing of ours [tried].
- **A `.slnx` must state the type,** on the project or once for the extension. Visual Studio refuses one that does not, registered or not, and `dotnet sln add` writes it [tried]:

	```xml
	<Project Path="tools/tools.rqproj" Type="13b669be-bb05-4ddf-9536-439f39a36129" />
	```

- **With the Common Project System's own type,** as above, a solution opens the project with no extension at all [tried]. That suits a `Reqq.Sdk` that is there before the
	extension is.
- **Only in 18.12.** 17.14 was not tried.
- **A project of one's own type,** as the extension registers it (`{6E5AB8AF-FB81-4C50-994A-8F4251BB4EC4}`), is what Visual Studio writes into a solution it makes. That solution needs the
	extension there; `dotnet build` takes both types [tried].
- **There is no properties page,** only an old empty dialog. Three sets of capabilities that C# and F# use were tried, and none brings theirs, so it seems to take code. The project's icon is a
	generic one for the same reason. *Agreed 2026-12-25:* without, as the project file is short.
- **A template** for *Create a new project* is a package that a `.pkgdef` entry names the folder of (`TemplateEngine\Templates`). A folder of loose files does nothing, and neither does a
	package without a `.nuspec` [tried]. `Reqq.Sdk` holds the same template for `dotnet new`: one package for both, so the version that a new project names is its own.
- **If it turns out to lack something,** the next step is a project type of our own on the Common Project System (CPS). Its README still says preview [docs][cps], and its
	newest public package is 17.9 [docs][cpssdk], with none for Visual Studio 2026.

Other languages show the range: PeachPie's documentation says Visual Studio opens its projects with no extension [docs][peachpie], and F# is built into the project system that C# uses [docs][fsharp].

### How an editor knows a project

*Agreed and built 2026-12-25.* An editor's language server sees a script, not its project, and marked every `use` of a package as an error.

- **A build lists the project's libraries** in `obj/<project's file>.references.txt`, a full path in each line: those that `reqq --build` gets. The target that Visual Studio runs when it opens a
	project (`CompileDesignTime`) writes it too, so it is there before anything is built, and has the path of a C# project's library that is still to come.
- **The server reads that list** for the nearest `.rqproj` in or above a script's folder. It reads no project and runs no MSBuild: a project can have MSBuild run any program, and nothing may run
	because somebody opened a script. A listed library is loaded without its code, as one of a `requires library` is, and one on a network share that the project is not on is left alone.
	*Rejected:* asking MSBuild, for that reason. Also an extension that tells the server, as each editor would need one that knows projects.
- **The path has no configuration in it,** as the server can't know which one counts: the last build does.
- **The server looks for changes itself,** every two seconds in which nothing else happens: at the list, the libraries, the modules, and at those that are missing. *Rejected:* having the system
	watch them. They lie in many folders, some of which are not there yet, and a burst of changes during a build can overflow a watcher.
- **A project's scripts may use every type,** with no `use`, as its build has it: the program has no sandbox (2026-12-25). The server has a second engine for them, which allows everything. The price: a script of
	a project that `reqq` runs by itself may lack a `use`, and the editor doesn't say so. *Rejected:* going by whether the script is the project's `main.reqq` or a module of it, which only MSBuild knows.
- **Each open script sees its own libraries only.** Their copies are all in one process, and "every type" would find another script's: a type its project lacks, or another copy of one it has.
- **What it does not find:** a project whose `obj` lies elsewhere (`UseArtifactsOutput`), and the project of a module that is outside its folder.
- **For hosts,** `ReqqEngine.Check`, `Classify`, `Complete` and `Describe` take `references`, as `Build` does.

### Running and debugging

- **F5** works for a project's program with nothing of ours [tried]: it is a .NET program, which the project system knows how to start.
- **Breakpoints in a program** that `reqq --build --debug` made work with the .NET debugger, and F9 sets one in a `.reqq` file, with nothing in the extension for it [tried]. See
	[debug information](compiler.md#debug-information).
- **Breakpoints in a script** that `reqq` runs work with the .NET debugger too, in both editors [tried]: `reqq --debug` compiles the script as `--build --debug` does, and loads the code
	with its PDB, both from memory. *Agreed 2026-12-26.* It stops in modules and lambdas, steps from one into the other and back, and passes over Reqq's own code when `reqq` is a Release build. The sandbox stays.
	Runs without `--debug` are as they were.
- **Ctrl+C is not shown as an error** of the script. It is an exception that leaves the script's code, and a debugger with *Just My Code* stops at those. So the script's thread catches a cancellation in a method
	of its own, with .NET's `DebuggerDisableUserUnhandledExceptions` [docs][unhandled]. Errors are caught elsewhere, so the debugger stops where they are thrown, as before [tried]. *Not yet:* the body of an `async` call, which
	the runtime catches, and a cancellation that .NET code wrapped, as `List.Sort` does.
- *Set aside:* a debug adapter of our own, for the Debug Adapter Protocol, which would serve Code and Visual Studio both [docs][dap]. It is a whole debugger to write, and what it would give beyond this is little:
	watches in Reqq and not C#, the code of an `interpret`, and editors such as VSCodium, where Microsoft's debugger may not be used. It is [idea 24](dumb-ideas.md).
- **In Code,** F5 debugs the script in the editor with no `launch.json`. Without the C# extension it says so and offers its page: the extension is not required, as all else works without it.
	A configuration of the type `reqq` becomes one for the C# extension's debugger before it starts, so there is no debugger of ours behind the name. *Built 2026-12-26.*
- **In Visual Studio,** F5 debugs the open script when no solution is open, as Ctrl+F5 runs it, and *Debug Reqq Script* in the menus does so always. The console window stays open at the end.
	While something is debugged, F5 is *Continue*, as everywhere, and the menu item is off. The debugger is asked to start `reqq` by `IVsDebugger4`, with the engine for .NET. *Built 2026-12-26.*

## Packaging

- Visual Studio 2026 takes extensions made for 17.x, and looks only at the lower bound of the version they name [docs][compat]. Proposed: build against 17.14's packages and name `[17.14,)`.
- One package can serve x64 and Arm64, with an `InstallationTarget` for each [docs][arm]. `reqq` itself stays outside the extension, as in Code, so nothing in it depends on the processor.
- It lives in `editors/visualstudio`. `dotnet build` makes it: the package `Microsoft.VSSDK.BuildTools` brings all it needs [tried]. It is not in `Reqq.slnx`, as that must build
	everywhere, and this only on Windows [guess].

## Slices

*Agreed 2026-12-24, in this order.*

1. *Built 2026-12-24.* **Colors and brackets,** with no code: the grammar and the configuration in a VSIX, made from the files in `editors/vscode`, not copies of them.
2. *Built 2026-12-24.* **The language server:** the content type, an `ILanguageClient`, the path to `reqq`, and a clear message when it is not there. In the server, plain text in a hover where the editor asks for it.
3. *Built 2026-12-25.* **Exact colors,** by the names Visual Studio has.
4. *Built 2026-12-25.* **Run the script** that is open, in a terminal: see [Running the open script](#running-the-open-script).
5. *Built 2026-12-25.* **`Reqq.Sdk`,** for `dotnet build` and `dotnet sln add`, with no Visual Studio in it.
6. *Built 2026-12-25.* **`.rqproj` in Visual Studio,** with F5, a template, and a language server that knows the project's libraries.
7. **Debugging a script,** in both editors, with the .NET debugger and no adapter of our own (*agreed 2026-12-26*):
	1. *Built 2026-12-26.* `reqq --debug`.
	2. *Built 2026-12-26.* F5 in Code.
	3. *Built 2026-12-26.* F5 in Visual Studio.

The first four are useful without the last three.

## To try by hand first

The extension in 17.14, the lowest version it names. The one here has an evaluation period that ended.

## Open questions

- What is `OutputType` called for checked scripts?
- What does a `Library` offer to C#? A static class for each script with its procedures as methods, say. But .NET has accessibility for everything: is a procedure `public`, `internal`
	or `private`, and how does a script say so? Reqq has no words for it. Nothing needs an answer before there are libraries.
- What can a Windows app do in a language that cannot declare classes? Making forms and handling their events needs none.

## Change log

- 2026-12-24: first version. `.rqproj` files are SDK-style projects, and come after `requires library`.
- 2026-12-24: the in-process model and the slices are agreed. A project says what it makes: scripts, a DLL, a console program or a Windows app. `.rqproj` files were
	tried: `dotnet build` and Visual Studio 2026 build them. F5 works, and Solution Explorer lists the scripts once their item type is declared. Its configurations must be declared too.
- 2026-12-24: a console program comes first and is the default, the program is `main.reqq`, and it has no sandbox. What a library offers C# waits.
- 2026-12-24: slice 1 is built, colors and brackets. `dotnet build` is enough to make the extension.
- 2026-12-24: slice 2 is built, the language server: errors, completion, hover, go to definition. It needs no trusted folder. Visual Studio 2026 takes Markdown in a hover after all, and an
	update of the extension needs `devenv /updateconfiguration`.
- 2026-12-25: slice 3 is built, exact colors, by Visual Studio's names for them, which the extension asks the server for.
- 2026-12-25: slice 4 is built: the open script runs in a console window, from a menu or with Ctrl+F5.
- 2026-12-25: slice 5 is built, `Reqq.Sdk`: `dotnet build`, `dotnet publish` and `dotnet sln add` take a `.rqproj`. New here: how it is made. New diagnostic RQ9010.
- 2026-12-25: slice 6 is built: Visual Studio opens, builds and debugs a `.rqproj`, and has a template for one, as `dotnet new` does. New here: how an editor knows a project's libraries. No properties page.
- 2026-12-25: in an editor, a script of a project may use every type with no `use`, as its build allows. An open question less.
- 2026-12-26: slice 7 needs no debug adapter: the .NET debugger debugs a script that `reqq --debug` runs. That option is built; the editors come next.
- 2026-12-26: F5 in Code debugs the open script.
- 2026-12-26: F5 in Visual Studio debugs the open script when no solution is open, and *Debug Reqq Script* does always. All seven slices are built.
- 2026-12-27: F1 on an `RQnnnn` in the error list opens its page, after a build too.
- 2026-12-28: the status bar says why a name can't be changed.
- 2026-12-29: a mistake is one row in Visual Studio's error list, after a build too, and its F1 is Visual Studio's own.
- 2026-12-29: a debugger no longer shows Ctrl+C as an error of the script.
- 2026-12-29: in Visual Studio, a method comes with its brackets, a blank picks a member after a dot, the menu stays closed in an empty line, and Reqq has a page under *Languages* in the options.
- 2026-12-30: the path of `reqq` is on the new options page of Visual Studio 2026, which says which `reqq` is in use.
- 2026-12-30: in Visual Studio, `(` picks what can be called, Enter after a whole word starts the next line, and quotes and braces close between brackets and quotes too.
- 2026-12-30: a light bulb offers the server's quick fixes.

[unhandled]: https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.debuggerdisableuserunhandledexceptionsattribute?view=net-11.0
[lsp]: https://learn.microsoft.com/en-us/visualstudio/extensibility/adding-an-lsp-extension?view=visualstudio
[experimental]: https://github.com/microsoft/VSExtensibility/blob/main/docs/experimental_apis.md
[mixed]: https://learn.microsoft.com/en-us/visualstudio/extensibility/visualstudio-extensibility/how-it-works/models/in-proc-extensions?view=visualstudio
[vsext366]: https://github.com/microsoft/VSExtensibility/issues/366
[vsext422]: https://github.com/microsoft/VSExtensibility/issues/422
[vsext271]: https://github.com/microsoft/VSExtensibility/issues/271
[cerneala]: https://github.com/Chevalier12/Cerneala/blob/HEAD/docs/archive/visual-studio-community-spike.md
[reqnroll]: https://github.com/reqnroll/Reqnroll.IdeSupport/blob/HEAD/docs/architecture/client-visualstudio.md
[rls]: https://github.com/HarbourMasters/RandoLogicScript/blob/HEAD/editors/visualstudio/src/RlsLanguageClient.cs
[grammar]: https://learn.microsoft.com/en-us/visualstudio/ide/adding-visual-studio-editor-support-for-other-languages?view=visualstudio
[langconfig]: https://learn.microsoft.com/en-us/visualstudio/extensibility/language-configuration?view=visualstudio
[sample]: https://github.com/microsoft/VSExtensibility/tree/main/New_Extensibility_Model/Samples/LanguageConfigurationSample
[msbuild]: https://learn.microsoft.com/en-us/visualstudio/msbuild/visual-studio-integration-msbuild?view=visualstudio
[sdktargets]: https://github.com/dotnet/sdk/blob/main/src/Tasks/Microsoft.NET.Build.Tasks/sdk/Sdk.targets
[slnadd]: https://github.com/dotnet/sdk/blob/main/src/Cli/dotnet/Commands/Solution/Add/SolutionAddCommand.cs
[cps]: https://github.com/microsoft/VSProjectSystem
[cpssdk]: https://www.nuget.org/packages/Microsoft.VisualStudio.ProjectSystem.SDK
[cpsnew]: https://github.com/microsoft/VSProjectSystem/blob/master/doc/overview/define_a_new_project_type.md
[dap]: https://github.com/microsoft/VSDebugAdapterHost/wiki/Packaging-a-VS-Code-Debug-Adapter-For-Use-in-VS
[peachpie]: https://docs.peachpie.io/php/ide/
[fsharp]: https://github.com/dotnet/project-system/blob/main/src/Microsoft.VisualStudio.ProjectSystem.Managed.VS/Packaging/ProjectTypeRegistration.cs
[compat]: https://devblogs.microsoft.com/visualstudio/modernizing-visual-studio-extension-compatibility-effortless-migration-for-extension-developers-and-users/
[arm]: https://learn.microsoft.com/en-us/visualstudio/extensibility/arm64/target-arm64-visual-studio-extension?view=vs-2022
