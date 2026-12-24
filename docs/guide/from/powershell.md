# Coming from PowerShell

How to do in Reqq what you do in a PowerShell script every day, and what works differently enough to catch you out.

Both use .NET, so many types and methods are ones you know. Reqq is not a shell, though: there are no cmdlets and no pipeline,
and it runs programs when you allow it to. To install it and run a script, see [the first script](../start/first-script.md).

## Side by side

### Variables and text

| Task | PowerShell | Reqq |
|---|---|---|
| Comment | `# a note` | `-- a note` |
| Assign | `$name = "Ada"` | `name = "Ada"` |
| Count up | `$count++` | `count += 1` |
| Print | `Write-Output "$name $count"` | `say name count` |
| Warning | `Write-Warning "disk is full"` | `warn "disk is full"` |
| Put values in a string | `"hello $name, next $($count + 1)"` | `$"hello {name}, next {count + 1}"` |
| Format a number | `"{0:N2}" -f $price` | `$"{price:N2}"` |
| Text with `\` in it | `'C:\temp'` | `@"C:\temp"` |
| Substring, replace | `$name.Substring(1, 2)`, `$name.Replace("A", "4")` | `name.Substring(1, 2)`, `name.Replace("A", "4")` |
| Split | `$parts = "a:b:c" -split ":"` | `parts = "a:b:c".Split(':')` |
| Split into variables | `$user, $rest = "root:x:0" -split ":", 2` | `parse var line user ":" rest` |
| Default for null | `$name ?? "nobody"` (PowerShell 7) | `name otherwise "nobody"` |
| Date and time | `Get-Date -Format "yyyy-MM-dd HH:mm"` | `$"{DateTime.Now:yyyy-MM-dd HH:mm}"` |
| Environment variable | `$env:PATH` | `Environment.GetEnvironmentVariable("PATH")` (needs a grant) |
| The script's own folder | `$PSScriptRoot` | `script.folder` |
| Pass all arguments on | `git @args` | `address shell $"git {args}"` |

[`parse`](../../language/parsing.md) can do much more than split at a character.

### Conditions and loops

| Task | PowerShell | Reqq |
|---|---|---|
| Equal, not equal | `$a -eq $b`, `$a -ne $b` | `a = b`, `a <> b` |
| Less, greater | `-lt`, `-ge` | `<`, `>=` |
| Ignore case | `$a -eq "ada"` | `a.Equals("ada", OrdinalIgnoreCase)` |
| Wildcard | `$f -like "*.log"` | `f.EndsWith(".log", OrdinalIgnoreCase)` |
| Regular expression | `$f -match '\.log$'` | `Regex.IsMatch(f, @"\.log$", RegexOptions.IgnoreCase)` |
| Contains an item | `$items -contains "c"` | `items.Contains("c")` |
| And, or, not | `-and`, `-or`, `-not` | `and`, `or`, `not` |
| `if` | `if ($n -gt 3) { "many" } else { "few" }` | `if n > 3 then say "many"; else say "few"` |
| `if` with several statements | `if (…) { … }` | `if … then do` … `end` |
| `switch` | `switch ($w) { "start" { … } default { … } }` | `select; when w is "start" then …; otherwise …; end` |
| `foreach` | `foreach ($f in $files) { … }` | `do f over files` … `end` |
| Count | `for ($i = 1; $i -le 3; $i++) { … }` | `do i = 1 to 3` … `end` |
| `while` | `while ($n -lt 3) { … }` | `do while n < 3` … `end` |
| `continue`, `break` | `continue`, `break` | `iterate`, `leave` |

[Loops](../../language/do.md) has the rest, such as leaving an outer loop.

### Arrays and hashtables

| Task | PowerShell | Reqq |
|---|---|---|
| Array | `$items = @("a", "b")` | `items = ["a", "b"]` |
| Append | `$items += "c"` | `items = [..items, "c"]`, or start with a list: `items = List of string(["a", "b"]); items.Add("c")` |
| Length, last item | `$items.Count`, `$items[-1]` | `items.Length`, `items.Last()` |
| Join | `$items -join ","` | `string.Join(",", items)` |
| Hashtable | `$ages = @{ ada = 36 }` | `ages = ["ada": 36]` |
| Set an entry | `$ages.alan = 41` | `ages["alan"] = 41` |
| Has a key | `$ages.ContainsKey("ada")` | `ages.ContainsKey("ada")` |
| Every entry | `$ages.GetEnumerator()` with `ForEach-Object` | `do (who, age) over ages` … `end` |

A PowerShell hashtable ignores the case of its keys, and a Reqq dictionary does not. For one that does, write
`ages = Dictionary of (string, int)(StringComparer.OrdinalIgnoreCase)`.

### Pipeline cmdlets and LINQ

A `.name` in the parentheses of a method is short for a function of one item: `.Where(.age > 40)` keeps the items whose `age`
is over 40. For the item itself, write [`lam x to x > 1`](../../language/syntax.md#lambdas).

| Task | PowerShell | Reqq |
|---|---|---|
| Filter | `$people \| Where-Object age -gt 40` | `people.Where(.age > 40)` |
| Take one property | `$people \| ForEach-Object name` | `people.Select(.name)` |
| Do something with each | `$people \| ForEach-Object { … }` | `do p over people` … `end` |
| Sort | `Sort-Object age`, `-Descending` | `.OrderBy(.age)`, `.OrderByDescending(.age)` |
| First items | `Select-Object -First 2` | `.Take(2)` |
| Group | `Group-Object city` | `.GroupBy(.city)`; each group has a `Key` |
| Count, sum | `Measure-Object age -Sum` | `.Count()`, `.Sum(.age)` |
| Without repeats | `Sort-Object -Unique` | `.Distinct()`, `.Order()` |

### Functions and scripts

| Task | PowerShell | Reqq |
|---|---|---|
| Function | `function greet([string]$who, $punct = "!") { "hi $who$punct" }` | `procedure greet(who as string, punct = "!") as string; return "hi" who \|\| punct; end` |
| Call it | `greet Bo "?"` | `say greet("Bo", "?")` |
| Name a parameter | `greet -who Bo` | `say greet(who: "Bo")` |
| Script parameters | `param($Path, [int]$Depth = 2)` | `parse arg path, depth as int?`, then `(depth otherwise 2)` |
| All arguments | `$args`, `$args.Count` | `args`, `args.Length` |
| Use another file | `. .\lib.ps1`, `Import-Module` | `requires "lib.reqq"` |
| End with an exit code | `exit 3` | `exit 3` |
| Throw | `throw "no file"` | `raise InvalidOperationException("no file")` |
| Catch | `try { … } catch [FormatException] { … } finally { … }` | `try` … `catch e as FormatException` … `finally` … `end` |
| The error's text | `$_.Exception.Message` | `e.Message` |

A procedure's parameter needs a type or a default value. Script arguments have no `-Name` form: they are words, taken in order or
read from `args`. A [`requires`](../../language/syntax.md#requires) file holds procedures and constants.

### Files and programs

File types need a [grant](#a-script-needs-grants). `--allow System.IO` covers those in this table.

| Task | PowerShell | Reqq |
|---|---|---|
| File or folder exists | `Test-Path x` | `File.Exists("x")`, `Directory.Exists("x")` |
| Read lines | `Get-Content t.txt` | `File.ReadAllLines("t.txt")` |
| Write, append lines | `Set-Content t.txt "one", "two"`, `Add-Content t.txt "three"` | `File.WriteAllLines("t.txt", ["one", "two"])`, `File.AppendAllLines("t.txt", ["three"])` |
| Copy, move, delete | `Copy-Item a b`, `Move-Item a b -Force`, `Remove-Item a` | `File.Copy(a, b, true)`, `File.Move(a, b, true)`, `File.Delete(a)` |
| Search lines | `Select-String -SimpleMatch tw t.txt` | `File.ReadLines("t.txt").Where(.Contains("tw", OrdinalIgnoreCase))` |
| List files | `Get-ChildItem *.txt` | `Directory.GetFiles(".", "*.txt")` |
| List below a folder | `Get-ChildItem -Recurse -File` | `Directory.EnumerateFiles(".", "*", AllDirectories)` |
| Join a path | `Join-Path logs app.log` | `Path.Combine("logs", "app.log")` |
| Run a program | `git status` | `address shell "git status"` |
| With a value | `git add -- $file` | `address shell $"git add -- {file}"` |
| Exit code | `$LASTEXITCODE` | `code = address shell "git status"` |
| Capture output | `$out = git --version` (a line each) | `out = (address capture "git --version").output` (one string) |
| Give a program input | `"hello" \| git hash-object --stdin` | `address shell "git hash-object --stdin" with input "hello\n"` (`\r\n` for a Windows line end) |

A listing in Reqq includes hidden files, which `Get-ChildItem` leaves out without `-Force`. `say` on an array or on a list of results writes the name of its type, not its items. Loop over it with `do … over`, or write
`say string.Join("\n", lines)`.

## What will surprise you

### A command is a string given to `address`

`git status` on a line of its own does not compile. A program is run with
[`address shell` or `address capture`](../../language/command.md#running-programs), and the script needs permission: at a console
`reqq` asks, and otherwise you start it with `--address shell`.

```text
> type ver.reqq
address shell "git --version"
> reqq --address shell ver.reqq
git version 2.56.1.windows.1
```

No shell reads the command, so there are no pipes or redirects in it, and single quotes don't group words. You don't need them
around a value: what is in braces stays within one argument. As with PowerShell's defaults, a nonzero exit code does not stop
the script.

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
> The last two let a script do anything you can, as a PowerShell script can. `reqq` says so in a line at each such run, and
> `reqq --footgun-mode off` brings the questions back. More in [No sandbox](../../language/command.md#no-sandbox).

Where `reqq` cannot ask, as in a scheduled task, you name the grants on the command line:

```text
> type exists.reqq
say File.Exists("notes.txt")
> reqq exists.reqq
exists.reqq(1,5): error RQ0133: 'System.IO.File' is not granted to this script; the host decides which .NET types a script may use.
reqq: to grant what the script needs, run it with --allow System.IO.File
> reqq --allow System.IO.File exists.reqq
False
```

### A value is not output

In PowerShell, a value on a line of its own is output, and a function returns everything it outputs. In Reqq you
write `say` to see a value. A call on its own, such as `name.ToUpper()`, runs, and its result is dropped without a word. Any other
value on its own does not compile:

```rexx
-- invalid: RQ0022
name = "Ada"
name
```

A procedure returns what follows `return`, and nothing else. What it says goes to the output, not to the caller:

```rexx
x = total()
say "x is" x

