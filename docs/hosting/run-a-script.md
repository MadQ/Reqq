# Run a script from C#

A C# program can run a Reqq script, pass it arguments, and get back what it said and what it returned. This page shows how,
with the pieces of [`samples/Embed/FirstRun.cs`](../../samples/Embed/FirstRun.cs).

## Add the package

Your program targets `net11.0`, and needs one package:

```text
dotnet add package Reqq.Hosting
```

> [!NOTE]
> `Reqq.Hosting` is not on nuget.org yet. Make the package from Reqq's repository, and tell NuGet where it is:
>
> ```text
> dotnet pack src/Reqq.Hosting -c Release
> dotnet nuget add source <the repository's folder>/artifacts/package/release --name reqq
> ```
>
> When you make it again later, delete the folder `.nuget/packages/reqq.hosting` in your home folder: NuGet keeps the first one it saw of a version.

Or reference the source, to work on both together. Clone the repository next to your program and add a project
reference. Building it needs the .NET SDK that the repository's `global.json` names.

```xml
<PropertyGroup>
	<TargetFramework>net11.0</TargetFramework>
</PropertyGroup>
<ItemGroup>
	<ProjectReference Include="..\Reqq\src\Reqq.Hosting\Reqq.Hosting.csproj" />
</ItemGroup>
```

The types on this page are in the `Reqq.Hosting` namespace.

## Run a script

Make a `ReqqEngine` and give `Run` the script as a string.

<!-- from: samples/Embed/FirstRun.cs -->
```csharp
var engine = new ReqqEngine { Output = output };
engine.Run("""
	do i = 1 to 3
		say "Hello from Reqq," i
	end
	""");
```

```output
Hello from Reqq, 1
Hello from Reqq, 2
Hello from Reqq, 3
```

`Output` is where `say` writes, any `TextWriter`. Left unset, it is `Console.Out`. The `output` in this example is a writer that
the example method receives.

