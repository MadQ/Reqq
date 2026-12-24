# Find duplicate files

This tutorial builds a script that lists the files in a folder, and in the folders in it, that have the same content. The names
and dates don't matter. It deletes nothing.

The finished script is [`samples/duplicates.reqq`](../../../samples/duplicates.reqq). This is a real run of it on a folder of
photos, with the [grants](../../language/command.md#grants-a-script-asks-for) it needs as options, in double quotes, which work in
cmd and PowerShell. The part after the comma names the .NET library that has the type:

```text
> reqq --allow System.IO --allow System.UnauthorizedAccessException --allow "System.Security.Cryptography.SHA256, System.Security.Cryptography" duplicates.reqq Photos
248000 bytes each:
    2025\beach.jpg
    backup\beach (1).jpg
    beach.jpg
101500 bytes each:
    backup\dog.jpg
    dog.jpg
Copies: 3, which take 597500 bytes.
```

It assumes [Find the largest files in a folder](largest-files.md). Save each program below as `step.reqq` and run `reqq step.reqq`.

## Skip what you don't have to read

Comparing every file with every other would read the whole disk. But two files of different sizes can't have the same content,
and .NET gives the size along with the name. So a file whose size no other file has is never opened. This step groups a made-up
list of files by size:

```rexx
files = [(name: "beach.jpg", size: 248000L), (name: "cat.jpg", size: 101500L), (name: "movie.mp4", size: 2000000L),
	(name: "dog.jpg", size: 101500L), (name: "beach (1).jpg", size: 248000L)]

sameSize = files
	.GroupBy(.size)
	.Where(.Count() > 1)
	.OrderByDescending(.Key)

do group over sameSize
	say group.Key "bytes:"
	do file over group
		say "   " file.name
	end
end
```

```output
248000 bytes:
    beach.jpg
    beach (1).jpg
101500 bytes:
    cat.jpg
    dog.jpg
```

- `GroupBy(.size)` makes one group for each size. A group has a `Key`, here the size, and is itself the list of its files.
- `Where(.Count() > 1)` drops the group of one, `movie.mp4`, and `OrderByDescending(.Key)` puts the largest first.

The same size doesn't make two files the same. The content decides.

## Let a hash stand for the content

A **hash** is a short value of fixed length worked out from the content. The same content gives the same hash. With
SHA-256, two different contents giving the same hash is so unlikely that you can treat the hash as the content.

So the script groups the files of one size a second time, by their hash. This step uses text in the program in place of files.
`hashOf` gives `null` for a file it can't read, and here an empty content stands for one:

<!--
-- grant: System.Security.Cryptography.SHA256,System.Security.Cryptography
-->
```rexx
files = [(name: "cat.jpg", content: "whiskers"), (name: "beach.jpg", content: "sand"),
	(name: "locked.jpg", content: ""), (name: "copy.jpg", content: "sand")]
unread = 0

do same over files.GroupBy(hashOf(.content))
	if same.Key is null then unread += same.Count()
	else if same.Count() > 1 then do
		say same.Key.Substring(0, 16)
		do file over same
			say "   " file.name
		end
	end
end
say "Not read:" unread

procedure hashOf(content as string) as string?
	if content = "" then return null    -- stands for a file that cannot be read
	return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)))
end hashOf
```

```output
F79D7D24558304D8
    beach.jpg
    copy.jpg
Not read: 1
```

- `GroupBy(hashOf(.content))` calls `hashOf` for each file and puts files with the same result together.
- The files with no hash form one group, whose `Key` is `null`. They are not copies of each other, so the script counts them in
	`unread` instead. It uses that number to avoid saying "No two files are the same." when it couldn't read them all.
- Of a set of equal files you need one, so the others, `Count() - 1` of them, are the copies.

`SHA256` is not in the safe core. At a console, `reqq` asks for it, and `a` settles it for good. Too strict for you?
[Turn it off](../../language/command.md#no-sandbox).

## Read the files, and go on when one fails

Another program may have a file locked, or you may not be allowed to read it. One such file must not stop the search, so
`hashOf` handles the error itself. Files need grants too, and `reqq` asks for them:

<!--
-- grant: System.IO.File System.IO.IOException System.UnauthorizedAccessException
-- grant: System.Security.Cryptography.SHA256,System.Security.Cryptography
-->
```rexx
use System.IO.File, System.IO.IOException, System.UnauthorizedAccessException, System.Security.Cryptography.SHA256

content = hashOf("no-such-file.jpg")
if content is null then say "no hash"
else say content

procedure hashOf(path as string) as string?
	try
		do using stream = File.OpenRead(path)
			return Convert.ToHexString(SHA256.HashData(stream))
		end
	catch e when e is IOException or e is UnauthorizedAccessException
		say "Not read:" path
		return null
	end
end hashOf
```

```output
Not read: no-such-file.jpg
no hash
```

A file that isn't there raises a kind of `IOException`. The script writes its message with `warn`, so it stays out of a saved
list.

- [`do using`](../../language/do.md#do-address-and-do-using) gives the open file a name and closes it when the block ends,
	however it ends.
- `SHA256.HashData(stream)` reads the file a piece at a time, so a large file doesn't have to fit in memory.
- [`try … catch … end`](../../language/syntax.md#try-catch-and-finally) handles an error. `when` limits it to the two kinds
	that reading a file is expected to give.

## Put it together

The script takes the files from disk, as [the first tutorial](largest-files.md#ask-net-for-the-files) does, and groups them by
size. It leaves out empty files, which are all the same and take no room. One setting differs:

<!-- from: samples/duplicates.reqq -->
```rexx
everywhere.AttributesToSkip = Hidden or System or ReparsePoint or FileAttributes(0x400000)
```

`AttributesToSkip` is a set of flags, values of an enum that can be combined, and `or` puts them together.

- `Hidden or System`: these are left alone, since the list is for clearing up.
- `ReparsePoint`: Windows' mark for a junction or a symbolic link. Through a junction to a folder that is also searched, each
	file would show twice, and deleting the "copy" would delete the file.
- `FileAttributes(0x400000)`: Windows' mark for a file that is only online, as OneDrive keeps them, which .NET has no name for.
	Reading such a file downloads it.

## The whole script

<!-- from: samples/duplicates.reqq -->
```rexx
-- duplicates: the files in a folder, and the folders in it, that have the same content.
--
--   duplicates folder
--
-- It only lists them, the copies of one file together, and deletes nothing. Left out are hidden and
-- system files, links to files and folders, files that are only online, and folders that may not be read.

use System.IO.Directory, System.IO.DirectoryInfo, System.IO.File, System.IO.FileInfo, System.IO.Path, System.IO.EnumerationOptions
use System.IO.FileAttributes, System.IO.IOException, System.UnauthorizedAccessException, System.Security.Cryptography.SHA256

parse arg folder
if folder = "" then do
	warn "usage: duplicates folder"
	exit 2
end
if not Directory.Exists(folder) then do
	warn "There is no folder" folder
	exit 1
end

everywhere = EnumerationOptions()
everywhere.RecurseSubdirectories = true
everywhere.IgnoreInaccessible = true
-- A link to a folder shows its files a second time. They are no copies: deleting one deletes the file.
-- 0x400000 is how Windows marks a file that is only online, as OneDrive keeps them: reading it would download it.
everywhere.AttributesToSkip = Hidden or System or ReparsePoint or FileAttributes(0x400000)

-- Files of different sizes differ, so only those that share a size are read. Empty files are all the same, and take no room.
sameSize = DirectoryInfo(folder).EnumerateFiles("*", everywhere)
	.Where(.Length > 0)
	.GroupBy(.Length)
	.Where(.Count() > 1)
	.OrderByDescending(.Key)

copies = 0
wasted = 0L
unread = 0
do group over sameSize
	do same over group.OrderBy(.FullName, StringComparer.Ordinal).GroupBy(hashOf(.FullName))
		if same.Key is null then unread += same.Count()
		else if same.Count() > 1 then do
			say group.Key "bytes each:"
			do file over same
				say "   " Path.GetRelativePath(folder, file.FullName)
			end
			copies += same.Count() - 1
			wasted += (same.Count() - 1) * group.Key
		end
	end
end

if copies > 0 then say $"Copies: {copies}, which take {wasted} bytes."
else if unread = 0 then say "No two files are the same."
else say "No copies among the files that could be read."

-- What stands for a file's content: two files with the same one are the same. Null when it cannot be read.
procedure hashOf(path as string) as string?
	try
		do using stream = File.OpenRead(path)
			return Convert.ToHexString(SHA256.HashData(stream))
		end
	catch e when e is IOException or e is UnauthorizedAccessException
		warn "Not read:" e.Message
		return null
	end
end hashOf
```

`parse arg folder` puts the [argument](../../language/parsing.md#script-arguments) into `folder`. What the header names as left
out is left out without a word.

## Clear up safely

Save the list and read it before you touch a file. The warnings stay on the screen:

```powershell
reqq duplicates.reqq Photos > copies.txt
```

In Windows PowerShell 5.1, run `[Console]::OutputEncoding = [Text.Encoding]::UTF8` first, or letters such as é are saved wrong.
PowerShell 7 doesn't need it.

> [!CAUTION]
> **Two names can be one file.**
>
> A *hard link* is a second name for the same file. The script lists the two names as copies, but deleting one frees nothing.
> `fsutil hardlink list Photos\movie.mp4` shows all the names of a file.

The setting above keeps junctions and symbolic links out of the list. Keep it that way. Then:

- **Find the files.** Names in the list start at the folder you searched: `dog.jpg` is `Photos\dog.jpg`.
- **Keep one of each set.** The script doesn't say which one is the original.
- **Use `-LiteralPath`** in PowerShell, with `Get-FileHash`, `Move-Item` and `Remove-Item`. Without it, `[1]` in a name is a
	pattern: `photo[1].jpg` means `photo1.jpg`, another file.
- **Check again if time has passed,** since the list shows the files as they were.
- **Move before you delete,** to a folder outside the searched one, and keep the folders apart there: two different files can
	share a name.

```powershell
Get-FileHash -LiteralPath 'Photos\beach.jpg', 'Photos\backup\beach (1).jpg'
New-Item -ItemType Directory Aside\backup
Move-Item -LiteralPath 'Photos\backup\dog.jpg' -Destination 'Aside\backup\dog.jpg'
```

Before you delete what you moved, give it time: a program, a shortcut or a symbolic link may need the file you removed. In a
OneDrive folder, deleting a file deletes it online too.

## Make it your own

**Search hidden and system files too.** Take `Hidden or System or` out of the setting, and keep the rest. Programs keep hidden
files for their own use, so think twice before you remove one.

**Skip small files.** Change `.Where(.Length > 0)` to `.Where(.Length > 100_000)`.

**Show sizes as people read them.** Add the [`size` procedure](largest-files.md#write-a-size-people-can-read), and write
`say size(group.Key) "each:"`.
