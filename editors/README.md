# Reqq in editors

`vscode/` is an extension for Visual Studio Code that shows the errors in `.reqq` files as you type, completes names, colors them, and runs them. Its grammar,
[`vscode/syntaxes/reqq.tmLanguage.json`](vscode/syntaxes/reqq.tmLanguage.json), is in TextMate's format, which many editors read. `visualstudio/` is one for Visual Studio, with the same grammar.

## Visual Studio Code

It isn't in the marketplace. Download `reqq-vscode-….vsix` from the [newest release](https://github.com/MadQ/Reqq/releases/latest) and install it:

```
code --install-extension reqq-vscode-0.3.0.vsix
```

Or make the package yourself, in `editors/vscode`, with Node.js on the machine:

```
npm ci
npx --yes @vscode/vsce package --out reqq.vsix
code --install-extension reqq.vsix
```

When there is no `code` on the `PATH`, it is `bin\code.cmd` in Visual Studio Code's folder, or use *Extensions: Install from VSIX...* in the command
palette.

`code --uninstall-extension madq.reqq` takes it away again.

The errors come from `reqq --language-server`, which the extension starts when you open a script. It looks for `reqq` on the `PATH`, or
takes the full path in the setting `reqq.path`.

- **To run the script** you are in, press the button with the triangle at the top right of the editor, or Ctrl+F5, or choose *Reqq: Run Script* from the menu of
	the right mouse button or the command palette. It is saved first, and runs in the terminal, which waits for a key at the end. `reqq` asks there for what the
	script needs, as always.
