# Session handoff

**2027-01-01 22:11 EST (Eastern Standard Time)**

## Summary

**The first samples, what writing them asked for, the documentation with its API reference, the sandbox's gaps and the silent mistakes.** All of it is
merged into `dev` and pushed. The last merge is `7314640`, text in `editors/README.md`. The version is 0.3.0, not published yet. All 4,226 tests passed on Windows with `01cd3f9`; what was merged since passed in the workflow *Tests*. No branch waits.

**The repository is public since 2026-12-27,** and the site is at [madq.github.io/Reqq](https://madq.github.io/Reqq/). The four packages are on nuget.org as version 0.2.0, made from `2f9b53ad`, tag `v0.2.0`.

| Merge | What |
|---|---|
| `b23b86c` | The sample `fp` ([samples](../../samples/README.md)), run on every tier by the suite; a lambda's own error is reported |
| `a6dbce3` | The samples `logsummary`, `rename`, `guess`, and `samples/Host`, a C# program that embeds Reqq |
| `b573bb8` | `reqq` asks at a console for the grants a script needs; `--no-ask`, `--forget` |
| `0ddabe5` | *Always* works in an elevated run too, with answers only an administrator can write |
| `01649ec` | `reqq --register`: Windows runs `.reqq` files by their name; `--unregister`, `--pause`, `#register` |
| `932b59b` | `.reqq` files show in Explorer's preview pane |
| `e85a21c` | A line that starts with `.` goes on with the one before it; an argument that was not passed is null |
| `f18630f` | `warn` writes a line to standard error |
| `e6ee140` | `with input` gives a command a text, such as a program's standard input |
| `0279665` | `--dangerously-grant-all`, `--footgun-mode on\|off` and `--sandbox`; `ReqqEngine.AllowEverything` for hosts |
| `b40b60e` | Patterns after `is`: `n is >= 2 and < 10 or 33`, `day is Saturday or Sunday` |
| `d749183` | Terse lambdas: `.Where(.age > 3)` for `.Where(lam p to p.age > 3)` |
| `77082b8` | Colors in editors: a grammar and an extension for Visual Studio Code ([editors](../../editors/README.md)) |
| `bf7ff89` | Colors in Explorer's preview pane, with a previewer of our own, `Reqq.Preview` |
| `db71b2f` | The documentation pilot: a [site](../../site/README.md) made of `docs/`, four pages, the `docs-writer` agent, and tests of links and of the output a page shows |
| `9885719` | Beside every mention of grants, how to do without the questions |
| `cd7f2f7` | **Breaking:** a loop's step of 0 is an error |
| `5400f35` | **Breaking:** `parse`'s positional patterns count from 0 |
| `759644a` | A loop to the largest value of its variable's type ends there |
| `b7c5656` | `args`, the arguments as an array, and a script without instructions starts with its `main` |
| `0c3e989` | Documentation, phase 2: 14 pages, the samples `largest`, `duplicates` and `sales`; Ctrl+C at a `parse pull` stops the script |
| `25afd90` | `reqq` asks for types in .NET libraries that nothing has loaded yet, such as `HttpClient` |
| `2a56fab` | `do i = 1 to 10 while x` (idea 13), `script.path` and `script.folder`, a list in a shell command as an argument each, warnings before the run (`ReqqEngine.Warned` for hosts), RQ0049 for `"a""b"`, one error for a missing `then`. **Breaking:** a procedure's name as a value, `say f (2)`, is RQ0140, not RQ0100 |
| `0c638b7` | Documentation, phase 3, the reference: a page per subject, with conversions, null, arguments and delegates new; every page tried against `reqq` by a reviewer |
| `f3fc747` | Code nested deeper than 1,000 levels is RQ0034 instead of a stack overflow, which ended the host; a cast of a `dynamic` value finds a type's own operators; one message on both tiers for a cast of a nullable without a value |
| `8538974` | The faults the reference's writers found, as the owner decided. **Breaking:** `string?` starts null; an exposed variable used before its first assignment is always an error; a module does not see the script that requires it; a raw string's line indented less than its closing quotes is RQ0050. New warnings RQ0221 to RQ0223, and RQ0666 with `#dijkstra on`; `u8` on interpolated strings; some twenty messages |
| `0e74bf2` | Documentation, phase 4: 27 pages, tutorials, how-to, concepts and embedding, with the samples `settings`, `backup`, `releases`, `each` and `samples/Embed`. A procedure that returns nothing may call itself; `--allow` options are printed in double quotes, for cmd. **Breaking:** an operator or conversion of a type needs the type's grant |
| `114ff16` | The sandbox's gaps ([#32](https://github.com/MadQ/Reqq/issues/32)). **Breaking:** `ReqqEngine.RegexTimeout` is a limit a script can't raise; in `reqq`, an `interpret` loads modules from the script's folder only, and a module on a network share needs a script on it (RQ0051); `Regex.CacheSize` is read-only |
| `a90c2d1` | The REPL shows what `and` groups beside an `or`, by a shade of the terminal's background (idea 12); `ReqqSession.Groups` for hosts |
| `6914dd1` | The [API reference](../api/README.md), made from the XML comments by a test |
| `a68c88d` | Silent mistakes ([#34](https://github.com/MadQ/Reqq/issues/34)): a line that ends with an operator goes on with the next; a `dynamic` variable no longer hides a procedure when it holds nothing to call; the hint RQ0224; `ReqqEngine.AsyncErrorDropped`. **Breaking:** `true`, `false`, `null`, `not` and `lam` name nothing (RQ0052); `main`'s `return` no longer hides the error of an unawaited `async` call |
| `1ec91a5` | In `tiered`, the work of `async` calls and of lambdas on other threads is compiled too ([#35](https://github.com/MadQ/Reqq/issues/35)): each thread counts its own heat |
| `1861c79` | A script can no longer catch its own cancellation, a session's kept lambda can be stopped between entries, and a refusal for lack of stack is not cached ([#33](https://github.com/MadQ/Reqq/issues/33)) |
| `9f46dca` | A nested type granted on its own can be named, `Environment.SpecialFolder`, with nothing else of the type it is in ([#31](https://github.com/MadQ/Reqq/issues/31)) |
| `6f622a4` | In `tiered`, loops in lambdas and nested procedures move to compiled code while they run, and a lambda made before the move at its next call ([#36](https://github.com/MadQ/Reqq/issues/36)): `BoundProgram.Movable`, `CompiledScript.Lambda`, `LambdaTieringBenchmarks` |
| `3cbf34b` | A type nested in a generic type can be named, with all type arguments last: `Dictionary.KeyCollection of (string, int)` ([#37](https://github.com/MadQ/Reqq/issues/37)); `use` takes that form too, and messages write it |
| `3ed47fa` | A static member of a generic type is reached through the type in parentheses, `(Comparer of int).Default` ([#38](https://github.com/MadQ/Reqq/issues/38)); a type in parentheses before a `.` is that type |
| `df670b5` | **Breaking:** `Dictionary of (string, int).KeyCollection(d)` is RQ0101, which shows the one name the type has |
| `90ec4c2` | REPL completion after `(Comparer of int).` and `Dictionary.`; after `as` and `of` only types and namespaces |
| `baa23ea` | A language server, `reqq --language-server`, with errors as you type in Visual Studio Code; `ReqqEngine.Check` and a diagnostic's end for hosts. Slice 1 of 4 |
| `61d9e1c` | Exact colors in Visual Studio Code, from the language server; `ReqqEngine.Classify` for hosts, with a constant, a procedure, a method, a member and a namespace told apart. The extension is 0.3.0. Slice 2 of 4 |
| `b6e08d9` | Completion in Visual Studio Code, from the language server; `ReqqEngine.Complete` for hosts. Extension methods and a tuple's element names in the REPL's completion too. The extension is 0.4.0. Slice 3 of 4 |
| `e9d28bc` | Hover, go to definition and an outline in Visual Studio Code, from the language server; `ReqqEngine.Describe` and `ReqqEngine.Outline` for hosts. The extension stays 0.4.0. Slice 4 of 4 |
| `06da883` | `requires library "lib/Acme.dll"`: a script's own .NET libraries ([page](../language/libraries.md)), which `reqq` asks for; `ReqqEngine.Libraries` for hosts. A design note on [Visual Studio](../design/visual-studio.md), researched, not tried |
| `a398f7d` | The note on Visual Studio after a trial: it opens, builds and runs `.rqproj` projects with a registration alone |
| `7cf351e` | `requires library` in the REPL, where `#allow lib/Acme.dll` allows one, and in editors, where none of a library's code runs; `LibraryResolvers.Files` takes `load`. The extension for Visual Studio Code is 0.4.1 |
| `233928b` | An extension for Visual Studio 2026 ([editors](../../editors/README.md#visual-studio)): colors, brackets, comments, indenting. Slice 1 of 7 |
| `1dc16f8` | The language server in Visual Studio: errors, completion, hover, go to definition, with an option for the path to `reqq`. The extension is 0.2.0. Slice 2 of 7 |
| `f084bf7` | In the REPL, an error's ID is a link to its page (idea 15), and `xs.Where(.` lists members (idea 16), as completion after a dot binds the whole entry; `ReplLoop.Links`, `ScriptDiagnostic.HelpLink` for hosts |
| `047f934` | Exact colors in Visual Studio, those of C#, by its own names for them. The extension is 0.3.0. Slice 3 of 7 |
| `536e274` | **Breaking.** A REPL variable has the type of its value, not `dynamic`, and a later entry may change it (idea 18); a failed entry leaves the old value. `BodyBinder.Session.cs`. Also a crash of `n = int.TryParse(s, out n)` in scripts |
| `c1c2e80` | `resources/`: the owner's logo, and `make-icons.py`, which makes the icon of `reqq.exe`, the README's banner, and sets for Linux and macOS that nothing uses yet. |
| `99b3739` | The crown on both extensions, the NuGet packages and the site |
| `4535856` | Visual Studio: *Run Reqq Script* and Ctrl+F5 run the open script in a console window. The extension is 0.4.0. Slice 4 of 7 |
| `a2993b0` | Visual Studio Code: a button, a menu and Ctrl+F5 run the open script in the terminal. The extension is 0.5.0. `--pause` waits on Linux and macOS too, tried in WSL; tests no longer depend on footgun mode being off |
| `d3e558e` | The plans for [compiling to disk](../design/compiler.md) and for [NuGet packages](../design/packages.md), agreed by the owner as proposed, the compiler first |
| `40d9412` | `reqq --build main.reqq --output bin`: a script as a program that `dotnet` runs without `reqq` ([page](../language/command.md#building-a-program)); `ReqqEngine.Build` for hosts; the project `Reqq.Program`. Slice 1 of 4: a script with `dynamic`, `interpret` or `trace ?` is RQ0227 |
| `e10d21d` | `dynamic` in a built program, slice 2 of 4: `ProgramSites` writes each operation's facts into the program as data and makes its site again there; `Reqq.Semantics` and `Reqq.Syntax` lie beside such a program only. RQ0227 is left for `interpret`, `trace ?`, a host's own names and clashing libraries |
| `a82b2b0` | `interpret` and `trace ?` in a built program, slice 3 of 4: `ProgramCode` writes what the code may see and use, `ProgramInterpreter` runs it, and Hosting with all below it lies beside such a program only. The code's `requires` count from the program's folder. RQ0227 is left for a host's own names and clashing libraries |
| `39477b6` | Debug information in a built program, slice 4 of 4, the last: `main.pdb`, and `--debug`, with which breakpoints, stepping and variables work in Visual Studio and Visual Studio Code ([page](../language/command.md#debugging-a-program)); `MethodCompiler.Debug.cs` and `ScriptBuilder.Debug.cs`. The extension for Code is 0.6.0, which lets F9 set a breakpoint in a script. `--debug` is off unless given, confirmed by the owner |
| `874f147` | `Reqq.Sdk`, slice 5 of 7 of Visual Studio: `dotnet build`, `run` and `publish` make a program of a `.rqproj`, with its packages and C# projects ([page](../language/projects.md)). The compiler is in the package. `--reference`, `--name` and `--inputs` for `--build`; `use Dapper`, a namespace of one word, when a library has it; RQ9010. `Reqq.Sdk.Tests` builds real projects, without the network |
| `c7e9349` | `.rqproj` in Visual Studio 2026, slice 6 of 7: it opens, builds and debugs one, with a template that `dotnet new` has too. Editors know a project's libraries, from a list a build leaves in `obj` ([how](../design/visual-studio.md#how-an-editor-knows-a-project)); the language server looks for changed files itself. `references` for `ReqqEngine.Check`, `Classify`, `Complete` and `Describe`. The extension is 0.5.0 |
| `175fda4` | In an editor, a project's scripts may use every .NET type with no `use`, as in its build ([why](../design/visual-studio.md#how-an-editor-knows-a-project)). A check sees no other open script's libraries |
| `fb95866` | `reqq --debug` runs a script for a .NET debugger, with its debug information in memory ([page](../language/command.md#debugging-a-script)); `ReqqEngine.Debug` for hosts. No debug adapter of our own is needed, which is idea 24 now |
| `222f787` | F5 in Visual Studio Code debugs the open script, with no `launch.json`, by the C# extension's debugger. The extension is 0.7.0 |
| `1bc2910` | F5 in Visual Studio debugs the open script when no solution is open, and *Debug Reqq Script* always. The extension is 0.6.0. The last of the seven slices |
| `96f3da0` | Two libraries with a type of one full name can be used together; naming the type is RQ0228. Any `use` of its namespace crashed `reqq` before |
| `fc2f075` | NuGet packages in scripts, slice 1 of 3: `requires package "Dapper" "2.1.35"` ([page](../language/packages.md), [why](../design/packages.md)), RQ0056 to RQ0059, `ReqqEngine.Packages` for hosts, the library `Reqq.Packages` with NuGet in a process of its own, `--allow package:` and `--allow feed:`, and `--build`. The clause is an error in the REPL and the editors |
| `c3d15f1` | Packages with native code, slice 2 of 3: `Microsoft.Data.Sqlite` works, in a run and in a built program. `PackageFiles.NativeFiles` for hosts. A package with no library of its own stands for those it needs |
| `cd3dbcd` | Packages in the REPL and in editors, slice 3 of 3, the last. An entry can add packages at any time, after `#allow package:Dapper@2.1.35`; what is loaded stays. An editor knows what was fetched before, or what its project has, runs none of it and fetches nothing: *Fetch Packages* runs the new `reqq --fetch main.reqq` in a terminal. `ReplLoop.EntryCancellation` and `PackageFetcher.Find` for hosts. The extensions are 0.8.0 (Code) and 0.7.0 (Visual Studio) |
| `dd13a76` | Reqq is under the [MIT License](../../LICENSE), as the owner chose, with [third-party notices](../../THIRD-PARTY-NOTICES.txt) that go with the command and into the packages; and a contributing guide, a code of conduct, a security policy and templates, for GitHub's community standards. `Reqq.Packages` can be packed. The extensions are 0.8.1 (Code) and 0.7.1 (Visual Studio) |
| `31ad1d9` | The site's `css-what` and `domutils` are versions without known vulnerabilities, by an override ([site/README.md](../../site/README.md)) |
| `b2c660b` | #39: a search of every loaded assembly reads the names in its metadata (`AssemblyTypes` in `Reqq.Runtime`) and loads only the types that match. The crash's cause was never found |
| `ff01d73` | The four NuGet packages are ready to be published ([design § 14](../design/language-design.md#packages)): `Reqq.Hosting` has all of Reqq's assemblies in it, each has a page, and tests install them from a folder |
| `bd38d99` | `.github/workflows/release.yml`, which makes and publishes them, started by hand |
| `0250b2a`, `d823016` | The readme and the package pages say how young Reqq is, why it exists, and to whom it owes what |
| `27b8323` | `.github/workflows/site.yml`, which publishes the site on GitHub Pages, started by hand. `SITE_ADDRESS` says where the site will be |
| `77afd66` | `release.yml` has a second box, which only checks that nuget.org lets the workflow in |
| `032b9dc` | Linux: the REPL in a terminal without a size, and libraries compiled ahead of time in editors; `.github/workflows/tests.yml`, which builds and tests on Linux, macOS and Windows |
| `fb5861f` | Tests that expected too much of macOS and of a busy computer: `tests/PoolThreads.cs`, and a minute before a wait counts as a hang |
| `28c6c7d` | The readme and the package pages say what was tested on which system |
| `d4f5a5f` | An error's ID links to its page on the site (`ScriptDiagnostic.HelpLink`), and the guides know the repository is public |
| `bac27e6` | The readme and the guides install Reqq from nuget.org |
| `f69f49c` | The workflow *Release* tags what it published, makes a GitHub release, and refuses a version that is on nuget.org |
| `c3adde7` | The workflow *Release* makes `reqq` for six systems and both editor extensions too, for the GitHub release. The extensions 0.8.1 and 0.7.1 were put on `v0.1.0` by hand |
| `6d78b01` | F1 on an `RQnnnn` in Visual Studio's error list opens its page, for a script's live errors and a build's (extension 0.7.2, tried by the owner) |
| `5f28260` | The test of a call limit error wrapped twice no longer fills the script thread's stack on Linux, where the workflow *Tests* died of it once |
| `afe0c2a` | Two async tests no longer depend on a short delay, which was over too early on a slow runner |
| `5cf39a4` | Naming a type passes over a loaded assembly that can't load it, as one being unloaded can't; it was RQ0055 for a library that had no part in it, or an exception to the host ([#41](https://github.com/MadQ/Reqq/issues/41)) |
| `c7388ea` | The version is 0.1.1, and the Visual Studio extension 0.7.3. Published on 2026-12-27, tag `v0.1.1`, from `68c88e1d` |
| `3c21736` | A target of a `parse` template can have a default, `parse arg dir or "." count as int or 10 .` **Breaking:** `or` after a target is a keyword. |
| `e1d39aa` | `change pattern when "" to "*.cs"`, and a block of `when … to …`: a new value when the old one passes a test. **Breaking,** in the REPL only: `change x` joined two variables. |
| `f5e210e` | `x = select n when 1 to "one"; otherwise "many"; end`: a `select` gives a value, and `select n` tests one, in clauses too. **Breaking:** a variable named `select` with a value right after it no longer joins the two. |
| `f4efe04`, `c1be3bb`, `3d188d8` | TextMateSharp 3.0.2, TUnit 1.95.10, the analyzers 5.13.0 and the SDK 11.0.101, which every machine that builds needs. Dependabot leaves `Microsoft.CodeAnalysis.CSharp` alone |
| `31fef9a` | The version is 0.2.0. It has defaults in templates, `change`, and `select` as a value |
| `ec0b2e1` | One version for the packages and both extensions, which go to 0.2.0 from 0.8.1 and 0.7.3; the test `Every_place_names_the_same_version` lists the places. Published as 0.2.0 on 2026-12-28, from `2f9b53ad` |
| `8c1bdf1` | The extension for Visual Studio Code is packed as one file, by `editors/vscode/bundle.js`, with its libraries' licenses. MessagePack, which only building the Visual Studio extension uses, is raised for its known vulnerabilities. Not in a published version yet |
| `ac686bc` | `size = if n < 10 to "small" else "big"` (idea 27): bound as a `select` with one `when` (`BindIfValue`), so neither tier changed. The `else` is required. **Breaking:** a variable named `if` no longer joins with a value after it. Not in a published version yet, nor on the site |
| `20eaa6e` | The workflow *Tests* runs on `ubuntu-26.04-arm` and `windows-11-arm` too |
| `311caf0` | Find all references in both editors, and marks at the other uses of a name; `ReqqEngine.FindReferences` for hosts. Hover and go to definition know labels and the names of arguments. Slice 1 of 3. Not in a published version yet |
| `c809736` | Rename in both editors (F2; Ctrl+R, Ctrl+R in Visual Studio) and `ReqqEngine.Rename` for hosts. It compiles what it makes and refuses, with the reason, when a word would mean something else. Slice 2 of 3. Not in a published version yet |
| `f6e3bd5` | Visual Studio is sent the reason a name can't be changed as a message, as it doesn't show the error. The test programs run at the lowest priority |
| `1f5d5bd` | Visual Studio says why a name can't be changed in its status bar, instead of a bar over the editor. The extension changed: both it and `reqq` have to be new |
| `50d7416` | **Breaking:** `default` takes the place of `otherwise`, as the operator (`int.TryParse(text) default 8080`) and in `select` and `change`; the old word is an error that says so ([why](../design/language-design.md#5-null-and-absence)). Completion offers `default` only where it fits, and `when`, `default` and `end` where a block goes on |
| `0402472` | Find references and rename look in the other scripts of the open folder, so a module's names can be renamed; every script that loads a changed file is checked first. Slice 3 of 3. For hosts: `others` of `ReqqEngine.Rename` and `FindReferences`, with `ScriptFile`. Not in a published version yet |
| `9743535` | Completion puts a blank after a keyword that something follows (`default `, `say `), in the REPL and both editors; not after one that can end its line. Not in a published version yet |
| `cf34b17` | A test waits for a thread to end instead of 20 ms: it had failed once on GitHub's Linux |
| `e83187c` | Completion puts in the brackets of a call, with the caret between them if there is something to pass; none where a function is wanted. REPL and both editors |
| `be45be3` | The REPL closes brackets and quotes, types over the closing one, and Backspace takes an empty pair (`Pairs.cs`); `(` picks a method in the list |
| `5ca9db0` | A `{` typed in a string that is still empty brings the `$`, in the REPL and the editors (`onTypeFormatting`). None of these four is in a published version yet |
| `1722c5b` | The REPL's completion list opens as a word is typed; Enter runs the entry unless the user moved in the list; `#complete off` ([why](../design/language-design.md#13-repl)). Not in a published version yet |
| `ec88fbe` | `#complete on 400ms` opens the list after a pause; what `#complete` sets is remembered in `settings`. On Windows the command's files are in `%LOCALAPPDATA%\.reqq`, where the first run, a test's too, moves them from `Reqq`. Not in a published version yet |
| `2a67c7a` | Help with a call's arguments in both editors, from the language server; `ReqqEngine.DescribeCall` for hosts. Not in a published version yet |
| `7317906` | The same help in the REPL, below the call; `ReqqSession.DescribeCall` for hosts. Up and Down go to the other overloads, Esc closes it, and `#complete off` leaves it. Tried with real keys beside the completion list and its pause. Not in a published version yet |
| `2b0c824` | `!git status` in the REPL runs a command in the platform's shell, once `#address shell` allows it (RQ9011); `ReplLoop.Shell` and `IsInCommand` for hosts. Tried with real keys on Linux and at a Windows console, Ctrl+C included. Not in a published version yet |
| `c333c50` | A `!` command that Ctrl+C ended says no exit code (it was -1073741510 on Windows, 130 elsewhere). Not in a published version yet |
| `4f87b77` | `#cd` in the REPL goes to another folder (RQ9012), and `requires`, `#load` and `!` count from it; what is loaded keeps its own folder ([why](../design/language-design.md#13-repl)). `ReqqSession.Folder`, `ReplLoop.Folder` and `ChangeFolder` for hosts. Tried with real keys on Linux only. Not in a published version yet |
| `f81bf88` | Visual Studio's error list shows a mistake once: the extension lists a project's build errors itself, but not those the language server says too ([why](../design/visual-studio.md)). F1 is Visual Studio's own now. Tried by the owner. Not in a published version yet |
| `1022935` | **Breaking:** `int("42")` reads a number from text, as a typed `parse` target does, and so does a cast to any type one takes ([why](../design/numeric-model.md#cast-syntax-the-functional-cast)). A guiding principle more: stay close to Rexx and ARexx, within reason. Not in a published version yet |
| `b7ded4a` | `#warn off RQ0205` turns a warning or hint off from its line on, and `#warn on` turns it on again, in a script, a module, the REPL's session and the editors ([why](../design/language-design.md#directives)); RQ0060 and RQ0061. `#dijkstra on` is short for `#warn on RQ0666`. A `//` comment may follow a directive. Not in a published version yet |
| `749d6d3` | A digit in single quotes that becomes a number, `n as int = '5'`, `int('5')` or `'5' * 2`, is the warning RQ0230 ([why](../design/numeric-model.md#cast-syntax-the-functional-cast)). Not in a published version yet |
| `6ec2d9b` | Microsoft.Build.Tasks.Core, which only building the Visual Studio extension uses, is raised to 17.8.43 for two known vulnerabilities. The `.vsix` was built with it and tried on Windows on 2026-12-30. Not in a published version yet |
| `375a34f` | Visual Studio: Tab, Enter and `(` put in a call with its brackets, a blank picks a member after a dot, the menu stays closed in an empty line, pairs close inside other pairs, and Reqq has a page under *Languages* in the options ([why](../design/visual-studio.md)). Tried by the owner. Not in a published version yet |
| `322b35b` | Visual Studio 2026: the path of `reqq` is under *Languages > Reqq > Program* in the options, with a line that says which `reqq` is in use; with none set, the box shows the one on the `PATH` ([why](../design/visual-studio.md)). 2022 keeps the old page, not tried there. The page was tried by the owner, the box showing the `PATH`'s one only by the agent. Not in a published version yet |
| `b5c55d4` | The Visual Studio Code extension takes `minimatch` 11.0.25 (GHSA-p9q2-3w37-w9wr; its patterns come from `reqq` itself, so nobody else could use it). The packaged extension was run in a profile of its own. Not in a published version yet |
| `baaf906` | The version is 0.3.0 everywhere it is named. The trial run of the workflow *Release* passed, and what it made was used: the command on Windows and Linux x64, the hosting package, a `.rqproj` project. Not published yet |
| `e1757d5` | Quick fixes (idea 25, first part): `ScriptDiagnostic.Fixes`, a light bulb in Visual Studio Code and Visual Studio. The changes of the text, all of a kind in a file, and `#warn off` around a place. Tried in both editors |
| `550ecbb` | Quick fixes, second part: a missing `use` or `requires package` is added at the top, and *Fetch Packages* at RQ0057. Both extensions changed. Tried in both editors |
| `01cd3f9` | REPL: Tab on the empty prompt brings the last entry put right, or its `#allow` and then the entry again; Tab in a call whose help is open goes on to the next place |
| `4806a18` | A tiering test gives the background compile a minute, not 10 seconds (#46): on a busy processor the wait was measured at 16 s, with every compile successful. The trial run of *Release* passed again for `2bcc164`, so without `01cd3f9` |
| `7314640` | How to create projects with a Visual Studio extension made from `dev`: their `Reqq.Sdk` isn't on nuget.org before the release ([editors](../../editors/README.md#visual-studio)). The steps were run in a fresh clone; the project built with `dotnet` and with Visual Studio's MSBuild, not from the *New Project* window |

What comes next is the owner's choice: see *Next*.

## Starting on another machine

**The history of `dev` was rewritten on 2026-12-26,** from 2026-12-23 on. A clone made before that has to be replaced by a new one: don't pull into it, and
never push from it.

The repository has the code, the design notes, AGENTS.md and the `roslynmcp` and `cr-loop` skills
(`.claude/skills/`; `cr-loop` since 2026-12-23, so that it loads in this repository only: where a
copy is still in `~/.claude/skills/cr-loop/`, delete that one, or it loads in every repository and
answers "review loop" there too). It does not have
these, which the way of working relies on and which live in the user's own setup:

- **MadQ.RoslynMcp**, the server behind the `roslyn_*` tools, and its `madq-roslynmcp` command, which
  `.github/hooks/roslynmcp.json` runs.
- **The owner's global rules** (`~/.claude/rules/`), among them where tool friction is logged.
- **The .NET SDK** 11.0.101 or a later feature band (`global.json`), and `gh` signed in to an account
  that can push to the repository.

The review ledgers stay behind too, but no loop is in progress, so nothing depends on them.

First: `git pull --ff-only` on `dev`, `roslyn_build_project`, then
`dotnet test --solution Reqq.slnx --no-build` (20 seconds to a minute).

## Decisions made (2026-12-24)

- **§3, an operator at a line's end** doesn't go on to an instruction, nor to a line such as `y = 3` (but after `and`, `or`, `xor`), and an
	assignment's `=` never goes on: each would quietly change what the lines mean.
- **§6, RQ0224 is an information,** the first, as the owner chose: the comparison can be meant. Samples mark it `-- info: RQ0224`.
- **.NET interop §2, a call that names a procedure's parameters is the procedure's,** whatever a `dynamic` variable of its name holds. It breaks only
	calls of a host's own delegate types. The owner confirmed it.
- **§7, once a run is cancelled, any `OperationCanceledException` is its cancellation,** whatever token it carries, and a plain `exit` at the top level checks too.
- **§11, heat is per thread,** not summed over a run, and lambdas that .NET calls on other threads are not kept out.
- **§12, what the sandbox does not do:** a script can end the process with a stack overflow in .NET code (.NET code that catches and wraps an error at each of some 500 levels does it: about 15 KB a wrap on Linux, 8 KB on Windows, of 16 MB), and an interface does not
  hide the object behind it. Both are stated, not closed. `say` writes terminal escapes as given; idea 2 is the place to design that.
- **§13, groups:** every `and` that is a side of an `or` without brackets, in conditions and patterns alike; a group in a group is a
  step further, to be looked at again once used. No groups where the terminal doesn't tell its background, as Windows' console window.
- **§15, the API reference** is in Git, `docs/api/`. After changing a public comment, run
  `The_API_reference_is_what_the_comments_say` with `REQQ_UPDATE_API=1`.

## Decisions made (2026-12-23)

The reasons are in the [language design](../design/language-design.md), in the sections named here.

- **§12, a check belongs where there is a boundary:** the sandbox stands between a script and what its user can do, and
  an elevated run's answers between the user's programs and an administrator's rights. What a
  program with the user's rights can already do is not guarded against.
- **§12, file writing is full access,** and the question for grants says so.
- **§3, only `.name` continues a line.** Reqq has no `?.`, so there is nothing to do for it.
- **§7, Breaking:** an argument that was not passed is null for `parse arg`, not `""`. Both read as empty.
- **§7, Breaking:** in a script with a procedure `warn`, the clause `warn("x")` is now the instruction, as with
  `say`; `call warn "x"` reaches the procedure.
- **§8, `with input`** takes a string, or a sequence as a line for each value ended by `\n`; a number and bytes are
  refused. The host decides who takes one, by a handler with three parameters, `(command, input, token)`.
- **§6, Breaking:** `x is int or true`, for a `dynamic` value or an object, asks whether `x` is `true`. A pattern takes constants
  only, and an `or` inside one with an `and` outside needs brackets (RQ0211).
- **§10, terse lambdas:** a name that starts with a dot is of the item of the innermost argument that can be a lambda with one
  parameter; one overload that takes such a lambda is enough. The item itself keeps `lam`.
- **§13, the editors' grammar is an approximation,** compared with the parser over every sample and case. The exact colors come from the
  language server, and the grammar's stay for the time before it answers and where it doesn't run.
- **§13, the language server** counts a `use` as granted, for its check alone, and runs nothing. It stands on the hosting API only. The extension
  starts it in trusted folders. The errors and the kinds of the words were checked in Visual Studio Code itself, in a throwaway profile.
- **§13, exact colors:** the binder notes what each name was bound to, only when asked. Strings, comments, numbers and operators
  stay with the grammar, which gets them right.
- **§13, completion in a file** asks the binder what it sees at the caret (`CaretView`), with a stand-in name for the word. A lambda is bound once per
  overload: for each node, the look with the fewest unknown types counts. The lists are `Completer`'s, for the REPL and files alike.
- **§13, hover and go to definition** ask the binder what one word means (`NameView`). A new place that binds a name says so with `Mean`, and one that makes a
  variable with `Defines`; `Every_name_in_a_script_means_something` finds one that is forgotten, when a sample or a case uses it.
- **§12 and §14, the previewer** is native code and references `Reqq.Syntax` alone. An ordinary build doesn't make it:
  `dotnet publish src/Reqq.Preview -r win-x64` from PowerShell, then another build, puts it next to `reqq.exe`. In Git Bash
  Git's own `link` is found in place of the linker, and the SDK remembers it in `artifacts/obj`: delete the project's folder there.
- **LINQ stays lazy in samples and pages:** `.ToArray()` only where it is needed, with the reason behind it, `.ToList()` only for a
  `List of T` used as one. The rule is in `.claude/agents/docs-writer.md`.
- **§3, `#dijkstra on`** asks for RQ0666, the warning about every `jump`. The design said "opt-in" and not how, so the directive was the
	agent's choice; the owner confirmed it.
- New diagnostics: RQ0050, RQ0209 to RQ0223, RQ0666, RQ1019, RQ1020, RQ9006 to RQ9008.
- `Same`, `Warn` and `Input` are at the end of `Keyword`, out of order, on purpose: the parser's keyword sets are a
  `ulong`, and `When` is bit 63.

From the session before (#26 to #30), still open: the spread's spelling, `..` (§16).

## How the literals are built (from #27, for the next change nearby)

- `src/Reqq.Semantics/Binding/BodyBinder.Collections.cs` lowers every literal to nodes that both tiers
  already run; neither tier has code of its own for it. `src/Reqq.Runtime/CollectionLiterals.cs` has
  the helpers they call.
- A literal with no spread and no entry keeps the path it had before #27.
- A spread that needs a conversion is walked by a lambda the binder makes, whose body is a `do over`.
  That is what lets a host cancel it (`cases/cancel/spread`).
- A lowered literal is wrapped in an identity `BoundConversion` with `CollectionElements`: overload
  resolution reads the elements from there.
- `..` is two adjacent `.` tokens, not a token of its own, so `..5` lexes as `.` and `.5` (RQ0019).
- **Every assignment path calls `NoteAssigned`,** and a delegate's `Invoke` takes .NET types, so
  `InvokeNested` converts (both from #25; still true for a change near nested procedures).
- Cases: `tests/Reqq.Conformance/cases/types/array-literal-*`, `dictionary-literal*`,
  `array-multi-dimensional*`. Cases are copied at build time, so rebuild after editing one.
- To run one case on one tier: `artifacts/bin/Reqq.Cli/debug/reqq.exe --tier compiled <file>`. It
  ignores `-- grant:` lines (use `--allow`).

## Known limits

- **A rare crash:** the Semantics tests died once of a stack overflow in .NET's `GetExportedTypes`, and not in 464 runs afterwards ([#39](https://github.com/MadQ/Reqq/issues/39)). Reqq no longer makes the call that crashed, but why it did was never found; reopen the issue if a dump shows more (`DOTNET_DbgEnableMiniDump=1` for the suite). A run that ends like this has no failed test: look at
  `Test run summary: Passed!`, or the exit code, and not at `failed: 0`.
- `Session_completion_while_entries_run_sees_a_consistent_session` timed out once, while the site was built beside the tests. Alone it takes 3 to 4 seconds, of 30.
- Three more tests of `Reqq.Hosting.Tests` failed once each on a busy computer, and not when run again: two that wait 5 and 10 seconds or so, and `A_hot_run_moves_to_compiled_code_at_a_loops_pass`, which expects a pass after 10 and saw 9. They depend on
  time; whether the last one's limit is one too high was not looked into.
- In a session, a package that brings a library which an earlier one needs and doesn't declare has to be required in an entry of its own, before the one that uses it ([why](../design/packages.md#in-the-repl)).
- A package that isn't fetched yet also gives errors that follow from it in an editor, such as RQ0019 at `use Dapper`. *Fetch Packages* was tried by scripts in Visual Studio Code and Visual Studio 2026, in throwaway profiles.
- Packages were fetched from nuget.org by hand only; the tests use a folder. Not covered by a test: a known vulnerability in the question (one was seen in what `reqq` keeps), the question at a console (tried by a script, "once" only), and a private feed
  that needs signing in, which was not tried at all. On Linux a package was used by hand in a container, on macOS by the tests only.
- A script of a project that `reqq` runs by itself may lack a `use`: the editor goes by the project's build and doesn't say so.
- A program built by a `reqq` that was published for one system runs on that system only. One of a `.rqproj` runs on any.
- MSBuild and NuGet remember a package by its version: after a change of `Reqq.Sdk` with the same one, delete `~/.nuget/packages/reqq.sdk` and end
  the build servers (`dotnet build-server shutdown`). The tests avoid both.
- `--footgun-mode on` was never run for real, only its parts by tests, and the modes of its file on Linux and macOS were never
  tried. In an elevated terminal it is for the whole machine.
- **Linux was tried by hand in a container only, on 2026-12-26:** the tool, scripts, grants, `address shell`, a package from nuget.org and the REPL in tmux. macOS was tried by the tests alone. Not tried on
  either: the extension for Visual Studio Code, a debugger, a desktop's terminal.
- On Linux and macOS, Ctrl+C doesn't reach a process that a program left running when it ended itself
  (#28). From how .NET works; not run on either.
- An uncaught RQ1016 from an `async` nested procedure or a `lam async` names its declaration, not the call (#29; on its page).
- A tuple value's elements and a tuple used as a key (`grid[Monday, 1]`) need an enum member's full name, as do
  compound assignments (`d -= Monday`); a deconstruction into typed targets doesn't (#30).
- The RQ0208 check is made on the overload that was chosen, so a new string variable `Monday` can still
  change which overload a call takes (#30).
- `frozen["a"]` on a `FrozenDictionary`, or any type whose indexer returns a
  reference is RQ0030; `frozen.TryGetValue("a") default 0` works.
- The element names a .NET class gives in its own base type (`class Points : List<(int X, int Y)>`)
  are not read (#26).
- Not built, each noted where it belongs in the design notes: an
  extension method as a delegate, `op_True`/`op_False` ([.NET interop](../design/dotnet-interop.md)),
  overload help in the REPL, an `interpret` that returns its variables.
- A recursion through a very deep expression can run out of stack on the interpreter where compiled code finishes: an
  `InsufficientExecutionStackException` ([§12, *Nesting*](../design/language-design.md)).
- A procedure with a declared type more than 200 calls down a chain that is bound at the first call is not checked for using an exposed
	variable too early.
- Code nested in itself compiles slowly near the limit: 990 `try` in each other take over 25 seconds on the IL tier, 500 take 5.
- Not measured: no benchmarks were run for #26 to #30, or for 2026-12-23 but for the nesting limit: parsing alone some 6% slower
  (1.59 to 1.70 ms per MB), lexing and parsing together and calls the same within the error.
- The groups' background was tried in a pseudo console with a scripted answer, and Windows Terminal's own answer was read, but nobody
  looked at the colors in a window, on a light background, in another terminal or over SSH.
- The elevated answers' folders on Linux and macOS (`/var/lib/reqq`, `/var/db/reqq`) were never tried.
- An older Windows program reads `with input`'s UTF-8 in the console's code page, and Windows' own `sort` takes
  lines of one character for UTF-16 (in `docs/language/command.md`).
- Outside an argument (`f = .name`) there are
  no terse lambdas.
- The preview pane's previewer was tried in Windows' preview process with a small program of the session's, in dark colors. Not
  tried: Explorer itself, light colors, a contrast theme, the keyboard, and Windows on ARM, which has none.
- Breakpoints were tried by scripts that drove Visual Studio 2026 and Visual Studio Code in throwaway profiles, on Windows only; no test covers them, only the PDB they read.
- A program built with `--build` was run on Windows only. Ctrl+C in one was tried by a script, in a hidden console: exit code 130, with the place. No test covers it.
- Ctrl+C at a `parse pull` was tried in a pseudo console by hand, six times; no test covers it, as the suite has no console. In the same
  console, Ctrl+Z and Enter gave the script a line instead of the end of the input, as it did before; not tried in a real window.
- The REPL writes an entry's warnings after the entry has run, and not at all when it throws; `reqq` writes a script's first.
- The pages' commands for Task Scheduler, cron, GitHub Actions and Azure Pipelines were checked against the vendors' documentation, not run.
- The question for a library was answered with "once" in a hidden, elevated console by a script. *Always* for one was not tried at a console.
- Libraries in the editor were tested through the language server's protocol, not in Visual Studio Code's window. A library with native code in the same file (C++/CLI) is RQ0055 there.
- Nobody has followed the pages' steps for `--register`, double-clicking, the context menu and the preview pane.
- What Visual Studio Code gets for each word was checked, but nobody looked at the colors in a light theme. In Visual Studio 2026 both were looked at, by pictures of its window; 17.14 was not tried.
- An update of the Visual Studio extension over an older version needs `devenv /updateconfiguration` once ([editors](../../editors/README.md#visual-studio)). Only installing with `VSIXInstaller` was tried.
- `.rqproj` in Visual Studio was tried by scripts that drove 2026 in a throwaway profile: opening, building, a breakpoint, the template. No test covers it. *Add > New Item* was not tried.
- An editor doesn't find a project whose `obj` lies elsewhere, nor that of a module outside its folder ([page](../language/projects.md#in-an-editor)). It was not tried in Visual Studio Code's window.
- Debugging a script was tried by hand on Windows, in Visual Studio 2026 and Visual Studio Code, not on Linux or macOS. No test starts a debugger. With a Debug build of `reqq`, stepping also goes into
  Reqq's own code; a Release build's is passed over. Watches are in C#, and an `interpret`'s code can't be stepped into.
- A sample's output is compared with the page only where an `output` fence shows it; prose is checked by nobody but a reviewer.
- The site was looked at in Chrome only, at one window size. The workflow *Site* builds it when started by hand, and it isn't hosted anywhere.

## Next

**The owner's look at phase 4 and the API reference** ([plan](../design/documentation-plan.md#phases)), and at the groups' shades in a
real terminal.

Candidates, none started and in no order:

- **Documentation in completion, hover and call help:** plan approved 2026-12-30, to be built after 0.3.0 is released. In two slices, the editors and then the REPL ([language design §13](../design/language-design.md#13-repl)).
- **Running the block at the caret in Visual Studio,** [#48](https://github.com/MadQ/Reqq/issues/48): after that. A throwaway trial works; its code is in `artifacts/live-trial` on the owner's Windows machine only.
- **Quick fixes,** left for later: guesses at typos. For a type name that two of a script's libraries have, the fix takes the first, as the message does.
- **Going public is done** (2026-12-27): repository, site and packages. All four were installed from nuget.org and used on Windows, the command and the SDK on Linux too. Left of it: the prefix `Reqq.`, which the owner wants reserved (a mail to account@nuget.org).
- **The next release is 0.3.0, and ready:** not before about 2027-01-04, and the owner starts it (Actions, *Release*, only the first box). When more is merged before, repeat the trial run. The draft of its notes is on the owner's Windows machine only, `artifacts/tmp/notes-0.3.0.md`: after the run, `gh release edit v0.3.0 --notes-file`, then the site. Until 1.0.0 one a week at the most (AGENTS.md, *Git Rules*). For the one after it: raise the version first, in `Directory.Build.props`; the test `Every_place_names_the_same_version` then says where else. A published one (0.1.0, 0.1.1, 0.2.0) can't be replaced. Every published version gets a tag, `vX.Y.Z`, on the commit it was made from, and a GitHub release (decided 2026-12-27); the workflow makes both, since 0.1.1. `reqq` from its files was started on Windows and Linux x64, not on macOS or Arm.
- **Arm:** the owner runs the REPL on a Raspberry Pi 5, and it works well (2026-12-27). The workflow *Tests* runs on Linux and Windows on Arm since 2026-12-28, and on macOS on Arm all along; all 3,697 pass. On the Pi itself all tests passed too, in 6 minutes (the owner, 2026-12-28).
- **The site is published by hand, right after a release and only then:** the workflow Site with its box ticked. It shows 0.2.0 now, and `docs/` is ahead of it.
- **No pull requests for now,** decided 2026-12-27: the owner's sessions go on merging into `dev` themselves, until someone else shows an interest (AGENTS.md, *Git Rules*).
- **Idea 26** in `dumb-ideas.md`: all built: `or` in templates, `change`, and `select` as a value. Idea 27, `if` as a value, is built too. The site is to be published with the next release, as its pages now show what 0.2.0 does not have.
- **Ideas 14, 17, 21, 22 and 23** in `dumb-ideas.md` are raw, from the owner, and not talked about yet.
- **Idea 28** in `dumb-ideas.md` is built. Still to be tried by hand: whether Visual Studio puts the caret between the brackets, and whether it asks for the `$`. The Visual Studio Code extension has to be built and installed again for both, as its settings changed.
- **A crash of the REPL seen once** (2026-12-28), in `ReplEditor.ReadEntry`, with three REPLs started by a script in one pseudo console each, on one history file. The exception itself was not caught, and about 90 more sessions did not repeat it.
- **Rename in editors** is built, all three slices ([design § 13](../design/language-design.md), *Find references and rename*). The owner tried slices 1 and 2 in both editors, slice 3 not yet. Not verified: that Visual Studio tells the server which folder is open; without it, a module's names are refused there. The test `A_folder_that_cant_be_read_keeps_the_name` checks nothing when run from an administrator's Git Bash, which can list every folder: run it from PowerShell.
- **More from the language server:** formatting, help with a call's arguments. Each needs a plan.
- **`--register` offers the Visual Studio Code extension,** put off when the extension was made.
- **The spread's spelling** (§16), when the owner wants to return to it.
- **Older raw ideas:** terminal escapes (2), raising a text (5), `clip` (7).

## The review loop, to keep an eye on

The critic passes were removed from AGENTS.md in `5c949bf`; the review loop is meant to cover them. In this
session it found real problems in most branches, all fixed: six in the question for grants, three in `--register`, two in the
preview pane, seven in the samples, one in `warn`, two in
`--dangerously-grant-all`, five in the patterns, one in the sandbox's gaps, four in the groups' background. It found seven in the editors' colors and one in the previewer. It found nothing in the elevated answers, the chained lines, `with input` or the terse lambdas. If
bugs of the kind the critics caught turn up later in merged work, bring a pass back.

Still open from the prompt audits:

- Nobody has tested whether RoslynMcp's default workspace follows a session that switches into a
  worktree (AGENTS.md says it doesn't).
- `cr-loop` says `code-review low` gives at most 4 findings and skips docs and tests. The skill's own text
  says so too; what it does was not measured.

## Outside the repository

- **On the machine this was written on** (the checkout in `E:\Dev\Projects\Reqq`): the review ledgers, in
  `~/.claude/cr-loop/MadQ-Reqq/`, and RoslynMcp's log of friction, in `%LOCALAPPDATA%\RoslynMcp\agent-feedback.md`.
- **On the other machine** (`J:\Projects\Reqq`), as of 2026-12-22 and not checked since: an uncommitted change to `AGENTS.md`
  in `J:\Projects\RoslynMcp`, left for the owner; `~/.claude/rules/agent-feedback.md`, a reconstruction to compare with the
  original, and its log (`~/.claude/agent-feedback.md`, four entries) to append to the original's; an untracked
  `.madq_roslynmcp.json` in the checkout, to leave alone.
  Also open there: the local `context7-mcp` skill repeats a global rule and a skill its server supplies, and the Bright Data
  plugin's `bright-data-mcp` skill says it must replace all web tools.

Anywhere:

- `git merge` doesn't read its message from standard input (`-F -` fails): write it to a file.
- The owner edits while an agent works: stage files by name, never with `git add -A`.
- A new `.cs` file written by the shell is not seen by `roslyn_build_project` at once; `roslyn_write_file` avoids it.
