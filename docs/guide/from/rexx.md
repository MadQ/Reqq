# Coming from Rexx and ARexx

What is the same in Reqq, what is spelled differently and what is gone, for someone who writes Rexx or ARexx. Reqq is inspired by
them but not compatible: an old script needs rewriting.

> [!WARNING]
> **Positional patterns of `parse` count from 0, not from 1.**
>
> A template copied from Rexx, such as `1 name 11 rest`, splits one character late, and nothing can warn you.

```rexx
line = "Lovelace  036"
parse var line 1 name 11 rest
say "[" || name || "][" || rest || "]"
parse var line 0 name 10 rest
say "[" || name || "][" || rest || "]"
```

```output
[ovelace  0][36]
[Lovelace  ][036]
```

Take 1 off every absolute column. Relative moves (`+10`, `-3`) stay as they are. See
[templates](../../language/parsing.md#templates).

## Side by side

### The same

`say`, `nop`, `exit`, `if` … `then` … `else`, `do` … `end`, `do forever`, `do while`, `do i = 1 to 10 by 2`, `do i = 1 to 10 while x`, `leave`, `iterate`,
`end i`, `select` with `when`, `parse` with `var`, `value` and `upper`, nesting `/* */` comments, `||`,
and joining by a blank or by abutting all work much as you know them.

### Spelled differently

| Task | Rexx | Reqq |
|---|---|---|
| Line comment | `--` (ooRexx, Regina) | `--` or `//` |
| Not equal, not | `\=`, `<>`, `\x` (ARexx: `~=`, `~x`) | `<>`, `not x` |
| Logic | `&`, `\|`, `&&` | `and`, `or`, `xor` |
| True, false | `1`, `0` | `true`, `false`; `say 1 = 1` writes `True` |
| Integer division, remainder | `7 % 2`, `7 // 2` | `7 / 2` (integers), `7 % 2` |
| Test at the bottom | `do until x` at the top | `do` … `end until x` (written where it is tested) |
| No `when` holds | `otherwise` | `default` |
| Count only | `do 5` | `do i = 1 to 5` |
| Loop over items | `do i = 1 to items.0` | `do item over items` |
| Procedure | `name: procedure` … `return` | `procedure name` … `end` |
| Its parameters | `parse arg a, b` | `procedure name(a as string, b as int)` |
| Share variables | `procedure expose total n` | `procedure name expose total, n` |
| Call, result | `call f 2; say result` | `x = f(2)` |
| Script arguments | `parse arg a b` | `parse arg a b` |
| All script arguments as one string | `arg(1)` | `string.Join(" ", args)` |
| Were there any | `arg()` | `args.Length > 0` |
| One word of them | `word(arg(1), 1)` | `args[0]` (an error when there is none) |
| Read a line | `parse pull line` | `parse pull line` |
| `arg`, `pull` alone | `arg a b`, `pull x` | `parse upper arg a b`, `parse upper pull x` |
| Run code from a string | `interpret s` | `interpret s expose x` |
| Command to the system | `"dir"` | `address shell "cmd /c dir"` |
| Exit code of a command | `rc` | `code = address shell "…"` |
| Trace | `trace r`, `trace ?r` | `trace results`, `trace ?results` |
| Errors | `signal on syntax` | `try` … `catch` … `end` |
| Jump | `signal label` | `jump label` |

A script's arguments come from the command line, one argument per word: `parse arg a, b` takes one argument for each template,
so an argument with blanks stays whole, and `parse arg a b` splits the arguments joined with blanks. Both, and `args`, are in
[script arguments](../../language/parsing.md#script-arguments). `address shell` needs `--address shell` or a yes to the question
`reqq` asks; see [a script needs grants](#a-script-needs-grants).

`jump` goes to a label in the same block or one around it, never into a block
([RQ0120](../../diagnostics/RQ0120.md)).

### What is gone, and what to use

| Rexx | In Reqq |
|---|---|
| `drop x` | no equivalent: assign `x` again |
| `push`, `queue`, `pull` from the queue, `queued()` | a `Queue of string` or `Stack of string` |
| `signal on novalue` | a name that is never assigned does not compile |
| `signal on error`, `failure` | test the command's value; a failed program is not an error |
| `signal on halt` | `finally` |
| `numeric digits` | choose a type: `long`, `decimal`, or `BigInteger` |
| stems (`count.word`, `a.0`) | a dictionary or a list |
| `value()`, `symbol()` | a dictionary |
| `trace` letters, such as `trace i` | `off`, `labels`, `all` or `results` |
| `parse source` | `script.path` and `script.folder` for the script's file |
| `parse version`, `parse linein` | no equivalent |
| `call f , 2` | a default value and a named argument |
| a comma that continues a line | an operator at the end of the line, brackets, or a line that starts with `.` |

A stem with a default becomes a dictionary with a default. A compound tail such as `grid.x.y` becomes `grid[x, y]`:

```rexx
count = Dictionary of (string, int) default 0
do word over "a b a".Split(" ")
	count[word] += 1
end
say count["a"] count["b"] count["zzz"] count.Count

grid = Dictionary of ((int, int), char) default '.'
grid[1, 2] = '#'
say grid[1, 2] grid[2, 1]
```

```output
2 1 0 2
# .
```

`numeric digits` has no counterpart. An `int` holds about 9 digits and overflowing it is an error; declare a variable
`as long` for more. For more digits, use `BigInteger`: `b as BigInteger = 2`, then `b ** 100`.

### Built-in functions

The functions are .NET methods. Positions count from 0 and nothing pads: asking for text past the end is an error. Wrap the
ones you use often in a procedure. ARexx lacks some of these, and has `find`, `readln` and `writeln` instead of `wordpos`,
`linein` and `lineout`.

| Rexx | Reqq |
|---|---|
| `length(s)` | `s.Length` |
| `substr(s, 2, 3)` | `s.Substring(1, 3)` |
| `left(s, n)` | `s.PadRight(n).Substring(0, n)` |
| `right(s, n)` | `s.PadLeft(n).Substring(Math.Max(0, s.Length - n))` |
| `center(s, w)`, with `s` shorter than `w` | `s.PadLeft((s.Length + w) / 2).PadRight(w)` |
| `pos(n, s)`, `lastpos(n, s)` | `s.IndexOf(n) + 1`, `s.LastIndexOf(n) + 1` |
| `copies("=", 5)` | `string('=', 5)` |
| `copies("ab", 3)` | `string.Concat(Enumerable.Repeat("ab", 3))` |
| `strip(s)`, `strip(s, "L")`, `"T"` | `s.Trim()`, `s.TrimStart()`, `s.TrimEnd()` |
| `strip(s, , "-")` | `s.Trim('-')` |
| `translate(s)` | `s.ToUpper()` |
| `translate(s, "13", "ac")` | `s.Replace("a", "1").Replace("c", "3")` (one after another) |
| `changestr`, `countstr` | `s.Replace(a, b)`, `s.Split(n).Length - 1` |
| `reverse(s)` | `string.Concat(s.Reverse())` |
| `insert`, `delstr(s, 2, 2)` | `s.Insert(n, new)`, `s.Remove(1, 2)` |
| `verify(s, set) = 0` | `s.All(lam c to set.Contains(c))` |
| `words(s)` | `w.Length`, with `w = s.Split(" ", RemoveEmptyEntries)` |
| `word(s, n)` | `w.ElementAtOrDefault(n - 1)` |
| `subword(s, 2, 2)` | `string.Join(" ", w.Skip(1).Take(2))` |
| `wordpos("x", s)` | `Array.IndexOf(w, "x") + 1` |
| `space(s)` | `string.Join(" ", w)` |
| `abbrev("information", "info")` | `"information".StartsWith("info")` |
| `datatype(x, "N")` | `double.TryParse(x, out n)`, for a string `x` (it also takes `1,234` and `NaN`) |
| `format(x, , 2)` | `x.ToString("F2")` |
| `abs`, `sign`, `max`, `trunc` | `Math.Abs`, `Math.Sign`, `Math.Max` (of two; `[a, b, c].Max()` for more), `Math.Truncate` (not of an integer) |
| `c2d(c)`, `d2c(n)` | `int(s[0])`, `char(n)` |
| `d2x`, `x2d` | `n.ToString("X")`, `Convert.ToInt32(s, 16)` |
| `random(1, 6)` | `Random.Shared.Next(1, 7)` (needs a grant) |
| `date("S")` | `DateTime.Today.ToString("yyyyMMdd")` |
| `date()` | `DateTime.Today.ToString("d MMM yyyy")` |
| `date("W")` | `DateTime.Today.ToString("dddd")` |
| `time()` | `DateTime.Now.ToString("HH:mm:ss")` |
| `time("R")`, `time("E")` | `start = DateTime.Now`, then `(DateTime.Now - start).TotalSeconds` |
| `linein(f)`, `lineout(f, t)` | `File.ReadLines(f)` (every line), `File.AppendAllLines(f, [t])` (need a grant) |
| `lineout(stderr, t)` | `warn t` |

In these methods, month and day names and decimal points follow the culture of the machine.

```rexx
s = "  the quick brown fox "
w = s.Split(" ", RemoveEmptyEntries)
say w.Length w.ElementAtOrDefault(1)
say "[" || w.ElementAtOrDefault(9) || "]"
say Array.IndexOf(w, "brown") + 1
```

```output
4 quick
[]
3
```

## What will surprise you

### Arithmetic that runs and gives another number

`/` between two integers drops the fraction, `%` is the remainder, and `//` starts a comment:

```rexx
say 7 / 2
say 7 / 2.0
say 7 % 2
say 7 // 2
say 2 ** 3 ** 2
```

```output
3
3.5
1
7
512
```

A number with a point is a binary `double`, so `0.1 + 0.2` is `0.30000000000000004`. Write `0.1m + 0.2m`, a `decimal`, for
Rexx's `0.3`.

`**` groups from the right, so `2 ** 3 ** 2` is 2 to the 9th, where Rexx gives 64. Numbers have types, and a result that does
not fit is an error:

```rexx
x = 999999999
try
	say x * 10
catch as OverflowException
	say "does not fit an int"
end
```

```output
does not fit an int
```

### Quotes and backslashes mean other things

A doubled quote does not put a quote in a string. It ends one string and starts another, which abuts it, and Reqq
warns that the two touch ([RQ0049](../../diagnostics/RQ0049.md)). A backslash is an escape, as in C#:

```rexx
-- warning: RQ0049
say "He said ""hi"""
say "C:\temp"
say @"C:\temp"
say "He said \"hi\""
```

```output
He said hi
C:	emp
C:\temp
He said "hi"
```

Single quotes hold one character, not a string ([RQ0005](../../diagnostics/RQ0005.md)). As a number, `'5'` is that character's
code, 53, and not 5, with a warning ([RQ0230](../../diagnostics/RQ0230.md)): write `5`, or `int("5")`.

### `=` compares exactly

Text is compared as it is: blanks count, and `"1.0"` is not `"1"`. Numbers compare as numbers only when both are numbers, and
text never turns into one on its own.

```rexx
say "abc " = "abc"
say "1.0" = "1"
say 1.0 = 1
say double.Parse("1.0") = 1
```

```output
False
False
True
True
```

There is no `==`; writing it is an error. Adding text to a number does not compile either
([RQ0106](../../diagnostics/RQ0106.md)). Read it as a number: `parse pull n as int`, or `int(n) + 1`.

### Names are case-sensitive

`Count` and `count` are two variables, and no error tells you when you have both:

```rexx
count = 3
Count = 10
say count Count
```

```output
3 10
```

Keywords are lowercase: `SAY` is reported ([RQ0021](../../diagnostics/RQ0021.md)).

### A name never assigned is an error

Rexx gives it its own name in uppercase. Reqq refuses to run the script:

```rexx
-- invalid: RQ0100
say total
```

A symbol used as a word must be a string:

```rexx
-- invalid: RQ0100
say Hello
```

### A command is not sent by writing a string

A string on its own is not a command ([RQ0022](../../diagnostics/RQ0022.md)). Say where it goes:

```rexx
-- invalid: RQ0022
"git status"
```

With `address shell` or `address capture`, `reqq` runs a program, without a shell in between; see
[running programs](../../language/command.md#running-programs). There is no `rc`: the command's value is the exit code. A
program that is not found is a .NET error.

### `interpret` sees nothing of yours

The code has its own variables. Name the ones it may change after `expose`, and those it may only read after `using`:

```rexx
total = 10
factor = 3
interpret "total = total * factor" expose total using factor
say total
```

```output
30
```

### A procedure is always isolated

A Rexx routine without `procedure` shares all its caller's variables. A Reqq procedure shares only those after `expose`
(and reads every `constant`), and its result is what `return` gives: there is no `result` variable. In a procedure, `parse arg`
still reads the script's arguments, not the procedure's: those are its parameters.

```rexx
total = 0
call add 5
say total twice(total)

procedure add(n as int) expose total
	total += n
end

procedure twice(n as int)
	return n * 2
end
```

```output
5 10
```

### A blank before `(` or `[` is a concatenation

`f(1)` is a call; `f (1)` is `f` followed by `(1)`. So a call needs its `(` right after the name.

### A script needs grants

A script starts with a safe part of .NET, which leaves out files, programs and more. At a console, `reqq`
[asks you](../../language/command.md#grants-a-script-asks-for) for the rest: answer `a` once, and the script has it from then on.

> [!TIP]
> **Too strict for you? Turn it off.**
>
> The question is there for scripts you didn't write. For your own, you choose:
>
> | You want | Do this |
> |---|---|
> | No more questions about this script | answer `a` (it asks again only for something new) |
> | No questions for one run | `reqq --dangerously-grant-all script.reqq` |
> | No questions, ever | `reqq --footgun-mode on` |
>
> The last two let a script do anything you can. `reqq` says so in a line at each such run, and `reqq --footgun-mode off`
> brings the questions back. More in [No sandbox](../../language/command.md#no-sandbox).

## For ARexx users: hosts and ports

`address` still sends a command to an application, but the application decides the names. A program that embeds Reqq registers
environments, and a script can use only those ([RQ0175](../../diagnostics/RQ0175.md) if it names another). `reqq` itself
offers `shell` and `capture`, for programs, with `--address shell` or a yes to its question.

- `address name` with no command does not set a default ([RQ0039](../../diagnostics/RQ0039.md)). Put the commands in a
	`do address name` … `end` block instead: there a clause that starts with a string is a command.
- There is no `options results`, `result` or `rc`. A command's value is what the application's handler returned, and a failure
	is an exception to `catch`.
- A command is a string or an interpolated string. The values in an interpolated one reach the application as values, not as
	text pasted into it.

This sample assumes an application that registered `log`, which writes out each command it gets:

<!--
-- address: log
-->
```rexx
file = "report.txt"
address log $"open {file}"
do address log
	"save"
	$"close {file}"
end
```

```output
log: open report.txt
log: save
log: close report.txt
```

Files that ARexx read with `open` and `readln` are .NET files: `File.ReadLines` and `File.AppendAllLines`, with a grant. More in
[host commands](../../language/address.md).

## What next

- [Parsing text](../../language/parsing.md), for every form of a template.
- [Clauses](../../language/clauses.md), for every form of a clause.
- [The first script](../start/first-script.md), to install Reqq and run one.
