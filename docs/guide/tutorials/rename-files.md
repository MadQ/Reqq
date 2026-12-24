# Rename many files safely

This tutorial builds a script that renames the files of a folder by a pattern, and never loses one. The same three habits work
for any script that changes files: show first, check everything before the first change, then do it.

The finished script is [`samples/rename.reqq`](../../../samples/rename.reqq). This is a real run of it on a folder with three
photos and a text file. Without `-go` it only shows the new names:

```text
> reqq --allow System.IO --allow System.UnauthorizedAccessException rename.reqq C:\Photos '^IMG_(\d+)' 'holiday-$1'
IMG_001.jpg -> holiday-001.jpg
IMG_002.jpg -> holiday-002.jpg
IMG_003.jpg -> holiday-003.jpg
3 to rename: -go does it.
```

With `-go` in front of the folder, it renames them:

```text
> reqq --allow System.IO --allow System.UnauthorizedAccessException rename.reqq -go C:\Photos '^IMG_(\d+)' 'holiday-$1'
IMG_001.jpg -> holiday-001.jpg
IMG_002.jpg -> holiday-002.jpg
IMG_003.jpg -> holiday-003.jpg
3 renamed.
```

You need [the `reqq` command](../../language/command.md) and some experience with scripting. No knowledge of regular
expressions is needed. The first four steps work on a list of names in memory, so you can run them without touching a file.
Save each program as `step.reqq` and run `reqq step.reqq`; the fourth takes arguments besides.

## Change a name with a pattern

A **regular expression** is a small language for describing text. This step uses one to turn `IMG_001.jpg` into
`holiday-001.jpg`.

```rexx
names = ["IMG_001.jpg", "IMG_002.jpg", "notes.txt"]
change = Regex(@"^IMG_(\d+)")

do name over names
	say name "->" change.Replace(name, "holiday-$1")
end
```

```output
IMG_001.jpg -> holiday-001.jpg
IMG_002.jpg -> holiday-002.jpg
notes.txt -> notes.txt
```

The pattern `^IMG_(\d+)` reads like this:

- `^` means "at the start of the name".
- `IMG_` is those four characters.
- `\d` is any digit, and `+` means "one or more of the thing before".
- The parentheses make a **group**: they remember what matched inside them.

In the replacement, `$1` stands for what the first group matched. `Replace` changes every part that matches (the
`^` allows one only) and leaves the rest,
so `.jpg` stays. A name that does not match, such as `notes.txt`, stays as it is. In a pattern, a `.` means "any character";
write `\.` for a real dot.

In the program:

- `["…", "…"]` is an [array literal](../../language/syntax.md#types-in-expressions), a fixed list of values.
- `name = value` [assigns a variable](../../language/syntax.md#declarations-and-assignments), which needs no declaration.
- `Regex(…)` makes a .NET `Regex` object. Reqq has no `new`.
- `@"…"` is a [verbatim string](../../language/lexical-structure.md#strings), in which `\` is an ordinary character. In a plain
  `"…"` string, `\d` is an error.
- [`do name over names … end`](../../language/syntax.md#do) runs its body once for each item.
- [`say`](../../language/syntax.md#instructions) writes a line. Values side by side are
  [joined with a blank](../../language/syntax.md#concatenation).

## Keep only what changes

A list of renames should not include `notes.txt`. This step makes a pair of old and new name for each file, and drops the
pairs where nothing changes.

```rexx
names = ["IMG_001.jpg", "IMG_002.jpg", "notes.txt"]
change = Regex(@"^IMG_(\d+)")

renames = names
	.Select(lam f to (old: f, new: change.Replace(f, "holiday-$1")))
	.Where(.new <> .old)
	.ToArray() -- worked out once, and used several times below
if renames.Length = 0 then do
	say "No file's name changes."
	exit
end

width = renames.Max(.old.Length)
do (old, new) over renames
	say old.PadRight(width) "->" new
end
say renames.Length "to rename."
```

```output
IMG_001.jpg -> holiday-001.jpg
IMG_002.jpg -> holiday-002.jpg
2 to rename.
```

- `Select`, `Where` and `Max` are .NET's LINQ methods. A line that starts with `.` continues the line before it.
- `Select` and `Where` do nothing until something asks for their results, and do it all again for each that asks. Here several
  things do: `Max`, the loop and `Length`. `ToArray` keeps the results, so the work is done once. Leave it out when a result is
  used only once.
- [`lam f to …`](../../language/syntax.md#lambdas) is a small function without a name: `f` goes in, the expression after
  `to` comes out.
- `(old: f, new: …)` is a [tuple](../../language/syntax.md#types-in-expressions): two values kept together, each with a name.
- `.new <> .old` is a [terse lambda](../../language/syntax.md#terse-lambdas): a name with a dot in front is a member of the
  item. `<>` means "not equal".
- [`if … then do … end`](../../language/syntax.md#if) runs several lines when the condition is true, and
  [`exit`](../../language/syntax.md#instructions) ends the script.
- `do (old, new) over renames` takes each tuple apart into two variables.
- `PadRight(width)` adds blanks to a string up to that length, so the arrows line up.

## Find the clashes before changing anything

Two files may get the same new name, or a new name may belong to another file already. If the script found a clash halfway, the
folder would be left half renamed. So it checks **every** pair first, and renames only when all of them are fine.

A **set** holds each value once and answers "is this one in it?" quickly. The script uses two: `taken`, the names that exist,
and `wanted`, the new names asked for so far.

```rexx
names = ["IMG_1.jpg", "IMG_1.jpeg", "IMG_2.jpg", "Holiday-2.jpg"]
change = Regex(@"^IMG_(\d+)\.jpe?g$")

renames = names
	.Select(lam f to (old: f, new: change.Replace(f, "holiday-$1.jpg")))
	.Where(.new <> .old)
	.ToArray() -- worked out once, and used several times below

taken = HashSet of string(names, StringComparer.OrdinalIgnoreCase)
wanted = HashSet of string(StringComparer.OrdinalIgnoreCase)
problems = 0
width = renames.Max(.old.Length)
do (old, new) over renames
	problem = whatIsWrong(old, new)
	if problem <> "" then problems += 1
	say old.PadRight(width) "->" new || problem
end
if problems > 0 then say problems "cannot be done."

procedure whatIsWrong(old as string, new as string) as string expose taken, wanted
	if not wanted.Add(new) then return "   (wanted twice)"
	if taken.Contains(new) and not new.Equals(old, OrdinalIgnoreCase) then return "   (taken)"
	return ""
end whatIsWrong
```

```output
IMG_1.jpg  -> holiday-1.jpg
IMG_1.jpeg -> holiday-1.jpg   (wanted twice)
IMG_2.jpg  -> holiday-2.jpg   (taken)
2 cannot be done.
```

To keep the program short, it leaves out the check for no renames at all, which the script has: `Max` fails on an empty list.

This pattern is a bit longer: `\.` is a real dot, `e?` means the `e` may be there or not, and `$` means "at the end of the
name".

- `HashSet of string(…)` makes a [generic](../../language/syntax.md#types-in-expressions) .NET set of strings.
  `StringComparer.OrdinalIgnoreCase` makes `Holiday-2.jpg` and `holiday-2.jpg` the same name, as Windows does.
- `wanted.Add(new)` adds the name and gives `False` when it was there already.
- A [`procedure`](../../language/syntax.md#procedure) is a function with a name. `as string` says what it
  returns, and after a parameter what it takes. It sees none of the script's variables except those it names after `expose`.
  The name after its `end` is optional, and must be the procedure's.
- `problems += 1` adds one to `problems`.
- `OrdinalIgnoreCase`, given to `Equals`, is .NET's `StringComparison.OrdinalIgnoreCase`: where a member of an enum is expected,
  its name is enough.
- `||` joins two strings with nothing between them.
- A name that only changes its case (`a.jpg` to `A.jpg`) is "taken" by the file itself, so the last test lets it through.

The first of two files that want the same name shows no mark, but the second does, and one mark is enough to stop everything.
The check is strict on purpose: it also refuses to rename `a` to `b` while `b` is being renamed to `c`, because the order of
the moves would matter.

## Read the arguments

Next, the folder, the pattern and the replacement come from the command line, with `-go` in front to really rename.

<!--
-- argument: -go
-- argument: C:\Photos
-- argument: ^IMG_(\d+)
-- argument: holiday-$1
-->
```rexx
parse arg first, second, third, fourth
go = first = "-go"
if go then (folder, pattern, replacement) = (second, third, fourth)
else (folder, pattern, replacement) = (first, second, third)
if folder = "" or pattern = "" or replacement is null then do
	warn "usage: rename [-go] folder pattern replacement"
	exit 2
end

try
	change = Regex(pattern)
catch e as RegexParseException
	say "The pattern is not right:" e.Message
	exit 2
end

say "Folder:" folder
say "Rename:" go
say change.Replace("IMG_001.jpg", replacement)
```

Run it as `reqq step.reqq -go C:\Photos '^IMG_(\d+)' 'holiday-$1'`. It doesn't touch the folder yet.

```output
Folder: C:\Photos
Rename: True
holiday-001.jpg
```

- [`parse arg`](../../language/parsing.md#script-arguments) puts the script's arguments into variables, one each, when commas
  separate them. An argument that was not given is `null`.
- `go = first = "-go"`: the first `=` assigns, and the second compares, so `go` is `True` or `False`.
- `(folder, pattern, replacement) = (…)` assigns three variables at once.
- `replacement is null` tells "not given" apart from "given as empty". An empty replacement is allowed: it takes the matched
  text away. A forgotten one is refused.
- [`warn`](../../language/syntax.md#warn) writes to the error output, so the message stays out of anything piped on.
- [`try … catch … end`](../../language/syntax.md#try-catch-and-finally) handles an error. A pattern such as `^IMG_(` is
  wrong, and `Regex` raises a `RegexParseException`.

The single quotes around the arguments in the runs above keep PowerShell and bash from reading `$1` as a variable of their own.
In bash, put the folder in quotes too, or it loses its `\`. In cmd.exe, use double quotes: `"^IMG_(\d+)" "holiday-$1"`. Windows
PowerShell 5.1 drops an empty argument, `''`; PowerShell 7 passes it on. In the replacement, write `${1}` for the group when a
digit follows it: `$10` would be the tenth group.

This is what two mistakes look like, with the script saved as `step.reqq`:

```text
> reqq step.reqq C:\Photos '^IMG_'
usage: rename [-go] folder pattern replacement
> reqq step.reqq C:\Photos '^IMG_(' x
The pattern is not right: Invalid pattern '^IMG_(' at offset 6. Not enough )'s.
```

## Use a real folder

Now the names come from the disk. The pieces below, put together, are [the whole script](#the-whole-script). Try it on a copy of a
folder first.

A script reaches only a [safe core](../../language/command.md#grants-a-script-asks-for) of
.NET; files are not in it. The script says what it needs at the top, with
[`use`](../../language/syntax.md#use), and you grant it with `--allow`. If you leave the options out at a console, `reqq` asks, and `a` settles it for good.
Too strict for you? [Turn it off](../../language/command.md#no-sandbox).

<!-- from: samples/rename.reqq -->
```rexx
use System.IO.Directory, System.IO.File, System.IO.Path, System.IO.IOException, System.UnauthorizedAccessException
```

`--allow System.IO` grants the `System.IO` namespace, which holds `Directory`, `File`, `Path` and `IOException`.
`UnauthorizedAccessException` is in `System`, so it needs an option of its own. Both are in the commands at the top of this
page. The line with `use` only states the needs: it grants nothing.

The list of names is now read from the folder:

<!-- from: samples/rename.reqq -->
```rexx
files = Directory.GetFiles(folder)
	.Select(lam f to Path.GetFileName(f))
	.Order(StringComparer.OrdinalIgnoreCase)
renames = files
	.Select(lam f to (old: f, new: change.Replace(f, replacement)))
	.Where(.new <> .old)
	.ToArray() -- worked out once, and used several times below
```

`Directory.GetFiles` gives full paths. `Path.GetFileName` keeps the last part, and `Order` sorts the names, ignoring case. The
rest is the `Select` and `Where` you wrote before.

A new name can be taken by a folder too, so `taken` holds everything in the folder:

<!-- from: samples/rename.reqq -->
```rexx
-- A folder's name is as taken as a file's.
taken = HashSet of string(Directory.GetFileSystemEntries(folder).Select(lam f to Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase)
wanted = HashSet of string(StringComparer.OrdinalIgnoreCase)
```

The procedure gets two more tests, for a new name that is not a file's name at all. For the second it needs `folder`:

<!-- from: samples/rename.reqq -->
```rexx
procedure whatIsWrong(old as string, new as string) as string expose taken, wanted, folder
	-- Windows drops the dots and blanks a name ends in, so 'a.txt.' would be 'a.txt'.
	if new = "" or new <> new.TrimEnd(' ', '.') or new <> Path.GetFileName(new) or new.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 then return "   (not a file's name)"
	-- Windows keeps some names for devices: a file moved to 'NUL' would be gone.
	if Path.GetFullPath(Path.Combine(folder, new)).StartsWith(@"\\.\", Ordinal) then return "   (not a file's name)"
	if not wanted.Add(new) then return "   (wanted twice)"
	-- A name that only changes its case is taken by the file itself.
	if taken.Contains(new) and not new.Equals(old, OrdinalIgnoreCase) then return "   (taken)"
	return ""
end whatIsWrong
```

It refuses an empty name; a name with a folder in it, such as `../IMG` (`Path.GetFileName` would give something else); a name
with a character the system does not allow; and a name that ends in a dot or a blank, which Windows would drop. The second test
refuses a name that Windows keeps for a device, such as `NUL`. It looks like any other name, but a file moved there is gone,
without an error.

## Rename, and say how far it got

With the checks done, the script has three cases. There are problems, or `-go` is missing, or it renames.

<!-- from: samples/rename.reqq -->
```rexx
select
	when problems > 0 then do
		say problems "cannot be done, so nothing was renamed."
		exit 1
	end
	when not go then say renames.Length "to rename: -go does it."
	otherwise
		done = 0
		try
			do (old, new) over renames
				File.Move(Path.Combine(folder, old), Path.Combine(folder, new))
				done += 1
			end
		catch e when e is IOException or e is UnauthorizedAccessException
			say "Stopped:" e.Message
			exit 1
		finally
			say done "renamed."
		end
end
```

[`select`](../../language/syntax.md#select) runs the first `when` whose condition is true, and `otherwise` when none is. So
without `-go`, and only when everything can be done, the script shows the count and changes nothing.

`File.Move` renames a file, and never overwrites one: it fails if the new name exists, for example because another program
made it a moment ago. A move can also fail because a file is open elsewhere. The `catch` takes both kinds of exception
(`when` adds a condition to a [`catch`](../../language/syntax.md#try-catch-and-finally), and `e is IOException` tests the type), and `finally` runs whether the loop
ended well or not, even after `exit`. So the script always says how many files it renamed.

This program shows the same shape on names in memory, with an error of its own, made with `raise`, at the second file:

```rexx
names = ["IMG_001.jpg", "IMG_002.jpg", "IMG_003.jpg"]
done = 0
try
	do name over names
		if name = "IMG_002.jpg" then raise InvalidOperationException("the file is in use")
		done += 1
	end
catch e as InvalidOperationException
	say "Stopped:" e.Message
	exit 1
finally
	say done "renamed."
end
```

```output
Stopped: the file is in use
1 renamed.
```

And here is the real script on a folder where another program holds `IMG_002.jpg` open:

```text
> reqq --allow System.IO --allow System.UnauthorizedAccessException rename.reqq -go C:\Photos '^IMG_(\d+)' 'holiday-$1'
IMG_001.jpg -> holiday-001.jpg
IMG_002.jpg -> holiday-002.jpg
IMG_003.jpg -> holiday-003.jpg
Stopped: The process cannot access the file because it is being used by another process.
1 renamed.
```

The script does not undo the files it already renamed. It tells you where it stopped, and a run without `-go` shows what a new
run would do. Look at that closely: a pattern that also matches the new names, such as `^`, would change them again.

## Tell the caller what happened

`exit` can give a number, the **exit code**, which the program that ran the script can read (`$LASTEXITCODE` in PowerShell, `$?`
in bash). See [exit codes](../../language/command.md#exit-code).

| Code | When |
|---|---|
| 0 | the files were renamed, shown, or there was nothing to change |
| 1 | a new name is not possible, or a rename failed |
| 2 | the arguments are missing, or the pattern is wrong |

A folder that does not exist ends the script with an error from .NET, `DirectoryNotFoundException`, and code 1.

## The whole script

<!-- from: samples/rename.reqq -->
```rexx
-- rename: renames the files of a folder by a regular expression.
--
--   rename [-go] folder pattern replacement
--
-- It only shows what it would do, until -go says to do it. $1 in the replacement is the pattern's first group:
--
--   rename C:\Photos '^IMG_(\d+)' 'holiday-$1'
--
-- An empty replacement takes the text away: '^IMG_' ''. A forgotten one is refused.
--
-- Nothing is renamed when any new name is taken, wanted twice or no file's name. The exit code is then 1.

use System.IO.Directory, System.IO.File, System.IO.Path, System.IO.IOException, System.UnauthorizedAccessException

parse arg first, second, third, fourth
go = first = "-go"
if go then (folder, pattern, replacement) = (second, third, fourth)
else (folder, pattern, replacement) = (first, second, third)
if folder = "" or pattern = "" or replacement is null then do
	warn "usage: rename [-go] folder pattern replacement"
	exit 2
end

try
	change = Regex(pattern)
catch e as RegexParseException
	say "The pattern is not right:" e.Message
	exit 2
end

files = Directory.GetFiles(folder)
	.Select(lam f to Path.GetFileName(f))
	.Order(StringComparer.OrdinalIgnoreCase)
renames = files
	.Select(lam f to (old: f, new: change.Replace(f, replacement)))
	.Where(.new <> .old)
	.ToArray() -- worked out once, and used several times below
if renames.Length = 0 then do
	say "No file's name changes."
	exit
end

-- A folder's name is as taken as a file's.
taken = HashSet of string(Directory.GetFileSystemEntries(folder).Select(lam f to Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase)
wanted = HashSet of string(StringComparer.OrdinalIgnoreCase)
problems = 0
width = renames.Max(.old.Length)
do (old, new) over renames
	problem = whatIsWrong(old, new)
	if problem <> "" then problems += 1
	say old.PadRight(width) "->" new || problem
end

select
	when problems > 0 then do
		say problems "cannot be done, so nothing was renamed."
		exit 1
	end
	when not go then say renames.Length "to rename: -go does it."
	otherwise
		done = 0
		try
			do (old, new) over renames
				File.Move(Path.Combine(folder, old), Path.Combine(folder, new))
				done += 1
			end
		catch e when e is IOException or e is UnauthorizedAccessException
			say "Stopped:" e.Message
			exit 1
		finally
			say done "renamed."
		end
end

-- Why a file cannot get its new name, as the end of its line; empty when it can.
procedure whatIsWrong(old as string, new as string) as string expose taken, wanted, folder
	-- Windows drops the dots and blanks a name ends in, so 'a.txt.' would be 'a.txt'.
	if new = "" or new <> new.TrimEnd(' ', '.') or new <> Path.GetFileName(new) or new.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 then return "   (not a file's name)"
	-- Windows keeps some names for devices: a file moved to 'NUL' would be gone.
	if Path.GetFullPath(Path.Combine(folder, new)).StartsWith(@"\\.\", Ordinal) then return "   (not a file's name)"
	if not wanted.Add(new) then return "   (wanted twice)"
	-- A name that only changes its case is taken by the file itself.
	if taken.Contains(new) and not new.Equals(old, OrdinalIgnoreCase) then return "   (taken)"
	return ""
end whatIsWrong
```

The lines that start with `--` are [comments](../../language/lexical-structure.md#whitespace-and-comments). The header is the
script's manual.

## Make it your own

Copy the script and try these, first without `-go`.

**Ignore case in the pattern.** Change the line `change = Regex(pattern)` to this:

```rexx
change = Regex("^img_", RegexOptions.IgnoreCase)
say change.Replace("IMG_001.jpg", "holiday-")
```

```output
holiday-001.jpg
```

In the script, write `Regex(pattern, RegexOptions.IgnoreCase)`. Then `^img_` also matches `IMG_001.jpg`.

**Rename only one kind of file.** In the `files = …` line, give `GetFiles` a second argument:
`Directory.GetFiles(folder, "*.jpg")`. Leave `taken` as it is, since a new name can clash with any file.

**Ask before renaming.** Put these lines before `select`:

```rexx
-- input: y
go = false
problems = 0
if not go and problems = 0 then do
	say "Type y to rename."
	parse pull answer
	go = answer = "y"
end
say go
```

```output
Type y to rename.
True
```

In the script, you need only the lines from `if` to `end`, since `go` and `problems` are there already. You can write
`renames.Length "to rename. Type y to do it."` as the question.
[`parse pull`](../../language/parsing.md#input-lines) reads a line of input. Any answer but `y`, or no input at all, leaves
`go` as `False`, and the script shows its usual "-go does it" line.
