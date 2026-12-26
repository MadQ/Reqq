# What a script may do

A script can use only the .NET types your program lets it use. This page shows how to grant more, take types away, and find out
what a script needs, with the pieces of [`samples/Embed/Permissions.cs`](../../samples/Embed/Permissions.cs).

## What the sandbox protects, and what it does not

With no grants, a script has a *safe core*: the types with a keyword, `Math`, `Convert`, text, dates and times, collections,
LINQ, and `Regex`. Nothing in it reaches outside the script: no files, processes, network, environment, reflection or threads.
Those need a grant from you: one call to `Allow`, or `AllowEverything` to
[turn the sandbox off](../language/command.md#no-sandbox).

The sandbox decides what a script can name. It does not limit what a run costs:

| Not limited | What you can do |
|---|---|
| Time | Pass a `CancellationToken` ([errors and cancelling](errors-and-cancelling.md)) |
| Memory | Nothing in the engine; limit the process |
| How much a script writes | Give it an `Output` that stops at a size |
| Stack used inside .NET | Nothing in the engine; run the script in another process |

A token stops a script at its next loop pass, or call of a procedure or lambda. A single .NET call that takes long, such as adding
up a huge range, finishes first, and a script can make one that takes almost forever
([regular expressions](#stop-a-regular-expression-that-runs-away)).

Calls between procedures go at most 1,000 deep ([RQ1003](../diagnostics/RQ1003.md)), and `AsyncCallLimit` caps unfinished `async`
calls at 10,000. Neither covers what .NET does inside a call: a LINQ query that a loop wraps in another query 200,000 times
overflows the stack when it is read. That ends your process, and no `catch` can stop it.

A granted type does all it can. `System.IO.File` can read and delete any file your process can. Even `System.IO.Path`, which looks
harmless, has `GetTempFileName`, which makes a file. So grant little. And what your own code hands to a script, the script has:
the objects you [expose](values.md), and the exceptions your code throws, with their messages, inner exceptions and stack traces.

The script runs inside your process, with your process's rights, and the safe core is enough to hang or end it. Run scripts from
people you do not trust in a process of their own, with limits set by the operating system.

## See what a script lacks

A script that uses a type it was not granted does not run. The result names the types.

<!-- from: samples/Embed/Permissions.cs -->
```csharp
var engine = new ReqqEngine { Output = output };
var result = engine.Run("""
	say File.Exists("orders.csv")
	""", "check.reqq");
output.WriteLine(result.Diagnostics[0]);
output.WriteLine($"It needs: {string.Join(", ", result.MissingGrants)}");
```

```output
check.reqq(1,5): error RQ0133: 'System.IO.File' is not granted to this script; the host decides which .NET types a script may use.
It needs: System.IO.File
```

## Grant types and namespaces

`Allow` grants types, on top of the safe core. `AllowNamespace` grants the public types of one namespace.

<!-- from: samples/Embed/Permissions.cs -->
```csharp
var engine = new ReqqEngine { Output = output };
engine.Allow(typeof(Path), typeof(File));
engine.AllowNamespace("System.Text.Json", typeof(System.Text.Json.JsonDocument).Assembly);
engine.Run("""
	use System.Text.Json
	say Path.GetExtension("orders.csv")
	do using document = JsonDocument.Parse("[1, 2, 3]")
		say document.RootElement.GetArrayLength()
	end
	""");
```

```output
.csv
3
```

- A granted type is in scope by its simple name. A script's [`use`](../language/use.md) states what it needs, and grants nothing.
- Grant a generic type by its definition, `typeof(List<>)`, and an array by its element type. Anything else is an
	`ArgumentException`. The types nested in a granted type come with it.
- A nested type can be granted on its own, `typeof(Environment.SpecialFolder)`. A script names it `Environment.SpecialFolder`, and
	gets nothing else of `Environment`.
- A namespace is exactly that one: `System.IO` does not include `System.IO.Compression`. It grants the types there at the time of
	the call. Name the assembly, as above, for a library that may not be loaded yet. A namespace with no types found is an
	`ArgumentException`.
- A `use` of a namespace is met only by `AllowNamespace` or `AllowAssembly`, not by granting its types one by one.
- `AllowAssembly(assembly)` grants every public type of a library of your own. It refuses an assembly that ships with .NET.

A value of a type that is not granted can still be held, passed on and written with `say`
([values](values.md#give-a-script-a-value)). The members of its type cannot be used, its operators and conversions included. Those of a granted base class
or interface can, the safe core's included ([an example](values.md#expose-an-interface-not-the-class)), and `do using` calls its
`Dispose`.

## Ask before granting

`MissingGrants` lets your program decide, or ask a person, and run the script again. Nothing of the script has run.

<!-- from: samples/Embed/Permissions.cs -->
```csharp
var engine = new ReqqEngine { Output = output };
const string Script = """
	use System.Version
	say Version("1.10") > Version("1.9")
	""";
HashSet<Type> harmless = [typeof(Version)];

var result = engine.Run(Script);
while (!result.Ran && result.MissingGrants.Count > 0 && result.MissingGrants.All(harmless.Contains))
{
	engine.Allow([.. result.MissingGrants]);
	result = engine.Run(Script);
}
```

```output
True
```

- A loop is needed because one check does not find everything. With `File` granted, `File.OpenText(name).ReadLine()` then asks for
	`StreamReader`.
- A `use` that names a namespace is listed in `MissingNamespaces`, which `AllowNamespace` takes.
- A script's [`interpret`](../language/interpret.md) is checked while the script runs, so a missing grant there is an exception
	([RQ1009](../diagnostics/RQ1009.md)).

## Give a wrapper instead of a powerful type

To let a script read reports, you need not grant `File`. Write a class that does the one thing, grant it, and expose it.

<!-- from: samples/Embed/Permissions.cs -->
```csharp
/// <summary>Reading reports for scripts: one folder of the disk, instead of all of it.</summary>
public sealed class Reports(IReadOnlyDictionary<string, string> files)
{
	/// <summary>A report's text, by its name alone.</summary>
	public string Read(string name) => files.TryGetValue(name, out var text) ? text : throw new FileNotFoundException($"There is no report '{name}'.");
}
```

<!-- from: samples/Embed/Permissions.cs -->
```csharp
var engine = new ReqqEngine { Output = output };
engine.Allow(typeof(Reports));
engine.Expose("reports", new Reports(new Dictionary<string, string> { ["may"] = "Sales went up." }));
engine.Run("""
	say reports.Read("may")
	""");
```

```output
Sales went up.
```

This one looks names up in a dictionary. A wrapper that opens files must check the name itself, so that neither `..\secret.txt` nor
a full path such as `C:\secret.txt` leaves the folder.

A script can also make objects of a granted class with its public constructors, and use its static members. If `Reports` had a
public constructor that takes a folder, a script could write `Reports("C:\")` and read there. Make such a constructor `internal`,
or grant [an interface](values.md#expose-an-interface-not-the-class) and not the class.

For work a script asks your program to do with a line of text, such as a query, see [commands](commands.md). An `address`
environment that you register is a permission too: a script can send it any command.

## Take things away

`Deny` takes a type away, even one of the safe core or one that another call granted, in either order. `AllowInterpret = false`
stops scripts from running text as code.

<!-- from: samples/Embed/Permissions.cs -->
```csharp
var engine = new ReqqEngine { Output = output, AllowInterpret = false };
engine.Deny(typeof(System.Text.RegularExpressions.Regex));
foreach (var script in new[] { """say Regex.IsMatch("a", "a")""", """interpret "say 1" """ })
	output.WriteLine(engine.Run(script).Diagnostics[0].Id);
```

```output
RQ0133
RQ0178
```

- A denied type is not listed in `MissingGrants`. The types with a keyword, such as `string`, cannot be denied.
- `Deny` takes away whole types, and only the ones you name: with `System.IO` granted and `File` denied, `FileInfo` still deletes
	files. To remove one member, use a wrapper.
- Interpreted code has the same grants as its script, so `interpret` gives a script no new power. Turn it off when a script might
	run text that someone else typed.

## Turn the sandbox off

`engine.AllowEverything()` lets scripts use every public .NET type, files, programs, reflection and native code included: a script
can then do whatever your process can. Use it for scripts you trust as much as your own code. It cannot be taken back, so make a
second engine for scripts you trust less. `Deny` then only guards against accidents, as reflection gets around it.

## Stop a regular expression that runs away

Some patterns take almost forever on some text. A `Regex` that a script makes, and the static `Regex` methods it calls, time out
after one second and throw `RegexMatchTimeoutException`, which the script can catch. Change it with `RegexTimeout`, or set
`Timeout.InfiniteTimeSpan` for no limit. A script may name a shorter timeout; a longer one is cut to yours, unless you called
`AllowEverything`.

This guards against accidents, not against a script that means harm:

- The limit is for one match. A script can run a slow pattern again and again, or on many texts.
- A `Regex` you expose keeps the timeout you made it with.

A token does not stop a match that is running. If that matters, `Deny(typeof(Regex))`, or run the script in another process.

## Modules

`requires` loads other scripts only through your [`Modules`](run-a-script.md#give-scripts-modules) method, so you decide which
files can be read that way. A module runs with the script's grants.

The code of an [`interpret`](../language/interpret.md) can make the names in its `requires` as it runs. When you read modules from
disk, keep that code to one folder: set `InterpretModules = ModuleResolvers.FilesWithin(folder)`. Without it, `Modules` answers for
that code too.

## Libraries

`requires library` loads a .NET library only through your `Libraries` method, which gets the name in the clause and the path of the
file that asks, as `Modules` does. It returns a `ScriptLibrary`, or `null` for none ([RQ0054](../diagnostics/RQ0054.md)). Without
the method, every `requires library` is [RQ0053](../diagnostics/RQ0053.md).

**A library's code is not in the sandbox.** To let a script load one is to let it do all that the library can.

- `LibraryResolvers.Files(folder)` loads any file a script names, so it is for scripts you trust. Pass `refuse`, which gets a library's full path
	before it is loaded, to decide for each: a reason refuses it ([RQ0055](../diagnostics/RQ0055.md)), and `null` allows it.
- A library your program has loaded already needs no file: `new ScriptLibrary(typeof(Widget).Assembly)`. The script's
	[`use`](../language/use.md) then says what it takes of it, where `AllowAssembly` gives every script all of it.
- `LibraryResolvers.Files` takes `load` as well, which gets the full path and gives the assembly, in place of .NET's `Assembly.LoadFrom`. An editor
	can load into a context of its own with it.
- `Deny` holds for a library's types too.
- A library stays loaded for as long as your process runs.
- `Check` asks for libraries as `Run` does. It runs nothing of the script, but .NET may run some of a library's own code as it is looked at,
	such as its module initializer.

## Packages

`requires package` loads a NuGet package only through your `Packages` method. It gets all the packages of a script and its modules in one call, and
returns a `ScriptPackages`: the files of each, and of those they need, or a `PackageProblem` for one that can't be had
([RQ0057](../diagnostics/RQ0057.md)) or that you refuse ([RQ0058](../diagnostics/RQ0058.md)). Without the method, every
`requires package` is [RQ0056](../diagnostics/RQ0056.md).

**A package's code is not in the sandbox,** as a library's is not.

The library `Reqq.Packages`, a [package](run-a-script.md#add-the-package) of its own, has a resolver that fetches them as `reqq` does: `engine.Packages = new PackageFetcher(folder).Resolve`. It fetches any package a
script names, so it is for scripts you trust, unless you decide for each:

- `RefuseToFetch` gets a package before anything is fetched, and `Refuse` once it is there, with what it needs and its known vulnerabilities. A reason refuses it.
- `AllowSources` says whether packages may come from sources that only a `nuget.config` in the scripts' folder, or above it, names. Without it, none do.
- `Cancellation` stops a fetch, which then ends the run with an `OperationCanceledException`. A script's own token doesn't.
- With a second argument, `new PackageFetcher(folder, kept)`, it keeps what it found in the folder `kept`, so that your program's next start needs no NuGet.
- Native code in a package is found by itself. A resolver of your own names those files in `PackageFiles.NativeFiles`, for the system it runs on.
- Reference `Reqq.Packages` from the program itself, not only from a library it uses: the program that runs NuGet has to lie beside yours.
- NuGet runs in a process of its own, so your program needs an installed .NET: one published as self-contained can't fetch.

Keep one fetcher for each folder of scripts. The packages of a script are loaded apart from your program's own libraries, so the two may have different versions of one, and
stay loaded for as long as your process runs.

## See also

- [The sandbox](../guide/concepts/sandbox.md): why it works this way.
- [Run a script from C#](run-a-script.md)