- **To debug the script,** set a breakpoint (F9) and press F5, or choose *Reqq: Debug Script*. It stops there, and you step through it and look at its variables, in the terminal it runs in
	as always. This needs Microsoft's [C# extension](https://marketplace.visualstudio.com/items?itemName=ms-dotnettools.csharp), which has the debugger; nothing else here does. Give the script arguments in a
	[`launch.json`](../docs/language/command.md#debugging-a-script).
- **Nothing you only open runs.** The script is only checked. What it asks for in a `use` counts as granted there, so you see its real errors; `reqq` still
	asks before it runs the script.
- **Colors** come from there too, a moment after a script opens: a procedure, a constant, a type and a member are told from a variable
	wherever they are named. Until then, and without the server, they come from the grammar.
- **Completion** opens after a dot and as you type: members, your own variables and procedures, keywords and types. After a `use`, it offers
	every type .NET has. Tab picks what is marked. Enter does too, but not when the word is whole already, so it ends a line after `end`. A keyword comes with
	a blank after it, unless it can end its line, as `end` and `do` can. A method or a procedure comes with its brackets, and the caret between them if there is
	something to pass. Where a function is wanted, as in `words.Select(int.Parse)`, it comes without them.
- **`{` in a string that is still empty** puts the `$` before it, so `"{}"` becomes `$"{}"`. Undo takes the `$` back, for a string that starts with a brace of its own.
- **Hold the mouse over a name** to see what it is: a variable's type, a procedure's first line, the overload a call uses. Ctrl+click, or F12, goes to
	where the script or a module declares it. What .NET declares has no place to go to.
- **Inside a call's brackets** you see what it takes, with the argument you are at marked. It opens at `(` and `,`, or with Ctrl+Shift+Space. The up and down arrows
	go through the overloads. A `dynamic` value's methods have none.
- **Find all references** (Shift+F12) to a variable, a constant, a procedure, a parameter or a label lists every place that names it, in the script, the modules
	it requires, and every other script of the open folder that can use the name. Without a folder, the scripts you have open are searched. The editor marks the other uses of the name the caret is on.
- **Rename Symbol** (F2) gives any of them another name, wherever it is named, in the other scripts of the open folder too. Every script it would change is compiled first: with a new
	error, or a word that would mean something else, nothing changes and the editor shows why. A module's procedures and constants can only be renamed with a folder open
	that the module is in, as other scripts may use them. Scripts in `bin`, `obj`, `.git`, `node_modules` and linked folders are left out.
- **A light bulb** at some errors and warnings has a change that puts them right: `otherwise` becomes `default`, a method gets its `()`, `x = null` becomes `x is null`. Click it, or press Ctrl+.
	at the mistake. If the file has several of a kind, one more choice changes all of them. A type that isn't granted gets its `use` at the top, and a package that isn't fetched can be fetched from there. A warning can be turned off there too, with `#warn off` and `#warn on` around the place. Only what is
	certain is offered, so a misspelled name has no light bulb.
- **The outline** and *Go to Symbol in Editor* (Ctrl+Shift+O) list the procedures and constants.
- **An error's ID** links to its page.
- **An error in a module** shows at the `requires` that loads it, too. A module you have open counts as you see it, saved or not.
- **A [library](../docs/language/libraries.md)** a script requires is read, not run: its types are known without a question. Build it again and the
	script is checked against the new one.
- **A [package](../docs/language/packages.md#in-an-editor)** a script requires is known once it was fetched. Until then it is an error: run the script, or choose *Reqq: Fetch Packages* from the menu of
	the right mouse button or the command palette, which gets the packages in a terminal and runs nothing of them. The error goes away by itself. The light bulb at the error does the same.
- **In a [project](../docs/language/projects.md#in-an-editor)** (`.rqproj`), a script has the project's packages and C# projects too, once `dotnet build` has built it.
- **In a folder you don't trust**, or without a `reqq`, there are colors, but no errors, no completion, nothing under the mouse, and no script runs. *Output > Reqq* says why.
- **After you replace `reqq`** with a newer one, use *Reqq: Restart Language Server* from the command palette. *Reqq: Stop Language Server* lets go of a
	`reqq.exe` that Windows won't let you replace.
- A script for a host of its own shows errors for the names that only the host gives it.

## Visual Studio

`visualstudio/` is an extension for Visual Studio 2026. It shows a script's errors as you type, completes names, says what a name is under the mouse, goes
to definitions (F12), finds references (Shift+F12), renames (Ctrl+R, Ctrl+R), offers fixes with a light bulb (Ctrl+.), and gives the words the colors they have in C#. It also closes brackets and quotes, comments lines out, and indents.

Tab and Enter pick a name from the menu, and a method comes with its brackets. After a dot, a blank picks it too, and `(` picks anything that can be called. *Tools > Options > Languages > Reqq* has the tabs, the line numbers and the closing
brackets, and *Auto list members* and *Parameter information*: turn those off, and the menus open only with Ctrl+Space and Ctrl+Shift+Space.

Download `reqq-visualstudio-….vsix` from the [newest release](https://github.com/MadQ/Reqq/releases/latest) and double-click it. It isn't signed, and the installer says so.

Or make it with the .NET SDK, on Windows, and double-click the file it makes:

```
dotnet build editors/visualstudio -c Release
artifacts\bin\Reqq.VisualStudio\release\Reqq.VisualStudio.vsix
```

**After an update,** close Visual Studio and run `devenv /updateconfiguration` once, from a *Developer Command Prompt*. Installing over an older version leaves
Visual Studio with its old list of what the extension has, and then there are colors but no errors.

The errors come from `reqq --language-server`, as they do in Visual Studio Code, and nothing runs because you open it. The extension looks for `reqq` on the `PATH`, or takes
the full path in *Tools > Options > Languages > Reqq > Program*, which also says which `reqq` is in use (in Visual Studio 2022: *Tools > Options > Reqq*, without that). When there is none, a bar at the
top says so.

**An error's page** opens with F1 on the error in the error list, or with *Show Error Help* from its menu: for a script you have open and for a project's build alike. A mistake that both
find is listed once. For a script you have open, a click on the code (`RQ0100`) does it too, from the version of `reqq` after 0.1.0 on.

**To run the script** you are in, choose *Run Reqq Script* from the menu of the right mouse button or from *Tools*, or press Ctrl+F5. It is saved first, and runs in a
console window that waits for a key at the end. `reqq` asks there for what the script needs, as always. With a solution open, Ctrl+F5 starts the solution's program,
and the menu still runs the script. For a key of its own, look for `Reqq.Run` in *Tools > Options > Keyboard*.

**To debug the script,** set a breakpoint (F9) and press F5, or choose *Debug Reqq Script* from the same menus. It runs in a console window too, stops at the breakpoint, and you step through it and look at its
variables. With a solution open, F5 debugs the solution's program, and the menu still the script. Its name for a key of its own is `Reqq.Debug`. [What a debugger can't do](../docs/language/command.md#debugging-a-script) in a script.

**To get the [packages](../docs/language/packages.md#in-an-editor)** that the script requires, choose *Fetch Reqq Packages* from the same menus. Nothing is fetched before you do so or run the script, and until then they are errors.
Its name for a key is `Reqq.FetchPackages`.

**[Projects](../docs/language/projects.md#in-visual-studio)** (`.rqproj`) open, build and start with F5, by themselves or in a solution. *Create a new project* has a template: look for `reqq`. It
fetches the package `Reqq.Sdk` from nuget.org the first time.

**With an extension made from `dev`,** a new project can fail with *The SDK 'Reqq.Sdk/…' specified could not be found*. It names the version the extension has, which is on nuget.org only
once it is released. Until then, make the package too, and a folder whose projects take it from there. In PowerShell, in the clone's folder, with a folder of your choice in the second line:

```powershell
dotnet build src/Reqq.Sdk -c Release
$folder = 'C:\Projects\ReqqDev'
New-Item -ItemType Directory -Force $folder | Out-Null
@"
<configuration>
	<config>
		<add key="globalPackagesFolder" value="cache" />
	</config>
	<packageSources>
		<add key="reqq-dev" value="$PWD\artifacts\package\release" />
	</packageSources>
</configuration>
"@ | Set-Content "$folder\nuget.config"
```

Then create the project with that folder as its *Location*. Other projects on the machine notice nothing: the package goes into the folder's own `cache`, and not into the one all projects share.
To take a newer build, close Visual Studio and delete `cache\reqq.sdk`. Once the version is released, delete `nuget.config` and `cache`.

**To replace `reqq`** with a newer one, close Visual Studio first: while the server runs, Windows won't let you.

*Extensions > Manage Extensions* takes the extension away again. It should work in Visual Studio 2022 from 17.14 on too, but nobody has tried.

If you copied the grammar to `%USERPROFILE%\.vs\Extensions\reqq` before there was an extension, delete that folder.

## Other editors

An editor that speaks the Language Server Protocol can start `reqq --language-server` itself, for files with the language ID `reqq`. Only
the extensions for Visual Studio Code and Visual Studio are made and kept up here.

## What the grammar can't do

A grammar goes by patterns, one line at a time, while Reqq's keywords aren't reserved: only the parser knows whether `catch` is
a keyword or somebody's variable. So a word is colored wrongly now and then where the language server doesn't run. The kinds of it found in the samples and
the conformance cases are listed in
[`grammar-differences.txt`](../tests/Reqq.Hosting.Tests/grammar-differences.txt), and a test fails when there is a new one.
