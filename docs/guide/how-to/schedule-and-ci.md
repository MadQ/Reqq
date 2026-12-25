# Schedule a script, or run it from CI

How to run a script when nobody is there to watch it: from Windows Task Scheduler, cron, GitHub Actions or Azure Pipelines. It
covers what the script may do, how you learn that it failed, and where its output goes.

The examples run this script, `nightly.reqq`, which checks that a folder is there:

<!--
-- grant: System.IO.Directory
-- argument: no-such-folder
-->
```rexx
use System.IO.Directory

parse arg folder
if not Directory.Exists(folder) then do
	warn "no such folder:" folder
	exit 2
end
say "checked" folder
```

```output
no such folder: no-such-folder
```

## Give the script its grants

With nobody there, `reqq` can't ask. A script that lacks a grant fails before any of it runs. Name each grant with `--allow`, and
add `--no-ask`, so that `reqq` never waits for an answer, even where a window is open:

```powershell
reqq --no-ask --allow System.IO.Directory nightly.reqq C:\Photos
```

To find out what to name, run the script once with `--no-ask` and no `--allow`. The lines of the error that start with
`reqq:` give the options:

```text
nightly.reqq(1,5): error RQ0177: The script needs 'System.IO.Directory', which its host did not grant; the host decides which .NET types a script may use.
reqq: to grant what the script needs, run it with --allow System.IO.Directory
```

