# Back up a folder

This tutorial builds a script that packs a folder into a zip file named after the time, and keeps only the newest few of those
files. It assumes [Install it, and run a first script](../start/first-script.md).

The finished script is [`samples/backup.reqq`](../../../samples/backup.reqq). This is a real run of it in PowerShell, the third of
three, told to keep 2:

```text
> reqq backup.reqq C:\Photos D:\Backups 2
D:\Backups\C+Photos-2026-12-23-224618.zip 2,930 KB
deleted C+Photos-2026-12-23-224613.zip
```

It needs a folder, a place for the backups, and optionally how many to keep: 7 if you don't say, and 0 keeps them all.

## Grants

The script reads a folder and writes and deletes files. A script may not do that by default, so `reqq` asks before it runs.
Press `a` and it does not ask about that again. You can also [turn the sandbox off](../../language/command.md#no-sandbox). Where
there is no console to ask at, `reqq` prints the `--allow` options to use, and
[the samples' README](../../../samples/README.md#backup) has them ready.

The first three steps touch no files. Save each as a `.reqq` file and run it with `reqq`. The last of them uses
`System.IO.Path`, a type the script names with [`use`](../../language/use.md), which also needs your `a`.

## Name the backup

The name is the folder's whole path and the time. A path has characters that a file name can't have, so a `+` takes their place.
The program takes a fixed time, so that you see the same output; the finished script takes `DateTime.Now`.

```rexx
#culture invariant

folder = @"C:\Users\Ada\Photos"
name = folder.Replace("%", "%25").Replace("+", "%2B").Replace(@":\", "+").Replace(@"\", "+")
time = DateTime(2026, 12, 23, 18, 15, 0)
say $"{name}-{time:yyyy-MM-dd-HHmmss}.zip"
```

```output
C+Users+Ada+Photos-2026-12-23-181500.zip
```

- The last part of the path alone would not do: `C:\Photos` and `E:\Old\Photos` would have the same name, and each would delete the
	backups of the other.
- The first two `Replace`s write a `+` in a folder's own name as `%2B`, and a `%` as `%25`, as web addresses do. So `C:\a+b` and
	`C:\a\b` have different names too.
- The finished script takes `Path.DirectorySeparatorChar` for the `\`, which is `/` on Linux and macOS.
- In an [interpolated string](../../language/strings.md#interpolated-strings), `{time:yyyy-MM-dd-HHmmss}` writes a date in that
	form: year first, then month, day, hour, minute and second, each with a fixed number of digits.
- [`#culture invariant`](../../language/source.md#directives) makes the script write dates and numbers the same on every machine.
	Without it, a machine set to Thai writes the year 2026 as 2569, and the names would not sort with those of another machine.

That form matters. Names written so, sorted as texts, are in the order of their times. The script needs no file dates to know
which backup is oldest.

## Delete only your own

A script that deletes files must be sure which are its own. The folder for backups may hold other files: backups of another
folder, a note, a zip you made by hand. The script deletes a file only if its name is **exactly** one it would have
given: the name it makes of the folder, a date and time in digits, and `.zip`. Here that name is `photos`.

```rexx
#culture invariant

name = "photos"
files = [
	"photos-2026-11-30-090000.zip",
	"photos-2026-12-23-181500.zip",
	"photos-old-2020-01-01-000000.zip",
	"photos-2026-01-05-233000.zip",
	"photos-before-the-move.zip",
	"photos-2026-12-01-120000.zip.txt",
	"photos-2026-12-09-070000.zip"
]

backups = files
	.Where(lam file to isBackup(file))
	.OrderDescending(StringComparer.Ordinal)
do old over backups.Skip(2)
	say "would delete" old
end

procedure isBackup(file as string) as bool expose name
	return Regex.IsMatch(file, $"^{Regex.Escape(name)}-[0-9]{{4}}-[0-9]{{2}}-[0-9]{{2}}-[0-9]{{6}}\\.zip$")
end isBackup
```

```output
would delete photos-2026-11-30-090000.zip
would delete photos-2026-01-05-233000.zip
```

- `Where` keeps the names that `isBackup` accepts. [`lam file to …`](../../language/lambdas.md) is a small function without a name.
- `OrderDescending` puts the newest first, and `Skip(2)` passes over the two to keep. What is left is older.
	`StringComparer.Ordinal` compares character by character, whatever the language of the machine.
- In the pattern, `^` and `$` are the start and the end of the name, so nothing may come before or after. `[0-9]{4}` is four
	digits. The braces are doubled because a single one starts a hole in an interpolated string.
- `Regex.Escape` makes a folder name such as `br[1]` stand for itself and not for a pattern.
- `expose name` lets the procedure see the script's variable `name`
	([variables and `expose`](../../language/procedures.md#variables-and-expose)).

`photos-old-…`, `photos-before-the-move.zip` and `….zip.txt` are not touched.

## Refuse a backup inside the folder

If the backups are inside the folder, each one packs all those before it, and the one being written too. The script refuses
that. `GetRelativePath` says how to get from the folder to the other path. A way that starts by going up with `..`, or that is a
full path of its own, such as another drive, leads outside.

<!--
-- grant: System.IO.Path
-->
```rexx
use System.IO.Path

do where over ["backups", "photos-backups", "photos", "photos/backups", "photos/new/../.."]
	say where "is inside photos:" inside(where, "photos")
end

procedure inside(path as string, folder as string) as bool
	way = Path.GetRelativePath(folder, path)
	return way = "." or not (way = ".." or way.StartsWith(".." || Path.DirectorySeparatorChar) or Path.IsPathRooted(way))
end inside
```

```output
backups is inside photos: False
photos-backups is inside photos: False
photos is inside photos: True
photos/backups is inside photos: True
photos/new/../.. is inside photos: False
```

Looking at whether one path starts with the other would call `photos-backups` inside `photos`. The check compares the paths
only: it does not follow a link or a junction.

## Make the zip

Now the script writes files. `ZipFile.CreateFromDirectory` packs what is in the folder. It takes a while, and it can fail: a
full disk, or a file that another program holds open. A half-written zip must never count as a backup, or deleting could keep it
and remove a good one.

So the zip is written under another name, with `.part` at the end, and renamed when it is whole:

<!-- from: samples/backup.reqq -->
```rexx
-- It has another name until it is whole, so a backup that was cut short never counts as one.
part = target || ".part"
try
	Directory.CreateDirectory(where)
	ZipFile.CreateFromDirectory(folder, part)
	File.Move(part, target)
catch e when e is IOException or UnauthorizedAccessException
	warn "no backup:" e.Message
	if File.Exists(part) then File.Delete(part)
	exit 1
end
say target $"{FileInfo(target).Length / 1024:N0} KB"
```

- `.part` names don't match `isBackup`, so one that is left behind when the script is stopped never counts as a backup. The script
	doesn't delete it later either: do that yourself.
- A link or junction to another folder is followed, and what is there is packed too. One that leads back to the folder itself makes
	the backup fail.
- `File.Move` renames. It runs only if the whole zip was written.
- On a failure the script removes the part, says why and exits with 1. It does not reach the deleting.

Here another program has one of the pictures open:

```text
> reqq backup.reqq C:\Photos D:\Backups 1
no backup: The process cannot access the file 'C:\Photos\2026\two.jpg' because it is being used by another process.
```

The script was told to keep 1, and there were two backups. Both are still there.

## Delete the old ones

Deleting comes last, so it happens **only after the new backup is there**:

<!-- from: samples/backup.reqq -->
```rexx
if keep = 0 then exit
-- The time is written so that the names in order are the backups in order. The new one is kept whatever the others are called.
backups = Directory.GetFiles(where)
	.Where(lam path to path <> target and isBackup(Path.GetFileName(path)))
	.OrderDescending(StringComparer.Ordinal)
failed = false
do old over backups.Skip(keep - 1)
	try
		File.Delete(old)
		say "deleted" Path.GetFileName(old)
	catch e when e is IOException or UnauthorizedAccessException
		warn "not deleted:" e.Message
		failed = true
	end
end
if failed then exit 1
```

- `keep` of 0 ends the script here.
- `GetFiles` gives full paths, so the name is cut off before `isBackup` looks at it.
- The new backup is one of those to keep, so it is left out of the list, and `keep - 1` others stay.
- A file that can't be deleted gets a message, and the loop goes on. The script then exits with 1.

> [!WARNING]
> **Newest means newest by name.**
>
> The names carry the local time. If the clock is set back, as it is when summer time ends, or a file with a matching name has a
> later date, an older backup may be kept in place of a newer one. The backup just made is never deleted.

## The whole script

<!-- from: samples/backup.reqq -->
```rexx
-- backup: packs a folder into a zip file named after the time, and deletes the oldest of its backups.
--
--   backup folder where [keep]
--
--   folder  what to back up
--   where   the folder for the backups, made when it isn't there
--   keep    how many backups to keep, 7 unless given; 0 keeps them all
--
-- It deletes only files with the names it gives itself, 'C+Photos-2026-12-23-181500.zip' for C:\Photos, and
-- only once the new backup is there. The exit code is 1 when something failed, and 2 for a wrong command line.

#culture invariant

use System.IO, System.IO.Compression.ZipFile, System.UnauthorizedAccessException

keep = 7
if args.Length < 2 or args.Length > 3 or (args.Length = 3 and not int.TryParse(args[2], out keep)) or keep < 0 then do
	warn "usage: backup folder where [keep]"
	exit 2
end
folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[0]))
where = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[1]))
if not Directory.Exists(folder) then do
	warn "there is no folder" folder
	exit 1
end
-- Each backup would hold all those before it, and the one being written.
if inside(where, folder) then do
	warn "the backups can't be in the folder itself"
	exit 2
end

-- From the whole path: by its last part alone, two folders called Photos would delete each other's backups.
name = folder.Replace("%", "%25").Replace("+", "%2B").Replace(@":\", "+").Replace($"{Path.DirectorySeparatorChar}", "+")
stamp = $"{DateTime.Now:yyyy-MM-dd-HHmmss}"
target = Path.Combine(where, $"{name}-{stamp}.zip")

-- It has another name until it is whole, so a backup that was cut short never counts as one.
part = target || ".part"
try
	Directory.CreateDirectory(where)
	ZipFile.CreateFromDirectory(folder, part)
	File.Move(part, target)
catch e when e is IOException or UnauthorizedAccessException
	warn "no backup:" e.Message
	if File.Exists(part) then File.Delete(part)
	exit 1
end
say target $"{FileInfo(target).Length / 1024:N0} KB"

if keep = 0 then exit
-- The time is written so that the names in order are the backups in order. The new one is kept whatever the others are called.
backups = Directory.GetFiles(where)
	.Where(lam path to path <> target and isBackup(Path.GetFileName(path)))
	.OrderDescending(StringComparer.Ordinal)
failed = false
do old over backups.Skip(keep - 1)
	try
		File.Delete(old)
		say "deleted" Path.GetFileName(old)
	catch e when e is IOException or UnauthorizedAccessException
		warn "not deleted:" e.Message
		failed = true
	end
end
if failed then exit 1

procedure isBackup(file as string) as bool expose name
	return Regex.IsMatch(file, $"^{Regex.Escape(name)}-[0-9]{{4}}-[0-9]{{2}}-[0-9]{{2}}-[0-9]{{6}}\\.zip$")
end isBackup

-- Whether a folder is another one, or somewhere below it. Neither path has a link followed.
procedure inside(path as string, folder as string) as bool
	way = Path.GetRelativePath(folder, path)
	return way = "." or not (way = ".." or way.StartsWith(".." || Path.DirectorySeparatorChar) or Path.IsPathRooted(way))
end inside
```

Besides the steps above:

- `int.TryParse(args[2], out keep)` reads the number of backups to keep, and refuses a text that is none. A wrong command line
	exits with 2.
- `GetFullPath` makes both paths full, and a folder that isn't there ends the script with 1.
- The name is taken as you type it. `Photos` and `photos` are the same folder on Windows, but their backups don't count as
	each other's, so type it the same way each time.

## Make it your own

- **Use UTC for the time**, `DateTime.UtcNow` in place of `DateTime.Now`, so that summer time does not disturb the order. Do it
	before the first backup: the names of old and new backups are compared.
- **Keep more or fewer by default**: change `keep = 7`.
- **Run it every night**: see [Schedules and CI](../how-to/schedule-and-ci.md). A scheduled run cannot ask, so give it its
	grants.

For more on files, see [Files](../how-to/files.md). For why a script has to ask, see
[The sandbox](../concepts/sandbox.md).
