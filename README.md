<h1><img src="resources/banner.png" alt="Reqq" width="640"></h1>

*Pronounced "reck", rhymes with "check".*

Reqq is an interpreted, embeddable .NET scripting language inspired by Rexx and ARexx:
terse, readable, keyword-driven and brace-free. It uses .NET's own types and libraries, has a
REPL, and compiles code that runs often to IL.

#### Do we really need yet another programming language?
No, we absolutely do not. Good-bye.

#### So why, then?
Because the idea never left me alone. I have wanted a language like this since the very first preview of the
.NET Framework, before the public had even seen it, and never had the time or the means to build one. Then, in
December 2026, I started on it with Claude, Anthropic's AI. In about two and a half weeks we got as far as would
have taken me several years on my own.

> **Status: early, and for the curious.** Reqq works: you can run scripts, use the REPL, and embed it in a .NET
> program. But so far nobody except its author has used it, and the language will change in ways that break your
> scripts. It is developed on Windows, and little tried on Linux or macOS. Nobody else has reviewed its sandbox, so
> don't rely on that against hostile code. Try it and tell us what's wrong with it, but don't build anything
> important on it yet.

---
<!--
-- grant: System.IO.Directory System.IO.File
-- argument: .
-->
```rexx
use System.IO.Directory, System.IO.File

parse arg dir pattern .
if pattern = "" then pattern = "*.cs"

total = 0
do f over Directory.GetFiles(dir, pattern)
	n = File.ReadAllLines(f).Length
	total += n
	say f.PadRight(60) n
end
say "Total:" total
```

## Running a script

Build the solution, then run a script with the `reqq` command:

```powershell
dotnet run --project src\Reqq.Cli -- hello.reqq
```

A script gets a safe core of .NET; the host grants the rest. The sample at the top counts lines in
files, so it needs `Directory` and `File`, as its `use` says:

```powershell
dotnet run --project src\Reqq.Cli -- --allow System.IO.Directory --allow System.IO.File count.reqq src "*.cs"
```

Without them, `reqq` asks at a console whether the script may have what it needs, and elsewhere says
which options grant it.
The script's `exit` value is the exit code; `reqq --help` lists the options. See
[the `reqq` command](docs/language/command.md).

## Packages

They are not on nuget.org yet.

| Package | For |
|---|---|
| [Reqq.Cli](src/Reqq.Cli/README.md) | the `reqq` command: `dotnet tool install --global Reqq.Cli` |
| [Reqq.Hosting](src/Reqq.Hosting/README.md) | running scripts in a .NET program |
| [Reqq.Packages](src/Reqq.Packages/README.md) | NuGet packages for the scripts of such a program |
| [Reqq.Sdk](src/Reqq.Sdk/README.md) | projects of scripts (`.rqproj`), built by `dotnet build` |

## Documentation

- [What Reqq is, and when to use something else](docs/guide/start/what-reqq-is.md)
- [Documentation map](docs/README.md)
- [Language design](docs/design/language-design.md)
- [Numeric model](docs/design/numeric-model.md)
- [Samples](samples/README.md)

## License

[MIT](LICENSE), copyright (c) 2026 Quinten Martens. The libraries by others that come with `reqq` are under licenses of their own: [third-party notices](THIRD-PARTY-NOTICES.txt).
