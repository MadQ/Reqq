# Coming from bash

How to do in Reqq what you do in a bash script every day, and what works differently enough to catch you out.

Reqq is not a shell. It is a scripting language that uses .NET's types for text, files and everything else, and runs
programs when you allow it to. To install it and run a script, see [the first script](../start/first-script.md).

## Side by side

### Variables and text

| Task | bash | Reqq |
|---|---|---|
| Comment | `# a note` | `-- a note` |
| Assign | `name=Ada` | `name = "Ada"` |
| Count up | `((count++))` | `count += 1` |
| Print | `echo "$name $count"` | `say name count` |
| Print to stderr | `echo "disk is full" >&2` | `warn "disk is full"` |
| Put values in a string | `"hello $name"` | `$"hello {name}"` |
| Several lines of text | `cat <<EOF` … `EOF` | `text = """` … `"""`, the closing quotes on a line of their own; `$"""` fills in variables |
| Length | `${#name}` | `name.Length` |
| Substring | `${name:1:2}` | `name.Substring(1, 2)` |
| Replace all | `${name//A/4}` | `name.Replace("A", "4")` |
| Upper case | `${name^^}` | `name.ToUpper()` |
| Split at a character | `IFS=: read -ra parts <<<"a:b:c"` | `parts = "a:b:c".Split(':')` |
| Split into variables | `IFS=: read -r user _ uid <<<"$line"` | `parse var line user ":" . ":" uid` |
| Default for a missing value | `${1:-nobody}` | `name otherwise "nobody"` (not for an empty one) |
| Environment variable | `$PATH` | `Environment.GetEnvironmentVariable("PATH")` (needs a grant) |
| Array | `items+=(c); echo ${#items[@]}` | `items = List of string(["a", "b"]); items.Add("c"); say items.Count` |
| Associative array | `declare -A ages; ((ages[ada]+=36))` | `ages = Dictionary of (string, int) default 0; ages["ada"] += 36` |

`parse` can do much more than split at a character: see [parsing text](../../language/parsing.md).

### Conditions, loops and functions

| Task | bash | Reqq |
|---|---|---|
| `if` | `if ((n > 3)); then …; else …; fi` | `if n > 3 then say "many"; else say "few"` |
| `if` with several commands | `if …; then …; fi` | `if n > 3 then do` … `end` |
| Empty string | `[[ -z $name ]]` | `name = ""` |
| And, not | `[[ -d . && ! -f nope ]]` | `Directory.Exists(".") and not File.Exists("nope")` |
| Match a pattern | `[[ $f =~ \.log$ ]]` | `Regex.IsMatch(f, @"\.log$")` |
| `case` | `case $w in start\|run) …;; esac` | `select; when w is "start" or "run" then say "go"; otherwise nop; end` |
| `for … in` | `for f in apple pear; do …; done` | `do f over ["apple", "pear"]; say f; end` |
| Count | `for ((i=1; i<=3; i++))` | `do i = 1 to 3` … `end` |
| `while` | `while ((n < 3)); do …; done` | `do while n < 3` … `end` |
| `continue`, `break` | `continue`, `break` | `iterate`, `leave` |
| Read input by line | `while IFS= read -r line; do …; done` | `do forever; parse pull line; if line is null then leave; say line; end` |
| Function with a result | `greet() { echo "hi $1"; }` | `procedure greet(who as string) as string; return "hi" who; end` |
| Use the result | `msg=$(greet Bo)` | `msg = greet("Bo")` |
| Script arguments by name | `first=$1 second=$2` | `parse arg first, second` |
| With a default | `dir=${1:-.}` | `parse arg dir or "."` |
| One argument, how many | `$1`, `$#` | `args[0]`, `args.Length` |
| Each argument | `for a in "$@"; do …; done` | `do a over args; say a; end` |
| All arguments as one string | `"$*"` | `parse arg all` |
| Pass them all on | `git "$@"` | `address shell $"git {args}"` |
| The script's own folder | `$(dirname "$0")` | `script.folder` |

`args` counts from 0, so `$1` is `args[0]`. An argument that holds blanks stays whole. Reading past the last one is an error;
`parse arg` gives `null` for an argument that is not there.

### Files