A [`use`](../../language/use.md) line at the top that names everything gives the whole list at once. A script that runs programs
also needs [`--address shell`](../../language/command.md#running-programs).

> [!TIP]
> **Too strict for you? Turn it off.**
>
> Answering `a` once at a console settles it for that script, path and user. For no questions at all, see
> [No sandbox](../../language/command.md#no-sandbox).

An "always" answer is stored for one user. A task that runs as another account, a service or a build agent doesn't have yours.
Nor does a run as administrator or root, which [keeps answers of its own](../../language/command.md#elevated-runs). `--allow` on
the command line works for all of them.

## Tell whether it worked

Task Scheduler and a build see the exit code. [cron](#cron) ignores it and mails what the script writes.

| Exit code | Meaning |
|---|---|
| 0 | the script ended well |
| the number after `exit` | what the script decided, such as 2 above |
| 1 | it did not run (a mistake in it, a missing grant or file), or an error ended it |
| 130 | it was stopped with Ctrl+C |

On Linux and macOS, only 0 to 255 get through. More in [exit code](../../language/command.md#exit-code).

## Keep a log

Send standard output and standard error to one file. Redirected output is UTF-8. On Windows, do it in a batch file,
`C:\Scripts\nightly.cmd`, which also sets the folder and passes the exit code on:

```bat
@echo off
cd /d "%~dp0"
C:\Tools\reqq\reqq.exe --no-ask --allow System.IO.Directory nightly.reqq C:\Photos >> nightly.log 2>&1
exit /b %errorlevel%
```

`%~dp0` is the batch file's own folder, so `nightly.reqq` and `nightly.log` are found wherever the task starts. A scheduled task
does not start in your script's folder, and a script reads a relative path from the folder it starts in. In PowerShell, `2>&1`
can put error lines in another order than the script wrote them.

In the script, `say` with `DateTime.Now` puts the time on a line: `say $"{DateTime.Now:yyyy-MM-dd HH:mm} checked {folder}"`.

## Windows Task Scheduler

Create a task that runs the batch file each day at 6:00, run it once to try it, and look at its `Last Result`, the exit code
(267009 means that it is still running):

```bat
schtasks /create /tn "Nightly check" /tr C:\Scripts\nightly.cmd /sc daily /st 06:00
schtasks /run /tn "Nightly check"
schtasks /query /tn "Nightly check" /v /fo list
```

To remove it:

```bat
schtasks /delete /tn "Nightly check" /f
```

- The task runs as the user who creates it, and only while that user is logged on: the query shows `Interactive only` as its
	`Logon Mode`. To run it at other times too, create it with `/ru`, the user's name and `/rp *`, which asks for the password.
- On a laptop, it does not start while the computer runs on its battery. A check box in the task's properties, in Task Scheduler's
	window, changes that.
- `/ru system` needs an administrator, and gives the script every right on the machine. Then keep the batch file, the script and
	`reqq` in a folder where only administrators can write: whoever can change one of them can do anything there. A new folder in
	`C:\` is not such a folder. With `/ru system`, it has none of your answers,
	your `PATH` or your culture: use full paths, `--allow`, and [`#culture`](../../language/conversions.md#culture) where the
	form of numbers and dates matters.
- The options are in Microsoft's [`schtasks` reference](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/schtasks-create).

## cron

Edit your crontab with `crontab -e` and add a line. This one runs at 6:00 each day:

```bash
0 6 * * * cd /home/ann/scripts && /home/ann/reqq/reqq --no-ask --allow System.IO.Directory nightly.reqq /home/ann/photos >> nightly.log 2>&1
```

- cron has a short `PATH`, often only `/usr/bin:/bin`, so write the full path of `reqq`.
- If .NET is installed in a folder of your own, name it on a line of its own above this one: `DOTNET_ROOT=/home/ann/.dotnet`.
- cron mails you what a command writes, where the machine can send mail. Here all of it goes to the log, so no mail comes. Leave
	out `2>&1`, and errors and `warn` lines are mailed.
- A `%` in a crontab command ends the command. Write `\%`.

A systemd service takes the `reqq` command in `ExecStart=`, and a timer starts it. No shell reads that line, so leave out the `cd`
and the redirection: name the folder in `WorkingDirectory=`, and the journal keeps the output. `DOTNET_ROOT` goes in
`Environment=`.

## GitHub Actions

Reqq is not published as a package or an action, so the job builds it from its source, as in
[install it](../start/first-script.md#build-reqq). The repository is private for now: store a token that can read it as the
secret `REQQ_TOKEN`.

```yaml
name: check
on: [push]
jobs:
  check:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - uses: actions/checkout@v7
        with:
          repository: MadQ/Reqq
          token: ${{ secrets.REQQ_TOKEN }}
          path: reqq
      - uses: actions/setup-dotnet@v6
        with:
          global-json-file: reqq/global.json
      - name: Build reqq
        working-directory: reqq
        run: dotnet publish src/Reqq.Cli -c Release -r linux-x64 --self-contained false -o "$RUNNER_TEMP/reqq"
      - name: Run the script
        run: '"$RUNNER_TEMP/reqq/reqq" --no-ask --allow System.IO.Directory nightly.reqq src'
```

The first checkout is your repository, with `nightly.reqq` and the folder to check, here `src`, at its root. An exit code other than
0 fails the step. On a Windows runner, publish for `win-x64`, run `reqq.exe`, and give both `run` steps `shell: bash`, as PowerShell
reads `$RUNNER_TEMP` in another way.

## Azure Pipelines

The same, with a [GitHub service connection](https://learn.microsoft.com/en-us/azure/devops/pipelines/library/service-endpoints#github-service-connection),
here named `github-connection`, that can read Reqq's repository:

```yaml
resources:
  repositories:
  - repository: reqq
    type: github
    endpoint: github-connection
    name: MadQ/Reqq
    ref: dev

pool:
  vmImage: ubuntu-latest

steps:
- checkout: self
  path: s/scripts
- checkout: reqq
  path: s/reqq
- task: UseDotNet@2
  inputs:
    useGlobalJson: true
    workingDirectory: $(Pipeline.Workspace)/s/reqq
- script: dotnet publish src/Reqq.Cli -c Release -r linux-x64 --self-contained false -o $(Agent.TempDirectory)/reqq
  workingDirectory: $(Pipeline.Workspace)/s/reqq
- script: $(Agent.TempDirectory)/reqq/reqq --no-ask --allow System.IO.Directory nightly.reqq src
  workingDirectory: $(Pipeline.Workspace)/s/scripts
```

`ref` names Reqq's default branch: without it, Azure Pipelines may look for `main`.

## Not covered here

- Every option: [the `reqq` command](../../language/command.md).
- Errors, `warn` and `exit` in the script: [errors](errors.md).
- Running a script by its name, with a shebang line or a double-click: [run scripts](../start/run-scripts.md).
- A script as a program, for a machine without `reqq`: [building a program](../../language/command.md#building-a-program).
- What grants are for: [the sandbox](../concepts/sandbox.md).
