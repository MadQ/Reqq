# Files and folders

Short answers for working with files: reading and writing them, finding them, and moving them around. The types are .NET's `File`,
`Directory`, `Path` and `FileInfo`.

Files need a [grant](../../language/command.md#grants-a-script-asks-for). At a console `reqq` asks before the script runs, and `a`
allows it for that script from then on. As an option, `--allow System.IO` grants every type this page takes from `System.IO`:

```powershell
reqq --allow System.IO list.reqq Photos
```

> [!TIP]
> **Too strict for you? Turn it off.**
>
> `reqq --dangerously-grant-all list.reqq` asks nothing for one run, and `reqq --footgun-mode on` asks nothing ever. Then a
> script can do anything you can. See [No sandbox](../../language/command.md#no-sandbox).

Most samples here take their file or folder from the command line. Run without one, they print what they print below, and
touch no file.

A path that isn't complete, such as `notes.txt`, counts from the folder you run `reqq` in, not from the script's folder.

## Read a whole file

`File.ReadAllText` gives the text as one string, and `File.ReadAllLines` gives an array of its lines.

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if File.Exists(path) then do
	say File.ReadAllText(path).Length "characters"
	say File.ReadAllLines(path).Length "lines"
end
else say "There is no such file."
```

```output
There is no such file.
```

A file that isn't there raises `FileNotFoundException`, and a folder that isn't there `DirectoryNotFoundException`.
`catch e as IOException` catches both, and a file that another program has locked. A file you may not read raises
`UnauthorizedAccessException`, and so does changing or deleting a read-only one. A plain `catch e` catches that too; to name the
type needs a grant of its own, `--allow System.UnauthorizedAccessException` or `a` when `reqq` asks. See [errors](errors.md).

## Read a file line by line

`File.ReadLines` reads as the loop asks, so a large file doesn't have to fit in memory.

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if File.Exists(path) then do
	number = 0
	do line over File.ReadLines(path)
		number += 1
		if line.Contains("error", OrdinalIgnoreCase) then say number line
	end
end
else say "There is no such file."
```

```output
There is no such file.
```

- The file stays open until the loop ends. On Windows, writing to it inside the loop raises `IOException`.
- Each use of `File.ReadLines(path)` reads the file again.
- To read what is piped into the script, use [`parse pull`](../../language/parsing.md#input-lines), which needs no grant.

## Write a file

`File.WriteAllText` writes a string, and `File.WriteAllLines` writes each item of a collection as a line. Both make the file, or
replace what it held, without asking. The folder must be there already: [make it](#make-a-folder) first.

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if path is null then say "usage: reqq save.reqq file"
else File.WriteAllLines(path, ["tea", "coffee"])
```

```output
usage: reqq save.reqq file
```

To write a piece at a time, open a `StreamWriter` with [`do using`](../../language/do.md#do-address-and-do-using), which closes
the file however the block ends. It also replaces what the file held, as soon as it opens it:

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if path is null then say "usage: reqq numbers.reqq file"
else do using writer = StreamWriter(path)
	do i = 1 to 3
		writer.WriteLine($"line {i}")
	end
end
```

```output
usage: reqq numbers.reqq file
```

## Add to the end of a file

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if path is null then say "usage: reqq log.reqq file"
else do
	File.AppendAllText(path, "started\n")
	File.AppendAllLines(path, ["tea", "coffee"])
end
```

```output
usage: reqq log.reqq file
```

The file is made if it isn't there. `AppendAllText` adds the text as it is, so write the line end yourself; `AppendAllLines`
uses [the system's](#choose-the-encoding-and-the-line-ends). A `StreamWriter` adds to a file when its second argument is `true`:
`StreamWriter(path, true)`.

## Find out whether something is there

<!--
-- grant: System.IO
-->
```rexx
say File.Exists(".") Directory.Exists(".") Path.Exists(".")
say File.Exists("no-such-file.txt")
```

```output
False True True
False
```

`.` is the current folder. `File.Exists` is true for files only, `Directory.Exists` for folders only, and `Path.Exists` for
either. An empty path gives `False`, not an error.

## List the files of a folder

`Directory.EnumerateFiles` takes a folder and a pattern, where `*` stands for any run of characters and `?` for one, or for none
just before a dot or at the end. `SearchOption.AllDirectories` takes in the folders below. On Windows, capitals in the pattern
don't matter.

<!--
-- grant: System.IO
-->
```rexx
parse arg folder
if Directory.Exists(folder) then do
	do file over Directory.EnumerateFiles(folder, "*.jpg").Order()
		say Path.GetFileName(file)
	end
	say "and in the folders below:"
	do file over Directory.EnumerateFiles(folder, "*.jpg", SearchOption.AllDirectories).Order()
		say Path.GetRelativePath(folder, file)
	end
end
else say "usage: reqq list.reqq folder"
```

```output
usage: reqq list.reqq folder
```

A run on a folder of photos:

```text
> reqq --allow System.IO list.reqq Photos
beach.jpg
dog.jpg
hidden.jpg
and in the folders below:
2025\cat.jpg
beach.jpg
dog.jpg
hidden.jpg
```

- Each item is the file's path, with the folder you gave at its start.
- The order isn't promised, so sort with `Order()` when it matters.
- `Directory.EnumerateDirectories` lists folders in the same way.
- A folder you may not open stops the search with an error. `EnumerationOptions` can skip it, and it also leaves out hidden and
	system files unless told otherwise:

<!--
-- grant: System.IO
-->
```rexx
options = EnumerationOptions()
options.RecurseSubdirectories = true
options.IgnoreInaccessible = true

parse arg folder
if Directory.Exists(folder) then say Directory.EnumerateFiles(folder, "*", options).Count() "files"
else say "usage: reqq count.reqq folder"
```

```output
usage: reqq count.reqq folder
```

## Put a path together and take it apart

`Path` works on the text of a path. The file doesn't have to exist.

<!--
-- grant: System.IO.Path
-->
```rexx
path = "photos/2026/cat.jpg"
say Path.GetFileName(path)
say Path.GetFileNameWithoutExtension(path)
say Path.GetExtension(path)
say Path.ChangeExtension(path, ".png")

say Path.Join("photos/", "cat.jpg")
say Path.Combine("photos/", "/backup")
```

```output
cat.jpg
cat
.jpg
photos/2026/cat.png
photos/cat.jpg
/backup
```

- `Path.Join` puts its parts one after the other, with a separator between them when there is none. `Path.Combine` drops what
	comes before a part that starts at the root, as `/backup` does.
- `Path.GetDirectoryName` gives the folder part, and `Path.GetFullPath` the complete path.
- In a plain string, `\` starts an escape. Write `@"C:\Photos"`, or use `/`, which Windows takes too.

## Find a file that lies beside the script

`script.folder` is the folder of the script's file, so this works from whatever folder the script is run.

<!--
-- grant: System.IO
-->
```rexx
settings = Path.Join(script.folder, "settings.json")
say Path.GetFileName(settings)
if not File.Exists(settings) then say "There are no settings yet."
```

```output
settings.json
There are no settings yet.
```

See [the script's own file](../../language/parsing.md#the-scripts-own-file-script).

## Copy, move and rename

A rename is a move to another name.

<!--
-- grant: System.IO
-->
```rexx
parse arg from, to
if not File.Exists(from) or to is null then say "usage: reqq copy.reqq file newfile"
else do
	File.Copy(from, to)
	File.Move(to, to || ".old")
end
```

```output
usage: reqq copy.reqq file newfile
```

With `a.txt b.txt`, this makes a copy `b.txt` and then renames it to `b.txt.old`. The new name is a file's, not that of a folder to
put it in.

`Copy` and `Move` raise `IOException` when the new name is taken. To replace that file, pass `true` to `Copy`, or
`overwrite: true` to `Move`; what it held is gone. `Directory.Move` moves a folder with all that is in it, to a name that isn't
taken, on the same drive.

.NET has no single call that copies a folder. Copy its files one at a time:

<!--
-- grant: System.IO
-->
```rexx
parse arg from, to
if not Directory.Exists(from) or to is null then say "usage: reqq copytree.reqq folder newfolder"
else do
	do file over Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)
		target = Path.Join(to, Path.GetRelativePath(from, file))
		Directory.CreateDirectory(Path.GetDirectoryName(target))
		File.Copy(file, target, true)
	end
end
```

```output
usage: reqq copytree.reqq folder newfolder
```

The `true` replaces files that the new folder has already, without asking. Leave it out to stop with an `IOException` at the first
one instead. With it, a read-only file there still stops the copy halfway. This copies no empty folders. Don't put the new folder
inside the one you copy.

## Delete a file or a folder

> [!CAUTION]
> **Nothing goes to the Recycle Bin.**
>
> A deleted file is gone. Print what a script would delete, and read that list, before you let it delete.

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if File.Exists(path) then File.Delete(path)
else if Directory.Exists(path) then Directory.Delete(path, true)
else say "There is nothing to delete."
```

```output
There is nothing to delete.
```

`Directory.Delete(path)` deletes an empty folder only. With `true` as second argument it deletes all that is in it too.
A read-only file, or one in use, raises an error, but by then other files in the folder are gone. `File.Delete` does nothing when
the file isn't there.

## Make a folder

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if path is null then say "usage: reqq make.reqq folder"
else Directory.CreateDirectory(path)
```

```output
usage: reqq make.reqq folder
```

`CreateDirectory` makes the folders above it too, and does nothing when the folder is there already.

## Get a file's size and date

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if File.Exists(path) then do
	info = FileInfo(path)
	say info.Name info.Length "bytes"
	say $"changed {info.LastWriteTime:yyyy-MM-dd HH:mm}"
end
else say "There is no such file."
```

```output
There is no such file.
```

A run on one of the photos:

```text
> reqq --allow System.IO size.reqq Photos/beach.jpg
beach.jpg 4 bytes
changed 2026-12-23 22:47
```

`Length` is a `long`. `DirectoryInfo(folder).EnumerateFiles("*")` gives a `FileInfo` for each file, so you can sort or add up by
size, as in [Find the largest files in a folder](../tutorials/largest-files.md).

## Use a temporary file

`Path.GetTempPath` is the system's folder for temporary files, and `Path.GetRandomFileName` makes a name that is unlikely to be
taken. Delete the file in a `finally`, so it goes also when something fails.

<!--
-- grant: System.IO
-->
```rexx
parse arg text
if text is null then say "usage: reqq temp.reqq text"
else do
	temp = Path.Join(Path.GetTempPath(), Path.GetRandomFileName())
	try
		File.WriteAllText(temp, text)
		say FileInfo(temp).Length "bytes"
	finally
		File.Delete(temp)
	end
end
```

```output
usage: reqq temp.reqq text
```

For a folder of your own, `Directory.CreateTempSubdirectory` makes a new, empty one and gives its `DirectoryInfo`.

## Choose the encoding and the line ends

Text is written as UTF-8 without a byte order mark (BOM). Give an `Encoding` as the last argument to write another one. This script
shows the bytes it wrote, in hex:

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if path is null then say "usage: reqq encoding.reqq file"
else do
	File.WriteAllText(path, "café\n")
	say Convert.ToHexString(File.ReadAllBytes(path))
	File.WriteAllText(path, "café\n", Encoding.UTF8)
	say Convert.ToHexString(File.ReadAllBytes(path))
	File.WriteAllText(path, "café\n", Encoding.Latin1)
	say Convert.ToHexString(File.ReadAllBytes(path))
end
```

```output
usage: reqq encoding.reqq file
```

```text
> reqq --allow System.IO encoding.reqq out.txt
636166C3A90A
EFBBBF636166C3A90A
636166E90A
```

- **`Encoding.UTF8` adds a BOM,** the `EFBBBF`. Leave the argument out when the reader of the file doesn't want one.
- **Reading** takes UTF-8, and follows a BOM if there is one. For a file in another encoding, name it:
	`File.ReadAllText(path, Encoding.Latin1)`. Otherwise its letters come out wrong, without an error.
- **Line ends** in `WriteAllText` and `AppendAllText` are the ones in your string: `"\n"` is one line feed.
- **`WriteAllLines`, `AppendAllLines` and `WriteLine`** use the system's line end, `\r\n` on Windows. To choose, join the lines
	yourself, or set a `StreamWriter`'s `NewLine`:

<!--
-- grant: System.IO
-->
```rexx
parse arg path
if path is null then say "usage: reqq unix.reqq file"
else do using writer = StreamWriter(path)
	writer.NewLine = "\n"
	writer.WriteLine("tea")
	writer.WriteLine("coffee")
end
```

```output
usage: reqq unix.reqq file
```

## Not covered here

- [Text](text.md): splitting and searching what you read, and bytes, hex and Base64.
- [Errors](errors.md): catching, cleaning up and exit codes.
- [Running programs](programs.md): handing a file to another program.
- [Read and change a JSON file](../tutorials/json-settings.md), and [From CSV to a report](../tutorials/csv-report.md).
- [Back up a folder, and delete old backups](../tutorials/back-up-a-folder.md), with zip files.