A script reaches only a safe core of .NET: text, numbers, dates, collections and the like, but no files, programs or network.
You grant more with `engine.Allow(typeof(File))`, or turn the sandbox off with `engine.AllowEverything()`
([No sandbox](../language/command.md#no-sandbox)). [What a script may do](permissions.md) has the rest.

## Find out whether it ran

`Run` checks the whole script before it runs any of it. A script with errors does not run, and `Run` does not throw for that: the
result says so.

<!-- from: samples/Embed/FirstRun.cs -->
```csharp
var engine = new ReqqEngine { Output = output };
var result = engine.Run("say totl", "report.reqq");
if (!result.Ran)
	foreach (var diagnostic in result.Diagnostics)
		output.WriteLine(diagnostic);
```

```output
report.reqq(1,5): error RQ0100: 'totl' has not been declared or assigned before this.
```

The second argument of `Run` is the script's file name. It names the place in diagnostics and errors, and may be left out. Without
it a diagnostic starts with `(1,5)`.

A `RunResult` has these:

| Property | What it holds |
|---|---|
| `Ran` | `false` when the script had errors |
| `Diagnostics` | every error and warning, each with `Id`, `Severity`, `Message`, `Path`, `Line` and `Column` |
| `ExitValue` | what the script passed to `exit` |
| `MissingGrants`, `MissingNamespaces` | what the script needs and was not granted ([permissions](permissions.md)) |

A script with only warnings runs, so look at `Diagnostics` even when `Ran` is `true`. To see warnings before the script runs, set
`Warned` to a method that takes them.

An error while the script runs is a different matter: `Run` throws it, and there is no result. See
[errors and cancelling](errors-and-cancelling.md).

## Pass arguments, get an answer

Give `Run` the arguments as a list of strings. The script reads them with `parse arg` and answers with `exit`.

<!-- from: samples/Embed/FirstRun.cs -->
```csharp
var engine = new ReqqEngine { Output = output };
var result = engine.Run("""
	parse arg width as int, height as int
	exit width * height
	""", arguments: ["6", "7"]);
if (result.ExitValue is int area)
	output.WriteLine($"The area is {area}.");
```

```output
The area is 42.
```

With commas in the template, as here, each part gets one argument. Without commas, the arguments are joined with a blank and the
template splits that text ([script arguments](../language/parsing.md#script-arguments)). An argument that was not passed reads as
empty. Read as an `int`, as here, that is an error ([RQ1012](../diagnostics/RQ1012.md)), and so is a word that is no number.

`ExitValue` is the .NET value the script gave, so test its type: `exit width * height` above gives an `int`, `exit "done"` a
`string`. It is `null` when the script ends without an `exit` that has a value.

For values that are more than text, see [give it values, and get results back](values.md).

## Run without waiting

`Run` blocks until the script ends. In a program with a UI thread, or in a server, await `RunAsync`, which takes the same
arguments: `var result = await engine.RunAsync(source);`. An error that `Run` would throw comes out of the `await`.

Both take a `cancellationToken` that stops the script ([errors and cancelling](errors-and-cancelling.md)).

## Give scripts modules

A script loads another script with [`requires`](../language/requires.md). You decide where that text comes from: set `Modules` to
a method that gets the name in the `requires` and the path of the file that asks, and returns a `ScriptModule`, or `null`.

<!-- from: samples/Embed/FirstRun.cs -->
```csharp
var engine = new ReqqEngine
{
	Output = output,
	Modules = (name, requiredBy) => name == "greetings"
		? new ScriptModule("greetings", """
			procedure greet(who as string) as string
				return "Good morning, " || who
			end greet
			""")
		: null,
};
engine.Run("""
	requires "greetings"
	say greet("Ada")
	""");
```

```output
Good morning, Ada
```

- Without `Modules`, every `requires` is an error ([RQ0046](../diagnostics/RQ0046.md)).
- A `null` answer is [RQ0047](../diagnostics/RQ0047.md). To refuse a module, return `ScriptModule.Refuse("it is not signed")`: the
	script's writer sees your reason ([RQ0051](../diagnostics/RQ0051.md)).
- The first argument of `ScriptModule` is the module's path. Errors name it, and a module is loaded once for each path.
- When you give `Run` a file name, your method is also asked for that name, with the same name as `requiredBy`. That lets the
	engine know a module that requires the script back. Returning `null` is fine.
- To read modules from disk, as `reqq` does, set `Modules = ModuleResolvers.Files(folder)`. It reads any file your process can, but
	those on a network share. For scripts that you did not write, `ModuleResolvers.FilesWithin(folder)` reads that folder and the folders in it only.

## Keep the engine

Set up one engine and use it for many runs, from several threads if you like. Each run starts fresh: no variable is left from the
run before.

The engine keeps the last 16 scripts it compiled, by text and file name, so running one again does not parse and check it again. A
change of grants or of exposed names compiles it again. A script that loads modules asks your method again on each run, and is
compiled again when an answer changes.

To keep variables from one piece of code to the next, as a prompt does, use a [session](sessions.md).

## Which tier runs a script

The `Tier` property picks how the code is executed. A script gives the same results on every tier.

| `ExecutionTier` | What it does |
|---|---|
| `Tiered` | The default. Starts on the interpreter, and compiles a busy script to IL |
| `Interpreter` | Interprets the whole run. Also the choice for Native AOT |
| `Compiled` | Compiles to IL before running. Not available in Native AOT |

Leave it alone unless you have a reason. [How Reqq runs a script](../guide/concepts/how-reqq-runs.md) explains the tiers.

## Next

- [Give it values, and get results back](values.md)
- [What a script may do](permissions.md)
- [Answer a script's commands](commands.md)
- [API reference](../api/README.md), for every type and member
- [`samples/Host/Shop.cs`](../../samples/Host/Shop.cs), a larger example: a shop whose price rules are scripts
