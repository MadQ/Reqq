# The REPL

`reqq` with no script, at a console, starts the REPL: type Reqq, and each entry runs as soon as it
is whole. Why it behaves as it does: [language design §13](../design/language-design.md#13-repl).

```text
reqq 0.3.0, the Reqq REPL: '#help' lists its commands, 'exit' ends it.
reqq> total = 0
reqq> do i = 1 to 3
          total += i
      end
reqq> total
6
reqq> exit
```

## Editing

At a console, an entry is edited whole, in as many lines as it takes:

- **Enter** runs the entry when it is whole, and adds a line when it is not (a `do` without its
	`end`, an open bracket, …). **Shift+Enter** always adds a line.
- **Up** and **Down** recall earlier entries, each whole, from this session and the ones before:
	the history keeps the last 500, in `%LOCALAPPDATA%\.reqq\history` on Windows and
	`$XDG_STATE_HOME/reqq/history` elsewhere (`~/.local/state/reqq/history` when that is not set);
	none is kept for an account with no profile folder.
- **Ctrl+C** clears the entry. While an entry or a `#load` runs, it stops it at its next loop
	pass, `jump`, call or `interpret`: the error is RQ1010, placed where it stopped, what it
	assigned stays, and the REPL reads the next entry. A second Ctrl+C, for an entry waiting in a
	.NET call that has not stopped yet, ends `reqq`.
- **What can complete a word** is listed as you type it: the
	session's variables, constants and procedures, then keywords, then the types and namespaces
	you may use. **Tab** picks the marked one. **Enter** still runs the entry, unless you moved in the list with **Up** or **Down**: then it
	picks what you moved to. The list closes when the word is whole, and **Esc** closes it for the rest of the word. **Ctrl+Space** opens it anywhere, also where no word has
	begun. [`#complete off`](#meta-commands) stops it from opening as you type.
- **A dot** lists the members of what is left of it: `s.` lists a string's
	members, `Math.` its static ones, `System.Collections.` what that namespace holds. For a generic
	type, `(Comparer of int).` lists its static members and `Dictionary.` the types nested in it. In
	`xs.Where(.`, a [terse lambda](../language/lambdas.md#terse-lambdas), it lists the members of an item of `xs`. After
	`as` and `of`, only types and namespaces are listed. A
	`dynamic` variable lists the members of the value it holds now.
- **What Tab picks** comes with a blank after a keyword that needs something after it. A method or a procedure
	comes with its brackets, and the caret between them if there is something to pass:
	`int.TryPa` becomes `int.TryParse()`. Typing `(` picks it too. With no list open, Tab after part of a word opens it, and **indents** where nothing
	completes the word before the caret, in a string or a comment too.
- **What a call takes** is shown below it from its `(` on: the procedure or the method, with the parameter underlined that the caret is at.
	Of several overloads you see the one your arguments fit best. **Up** and **Down** go to the others, and the one you go to stays while you type on in the call.
	**Esc** closes the help, and gives you Up and Down back for the history; the next `(` or `,` opens it again.
	**Tab** goes on to the next place in the call: to the end of the string or the argument the caret is in, then past the comma or the bracket after it.
- **An error that can be put right** says so in a line under it, such as `Tab: Change '==' to '='`. **Tab** on the empty prompt then brings the entry back with that change, for you to run with Enter
	or to go on typing in. If there are several ways, Tab again brings the next. For a type that is not granted it brings the [`#allow`](#meta-commands), and after that your entry again.
	An entry that has run, with a warning only or with an error on its way, is not offered again, as it would do everything twice.
- **Brackets and quotes** close themselves: `(` gives `()` with the caret in between, and typing the closing one goes over it. **Backspace** in an empty
	pair takes both. Enter runs the entry from inside the brackets too; for a call over several lines, use Shift+Enter.
	`{` in a string that is still empty puts the `$` before it, so `"{` becomes `$"{}"`. For a string that starts with a brace of its own, undo that
	(Ctrl+Z) and type `{` again.
- **Ctrl+D**, or **Ctrl+Z** on Windows, at an empty prompt ends the REPL with 0.

The entry is colored as you type: keywords, types, numbers, strings, comments and directives,
in the terminal's own colors, so its theme decides how they look. A word is colored as a keyword
only where Reqq reads it as one: in `value = 5`, `value` is a variable. Set the `NO_COLOR`
environment variable to anything to turn the colors off.

`and` binds tighter than `or`. Where both are in one condition without brackets, the parts joined by `and` get a slightly different
background, so you see what belongs together: in `a is >= 2 and < 10 or > 22 and < 30`, that is `a is >= 2 and < 10` and
`> 22 and < 30`. This needs a terminal that tells its background color, such as Windows Terminal. The console window that comes with
Windows doesn't.

When standard input or standard output is redirected, the REPL reads plain lines instead, with
the `...` prompt for each line after the first of an entry. So it does in a terminal that says it has no size, as some build
servers and containers make.

## Entries

- **An entry is one or more clauses**, as a script's. It runs when it is whole: a line that leaves
	something open (a `do`, `select`, `try` or `procedure` without its `end`, a bracket, a `/*`
	comment, a raw string, a `then` with nothing after it) asks for another line.
- **An expression says its value**, as `say` would: `total`, `1 + 2`, `names.Count`. So does a
	call that has a value, such as `numbers.Remove(4)`; a call with none says nothing, and so does a
	null value. An expression in a block or a branch says its value each time it runs
	(`do i = 1 to 3; i * i; end` says 1, 4 and 9); in a procedure's body it is an error, as in a
	script.
- **Variables are the session's.** A variable an entry assigns at its top level is kept for the
	entries after it. One assigned without a declaration has the type of its value, and a
	later entry may [give it another](#a-variables-type). One declared with a type, `n as int = 1`, keeps
	that type, and declaring it again, with another, replaces it.
- **Procedures are the session's** too: an entry that defines one lets the entries after it call
	it, and defining it again replaces it. A procedure sees the session's variables through
	`expose`, as a script's sees its top-level variables, and a lambda an entry makes keeps sharing
	them.
- **Errors.** An entry with a compile-time error runs nothing and changes nothing. A run-time error
	ends the entry, and what it assigned before the error stays. Errors are written as the `reqq`
	command writes a script's, placed in the entry: `(1,5): error RQ0100: …`. An error in a
	procedure an earlier entry defined is placed in that procedure: `<procedure bump>(2,2): error …`.
	At a console, the ID is a link to its page, where the terminal knows links: in Windows Terminal, hold Ctrl and click it.
- **`#abutment off`**, on a line of its own or first in an entry, turns blank concatenation off
	for that entry and the ones after it, until `#abutment on`. A procedure keeps the mode it was
	defined in.
- **`exit` ends the REPL**, and `reqq` exits with its value as it would for a script's
	([exit code](../language/command.md#exit-code)). `return` at the top level ends only the
	entry. The end of the input ends it with 0.

The command line's `--allow` options grant the REPL's entries as they grant a script; `--tier` does
not apply, as entries run on the interpreter. `--trace results` starts the entries with that
[trace](../language/trace.md) setting, and an entry's `trace` carries on to the entries
after it. The trace lines, what `warn` says, the banner and the prompts go to standard error, so `reqq > log` keeps
only what the entries say; at a console the trace lines are dimmed (unless `NO_COLOR` is set).

An entry may `requires "lib/tools.reqq"` a module, relative to [the folder you are in](#the-folder-you-are-in):
its procedures and constants stay for the entries after it, and an edit to the file is in the next
entry ([`requires`](../language/requires.md)).

### A variable's type

A variable you don't declare has the type of its value, as in a script. A later entry may give it a value of another type:

```text
reqq> b = File.ReadAllLines("names.txt")
reqq> b.Count()
12
reqq> b = b.Count()
reqq> b + 1
13
```

- **In a branch or a loop's body** a variable keeps its type, as the line may not run: after `x = 1`, `if ok then x = "a"` is
	[RQ0102](../diagnostics/RQ0102.md). So is a second type in one entry, `x = 1; x = "a"`.
- **An entry that fails** before it assigns the variable leaves the value it had.
- **A variable given an `object`** is [`dynamic`](../language/types.md#dynamic): its members are found when the entry runs. For one that takes any value
	anywhere, declare it: `x as dynamic = 1`.
- **A lambda** you made before goes on with the old value. **A procedure** sees the new variable, and when its body can't
	take the new type, the entry is an error that names the procedure.

## Meta-commands

A line that starts with `#` and one of these names is the REPL's, not Reqq: the REPL runs it
itself. Their errors have IDs from [RQ9001](../diagnostics/RQ9001.md).

- **`#allow System.IO.File …`** grants .NET types or namespaces to the entries that follow, as
	`--allow` does, by the same names: the full name, with the assembly's after a comma for a type
	or namespace outside the core library, in quotes because of the blank (`#allow 'Acme.Tools, Acme'`).
	An entry that needs a type or namespace no one granted says which `#allow` grants it.
	A name that ends in `.dll` is the file of a [library](../language/libraries.md) that an entry requires, from the folder you are
	in: `#allow lib/Acme.Widgets.dll`. Its code can do anything you can. So can that of a [package](../language/packages.md#in-the-repl), which
	`#allow package:Dapper@2.1.35` allows, and `#allow feed:https://example.com/index.json` a source of packages that only a `nuget.config` in the folder `reqq` was started in names.
- **`#load tools.reqq`** runs a script in the session, from the folder you are in
	unless the path says otherwise: its variables and procedures are the session's afterwards. Otherwise it runs as a
	script: an expression alone is an error rather than a value said, its errors name its
	path, its `#abutment` is its own, and its `exit` ends the script, not the REPL.
- **`#address shell`** lets the entries that follow run programs with `address shell` and `address capture`, as
	starting `reqq` with `--address shell` does ([running programs](../language/command.md#running-programs)).
	It takes one name, and `shell` is the only one the `reqq` command has. A REPL another host
	embeds has `#address` only when that host offers environments (`ReplLoop.Address`).
- **`#cd scripts`** goes to another [folder](#the-folder-you-are-in), and `#cd` alone says which one you are in.
- **`#register`** makes Windows run `.reqq` files by their name, and **`#unregister`** takes it back, as
	`--register` and `--unregister` do ([running a script by its name](../language/command.md#running-a-script-by-its-name)).
	An embedded REPL has them only when its host offers them (`ReplLoop.Register`).
- **`#complete off`** makes the list of what can complete a word open only after a dot, on Ctrl+Space, and on Tab after part of a word. Enter then picks the
	marked one, as you asked for the list. **`#complete on`** is how the REPL starts.
	**`#complete on 400ms`** opens the list only when you pause that long in a word (`0.4s` and `400` are the same; 5 seconds at the most). After a dot, on
	Ctrl+Space and on Tab it still opens at once. A later `#complete on` keeps the pause, and `#complete on 0` takes it away. `#complete` alone says what is set. The
	next session has it too: it is kept in the file `settings` beside the history, as the lines you would type. Only a REPL with its editor has `#complete`.
- **`#help`** lists these, and the keys when the REPL has its editor.

`#abutment` is not a meta-command but Reqq's own directive, so it goes to the session as an entry.
[`#warn off RQ0049`](../language/source.md#turning-a-warning-off) is one too, and turns that warning off for the rest of the session.
A `use` lasts only for its entry, and needs no more: it states what code needs, and a granted type
is there for every entry with or without one.

## The folder you are in

You start in the folder `reqq` was started in. `#cd` goes to another, and says which that is. Alone it only says it:

```text
reqq> #cd scripts
/home/matey/scripts
reqq> #cd "../two words"
/home/matey/two words
reqq> #cd ~
/home/matey
```

- **It needs no grant,** as it runs nothing. A folder it can't go to is [RQ9012](../diagnostics/RQ9012.md).
- **What comes after counts from there:** `requires` and `requires library`, `#load`, the library an `#allow` names, `File` and the like, and the programs that `!` and
	`address shell` start.
- **What you loaded stays.** A module you required, or a script you loaded, is still the one of its own folder.
- **Packages** go on as the `nuget.config` of the folder `reqq` was started in says.
- **The code of an [`interpret`](../language/interpret.md)** may load modules from every folder you have been in, and the folders in it.
- **An entry may go too,** with `Directory.SetCurrentDirectory`, once you grant `System.IO.Directory`. It is the same folder.
- **`~` at the start** is your own folder.

A REPL another host embeds has `#cd` only when that host lets it (`ReplLoop.ChangeFolder`).

## Commands for your shell

A line that starts with `!` goes to your system's shell, `cmd` on Windows and `sh` elsewhere:

```text
reqq> #address shell
reqq> !git status --short
 M README.md
reqq> !ls | wc -l
12
```

- **You allow it first,** with `#address shell` or by starting `reqq` with `--address shell`. Until then it is
	[RQ9011](../diagnostics/RQ9011.md), and nothing runs.
- **It is the shell's text, not Reqq's,** up to the end of the line: pipes, redirects and the shell's own commands work, and `{name}` is not filled in. To give a
	program a value of yours, use [`address shell`](../language/command.md#running-programs), which starts it without a shell: `address shell $"git add {file}"`.
- **The command has the console,** so an editor or another REPL works in it. Ctrl+C goes to the command, and `reqq` waits for it to end.
- **An exit code** is said when it is not 0: `exit code 1`. None is when you ended the command with Ctrl+C.
- **`!cd` changes nothing here:** each command has a shell of its own, which ends with it. [`#cd src`](#the-folder-you-are-in) goes to a folder for all that
	comes after, and `!cd src && git log` for one command.
- **Only in the REPL,** as an entry of its own. A script has `address shell`. A REPL another host embeds has `!` only when that host runs commands
	(`ReplLoop.Shell`).

## Not yet

The entry's own variables in the completion list, and interactive tracing (`trace ?results`).
