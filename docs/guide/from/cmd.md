# Coming from cmd.exe

How to do in Reqq what you do in a batch file, and what works differently enough to catch you out.

Reqq is not a command shell. It is a scripting language that uses .NET for text, files and the rest, and runs programs when you
allow it to. To install it and run a script, see [the first script](../start/first-script.md).

## Side by side

### Variables and text

| Task | Batch | Reqq |
|---|---|---|
| Comment | `rem a note`, `:: a note` | `-- a note` |
| Print | `echo hello %name%` | `say "hello" name` |
| Assign | `set "name=Ada Lovelace"` | `name = "Ada Lovelace"` |
| Arithmetic | `set /a n=7/2` | `n = 7 / 2` |
| Ask the user | `set /p "name=Name? "` | `say "Name?"`, then `parse pull name` |
| Replace in a value | `%name:A=4%` (ignores case) | `name.Replace("A", "4", OrdinalIgnoreCase)` |
| Part of a value | `%name:~1,2%` | `name.Substring(1, 2)` |
| Date and time | `%date% %time%` | `$"{DateTime.Now:yyyy-MM-dd HH:mm}"` |
| Environment variable | `%PATH%` | `Environment.GetEnvironmentVariable("PATH")` (needs a grant) |
| Argument | `%1`, `%~1` | `args[0]` (counted from 0) |
| All arguments | `%*` | `parse arg all` for one string, `args` for an array |
| Pass them all on | `git %*` | `address shell $"git {args}"` |
| The script's own folder | `%~dp0` | `script.folder` |