procedure total as int
	say "adding"
	return 1 + 2
end
```

```output
adding
x is 3
```

### A failed file operation stops the script

By default, `Get-Content` of a missing file writes an error and the script goes on. In Reqq an error from .NET ends the script with
exit code 1, unless a [`catch`](../../language/syntax.md#try-catch-and-finally) handles it:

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

### There is no pipeline

Nothing flows from one command into the next. You call methods on a collection and loop over the result with `do … over`. The
methods are .NET's LINQ.

```rexx
people = [(name: "Ada", age: 36, city: "London"), (name: "Grace", age: 85, city: "New York"), (name: "Alan", age: 41, city: "London")]

do p over people.Where(.age > 40).OrderBy(.name)
	say p.name p.age
end
say string.Join(", ", people.Select(.name))
do g over people.GroupBy(.city)
	say g.Key g.Count()
end
```

```output
Alan 41
Grace 85
Ada, Grace, Alan
London 2
New York 1
```

`(name: "Ada", age: 36)` is a [tuple](../../language/syntax.md#types-in-expressions) with named parts, which serves where you
would use a `[pscustomobject]`.

### Case counts

`-eq`, `-like`, `-match`, `-contains`, `-replace`, `switch` and `Sort-Object -Unique` ignore case unless you ask otherwise. Reqq
compares text exactly, in `select`, `Contains` and `Distinct` too:

```rexx
name = "Ada"
say name = "ada"
say name.Equals("ada", OrdinalIgnoreCase)
say name <> "Bob"
```

```output
False
True
True
```

Names count case too. `Name` and `name` are two variables, and a method is written as .NET spells it: `ToUpper()`, not
`toupper()`. Note also that `=` both assigns and compares, so `same = a = b` sets `same` to `True` or `False`.

### Text is not turned into a number

PowerShell reads `1 + "1"` as `2`, and `"1" + 1` as `11`. Reqq does neither:

```rexx
-- invalid: RQ0106
a = "1"
say a + 1
```

Read the number out of the text with `int.Parse`, and join text with a blank or `||`:

```rexx
a = "1"
say int.Parse(a) + 1
say a || 1
say a 1
```

```output
2
11
1 1
```

A variable keeps the type it got first, so a number's variable can't be given text later.

### Quotes work differently

Braces are filled in only in a string that starts with `$`, and there is no `$` before a variable's name. Single quotes make one
character, so `'hello'` is an error. A backslash starts an escape, as in C#, unless the string starts with `@`.

A quote inside a string is written `\"`. PowerShell's `""` is read as two strings side by side, so the quotes are lost,
and Reqq warns about it ([RQ0049](../../diagnostics/RQ0049.md)):

