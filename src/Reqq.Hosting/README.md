# Reqq.Hosting

Runs [Reqq](https://github.com/MadQ/Reqq) scripts in your .NET program. Reqq is a scripting language inspired by Rexx and ARexx: terse, readable and
keyword-driven, with the types of .NET. Use it for rules, formulas, automation, or whatever people you trust should be able to change without a build.

```csharp
using Reqq.Hosting;

var engine = new ReqqEngine();
var result = engine.Run("""
	parse arg name
	do i = 1 to 2
		say i "Hello from Reqq," name
	end
	return 6 * 7
	""", "hello.reqq", ["Ada"]);

if (!result.Ran)
	foreach (var diagnostic in result.Diagnostics)
		Console.WriteLine(diagnostic);
Console.WriteLine(result.ExitValue);
```

```output
1 Hello from Reqq, Ada
2 Hello from Reqq, Ada
42
```

- **A script is in a sandbox.** It has text, numbers, dates, collections and the like, but no files, programs or network, until you grant them:
	`engine.Allow(typeof(File))`. It doesn't limit time or memory, and isn't meant to hold hostile code.
- **Code that runs often is compiled to IL.** A script starts in an interpreter.
- **Many mistakes are found before the script runs,** with a line and a column.

It needs .NET 11. Reqq is young. Its tests pass on Windows, Linux and macOS, but it has hardly been used outside Windows. Until version 1.0, a new version may break your scripts, and your code that uses this API.

[Run a script from C#](https://github.com/MadQ/Reqq/blob/dev/docs/hosting/run-a-script.md) · [What a script may do](https://github.com/MadQ/Reqq/blob/dev/docs/hosting/permissions.md) ·
[The language](https://github.com/MadQ/Reqq/blob/dev/docs/guide/start/tour.md) · [API reference](https://github.com/MadQ/Reqq/blob/dev/docs/api/README.md)
