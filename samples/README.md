# Samples

Example scripts, each a tool that does something useful. The conformance suite runs them on every
tier ([SampleTests.cs](../tests/Reqq.Conformance/SampleTests.cs)), so they work with the Reqq they
come with.

A script gets a [safe core](../docs/design/dotnet-interop.md) of .NET, and its user grants the
rest, so each command below says what the script may reach. Without a grant, `reqq` says which
option is missing. The commands are for PowerShell.

| Script | What it does | What it shows |
|---|---|---|
| [fp.reqq](fp.reqq) | The full Windows path of a name in any notation | a [module](lib/paths.reqq), `parse`, `select`, tuples, deconstruction, catching .NET's exceptions |

## fp

```powershell
reqq --allow System.IO --allow System.Environment --allow System.UnauthorizedAccessException `
	--allow 'System.Uri, System.Private.Uri' --allow 'System.Console, System.Console' `
	fp.reqq /mnt/c/windows/system32
```

This gives `C:\Windows\System32`. Pipe names in, one a line, to translate many, or pipe the
result on to `clip` to copy it.

It is a port of two small C# programs, `cp` and `fp`, written anew rather than translated. It leaves
two things out: the clipboard, and the folder of a WSL distribution, which is in the registry, so
`/home/me` stays a path on the current drive.

