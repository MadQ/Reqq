# A tool others can use

A script that only you run can be rough. One that others run needs to be told what to do in a few ways, say what went wrong, and
ask for no more than it needs. This tutorial takes a script through that. [A guessing game](guessing-game.md) is a good start if
you have not written a script before.

The finished tool is [`samples/fp.reqq`](../../../samples/fp.reqq), with a module,
[`samples/lib/paths.reqq`](../../../samples/lib/paths.reqq). It takes a path in whatever notation it was copied in, and says the
Windows path it means. This is a real run of it:

```text
> reqq fp.reqq /mnt/c/windows/system32
C:\Windows\System32
> reqq fp.reqq -q c:/windows/nope/x.txt
C:\Windows\nope\x.txt
```

The second path isn't there, so the answer is a best guess, and the script ends with exit code 1. It assumes that you have
[the `reqq` command](../start/first-script.md).

The first steps only work on text. The finished tool also looks at files, which needs a grant: `reqq` asks before it runs, and
answering `a` settles it for this script. You can also [turn the sandbox off](../../language/command.md#no-sandbox). The run
above is one after that answer.

The finished tool is for Windows. The steps work anywhere. Save each step as `step.reqq`.

## Take a name as an argument

The script reads a name, and translates two notations: the `/mnt/c/…` that a WSL shell shows, and the line and column a compiler
puts after a file name. Run it with `reqq step.reqq /mnt/c/reports/summary.cs:12:5`:

<!--
-- argument: /mnt/c/reports/summary.cs:12:5
-->
```rexx
parse arg name
say windowsPath(name)

procedure windowsPath(text as string) as string
	path = text.Trim().Trim('"').Replace('/', '\\')

	-- A compiler writes file:line:column. The first two characters may be a drive, whose colon stays.
	parse var path start +2 body ":" .
	path = start || body

	-- WSL's name for a drive.
	parse caseless var path before @"\mnt\" drive @"\" rest
	if before = "" and drive.Length = 1 then return drive.ToUpperInvariant() || @":\" || rest
	return path
end windowsPath
```

```output
C:\reports\summary.cs
```

- [`parse arg name`](../../language/parsing.md#parse-arg) puts the arguments in `name`.
- `Replace` turns every `/` into `\`. In single quotes, `'\\'` is one character, with the backslash written twice.
- In [`parse var`](../../language/parsing.md#templates), `+2` takes the first two characters, so that the colon of `C:` is not
	seen. `":"` splits at the next one, and `.` drops what follows.
- `caseless` matches `\mnt\` in capitals too. `@"…"` is a string in which a backslash is only a backslash.
- A [procedure](../../language/procedures.md) does the translating, so that the rest of the script can call it.

Git Bash on Windows changes an argument such as `/mnt/c/reports` into a path in its own folder before `reqq` gets it. Put
`MSYS_NO_PATHCONV=1` before the command there, or pipe the name in, as the next step can.

## Read names from input too

A tool is easier to use when it also works in a pipe. With no name as an argument, this one reads names, one to a line. Put
`/mnt/c/reports/summary.cs:12:5`, an empty line and `C:/Photos/2026` in `names.txt`, and run
`Get-Content names.txt | reqq step.reqq`:

<!--
-- input: /mnt/c/reports/summary.cs:12:5
-- input:
-- input: C:/Photos/2026
-->
```rexx
parse arg name
if name <> "" then say windowsPath(name)
else do forever
	parse pull line
	if line is null then leave
	if line.Trim() <> "" then say windowsPath(line)
end

procedure windowsPath(text as string) as string
	path = text.Trim().Trim('"').Replace('/', '\\')

	-- A compiler writes file:line:column. The first two characters may be a drive, whose colon stays.
	parse var path start +2 body ":" .
	path = start || body

	-- WSL's name for a drive.
	parse caseless var path before @"\mnt\" drive @"\" rest
	if before = "" and drive.Length = 1 then return drive.ToUpperInvariant() || @":\" || rest
	return path
end windowsPath
```

```output
C:\reports\summary.cs
C:\Photos\2026
```

[`parse pull`](../../language/parsing.md#input-lines) reads the next line. At the end of the input it gives null, which ends the
loop. An empty line is skipped. In cmd.exe and bash, `reqq step.reqq < names.txt` gives it the file. With neither a name nor
a pipe, the script waits for names you type, until Ctrl+Z and Enter (Ctrl+D on
Linux and macOS).

## Take options, and say how to use it

Options come before the name. This part reads them; the finished script has one more, `-a`. Run it with
`reqq step.reqq -q "C:/My Files"`:

<!--
-- argument: -q
-- argument: C:/My Files
-->
```rexx
quiet = false

parse arg name
do while name.StartsWith('-')
	parse var name option name
	select
		when option = "-q" then quiet = true
		otherwise
			warn "usage: fp [-q] [name]"
			exit 2
	end
end
say "quiet:" quiet
say "name:" name
```

```output
quiet: True
name: C:/My Files
```

`parse arg name` joins the arguments into one text. Each turn of the loop takes the first word off it, so what is left is the
name, blanks included.

An option the script doesn't know gets a **usage line**: the shape of the command, with what is optional in square brackets.
[`warn`](../../language/instructions.md#warn) writes it to the error output, and [`exit 2`](../../language/command.md#exit-code)
ends the script with a code that says it was called wrong:

```text
> reqq step.reqq -x C:/Photos
usage: fp [-q] [name]
```

## Keep warnings apart, and say so with the exit code

Some answers are less sure than others. Here, a path without a drive letter is a guess. The path still goes to the output, the
reason goes to the error output, and the exit code is 1. This time, `names.txt` holds `/mnt/c/reports` and `reports/summary.cs`:

<!--
-- input: /mnt/c/reports
-- input: reports/summary.cs
-->
```rexx
quiet = false
guesses = 0

parse arg name
do while name.StartsWith('-')
	parse var name option name
	select
		when option = "-q" then quiet = true
		otherwise
			warn "usage: fp [-q] [name]"
			exit 2
	end
end

if name <> "" then show(name)
else do forever
	parse pull line
	if line is null then leave
	if line.Trim() <> "" then show(line)
end

if guesses > 0 then exit 1

procedure show(name as string) expose quiet, guesses
	path = windowsPath(name)
	say path
	if Regex.IsMatch(path, "^[A-Za-z]:") then return
	guesses += 1
	if not quiet then warn $"No drive in \"{name}\"; best guess: {path}"
end show

procedure windowsPath(text as string) as string
	path = text.Trim().Trim('"').Replace('/', '\\')

	-- A compiler writes file:line:column. The first two characters may be a drive, whose colon stays.
	parse var path start +2 body ":" .
	path = start || body

	-- WSL's name for a drive.
	parse caseless var path before @"\mnt\" drive @"\" rest
	if before = "" and drive.Length = 1 then return drive.ToUpperInvariant() || @":\" || rest
	return path
end windowsPath
```

```output
C:\reports
reports\summary.cs
No drive in "reports/summary.cs"; best guess: reports\summary.cs
```

A file or a pipe that takes the output gets the paths alone, and the warning stays on the screen:

```text
> Get-Content names.txt | reqq step.reqq > paths.txt
No drive in "reports/summary.cs"; best guess: reports\summary.cs
> Get-Content paths.txt
C:\reports
reports\summary.cs
> $LASTEXITCODE
1
```

- `-q` turns the warnings off. The exit code stays.
- [`expose`](../../language/procedures.md#variables-and-expose) lets `show` read `quiet` and add to `guesses`, which belong to
	the script.
- `$"…"` is a string with holes, and `\"` is a quote inside it.

In bash, the code is `$?`, and in cmd.exe `%errorlevel%`.

## Make the translation a module

Other scripts may want to translate paths too. A **module** is a file of procedures that scripts load with
[`requires`](../../language/requires.md). Save this as `lib/paths.reqq`, in a `lib` folder beside the script:

```rexx
-- module: lib/paths.reqq
procedure windowsPath(text as string) as string
	path = text.Trim().Trim('"').Replace('/', '\\')

	-- A compiler writes file:line:column. The first two characters may be a drive, whose colon stays.
	parse var path start +2 body ":" .
	path = start || body

	-- WSL's name for a drive.
	parse caseless var path before @"\mnt\" drive @"\" rest
	if before = "" and drive.Length = 1 then return drive.ToUpperInvariant() || @":\" || rest
	return path
end windowsPath
```

The script then starts with `requires`, and has no `windowsPath` of its own:

<!--
-- input: /mnt/c/reports
-- input: reports/summary.cs
-->
```rexx
requires "lib/paths.reqq"

quiet = false
guesses = 0

parse arg name
do while name.StartsWith('-')
	parse var name option name
	select
		when option = "-q" then quiet = true
		otherwise
			warn "usage: fp [-q] [name]"
			exit 2
	end
end

if name <> "" then show(name)
else do forever
	parse pull line
	if line is null then leave
	if line.Trim() <> "" then show(line)
end

if guesses > 0 then exit 1

procedure show(name as string) expose quiet, guesses
	path = windowsPath(name)
	say path
	if Regex.IsMatch(path, "^[A-Za-z]:") then return
	guesses += 1
	if not quiet then warn $"No drive in \"{name}\"; best guess: {path}"
end show
```

```output
C:\reports
reports\summary.cs
No drive in "reports/summary.cs"; best guess: reports\summary.cs
```

- The path of a module is found from the folder of the file that requires it, not from the folder you are in.
- A module holds procedures and constants. It sees none of the script's variables, so give it what it needs as arguments.

## Look at the disk

The finished module knows more notations: its `windowsPath` also takes `file:` URIs, `~` for your home folder, and others
listed in [the file](../../../samples/lib/paths.reqq), and gets the home folder as
a second argument. Then it asks the disk. Its `resolve` gives back two things, the path and
what is wrong with it, as a [tuple](../../language/tuples.md):

<!-- from: samples/lib/paths.reqq -->
```rexx
procedure resolve(text as string) as (path as string, problem as string)
	path = onDrive(windowsPath(text, homeFolder()))
	(full, problem) = spelledAsOnDisk(path)
	if problem = "" then return (full, "")

	found = findAll(text)
	if found.Count > 0 then return (found[0], "")
	return (full, problem)
end resolve
```

`show` in the tool takes the two apart with `(path, problem) = …`. An empty `problem` means the path is sure:

<!-- from: samples/fp.reqq -->
```rexx
	(path, problem) = resolve(name)
	say path
	if problem = "" then return
	guesses += 1
	if not quiet then warn $"{problem} (for \"{name}\"; best guess: {path})"
```

A script of your own can use the module the same way. Save this as `where.reqq`, beside the `lib` folder that has the
finished `paths.reqq`. It needs the same grants as the tool:

```text
requires "lib/paths.reqq"

parse arg name
(path, problem) = resolve(name)
say path
if problem <> "" then warn problem
```

```text
> reqq where.reqq /mnt/c/windows/system32
C:\Windows\System32
> reqq where.reqq c:/nope
C:\nope
Could not find 'C:\nope'.
```

## Ask for what you need

A script reaches only a safe part of .NET until you grant more. A [`use`](../../language/use.md) at the top of a file names what
it needs, so a reader sees it and `reqq` can ask for all of it at once. The finished module starts with this:

<!-- from: samples/lib/paths.reqq -->
```rexx
use System.Uri, System.Environment, System.IO.Path, System.IO.Directory
use System.IO.IOException, System.UnauthorizedAccessException
```

At a console, `reqq` shows these and asks before anything runs. Answer `a`, and it does not ask again for this script. You are
free to decide otherwise: [turn the sandbox off](../../language/command.md#no-sandbox).

Where there is no one to ask, such as in a scheduled task, `--no-ask` makes `reqq` fail instead, and its last line says which
options grant what is missing:

```text
> reqq --no-ask fp.reqq c:/windows
…
reqq: to grant what the script needs, run it with --allow "System.Uri, System.Private.Uri" --allow System.Environment --allow System.IO.Path --allow System.IO.Directory --allow System.IO.IOException --allow System.UnauthorizedAccessException
```

Put those options before the script's path:

```powershell
reqq --allow "System.Uri, System.Private.Uri" --allow System.Environment --allow System.IO.Path --allow System.IO.Directory `
	--allow System.IO.IOException --allow System.UnauthorizedAccessException fp.reqq /mnt/c/windows/system32
```

[Run from a scheduled task](../start/run-scripts.md#run-it-from-a-scheduled-task) and
[Schedules and CI](../how-to/schedule-and-ci.md) have the rest.

## The whole tool

<!-- from: samples/fp.reqq -->
```rexx
-- fp: the full Windows path of a name, whatever notation it is in.
--
--   fp [-a] [-q] [name]
--
-- With no name, it reads names from standard input, one a line.
--   -a  every place a bare name is found in, the current folder and PATH, not only the first
--   -q  says nothing about a path that was not found
--
-- The exit code is 1 when a path is only a best guess, and 2 for an unknown option.

requires "lib/paths.reqq"

everywhere = false
quiet = false
guesses = 0

parse arg name
do while name.StartsWith('-')
	parse var name option name
	select
		when option = "-a" then everywhere = true
		when option = "-q" then quiet = true
		otherwise
			warn "usage: fp [-a] [-q] [name]"
			exit 2
	end
end

if name <> "" then show(name)
else do forever
	parse pull line
	if line is null then leave
	if line.Trim() <> "" then show(line)
end

if guesses > 0 then exit 1

procedure show(name as string) expose everywhere, quiet, guesses
	if everywhere then do
		found = findAll(name)
		do path over found
			say path
		end
		if found.Count > 0 then return
	end

	(path, problem) = resolve(name)
	say path
	if problem = "" then return
	guesses += 1
	if not quiet then warn $"{problem} (for \"{name}\"; best guess: {path})"
end show
```

Its module is [`samples/lib/paths.reqq`](../../../samples/lib/paths.reqq). The comment at the top is the tool's help: the shape of
the command, each option, and what the exit codes mean. With `-a`, it lists every file or folder that a bare name such as
`notepad` can mean, in the current folder and on the `PATH`.

## Give it to someone

Copy `fp.reqq` and its `lib` folder together. The other person needs `reqq`, and answers the question once.

On Windows, they can also run it by its name, as `fp c:/windows` in cmd.exe, or `.\fp c:/windows` in PowerShell from its folder,
after registering `reqq` for `.reqq` files once. [Run scripts by name](../start/run-scripts.md#run-it-by-its-name-windows) says
how, and what happens to the questions.

## Make it your own

**Another notation.** Add it to `windowsPath`, beside the others. A `do` over a list of prefixes, as the module does for
`\mnt\` and `\cygdrive\`, takes another one as another string.

**Your own tool.** Keep the shape: options first, then names as arguments or lines of input; answers on the output, warnings on
the error output; 0 when all is well, 1 when something is not sure, 2 when the call was wrong.
