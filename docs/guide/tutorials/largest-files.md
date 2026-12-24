# Find the largest files in a folder

This tutorial builds a script that lists the largest files in a folder and in the folders in it, for when a disk fills up and you
want to know why. It only reads.

The finished script is [`samples/largest.reqq`](../../../samples/largest.reqq). This is a real run of it on a folder of photos,
asking for the four largest files:

```text
> reqq --allow System.IO largest.reqq Photos 4
    1.9 MB  movie.mp4
  242.2 KB  2025\beach.jpg
  242.2 KB  backup\beach (1).jpg
  242.2 KB  beach.jpg
    2.9 MB  in 7 files
```

You need [the `reqq` command](../../language/command.md) and some experience with scripting. Save each program below as
`step.reqq` and run `reqq step.reqq`, with arguments where the text gives them.

## Read the arguments

The script takes a folder and, if you like, how many files to list. Run this step as `reqq step.reqq Photos`.

<!--
-- argument: Photos
-->
```rexx
if args.Length = 0 then do
	warn "usage: largest folder [how many]"
	exit 2
end

folder = args[0]
most = 10
if args.Length > 1 then most = int.TryParse(args[1]) otherwise 0
if most < 1 then do
	warn "How many to list is a number from 1."
	exit 2
end

say "Folder:" folder
say "To list:" most
```

```output
Folder: Photos
To list: 10
```

