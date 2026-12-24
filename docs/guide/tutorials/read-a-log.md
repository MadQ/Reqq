# What a log says

This tutorial builds a script that reads a log and says in a few lines what is in it: how many entries of each level, the
busiest hours, and the errors that come back most. The same pattern works for any text that is too long to read: take it line by
line, pick each line apart, count, and sort.

The finished script is [`samples/logsummary.reqq`](../../../samples/logsummary.reqq). This is a real run of it on a small log:

```text
> Get-Content app.log | reqq logsummary.reqq
9 entries, 2 more lines

      4     44%  ERROR
      3     33%  INFO
      1     11%  FATAL
      1     11%  WARN

Busiest hours
      5  2026-12-15 10:00  ##############################
      3  2026-12-15 11:00  ##################
      1  2026-12-15 09:00  ######

Most frequent errors
      3  Payments: card declined for order #
      1  Disk: full
      1  Mail: cannot reach server
```

This is its `app.log`:

```text
2026-12-15 09:58:12 INFO Server: started
2026-12-15 10:02:44 WARN Disk: 91% full
2026-12-15 10:15:03 ERROR Payments: card declined for order 1234
2026-12-15 10:32:07 ERROR Payments: card declined for order 5678
2026-12-15 10:41:19 INFO Orders: order 5678 saved
2026-12-15 10:47:55 ERROR Mail: cannot reach server
   at Mail.Send()
   at Orders.Confirm()

2026-12-15 11:03:00 INFO Orders: order 5679 saved
2026-12-15 11:20:31 ERROR Payments: card declined for order 9001
2026-12-15 11:59:59 FATAL Disk: full
```

You need [the `reqq` command](../start/first-script.md) and some experience with scripting. The script reads only what you pipe
to it, so it needs no permission for any file.

The script expects a date, a time, a level and a message on each line, with blanks between them:

```text
2026-12-15 10:32:07 ERROR Payments: card declined for order 1234
```

Each step below shows its input above the program. To try one, save the program as `step.reqq` and the input as `step.txt`, then
run `Get-Content step.txt | reqq step.reqq` in PowerShell, or `reqq step.reqq < step.txt` in cmd.exe and bash.

## Read the log line by line

`parse pull` reads the next line of the input. At the end of the input it gives `null`, so a loop that runs until then reads the
whole log.

```text
2026-12-15 09:58:12 INFO Server: started
2026-12-15 10:15:03 ERROR Payments: card declined for order 1234

   at Mail.Send()
```

<!--
-- input: 2026-12-15 09:58:12 INFO Server: started
-- input: 2026-12-15 10:15:03 ERROR Payments: card declined for order 1234
-- input:
-- input:    at Mail.Send()
-->
```rexx
count = 0
do forever
	parse pull line
	if line is null then leave
	if line.Trim() = "" then iterate
	count += 1
end
say count "lines"
```

```output
3 lines
```