```rexx
-- warning: RQ0049
name = "Ada"
say "hello $name"
say $"hello {name}"
say "he said \"hi\""
say "he said ""hi"""
say "C:\temp\new"
say @"C:\temp\new"
```

```output
hello $name
hello Ada
he said "hi"
he said hi
C:	emp
ew
C:\temp\new
```

### A missing entry is an error

By default PowerShell gives `$null` for a key that is not in a hashtable, or an index past the end of an array. In Reqq each stops
the script with an error. Ask first with `ContainsKey` or `Length`, or give a dictionary a
[default](../../language/syntax.md#declarations-and-assignments):

```rexx
ages = ["ada": 36]
say ages.ContainsKey("bob")

counts = Dictionary of (string, int) default 0
counts["bob"] += 1
say counts["bob"] counts["eve"]
```

```output
False
1 0
```

A variable that is never assigned is an error too, found before the script runs.

### A procedure does not see the script's variables

A PowerShell function reads the script's variables, and assigning one makes a local variable. A procedure sees only the
variables it lists after [`expose`](../../language/syntax.md#procedure), and then changes them for real:

```rexx
total = 5
bump()
say total

procedure bump expose total
	total = total + 1
end
```

```output
6
```

Without `expose total`, the script does not compile.

### .NET is the same, the spelling is not

`[Math]::Max(2, 7)` is `Math.Max(2, 7)`, `[int]::MaxValue` is `int.MaxValue`, and `[System.Text.StringBuilder]::new()` is
`StringBuilder()`. There are no square brackets around types, no `::` and no `new`:

```rexx
say Math.Max(2, 7) int.MaxValue
text = StringBuilder()
text.Append("a").Append("b")
say text
```

```output
7 2147483647
ab
```

What differs is how much of .NET a script reaches without a [grant](#a-script-needs-grants).