`args[0]` is an error when the script got no argument, so look at `args.Length` first, or take arguments by name with
[`parse arg`](../../language/parsing.md#script-arguments), which gives null for one that is missing.

### Conditions, loops and labels

| Task | Batch | Reqq |
|---|---|---|
| Equal | `if "%a%"=="%b%"` | `if a = b then …` |
| Ignore case | `if /i "%a%"=="yes"` | `if a.Equals("yes", OrdinalIgnoreCase) then …` |
| Less than | `if %n% LSS 10` | `if n < 10 then …` |
| Exists; is a folder | `if exist x`, `if exist x\` | `Path.Exists("x")`, `Directory.Exists("x")` (`File.Exists` is false for a folder) |
| Exit code is 1 or more | `if errorlevel 1` | `if code >= 1 then …` |
| Several commands | `( … )` | `do` … `end` |
| `else` | `if … ( … ) else ( … )` | `if … then … else …` |
| Each word | `for %%i in (apple pear) do` | `do i over ["apple", "pear"]` … `end` |
| Count | `for /l %%i in (1,1,3) do` | `do i = 1 to 3` … `end` |
| Each file | `for %%f in (*.txt) do` | `do f over Directory.GetFiles(".", "*.txt")` … `end` |
| Each line of a file | `for /f "usebackq delims=" %%l in ("t.txt") do` | `do line over File.ReadLines("t.txt")` … `end` |
| Split a line | `for /f "tokens=1,2 delims=:" %%a in (…) do` | `parse var line user ":" password ":" .` |
| Jump | `goto done`, `:done` | `jump done`, `done:` |
| Subroutine | `call :greet Bo`, `:greet` | `greet("Bo")`, `procedure greet(who as string)` … `end` |
| Leave a subroutine | `exit /b 0` | `return` |
| End the script | `exit /b 3` | `exit 3` |

`for /f` skips empty lines, and lines that start with `;`. `File.ReadLines` gives every line, and `.Where(lam l to l <> "")` leaves
out the empty ones.

### Files

File types need a [grant](#files-need-a-grant). `--allow System.IO` covers those in this table.

| Task | Batch | Reqq |
|---|---|---|
| Lines that hold a text | `findstr /i tw t.txt` | `File.ReadLines("t.txt").Where(.Contains("tw", OrdinalIgnoreCase))` |
| List names | `dir /b` | `Directory.EnumerateFileSystemEntries(".")` |
| List below a folder | `dir /b /s /a-d` | `Directory.EnumerateFiles(".", "*", AllDirectories)` |
| Copy, overwriting | `copy /y a b` | `File.Copy(a, b, true)` |
| Move, overwriting | `move /y a b` | `File.Move(a, b, true)` |
| Delete | `del a` | `File.Delete(a)` |
| Delete a folder and all in it | `rd /s /q old` | `Directory.Delete("old", true)` |
| Make folders | `mkdir sub\deeper` | `Directory.CreateDirectory(@"sub\deeper")` |
| Write, append | `echo one>t.txt`, `>>` | `File.WriteAllText("t.txt", "one\n")`, `File.AppendAllText("t.txt", "two\n")` |
| Go to a folder and back | `pushd lib`, `popd` | `Directory.SetCurrentDirectory("lib")`, and back again |
| Current folder | `%CD%` | `Directory.GetCurrentDirectory()` |

A listing gives each name with its folder, as you wrote the folder (`.\a.txt`), and includes hidden files, which `dir /b` and `for`
leave out. `Path.GetFileName` takes the folder off. `b` must be a file's name, not a folder's.

`say` on an array or on a list of results writes the name of its type, not its items. Loop over it with `do … over`, or write
`say string.Join("\n", lines)`.

`pushd` has no list of folders to return to here, so keep the old one in a variable and go back in a `finally`:

```text
here = Directory.GetCurrentDirectory()
try
	Directory.SetCurrentDirectory("lib")
	address shell "git status"
finally
	Directory.SetCurrentDirectory(here)
end
```

### Programs

| Task | Batch | Reqq |
|---|---|---|
| Run a program | `git --version` | `address shell "git --version"` |
| With a value | `git add -- "%file%"` | `address shell $"git add -- {file}"` |
| Exit code | `%errorlevel%` | `code = address shell "git --version"` |
| Capture output | `for /f "delims=" %%v in ('git --version') do set v=%%v` | `v = (address capture "git --version").output` |
| Each line of the output | `for /f "delims=" %%l in ('…') do` | `do line over output.Split("\n", RemoveEmptyEntries or TrimEntries)` … `end` |
| Output to a file | `git --version > log.txt` | `File.WriteAllText("log.txt", (address capture "git --version").output)` |
| Give a program input | `echo hello\| git hash-object --stdin` | `address shell "git hash-object --stdin" with input "hello\n"` (`\r\n` for a Windows line end) |

## What will surprise you

### A command is not run by writing its name

`git status` on a line of its own does not compile. A program is run with
[`address shell` or `address capture`](../../language/command.md#running-programs), and the script needs permission: at a console
`reqq` asks, and otherwise you start it with `--address shell`.

```text
> type ver.reqq
address shell "git --version"
> reqq --address shell ver.reqq
git version 2.56.1.windows.1
```

The program is started directly, without cmd.exe. So cmd's own commands, such as `dir` and `copy`, are not there, and `>` and
`|` do nothing special. A `.bat` or `.cmd` file is refused. To run one, or a built-in command, run cmd itself:

```text
address shell "cmd /c dir /b"
```

### `%name%` is only text

There is no expansion of `%name%`. A variable is written by its name, or in braces in a string that starts with `$`:

```rexx
name = "Ada"
say "hello %name%"
say "hello" name
say $"hello {name}"
```

```output
hello %name%
hello Ada
hello Ada
```

### A backslash starts an escape

In a plain string, `\t` is a tab and `\n` a new line, so a Windows path can come out broken, and `"C:\data"` does not compile.
Put `@` in front of a path:

```rexx
say "C:\temp\new"
say @"C:\temp\new"
```

```output
C:	emp
ew
C:\temp\new
```

A quote inside a string is `\"`. In an `@` string it is `""`.

### A block sees what it just set

cmd reads a whole `( … )` block before running it, so `%x%` inside has the value from before the block. Reqq reads each variable
when the line runs, and needs no delayed expansion:

```rexx
x = 1
if x = 1 then do
	x = 2
	say "inside" x
end
say "after" x
```

```output
inside 2
after 2
```

### Blanks and `&` in a value change nothing

In a batch file, a value is pasted into the line and read again, so a blank can split a file's name and a `&` can start another
command. A Reqq variable is one value wherever you use it:

```rexx
name = "my file & echo oops.txt"
say name
```

```output
my file & echo oops.txt
```

The same holds in a command, where what is in braces stays within one argument. If you run `cmd /c` yourself, cmd reads the
text again by its own rules.

### Variables are not the environment

`set` makes an environment variable, which the programs you start get. A Reqq variable stays in the script. To hand one to a
program, set the environment variable, which needs the grant `System.Environment`:

```text
> type who.reqq
Environment.SetEnvironmentVariable("WHO", "Ada")
address shell "cmd /c echo %WHO%"
> reqq --address shell --allow System.Environment who.reqq
Ada
```

The window you ran `reqq` from keeps its own environment, so the script needs no `setlocal`.

### A name never assigned is an error

A batch file puts nothing where an unknown `%name%` stands. Reqq refuses to run the script, before its first line:

```rexx
-- invalid: RQ0100
say "starting"
say totl
```

### Procedures are not labels

A procedure is not reached by running past the line above it, so you need no `goto :eof` before your subroutines. It takes named
parameters, can return a value, and sees the script's variables only if it lists them after
[`expose`](../../language/syntax.md#procedure):

```rexx
greet("Bo")
say "back"

procedure greet(who as string)
	say "hi" who
end
```

```output
hi Bo
back
```

[`jump`](../../language/syntax.md#labels) is the nearest thing to `goto`. It can leave a block but not go into one, and a loop is
written with [`do`](../../language/do.md), not with a jump back.

### Files need a grant

A script starts with a safe part of .NET, which leaves out files, the environment and more. At a console, `reqq`
[asks you](../../language/command.md#grants-a-script-asks-for) for the rest: answer `a` once, and the script has it from then on.

> [!TIP]
> **Too strict for you? Turn it off.**
>
> The question is there for scripts you didn't write. For your own, you choose:
>
> | You want | Do this |
> |---|---|
> | No more questions about this script | answer `a` (it asks again only for something new) |
> | No questions for one run | `reqq --dangerously-grant-all copy.reqq` |
> | No questions, ever | `reqq --footgun-mode on` |
>
> The last two let a script do anything you can, as a batch file can. `reqq` says so in a line at each such run, and
> `reqq --footgun-mode off` brings the questions back. More in [No sandbox](../../language/command.md#no-sandbox).

Where `reqq` cannot ask, as in a scheduled task, give the grants on the command line:
`reqq --allow System.IO copy.reqq`.

### A failed file operation stops the script

A program's nonzero exit code does not stop a script, as in a batch file: keep the code and test it. A .NET error is different.
A `File.Copy` of a file that isn't there ends the script with exit code 1, unless a
[`catch`](../../language/syntax.md#try-catch-and-finally) handles it:

```rexx
try
	n = int.Parse("twelve")
catch as FormatException
	say "not a number"
end
say "still here"
```

```output
not a number
still here
```
