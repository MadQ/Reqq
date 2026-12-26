# Reqq.Hosting

Runs [Reqq](https://github.com/MadQ/Reqq) scripts in your .NET program. Reqq is a scripting language inspired by Rexx and ARexx: terse, readable and
keyword-driven, with the types of .NET. Use it for rules, formulas, automation, or whatever your users should be able to change without a build.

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
	`engine.Allow(typeof(File))`.
- **Fast enough for hot code.** A script starts in an interpreter, and what runs often is compiled to IL.
- **Errors are specific,** with a line and a column, and found before the script runs where they can be.

It needs .NET 11. Reqq is young: until version 1.0, a new version may change the language and this API.

[Run a script from C#](https://github.com/MadQ/Reqq/blob/dev/docs/hosting/run-a-script.md) · [What a script may do](https://github.com/MadQ/Reqq/blob/dev/docs/hosting/permissions.md) ·
[The language](https://github.com/MadQ/Reqq/blob/dev/docs/guide/start/tour.md) · [API reference](https://github.com/MadQ/Reqq/blob/dev/docs/api/README.md)
