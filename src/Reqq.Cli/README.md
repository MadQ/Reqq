# reqq

The command for [Reqq](https://github.com/MadQ/Reqq), a scripting language for .NET inspired by Rexx and ARexx: terse, readable and keyword-driven. It is a language of its own: scripts written for Rexx need rewriting.

```text
dotnet tool install --global Reqq.Cli
```

Save this as `words.reqq`, and run it with `reqq words.reqq`:

```rexx
counts = Dictionary of (string, int) default 0
do word over "the kettle and the cup and the spoon".Split(" ")
	counts[word] += 1
end
do (word, count) over counts
	if count > 1 then say word "is there" count "times"
end
```

```output
the is there 3 times
and is there 2 times
```

- **`reqq` by itself starts a REPL,** with colors and completion.
- **A script is in a sandbox:** when it needs a file, a program or the network, `reqq` asks first, at a console.
- **NuGet packages** are one line in a script, `requires package "Dapper" "2.1.35"`.
- **`reqq --build`** makes a program of a script.

It needs the .NET 11 SDK, which `dotnet tool` is part of. Reqq is young. Its tests pass on Windows, Linux and macOS, but it has hardly been used outside Windows. Until version 1.0, a new version may break your scripts.

[A tour in ten minutes](https://github.com/MadQ/Reqq/blob/dev/docs/guide/start/tour.md) · [The command](https://github.com/MadQ/Reqq/blob/dev/docs/language/command.md) · [The REPL](https://github.com/MadQ/Reqq/blob/dev/docs/repl/README.md)