File types need a [grant](#a-script-needs-grants), here `System.IO.File`, `System.IO.Directory` and `System.IO.Path`.

| Task | bash | Reqq |
|---|---|---|
| File or folder exists | `[[ -f x ]]`, `[[ -d x ]]` | `File.Exists("x")`, `Directory.Exists("x")` |
| Read all lines | `mapfile -t lines < t.txt` | `lines = File.ReadAllLines("t.txt")` |
| Lines that hold a text | `grep tw t.txt` | `do line over File.ReadLines("t.txt").Where(.Contains("tw")); say line; end` |
| Write, append | `echo one > t.txt`, `>>` | `File.WriteAllText("t.txt", "one\n")`, `File.AppendAllText("t.txt", "two\n")` |
| List by pattern | `for f in *.txt` | `do f over Directory.GetFiles(".", "*.txt"); say f; end` |
| Sort lines | `sort t.txt` | `File.ReadLines("t.txt").Order()` |
| Join a path | `"logs/app.log"` | `Path.Combine("logs", "app.log")` |
| Make folders | `mkdir -p sub/deeper` | `Directory.CreateDirectory("sub/deeper")` |
| Copy, move, delete | `cp`, `mv`, `rm` | `File.Copy(a, b)`, `File.Move(a, b)`, `File.Delete(a)` |

`File.Copy` and `File.Move` fail when `b` exists, where `cp` and `mv` overwrite it; `File.Copy(a, b, true)` overwrites. `b` is a
file's name, not a folder's. `GetFiles` gives each name with its folder (`Path.GetFileName(f)` takes it off), and nothing at all
when no file matches.

### Programs and errors

Running programs needs `--address shell`.

| Task | bash | Reqq |
|---|---|---|
| Run a program | `git --version` | `address shell "git --version"` |
| With a value as an argument | `git add -- "$file"` | `address shell $"git add -- {file}"` |
| Exit code | `$?` | `code = address shell "git --version"` |
| Capture output | `out=$(git --version)` | `out = (address capture "git --version").output` |
| Code and output | `out=$(…); code=$?` | `(code, output) = address capture "git --version"` |
| Give a program input | `echo hello \| git hash-object --stdin` | `address shell "git hash-object --stdin" with input "hello\n"` |
| End with an exit code | `exit 3` | `exit 3` |
| Stop on a failed program | `set -e` | `if code <> 0 then exit code`, after each one |
| Clean up at the end | `trap 'echo done' EXIT` | `try` … `finally; say "done"; end` |
| Handle an error | `cmd \|\| echo failed` | `catch e` in a `try`, for a .NET error; test `code` for a program |

## What will surprise you

### A command is not run by writing its name

`git status` on a line of its own does not compile. A program is run with `address shell` or `address capture`, followed
by the command in a string:

```rexx
-- invalid: RQ0022
git status
```

The script also needs permission to run programs. At a console `reqq` asks; otherwise start it with `--address shell`.

```text
> type ver.reqq
address shell "git --version"
> reqq ver.reqq
ver.reqq(1,9): error RQ0175: There is no address environment 'shell': a script can send commands only to the environments its host registered.
reqq: to let the script run programs, run it with --address shell
```

No shell runs the command, so there are no pipes, redirects, globs or built-ins such as `echo` inside it. Take a program's output
with `address capture`, work on it in Reqq, and give it to the next with `with input`. See
[running programs](../../language/command.md#running-programs).

### A script needs grants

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
> | No questions for one run | `reqq --dangerously-grant-all exists.reqq` |
> | No questions, ever | `reqq --footgun-mode on` |
>
> The last two let a script do anything you can, as a bash or Python script always could. `reqq` says so in a line at each such
> run, and `reqq --footgun-mode off` brings the questions back. More in [No sandbox](../../language/command.md#no-sandbox).

Where `reqq` cannot ask, as in a scheduled task, you name the grants when you run the script:

```text
> type exists.reqq
say File.Exists("notes.txt")
> reqq exists.reqq
exists.reqq(1,5): error RQ0133: 'System.IO.File' is not granted to this script; the host decides which .NET types a script may use.
reqq: to grant what the script needs, run it with --allow System.IO.File
> reqq --allow System.IO.File exists.reqq
False
```

### A failed program does not stop the script

A nonzero exit code is a value, not an error. This script carries on, and ends with exit code 0:

```text
> type check.reqq
address shell "git no-such-command"
say "still here"
> reqq --address shell check.reqq
git: 'no-such-command' is not a git command. See 'git --help'.
still here
```

Keep the code and test it. A program that isn't there is no exit code but a .NET error. Such an error is different: it stops the script with exit code 1, as under `set -e`, unless a
`catch` handles it.

### Nothing is word-split or globbed

A variable is one value wherever you use it, and there is nothing to quote around it:

```rexx
who = "Ada  Lovelace"
files = "*.txt"
say who
say files
```

```output
Ada  Lovelace
*.txt
```

The same holds for a command. A value in braces stays within one argument, and `*`, `|` and `$HOME` reach the program as
they are written. `git rev-parse --sq-quote` shows the arguments it was given:

```text
> type args.reqq
value = "a b"
files = "*.txt"
(code, output) = address capture $"git rev-parse --sq-quote {value} {files} x|y $HOME"
say output
> reqq --address shell args.reqq
 'a b' '*.txt' 'x|y' '$HOME'
```

### `$` and quotes mean other things

Braces in a string are filled in only when the string starts with `$`. There is no `$` before a variable's name, and
single quotes hold one character, not a string.

```rexx
name = "Ada"
say "hello {name}"
say $"hello {name}"
```

```output
hello {name}
hello Ada
```

### Values have types

`"1"` is text and `2` is a number, and Reqq never reads a number out of text for you. `+` adds, and never joins text:

```rexx
-- invalid: RQ0106
a = "1"
b = 2
say a + b
```

Read the number out of the text with `int.Parse`. How `<` and `=` compare depends on the type too:

```rexx
a = "1"
say int.Parse(a) + 2
say "10" < "9"
say 10 < 9
say "1.0" = "1"
say 1.0 = 1
say "a" = "A"
```

```output
3
True
False
False
True
False
```

`=` compares, `==` is an error, and a variable keeps the type it got first.

### A blank joins with a blank

Two values side by side are joined, with one blank between them if you wrote any blanks. Values that touch, or `||`, join
without one.

```rexx
name = "Ada"
say "hello"    name
say "hello," name"!"
say "file" || 7
```

```output
hello Ada
hello, Ada!
file7
```

### A name never assigned is an error

bash reads an unset variable as empty. Reqq refuses to run the script, as `set -u` would, but before the first line runs:

```rexx
-- invalid: RQ0100
say "starting"
say total
```

An argument that was not passed is different. It is null, which reads as empty:

```rexx
parse arg name
say "[" || name || "]"
say name otherwise "nobody"
```

```output
[]
nobody
```

### A procedure does not see the script's variables

A bash function reads and changes the script's variables. A procedure sees only those it lists after `expose`:

```rexx
total = 0
bump()
say total

procedure bump expose total
	total += 1
end
```

```output
1
```

Without `expose total`, `total += 1` does not compile. A plain `total = 1` would, and set a variable of the procedure's own.
