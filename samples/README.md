# Samples

Example scripts, each a tool that does something useful. The conformance suite runs them on every
tier ([SampleTests.cs](../tests/Reqq.Conformance/SampleTests.cs)), so they work with the Reqq they
come with.

A script gets a [safe core](../docs/design/dotnet-interop.md) of .NET, and its user grants the
rest, so each command below says what the script may reach. Without the options, `reqq`
[asks](../docs/language/command.md#grants-a-script-asks-for) at a console. The commands are for PowerShell.

| Script | What it does | What it shows |
|---|---|---|
| [fp.reqq](fp.reqq) | The full Windows path of a name in any notation | a [module](lib/paths.reqq), `parse`, `select`, tuples, deconstruction, catching .NET's exceptions |
| [logsummary.reqq](logsummary.reqq) | What a log says: levels, busiest hours, errors that come back | `parse pull`, dictionaries with a default, `do (key, value) over` |
| [rename.reqq](rename.reqq) | Renames files by a regular expression, after showing how | tuples, sets, `try` with `finally`, LINQ |
| [largest.reqq](largest.reqq) | The largest files in a folder | `args`, LINQ, a procedure that formats |
| [duplicates.reqq](duplicates.reqq) | Files with the same content | grouping, `do using`, `try`, links and what must not be deleted |
| [sales.reqq](sales.reqq) | A CSV file as a table: what each region sold, by month | `parse pull`, a regular expression, tuples as keys, `#culture` |
| [settings.reqq](settings.reqq) | Reads and changes the values of a JSON file | `args`, procedures that call themselves, null, writing a file safely |
| [backup.reqq](backup.reqq) | Packs a folder into a zip file, and deletes its oldest backups | dates in names, `try`, deleting only what is one's own |
| [releases.reqq](releases.reqq) | The latest release of projects on GitHub | a web API, `async procedure`, JSON, errors that are expected |
| [each.reqq](each.reqq) | Runs a program for each line of input, several at a time | `address capture`, a queue of tasks |
| [guess.reqq](guess.reqq) | A number guessing game | a loop, `select`, a try-call (`int.TryParse(answer)`) |

[Host/](Host) is a C# program that [embeds Reqq](#an-example-host).

[Embed/](Embed) has the short C# examples of the documentation's pages on embedding, a file for each page:
`dotnet run --project samples\Embed Commands`.

## fp

```powershell
reqq --allow System.IO --allow System.Environment --allow System.UnauthorizedAccessException `
	--allow "System.Uri, System.Private.Uri" `
	fp.reqq /mnt/c/windows/system32
```

This gives `C:\Windows\System32`. Pipe names in, one a line, to translate many, or pipe the
result on to `clip` to copy it.

It is a port of two small C# programs, `cp` and `fp`, written anew rather than translated. It leaves
two things out: the clipboard, and the folder of a WSL distribution, which is in the registry, so
`/home/me` stays a path on the current drive.

## logsummary

```powershell
Get-Content app.log | reqq logsummary.reqq
```

It reads the log from its input, so it needs no grant at all. Its header says what the lines look like.

## rename

```powershell
reqq --allow System.IO --allow System.UnauthorizedAccessException rename.reqq C:\Photos '^IMG_(\d+)' 'holiday-$1'
```

This only shows the new names. `rename.reqq -go …` renames, unless a name is taken or wanted twice.

## largest

```powershell
reqq --allow System.IO largest.reqq C:\Projects 20
```

## duplicates

```powershell
reqq --allow System.IO --allow System.UnauthorizedAccessException `
	--allow "System.Security.Cryptography.SHA256, System.Security.Cryptography" duplicates.reqq C:\Photos
```

It lists the copies and deletes nothing.

## sales

```powershell
Get-Content sales.csv | reqq sales.reqq
```

It needs no grant. Its header says what the file looks like.

## settings

```powershell
reqq --allow System.IO.File --allow System.IO.IOException --allow System.UnauthorizedAccessException `
	--allow "System.Text.Json, System.Text.Json" --allow "System.Text.Json.Nodes, System.Text.Json" `
	--allow "System.Text.Encodings.Web.JavaScriptEncoder, System.Text.Encodings.Web" `
	settings.reqq appsettings.json Logging.LogLevel.Default Warning
```

It answers `Logging.LogLevel.Default was Information and is Warning`. A name with a dot in it can't be reached.

## backup

```powershell
reqq --allow System.IO --allow System.UnauthorizedAccessException `
	--allow "System.IO.Compression.ZipFile, System.IO.Compression.ZipFile" backup.reqq C:\Photos D:\Backups 5
```

It deletes old backups, but nothing else: only files that have the names it gives.

## releases

```powershell
reqq --allow "System.Net.Http, System.Net.Http" --allow "System.Net.Http.Headers.HttpRequestHeaders, System.Net.Http" `
	--allow "System.Net.HttpStatusCode, System.Net.Primitives" --allow "System.Text.Json, System.Text.Json" `
	--allow System.Threading.Tasks.TaskCanceledException releases.reqq PowerShell/PowerShell cli/cli
```

## each

```powershell
Get-Content servers.txt | reqq --address shell --allow System.ComponentModel.Win32Exception `
	--allow System.Threading.Tasks each.reqq ping -n 1 '{}'
```

## guess

```powershell
reqq --allow System.Random guess.reqq
```

## An example host

```powershell
dotnet run --project samples\Host
```

A shop whose price rules are the scripts in [Host/rules/](Host/rules). [Shop.cs](Host/Shop.cs) shows
what a host does with an engine:

- it grants its own types (`Allow`), and nothing that reaches outside;
- it exposes an order to read, and a discount that a script sets and the shop checks (`ExposeProperty`);
- it answers a script's questions about the stock (`Address`), with values as arguments, never as text;
- it stops a rule that never ends, and shows where a wrong one went wrong.

Two of the rules are wrong on purpose: one reads a file, and one never ends.