- [`do forever … end`](../../language/do.md) repeats until something inside it ends it.
- [`parse pull line`](../../language/parsing.md#input-lines) puts the next line into `line`, without its line break.
- `leave` ends the loop. `iterate` skips to the next pass, here for a line with only blanks in it.
- An empty line is `""`, not `null`, so it doesn't end the loop.
- `line` is a .NET string, so it has .NET's members, such as `Trim`.

## Split a line and count the levels

`parse var` splits a string into variables by a **template**. With names only, each takes the next word, and the last takes all
that is left.

To count, the script uses a **dictionary**, which holds a value for each key, here a number for each level. With `default 0`, a
key that isn't there yet reads as `0`, so adding one to it works the first time.

```text
2026-12-15 09:58:12 INFO Server: started
2026-12-15 10:15:03 ERROR Payments: card declined for order 1234
2026-12-15 10:32:07 ERROR Payments: card declined for order 5678
   at Mail.Send()
```

<!--
-- input: 2026-12-15 09:58:12 INFO Server: started
-- input: 2026-12-15 10:15:03 ERROR Payments: card declined for order 1234
-- input: 2026-12-15 10:32:07 ERROR Payments: card declined for order 5678
-- input:    at Mail.Send()
-->
```rexx
levels = Dictionary of (string, int) default 0
total = 0
more = 0
do forever
	parse pull line
	if line is null then leave
	if line.Trim() = "" then iterate

	parse var line date time level rest
	if not isLevel(level) then do
		more += 1
		iterate
	end
	total += 1
	levels[level] += 1
end

say total "entries," more "more lines"
do (name, count) over levels
	say name count
end

procedure isLevel(word as string) as bool
	return ["TRACE", "DEBUG", "INFO", "WARN", "ERROR", "FATAL"].Contains(word)
end isLevel
```

```output
3 entries, 1 more lines
INFO 1
ERROR 2
```

- `Dictionary of (string, int)` is .NET's dictionary from strings to integers.
	[`default`](../../language/syntax.md#declarations-and-assignments) gives the value of a missing key.
- [`parse`](../../language/parsing.md) puts the first word into `date`, the second into `time`, the third into `level` and the
	rest into `rest`. A word that isn't there reads as `""`.
- A [`procedure`](../../language/syntax.md#procedure) is a function with a name. This one says whether a word is a level.
- `do (name, count) over levels` takes each pair of the dictionary apart into two variables.

A line whose third word isn't a level, such as a line of a stack trace, is counted apart. That way no line with text in it
disappears without a trace. The script looks at the third word only: it doesn't check that the first two are a date and a time.

## Sort, and draw bars

The most frequent should come first. `OrderByDescending(.Value)` sorts the pairs of a dictionary by their count, and
`ThenBy(.Key, …)` puts pairs with the same count in the order of their names.

```text
2026-12-15 09:58:12 INFO Server: started
2026-12-15 10:02:44 WARN Disk: 91% full
2026-12-15 10:15:03 ERROR Payments: card declined for order 1234
2026-12-15 10:32:07 ERROR Payments: card declined for order 5678
2026-12-15 11:03:00 INFO Orders: order 5679 saved
```

<!--
-- input: 2026-12-15 09:58:12 INFO Server: started
-- input: 2026-12-15 10:02:44 WARN Disk: 91% full
-- input: 2026-12-15 10:15:03 ERROR Payments: card declined for order 1234
-- input: 2026-12-15 10:32:07 ERROR Payments: card declined for order 5678
-- input: 2026-12-15 11:03:00 INFO Orders: order 5679 saved
-->
```rexx
#culture invariant

levels = Dictionary of (string, int) default 0
hours = Dictionary of (string, int) default 0
total = 0
do forever
	parse pull line
	if line is null then leave
	parse var line date time level rest
	parse var time hour ":" .
	total += 1
	levels[level] += 1
	hours[date hour || ":00"] += 1
end

do (name, count) over byCount(levels)
	say $"{count,7}  {double(count) / total,6:P0}  {name}"
end

say
say "Busiest hours"
widest = hours.Values.Max()
do (name, count) over byCount(hours).Take(3)
	say $"{count,7}  {name}  {string('#', count * 30 / widest)}"
end

procedure byCount(counts as Dictionary of (string, int)) as IEnumerable of KeyValuePair of (string, int)
	return counts.OrderByDescending(.Value).ThenBy(.Key, StringComparer.Ordinal)
end byCount
```

```output
      2    40 %  ERROR
      2    40 %  INFO
      1    20 %  WARN

Busiest hours
      3  2026-12-15 10:00  ##############################
      1  2026-12-15 09:00  ##########
      1  2026-12-15 11:00  ##########
```

To keep the program short, it takes every line to be an entry. The finished script keeps the tests of the step before: without
them, a stack-trace line counts as an entry whose level is empty or a word of its own.

- `.Value` and `.Key` are [terse lambdas](../../language/syntax.md#terse-lambdas): a name with a dot in front is a member of the
	item. `OrderByDescending` and `ThenBy` are .NET's LINQ methods.
- `parse var time hour ":" .` splits at the colon. A `.` in a template drops what it would take.
- `||` joins two strings with nothing between them, and a blank between two values joins them with a blank.
	So `date hour || ":00"` is `2026-12-15 10:00`.
- `$"…"` is an [interpolated string](../../language/lexical-structure.md#interpolated-strings): `{count,7}` writes the number
	right-aligned in 7 columns, and `{…:P0}` writes a fraction as a percentage with no decimals.
- `double(count)` makes the count a number with decimals, because dividing two integers drops the remainder.
- `string('#', n)` is a string of `n` times `#`. The longest bar is 30 characters, for the busiest hour.
- `Take(3)` keeps the first three.

The line `#culture invariant` makes this sample write numbers the same way on every machine, with a blank before `%`. The
finished script leaves it out, so it writes percentages as your machine's culture does: `44%` with US English.

## Make like errors alike

"Card declined for order 1234" and "card declined for order 5678" are the same error about two orders. A **regular
expression** describes text by a pattern: `\d+` means one or more digits. Replacing each run of digits with `#` makes the two
messages equal, so they are counted together.

```text
2026-12-15 10:15:03 ERROR Payments: card declined for order 1234
2026-12-15 10:32:07 ERROR Payments: card declined for order 5678
2026-12-15 10:47:55 ERROR Mail: cannot reach server
2026-12-15 11:59:59 FATAL Disk: full
```

<!--
-- input: 2026-12-15 10:15:03 ERROR Payments: card declined for order 1234
-- input: 2026-12-15 10:32:07 ERROR Payments: card declined for order 5678
-- input: 2026-12-15 10:47:55 ERROR Mail: cannot reach server
-- input: 2026-12-15 11:59:59 FATAL Disk: full
-->
```rexx
errors = Dictionary of (string, int) default 0
do forever
	parse pull line
	if line is null then leave
	parse var line date time level rest
	if level = "ERROR" or level = "FATAL" then errors[Regex.Replace(rest.Trim(), @"\d+", "#")] += 1
end

do (name, count) over errors.OrderByDescending(.Value).ThenBy(.Key, StringComparer.Ordinal)
	say $"{count,7}  {name}"
end
```

```output
      2  Payments: card declined for order #
      1  Disk: full
      1  Mail: cannot reach server
```

`Regex.Replace` is .NET's method: the text, the pattern, and what to put in place of each match. `@"…"` is a
[verbatim string](../../language/lexical-structure.md#strings), in which `\` is an ordinary character.

The key of a dictionary can be any string, here the whole message.

## Choose how many errors to list

The script lists five errors unless its argument says otherwise. `parse arg given as int? .` reads the first word of the
arguments as a number.

<!--
-- argument: 2
-->
```rexx
parse arg given as int? .
most = given otherwise 5
say "Listing" most "errors."
```

```output
Listing 2 errors.
```

Run this step as `reqq step.reqq 2`.

- [`parse arg`](../../language/parsing.md#script-arguments) parses the script's arguments.
- `as int?` is a [typed target](../../language/parsing.md#targets-are-strings-unless-typed): the word is read as an integer. The
	`?` lets it be `null`, which it is when there is no argument.
- `given otherwise 5` is `given`, or `5` when `given` is `null`.
- The `.` takes the words after the first, so they are ignored.

A word that is no number, such as `reqq logsummary.reqq abc`, ends the script with an error that says so,
[RQ1012](../../diagnostics/RQ1012.md).

## The whole script

<!-- from: samples/logsummary.reqq -->
```rexx
-- logsummary: what a log says, in a few lines: how many of each level, the busiest hours, and the errors
-- that come back most.
--
--   Get-Content app.log | reqq logsummary.reqq [how many errors to list, 5 unless given]
--
-- It reads lines like this one, and counts the others, such as a stack trace's, apart as "more lines":
--
--   2026-12-15 10:32:07 ERROR Payments: card declined for order 1234

parse arg given as int? .
most = given otherwise 5

levels = Dictionary of (string, int) default 0
hours = Dictionary of (string, int) default 0
errors = Dictionary of (string, int) default 0
total = 0
more = 0

do forever
	parse pull line
	if line is null then leave
	if line.Trim() = "" then iterate

	parse var line date time level rest
	parse var time hour ":" .
	if not isLevel(level) then do
		more += 1
		iterate
	end

	total += 1
	levels[level] += 1
	hours[date hour || ":00"] += 1
	-- The same error about another order is the same error.
	if level = "ERROR" or level = "FATAL" then errors[Regex.Replace(rest.Trim(), @"\d+", "#")] += 1
end

if total = 0 then do
	say "No line has a level, such as INFO or ERROR, as its third word."
	exit 1
end

say total "entries," more "more lines"
say
do (name, count) over byCount(levels)
	say $"{count,7}  {double(count) / total,6:P0}  {name}"
end

say
say "Busiest hours"
widest = hours.Values.Max()
do (name, count) over byCount(hours).Take(3)
	say $"{count,7}  {name}  {string('#', count * 30 / widest)}"
end

if errors.Count > 0 and most > 0 then do
	say
	say "Most frequent errors"
	do (name, count) over byCount(errors).Take(most)
		say $"{count,7}  {name}"
	end
end

procedure isLevel(word as string) as bool
	return ["TRACE", "DEBUG", "INFO", "WARN", "ERROR", "FATAL"].Contains(word)
end isLevel

-- The most frequent first, and of equally frequent ones the first by name.
procedure byCount(counts as Dictionary of (string, int)) as IEnumerable of KeyValuePair of (string, int)
	return counts.OrderByDescending(.Value).ThenBy(.Key, StringComparer.Ordinal)
end byCount
```

The lines that start with `--` are [comments](../../language/lexical-structure.md#whitespace-and-comments). The finished script
puts the parts together. It leaves out the list of errors when there are none, or when the argument is `0`. When no line is an
entry, it says so and ends with `exit 1`; without that test, `hours.Values.Max()` would fail on an empty dictionary.

## Give it a file

The script reads its input, so give it the file that way. The words after the script's name are its argument.

In PowerShell, which has no `<`:

```powershell
Get-Content app.log | reqq logsummary.reqq 10
```

In cmd.exe:

```bat
reqq logsummary.reqq 10 < app.log
```

In bash:

```bash
reqq logsummary.reqq 10 < app.log
```

Windows PowerShell 5.1 (`powershell`, not `pwsh`) turns letters outside ASCII into `?` on the way to a program, and can garble
them on the way from it to a file. For a log in UTF-8, set both directions first:

```powershell
$OutputEncoding = [Console]::OutputEncoding = [Text.UTF8Encoding]::new()
Get-Content app.log -Encoding utf8 | reqq logsummary.reqq > summary.txt
```

## Make it your own

**Another layout.** The template is the one line that knows what your log looks like. For a line such as
`[WARN] 2026-12-15 10:32 disk full`, the template can name the brackets:

```rexx
line = "[WARN] 2026-12-15 10:32 disk full"
parse var line "[" level "]" date time rest
say level
say date
say time
say rest
```

```output
WARN
2026-12-15
10:32
disk full
```

[Parsing text](../../language/parsing.md#templates) has the other things a template can do.

**Other levels.** If your log says `WARNING`, add it to the list in `isLevel`. The test is case-sensitive: `error` is not
`ERROR`. To accept both, write `parse var line date time level rest` as before, then `level = level.ToUpper()`.

**Errors and warnings together.** In the line that fills `errors`, add `or level = "WARN"`.

**More hours.** Change `Take(3)` to show more, or leave it out to show every hour that has an entry.
