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
| [guess.reqq](guess.reqq) | A number guessing game | a loop, `select`, a try-call (`int.TryParse(answer)`) |

[Host/](Host) is a C# program that [embeds Reqq](#an-example-host).

## fp

```powershell
reqq --allow System.IO --allow System.Environment --allow System.UnauthorizedAccessException `
	--allow 'System.Uri, System.Private.Uri' `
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
	--allow 'System.Security.Cryptography.SHA256, System.Security.Cryptography' duplicates.reqq C:\Photos
```

It lists the copies and deletes nothing.

## sales

```powershell
Get-Content sales.csv | reqq sales.reqq
```

It needs no grant. Its header says what the file looks like.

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