- [`args`](../../language/parsing.md#args) is the script's arguments as an array of strings, counted from 0. `args[0]` is the
	first one. Asking for one that was not passed is an error, so the script looks at `args.Length` first.
- `most = 10` is the default. A second argument replaces it.
- `int.TryParse` is .NET's. In Reqq, with the text alone, it gives the number, or `null` when the text is not one.
- [`otherwise`](../../language/syntax.md#expressions) gives the value to use instead of a `null`. Here that is `0`, so one
	test, `most < 1`, catches `lots`, `2.5`, `0` and `-3`.
- [`warn`](../../language/syntax.md#warn) writes to the error output, and `exit 2` ends the script with that
	[exit code](../../language/command.md#exit-code).

Check the arguments before you start the work:

```text
> reqq step.reqq
usage: largest folder [how many]
> reqq step.reqq Photos lots
How many to list is a number from 1.
```

## Write a size people can read

A file's size is a number of bytes. `248000` is harder to read than `242.2 KB`, so the script has a
[procedure](../../language/syntax.md#procedure), a function with a name, that turns one into the other.

```rexx
say size(6)
say size(1536)
say size(2000000)

procedure size(bytes as long) as string
	if bytes < 1024 then return $"{bytes} B"
	amount = double(bytes)
	do unit over ["KB", "MB", "GB"]
		amount /= 1024
		if amount < 1023.95 then return $"{amount:0.0} {unit}"
	end
	return $"{amount / 1024:0.0} TB"
end size
```

```output
6 B
1.5 KB
1.9 MB
```

- `bytes as long` takes a 64-bit number, since a file can be larger than an `int` can count. `as string` is what the procedure
	returns.
- `$"…"` is an [interpolated string](../../language/lexical-structure.md#interpolated-strings): the code between braces is put
	into the text. After a `:` comes a .NET format, and `0.0` means one digit after the point.
- `double(bytes)` makes a number with decimals, so that dividing keeps them.
- [`do unit over […]`](../../language/do.md#over-a-collection) divides by 1024 for one unit after the other, and returns at the
	first that gives a number below 1023.95. From there up, one decimal would round to `1024.0`.

## Sort, and take the first ones

Here the files are made up in the program. Each is a
[tuple](../../language/syntax.md#types-in-expressions), two values kept together, with the names `name` and `size`.

```rexx
files = [(name: "notes.txt", size: 6L), (name: "movie.mp4", size: 2000000L),
	(name: "beach.jpg", size: 248000L), (name: "dog.jpg", size: 101500L)]

do file over files.OrderByDescending(.size).ThenBy(.name, StringComparer.Ordinal).Take(3)
	say $"{file.size,10}  {file.name}"
end
say $"{files.Sum(.size),10}  bytes in {files.Length} files"
```

```output
   2000000  movie.mp4
    248000  beach.jpg
    101500  dog.jpg
   2349506  bytes in 4 files
```

- `OrderByDescending`, `ThenBy`, `Take` and `Sum` are .NET's LINQ methods. They sort by size, largest first, then by name where
	two sizes are equal, keep three, and add up.
- `.size` is a [terse lambda](../../language/syntax.md#terse-lambdas): a name with a dot in front is a member of each item.
	`OrderByDescending(.size)` means "order by each file's size".
- `StringComparer.Ordinal` compares names character by character, so equal sizes come in the same order whatever your language
	settings are.
- `,10` in a hole is a width: the value is padded with blanks on the left to 10 characters, so the column lines up. A negative
	width, `,-10`, pads on the right.
- The `L` in `6L` makes the number a `long`, as a file's size is.

## Ask .NET for the files

Now the files come from the disk. A script reaches only a safe core of .NET, and files are not in it, so you grant them:
`--allow System.IO`. Run without it at a console, `reqq` asks, and `a` settles it for good. Too strict for you?
[Turn it off](../../language/command.md#no-sandbox).

Run this as `reqq --allow System.IO step.reqq Photos`, with a folder of your own.

<!--
-- grant: System.IO.Directory System.IO.DirectoryInfo System.IO.FileInfo System.IO.EnumerationOptions System.IO.FileAttributes
-- argument: no-such-folder
-->
```rexx
use System.IO.Directory, System.IO.DirectoryInfo, System.IO.FileInfo, System.IO.EnumerationOptions, System.IO.FileAttributes

folder = args[0]
if not Directory.Exists(folder) then do
	say "There is no folder" folder
	exit 1
end

everywhere = EnumerationOptions()
everywhere.RecurseSubdirectories = true
everywhere.IgnoreInaccessible = true
everywhere.AttributesToSkip = ReparsePoint
files = DirectoryInfo(folder).EnumerateFiles("*", everywhere).ToArray() -- the disk is read once, and the files used several times below
say files.Length "files," files.Sum(.Length) "bytes"
```

With a folder that isn't there, it prints:

```output
There is no folder no-such-folder
```

With the folder of photos:

```text
7 files, 3048500 bytes
```

- [`use`](../../language/syntax.md#use) states what the script needs, so that `reqq` can ask for all of it at once. It grants
	nothing.
- `DirectoryInfo(folder)` makes a .NET object for the folder. Reqq has no `new`.
- `EnumerateFiles` gives a `FileInfo` for each file, which knows its `Length` and its `FullName`, the whole path. `"*"` means
	every name.
- `EnumerateFiles` goes through the folders again each time its result is used. `ToArray` keeps the files, since the script uses
	them more than once.

### Folders you may not read

The short way to ask for every file stops at the first folder you may not read:

```text
> type all.reqq
say Directory.GetFiles(args[0], "*", SearchOption.AllDirectories).Length
> reqq --allow System.IO all.reqq C:\Photos
all.reqq(1,1): error UnauthorizedAccessException: Access to the path 'C:\Photos\private' is denied.
```

With `EnumerationOptions` and `IgnoreInaccessible`, .NET passes over such a folder and goes on. It is on already in a new
`EnumerationOptions`; the script sets it so that a reader sees it. Nothing says what was passed over. If the folder you name is
itself one you may not read, the count is 0.

### Files that are left out

.NET has a say in what is listed. A new `EnumerationOptions` skips what is marked **hidden** or **system**, and doesn't look
inside a hidden folder. Such files can fill a disk, so the script replaces that with `AttributesToSkip = ReparsePoint`.

A **reparse point** is how Windows marks a link, such as a junction or a symbolic link. So hidden and system files count, and
a link to another folder isn't followed: what it leads to is not listed, or not listed twice. Links to files are left out too,
and so is anything else Windows marks as a reparse point.

The total can differ from what the disk holds. A *hard link*, a second name for a file, is listed and counted as a file of its
own. A OneDrive file that is only online counts in full, though it takes no room; with
`ReparsePoint or FileAttributes(0x400000)` as the setting, such files are left out.

## The report

The last part is the loop from before, with real files. The script keeps the sum of all sizes for its last line:

<!-- from: samples/largest.reqq -->
```rexx
total = files.Sum(.Length)
```

`Path.GetRelativePath` shortens each path to the part below the folder you named:

<!-- from: samples/largest.reqq -->
```rexx
do file over files.OrderByDescending(.Length).ThenBy(.FullName, StringComparer.Ordinal).Take(most)
	say $"{size(file.Length),10}  {Path.GetRelativePath(folder, file.FullName)}"
end
say $"{size(total),10}  in {files.Length} files"
```

A hole holds any expression, here a call of `size`.

## The whole script

<!-- from: samples/largest.reqq -->
```rexx
-- largest: the largest files in a folder and the folders in it.
--
--   largest folder [how many to list, 10 unless given]
--
-- Hidden files count too. A folder that may not be read is left out, and so is a link to another folder.

use System.IO.Directory, System.IO.DirectoryInfo, System.IO.FileInfo, System.IO.Path, System.IO.EnumerationOptions, System.IO.FileAttributes

if args.Length = 0 then do
	warn "usage: largest folder [how many]"
	exit 2
end

folder = args[0]
most = 10
if args.Length > 1 then most = int.TryParse(args[1]) otherwise 0
if most < 1 then do
	warn "How many to list is a number from 1."
	exit 2
end
if not Directory.Exists(folder) then do
	warn "There is no folder" folder
	exit 1
end

everywhere = EnumerationOptions()
everywhere.RecurseSubdirectories = true
everywhere.IgnoreInaccessible = true
everywhere.AttributesToSkip = ReparsePoint
files = DirectoryInfo(folder).EnumerateFiles("*", everywhere).ToArray() -- the disk is read once, and the files used several times below
total = files.Sum(.Length)

do file over files.OrderByDescending(.Length).ThenBy(.FullName, StringComparer.Ordinal).Take(most)
	say $"{size(file.Length),10}  {Path.GetRelativePath(folder, file.FullName)}"
end
say $"{size(total),10}  in {files.Length} files"

-- A number of bytes as people read it: 1536 is 1.5 KB.
procedure size(bytes as long) as string
	if bytes < 1024 then return $"{bytes} B"
	amount = double(bytes)
	do unit over ["KB", "MB", "GB"]
		amount /= 1024
		if amount < 1023.95 then return $"{amount:0.0} {unit}"
	end
	return $"{amount / 1024:0.0} TB"
end size
```

## Make it your own

**Leave out hidden and system files.** `AttributesToSkip` is a set of flags, values of an enum that can be combined, and `or`
puts them together:

<!--
-- grant: System.IO.EnumerationOptions System.IO.FileAttributes
-->
```rexx
everywhere = EnumerationOptions()
everywhere.AttributesToSkip = Hidden or System or ReparsePoint
say everywhere.AttributesToSkip
```

```output
Hidden, System, ReparsePoint
```

In the script, change the line that sets `AttributesToSkip` to the second line here. Links are still left out.

**List only one kind of file.** Give `EnumerateFiles` another pattern: `"*.mp4"` in place of `"*"`. The total is then that of
those files.

**List only what is over a size.** Put `.Where(.Length > 100_000_000)` after `files` in the `do file over` line, for files over
100 million bytes. The last line still counts every file.

To find files that take space twice, go on to [Find duplicate files](duplicate-files.md).
