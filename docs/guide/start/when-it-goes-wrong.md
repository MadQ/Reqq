# When something goes wrong

A script stops with a message, gives a wrong answer, or never ends. This page is a way to find the mistake in each case.

## Read the message

Say `greet.reqq` has a misspelled name in its second line:

```text
> type greet.reqq
name = "Ada"
say "Hello," nmae
> reqq greet.reqq
greet.reqq(2,14): error RQ0100: 'nmae' has not been declared or assigned before this.
```

| Part | Meaning |
|---|---|
| `greet.reqq` | the script |
| `(2,14)` | line 2, column 14, both counted from 1. A tab is one column |
| `error` | `error` or `warning` |
| `RQ0100` | the ID. Each has a page with a sample, here [RQ0100](../../diagnostics/RQ0100.md) |
| the rest | what is wrong |

Nothing of the script ran. `reqq` checks the whole script before it starts, so fix these messages as often as you like without
fearing that half of the script has done its work. (Code that a script builds while it runs, with
[`interpret`](../../language/syntax.md#interpret), is checked only then.)

## Several messages at once

One mistake can give several messages. This script lacks a `then` in its second line:

```text
> type count.reqq
do i = 1 to 3
	if i > 1 do
		say i
	end
end
> reqq count.reqq
count.reqq(2,5): error RQ0105: Operator '>' is not defined for int and string.
count.reqq(2,11): error RQ0100: 'do' has not been declared or assigned before this.
count.reqq(2,13): error RQ0019: Expected 'then'.
count.reqq(5,1): error RQ0025: 'end' has no block to belong to here.
```

Start with the first line that has a message. Read all the messages for that line, since one of them may explain the others: here
it is the third. Fix it, and run the script again before you look further down. The other three go away with it.

All the IDs are listed in [diagnostics](../../diagnostics/README.md).

## A warning

A warning points at something that is allowed and probably not what you meant. The script runs anyway, and when it has run to its
end, `reqq` writes the warning:

```text
> type list.reqq
xs = [10, 20]
say xs [1]
> reqq list.reqq
System.Int32[] System.Int32[]
list.reqq(2,8): warning RQ0205: The blank before '[' makes an array literal of it, concatenated with the value before it. To index that value, write the '[' right after it, with no blank.
```

The script wrote the two arrays, not the second element. `xs[1]` is the element.

## An error while the script runs

Some mistakes show only when the script runs, such as text that should be a number. This is `average.reqq`:

```text
> type average.reqq
say "start"
say average("4 8 x")

procedure average(text as string) as int
	total = 0
	words = text.Split(' ')
	do word over words
		total += int.Parse(word)
	end
	return total / words.Length
end
> reqq average.reqq
start
average.reqq(8,3): error FormatException: The input string 'x' was not in a correct format.
```

The script ran up to the failure, so whatever it did before that is done. The place is the statement that failed, inside the
procedure here. The message doesn't say which call or which pass of the loop led there; [`trace`](#follow-the-script-with-trace)
does.

What stands where the ID was tells you who raised the error:

- **An ID**, such as `RQ1000`, is one of Reqq's own errors. It has a page: [RQ1000](../../diagnostics/RQ1000.md) is a `select`
	in which no `when` matched and that has no `otherwise`.
- **A name**, such as `FormatException`, is a .NET exception. The .NET documentation has a page for it.

A script can [`catch`](../../language/syntax.md#try-catch-and-finally) an error it expects, and carry on:

```rexx
try
	n = int.Parse("12x")
	say n
catch e as FormatException
	say "Not a number:" e.Message
end
```

```output
Not a number: The input string '12x' was not in a correct format.
```

## The exit code

A program that runs your script sees how it ended in the exit code. PowerShell has it in `$LASTEXITCODE`, bash in `$?`, and
cmd.exe in `%errorlevel%`.

| Code | The script |
|---|---|
| 0 | ran to its end, warnings or not |
| 1 | didn't compile, or stopped with an error |
| 130 | was stopped with Ctrl+C |

A script can choose its own with `exit 2`, say. [Exit code](../../language/command.md#exit-code) has the rest.

## Follow the script with `trace`

A script with no error can still be wrong. Three scores are checked here, and a score of 50 should pass, but the script counts
one pass instead of two:

```rexx
passed = 0
trace results
do score over [72, 50, 31]
	if score > 50 then passed += 1
end
trace off
say passed "passed."
```

```output
     3 *-* do score over [72, 50, 31]
       >>>   72
     4 *-*   if score > 50
       >>>   True
     4 *-*   passed += 1
       >>>   1
     3 *-* do score over [72, 50, 31]
       >>>   50
     4 *-*   if score > 50
       >>>   False
     3 *-* do score over [72, 50, 31]
       >>>   31
     4 *-*   if score > 50
       >>>   False
     6 *-* trace off
1 passed.
```

- A line with `*-*` is a clause about to run: its line number in the script, then its text, indented inside blocks.
- A line with `>>>` is what that clause computed: the value assigned, the item a loop took, the answer of a condition.

The second pass shows `50`, then `False`. The condition needs `>=`.

`trace` and `trace off` go around the part you want to see. `trace all` shows the clauses without the values, and `trace labels`
only the labels and procedures passed through. To trace a whole script without editing it, run
`reqq --trace results scores.reqq`. `reqq` writes trace lines to the error output, so `> out.txt` keeps them out of the file.

### Stop and look

With a `?` in front, `trace` pauses after each clause it shows, and reads a line. Press Enter to go on. Or type Reqq, which runs
right there: `say` a variable, or assign one to see how the script goes with another value. `trace off` stops tracing and pausing.

Here the script is `scores.reqq` without its two `trace` lines. The first pause got Enter, the second `say score passed`, and the
third `trace off`:

```text
> reqq --trace ?results scores.reqq
     1 *-* passed = 0
       >>>   0
       +++ Interactive trace: Enter runs on; a line of Reqq runs here; 'trace off' ends the trace. +++

     2 *-* do score over [72, 50, 31]
       >>>   72
say score passed
72 0
trace off
1 passed.
```

In a script, write `trace ?results` where the pausing should start. The lines it reads come from the same input as
[`parse pull`](../../language/parsing.md#input-lines), so don't pipe input to a script while you step through it. See
[interactive tracing](../../language/syntax.md#interactive-tracing).

## A script that never ends

Press Ctrl+C. `reqq` stops the script and says where it was. It runs the script's `finally` blocks on the way out, so a line
there can tell you how far the script got. This is `loop.reqq`:

```text
> type loop.reqq
count = 0
try
	do while count < 10
		if count = 3 then iterate
		count += 1
	end
finally
	say "count got to" count
end
> reqq loop.reqq
count got to 3
loop.reqq(3,2): error RQ1010: The run was cancelled by its host.
```

The exit code is 130. If the script is waiting inside a .NET call and doesn't stop, press Ctrl+C again. That ends `reqq` at once,
without the `finally` blocks.

To see why a loop doesn't end, run it with `reqq --trace all loop.reqq` and press Ctrl+C after a moment. The trace settles into
these three lines, over and over, and `count += 1` is no longer among them:

```text
     3 *-*   do while count < 10
     4 *-*     if count = 3
     4 *-*     iterate
```

## A grant is missing

A script may use a safe part of .NET, and anything beyond that, such as files, needs your *grant*. At a console `reqq` asks
before the script starts: type `a` and press Enter, and it doesn't ask about that again. Where it can't ask, as in a scheduled task, the script
doesn't run:

```text
> type exists.reqq
say File.Exists("notes.txt")
> reqq --no-ask exists.reqq
exists.reqq(1,5): error RQ0133: 'System.IO.File' is not granted to this script; the host decides which .NET types a script may use.
reqq: to grant what the script needs, run it with --allow System.IO.File
```

The last line gives the option to add: `reqq --allow System.IO.File exists.reqq`.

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

## What next

- [Diagnostics](../../diagnostics/README.md): every ID and its page.
- [The `reqq` command](../../language/command.md): its options and what it writes where.
- [The REPL](../../repl/README.md): try the line that puzzles you on its own.
