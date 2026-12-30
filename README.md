<h1><img src="resources/banner.png" alt="Reqq" width="640"></h1>

[![Tests](https://img.shields.io/github/actions/workflow/status/MadQ/Reqq/tests.yml?branch=dev&label=tests&logo=github)](https://github.com/MadQ/Reqq/actions/workflows/tests.yml)
[![NuGet](https://img.shields.io/nuget/v/Reqq.Cli?label=nuget&logo=nuget)](https://www.nuget.org/packages/Reqq.Cli)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/11.0)
[![Documentation](https://img.shields.io/badge/docs-madq.github.io-8A2BE2)](https://madq.github.io/Reqq/)
[![License: MIT](https://img.shields.io/github/license/MadQ/Reqq)](LICENSE)

*Pronounced "reck", rhymes with "check".*

Reqq is an interpreted, embeddable .NET scripting language inspired by Rexx and ARexx:
terse, readable, keyword-driven and brace-free. It uses .NET's own types and libraries, has a
REPL, and compiles code that runs often to IL. It is neither Rexx nor ARexx, but [owes a lot to both](#credits).

#### Do we really need yet another programming language?
No, we absolutely do not. Good-bye.

#### So why, then?
Because the idea never went away. It dates back to the very first preview of the .NET Framework, before the public
had even seen it, and in all the years since, there was never the time or the means to build it. Work finally began
in December 2026, together with Claude, Anthropic's AI. About two and a half weeks later, Reqq was as far along as
several years of working alone would have brought it.

> **Status: early, and for the curious.** Reqq works: you can run scripts, use the REPL, and embed it in a .NET
> program. But so far nobody except its author has used it, and the language will change in ways that break your
> scripts. It is developed on Windows. Its tests pass on Linux and macOS too, but it has hardly been used there. Nobody
> else has reviewed its sandbox, so don't rely on that against hostile code. Try it and [say what's wrong with it](https://github.com/MadQ/Reqq/issues), or
> fix it and [submit a pull request](CONTRIBUTING.md), but don't build anything important on it yet.

---
<!--
-- grant: System.IO.Directory System.IO.File
-- argument: .
-->
```rexx
use System.IO.Directory, System.IO.File

parse arg dir or "." pattern or "*.cs" .

total = 0
do f over Directory.GetFiles(dir, pattern)
	n = File.ReadAllLines(f).Length
	total += n
	say f.PadRight(60) n
end
say "Total:" total
```

## Running a script

Install the `reqq` command, which needs the [.NET 11 SDK](https://dotnet.microsoft.com/download), then run a script with it:

```powershell
dotnet tool install --global Reqq.Cli
reqq hello.reqq
```

A script gets a safe core of .NET; the host grants the rest. The sample at the top counts lines in
files, so it needs `Directory` and `File`, as its `use` says:

```powershell
reqq --allow System.IO.Directory --allow System.IO.File count.reqq src "*.cs"
```

Without them, `reqq` asks at a console whether the script may have what it needs, and elsewhere says
which options grant it.
The script's `exit` value is the exit code; `reqq --help` lists the options. See
[the `reqq` command](docs/language/command.md).

## Packages

They are on [nuget.org](https://www.nuget.org/packages?q=Reqq).

| Package | For |
|---|---|
| [Reqq.Cli](src/Reqq.Cli/README.md) | the `reqq` command: `dotnet tool install --global Reqq.Cli` |
| [Reqq.Hosting](src/Reqq.Hosting/README.md) | running scripts in a .NET program |
| [Reqq.Packages](src/Reqq.Packages/README.md) | NuGet packages for the scripts of such a program |
| [Reqq.Sdk](src/Reqq.Sdk/README.md) | projects of scripts (`.rqproj`), built by `dotnet build` |

## In your editor

[Extensions for Visual Studio Code and Visual Studio](editors/README.md) color scripts, show their errors as you type, and complete names
(IntelliSense), those of .NET's types included. Hold the mouse over a name to see what it is, press F12 to go to where the script declares it,
and F5 to debug. Visual Studio also opens and builds `.rqproj` projects. Neither extension is in a marketplace yet.

## Documentation

- [What Reqq is, and when to use something else](docs/guide/start/what-reqq-is.md)
- [Documentation map](docs/README.md)
- [Language design](docs/design/language-design.md)
- [Numeric model](docs/design/numeric-model.md)
- [Samples](samples/README.md)

## Credits

Reqq is a language of its own, not a version of Rexx or ARexx, and scripts written for those need rewriting. It is an independent project, not
affiliated with or endorsed by the [Rexx Language Association](https://www.rexxla.org), IBM or Microsoft. But it wouldn't exist without the work of others:

- **Mike Cowlishaw** created [Rexx](https://speleotrove.com/rexxhist/rexxhistory.html) at IBM, starting in 1979. `say`, `parse`, `do` … `end`, and the idea that a language should be easy on the
  people who read and write it, come from there.
- **William S. Hawes** wrote [ARexx](https://en.wikipedia.org/wiki/ARexx) for the Amiga, in 1987. It let a script drive any program that listened, which is what Reqq's `address` and its hosting are after.
- **[Open Object Rexx](https://www.oorexx.org)**, which began at IBM and is now kept by the Rexx Language Association, has the `--` comment and the `requires` that Reqq took over.
- **C# and .NET**, by Microsoft and many contributors, gave Reqq its types, its libraries, much of its expressions, and the ground it runs on.

What is wrong with Reqq is its own doing.

## License

[MIT](LICENSE), copyright (c) 2026 Quinten Martens. The libraries by others that come with `reqq` are under licenses of their own: [third-party notices](THIRD-PARTY-NOTICES.txt).
