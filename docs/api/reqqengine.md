# ReqqEngine

```csharp
public sealed class ReqqEngine
```

Runs Reqq scripts: the entry point of the embedding API ([language design §12](../design/language-design.md#12-embedding)).

Its properties and methods say what a script may do and where it reads and writes: its output, its culture, its tier, the .NET types it may use ([`Allow`](reqqengine.md#allow)), the `address` environments it may send commands to ([`Address`](reqqengine.md#address)) and the values the host gives it ([`Expose`](reqqengine.md#expose)).

## Constructors

### ReqqEngine

```csharp
public ReqqEngine()
```

Makes a ReqqEngine.

## Properties

### AllowInterpret

```csharp
public bool AllowInterpret { get; set; }
```

Whether scripts may run code given as text with `interpret` ([language design §9](../design/language-design.md#9-interpret)). `true` unless set: the code has the grants and the `address` environments of the script that interprets it, so it can do nothing the script itself could not.

Turn it off for a host that runs scripts it does not trust to build code safely, such as one that could interpret text a user typed: an `interpret` is then [RQ0178](../diagnostics/RQ0178.md) and the script does not compile. A script compiled before a change is compiled again on its next run.

The code runs on [`ExecutionTier.Interpreter`](executiontier.md), whatever [`Tier`](reqqengine.md#tier) runs the script, in the script's run: an `exit` in it ends the script. Code that does not compile is the run-time error [RQ1009](../diagnostics/RQ1009.md), which lists its errors. The engine keeps the last 64 pieces of code it compiled, apart from its scripts, so code interpreted again is not compiled again.

### AsyncCallLimit

```csharp
public int AsyncCallLimit { get; set; }
```

How many `async` calls of a run may be unfinished at once ([.NET interop §3](../design/dotnet-interop.md#3-slices)): a call started past it ends with [RQ1016](../diagnostics/RQ1016.md), on every tier, whether the call holds a thread while it waits or not. 10,000 unless set. Read when a run starts, as the other properties are; [`ReqqSession`](reqqsession.md) entries use it too.

Throws:

- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): Set to less than 1.

A host that runs scripts it does not trust may lower it, as a cap on what a run can start; one that runs many calls at once may raise it. A system whose own limit on threads is lower ends an interpreted call that cannot get one with [RQ1016](../diagnostics/RQ1016.md) too. Without script threads ([`ScriptThreads`](reqqengine.md#scriptthreads) false, a browser, WASI) a body runs to its end on its caller's thread, so a run's calls are unfinished only while one calls another; this limit does not apply there, and the default of 10,000 bounds how deep such calls go. A host that lowers it as a cap gets that cap only with script threads.

### AsyncErrorDropped

```csharp
public Action<Exception>? AsyncErrorDropped { get; set; }
```

Given each error of an `async` call that nobody awaited and that does not end the run, because the script's own `exit` or error does, or an earlier such error ([.NET interop §3](../design/dotnet-interop.md#3-slices)). `null`, the default, for none: those errors are then lost. [`ScriptPlace.Of`](scriptplace.md#of) has the place of each.

Called once the run is over, before [`Run`](reqqengine.md#run) returns or throws, on the thread the script ran on, and for a session's entries too ([`ReqqSession`](reqqsession.md)). An exception it throws takes the place of the run's result or error.

### Culture

```csharp
public CultureInfo? Culture { get; set; }
```

The culture scripts format and parse numbers in, unless a script pins its own with `#culture` ([numeric model §6](../design/numeric-model.md#6-overflow-division-and-formatting)). `null`, the default, is the current culture of the thread that runs the script.

### Debug

```csharp
public bool Debug { get; set; }
```

Whether [`Run`](reqqengine.md#run) and [`RunAsync`](reqqengine.md#runasync) compile a script for a .NET debugger that is attached to the process: it can then stop at each clause and show each variable. `false` unless set.

The script is compiled whatever [`Tier`](reqqengine.md#tier) says, with its debug information in memory, and .NET does not optimize its code, so it runs slower. The debugger finds a script, and a module, by the path that the host gives it. A stack trace of .NET then names their lines too.

The debugger can't step into the code of an `interpret`, nor into the entries of a [`ReqqSession`](reqqsession.md), which run on the interpreter. What the script may use stays as it is, but whoever debugs it can run any code in the process. A script compiled before a change is compiled again on its next run.

### ErrorOutput

```csharp
public TextWriter? ErrorOutput { get; set; }
```

Where `warn` writes ([language design §7](../design/language-design.md#7-control-flow), *Warnings*): messages for whoever runs the script, apart from what it says. `null`, the default, is [`Output`](reqqengine.md#output), so no warning is lost in a host that does not set it. A script's run-time error is not written here: it is thrown to the host.

### Input

```csharp
public TextReader? Input { get; set; }
```

What `parse pull` reads a line from ([language design §7](../design/language-design.md#7-control-flow), *Parsing text*), as [`TextReader.ReadLine`](https://learn.microsoft.com/dotnet/api/system.io.textreader.readline) reads it: its line break dropped, and null at the end of the input, which sets every target to null. `null`, the default, gives scripts no input: `parse pull` is then [RQ1014](../diagnostics/RQ1014.md) when it runs.

Not [`Console.In`](https://learn.microsoft.com/dotnet/api/system.console.in) by default, unlike [`Output`](reqqengine.md#output): a script in a host that has no console, a service or a window, would wait on a read that never comes, or read nothing without saying so. A read blocks the run until a line comes or the input ends, and cancellation does not stop it: a cancelled run stops once the read returns. The code of a script's `interpret`s reads the same input, and so do a [`ReqqSession`](reqqsession.md)'s entries.

### InterpretModules

```csharp
public ModuleResolver? InterpretModules { get; set; }
```

Finds the modules the code of an `interpret` requires, in place of [`Modules`](reqqengine.md#modules); `null`, the default, leaves them to [`Modules`](reqqengine.md#modules).

A script writes the names in its own `requires` down, where its reader sees them. An `interpret`'s code can be made as it runs, so its names can be anything, one with the script's data in it included. A host that loads modules from disk for scripts it does not trust sets this to [`FilesWithin`](moduleresolvers.md#fileswithin) the script's folder, as the `reqq` command does.

### Libraries

```csharp
public LibraryResolver? Libraries { get; set; }
```

Loads the .NET libraries a script's `requires library` names ([.NET interop §1](../design/dotnet-interop.md#1-decided), *Libraries of a script's own*). `null`, the default, loads none: every one is then the error [RQ0053](../diagnostics/RQ0053.md). [`Files`](libraryresolvers.md#files) loads them from disk.

A library's code is not in the sandbox: to load one is to grant all it can do. A script that requires one names its types, or their namespaces, in a `use`, and needs no other grant for them; [`Deny`](reqqengine.md#deny) still takes one away.

The code of an `interpret` and the entries of a [`ReqqSession`](reqqsession.md) are answered by it too. So is a [`Check`](reqqengine.md#check), which then loads the library but runs nothing of the script. .NET may run some of the library's own code even so, such as its module initializer.

### Modules

```csharp
public ModuleResolver? Modules { get; set; }
```

Finds the modules a script's `requires` names ([language design §7](../design/language-design.md#7-control-flow), *Modules*, and §12). `null`, the default, loads none: every `requires` is then the error [RQ0046](../diagnostics/RQ0046.md), as reading files is the host's to allow, as granting types is. [`Files`](moduleresolvers.md#files) reads them from disk.

The script and its modules compile and run as one program, on every tier. The code of an `interpret` loads its own, counted from the file the `interpret` is in, and an entry of a [`ReqqSession`](reqqsession.md) loads them from no file (`requiredBy` empty), with the property as it is when the code or the entry runs. A script run again is compiled again when the resolver's answers changed.

### Output

```csharp
public TextWriter Output { get; set; }
```

Where `say` writes. [`Console.Out`](https://learn.microsoft.com/dotnet/api/system.console.out) unless set.

### Packages

```csharp
public PackageResolver? Packages { get; set; }
```

Finds the NuGet packages a script's `requires package` clauses name. `null`, the default, loads none: every one is then the error [RQ0056](../diagnostics/RQ0056.md). The library `Reqq.Packages` has a resolver that fetches them.

A package's code is not in the sandbox, as that of [`Libraries`](reqqengine.md#libraries) is not. A script names a package's types, or their namespaces, in a `use`, and needs no other grant for them; [`Deny`](reqqengine.md#deny) still takes one away.

The code of an `interpret` has the packages its script requires, and may require no others, so nothing is asked for while a script runs. An entry of a [`ReqqSession`](reqqsession.md) can add to those of the entries before it: the resolver is then asked for all of them, the new ones last. What is loaded stays.

### RegexTimeout

```csharp
public TimeSpan RegexTimeout { get; set; }
```

The match timeout of a [`Regex`](https://learn.microsoft.com/dotnet/api/system.text.regularexpressions.regex) a script makes, and of the static `Regex` methods it calls, when the call names none: one second unless set ([.NET interop §1](../design/dotnet-interop.md#1-decided)).

Throws:

- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): The value is not positive, or more than about 24 days, and not [`Timeout.InfiniteTimeSpan`](https://learn.microsoft.com/dotnet/api/system.threading.timeout.infinitetimespan).

A pattern that backtracks without end would otherwise hold the run for ever: past the timeout, the call throws [`RegexMatchTimeoutException`](https://learn.microsoft.com/dotnet/api/system.text.regularexpressions.regexmatchtimeoutexception), which a script can catch. A call that names a longer timeout gets this one, and a `Regex` keeps the timeout it was made with. Set [`Timeout.InfiniteTimeSpan`](https://learn.microsoft.com/dotnet/api/system.threading.timeout.infinitetimespan) for none. The timeout is read when a script compiles: a script compiled before a change is compiled again on its next run.

A call chosen when it runs, on a `dynamic` argument, gets it too, and so does a static method made a delegate. Not covered: a `Regex` the host passes in, which has the timeout the host made it with. A script that may use everything ([`AllowEverything`](reqqengine.md#alloweverything)) may name a longer timeout, and keeps it.

### ScriptThreads

```csharp
public bool ScriptThreads { get; set; }
```

Whether scripts run on script threads ([language design §12](../design/language-design.md#12-embedding)): true by default, false in a browser or under WASI, which have none. With false, a script runs as it does there: on the thread that calls [`Run`](reqqengine.md#run) (or [`RunAsync`](reqqengine.md#runasync), whose task is then done when it returns), a tiered run is interpreted, each `async` body runs to its end on its caller's thread, and an `await` of a task that is not done is [RQ1017](../diagnostics/RQ1017.md) ([.NET interop §3](../design/dotnet-interop.md#3-slices), slice 5c, *Without script threads*). Read when a run starts, as the other properties are; [`ReqqSession`](reqqsession.md) entries use it too.

Setting it to true in a browser or under WASI changes nothing: there are still no threads to run on. False elsewhere is for a host that must keep a script on its own thread, and for trying a script as it will run in a browser; its runs lose what script threads give ([`Run`](reqqengine.md#run)): a deep recursion may end with [`InsufficientExecutionStackException`](https://learn.microsoft.com/dotnet/api/system.insufficientexecutionstackexception) on a small stack before it reaches [RQ1003](../diagnostics/RQ1003.md).

### Tier

```csharp
public ExecutionTier Tier { get; set; }
```

The execution tier that runs scripts. [`ExecutionTier.Tiered`](executiontier.md) unless set.

### Trace

```csharp
public ScriptTrace Trace { get; set; }
```

The trace setting a script's run starts with, as if its first clause were a `trace` ([language design §7](../design/language-design.md#7-control-flow), *Tracing*): [`ScriptTrace.Off`](scripttrace.md) unless set. The script's own `trace` changes it for the rest of its run. A [`ReqqSession`](reqqsession.md) starts with the setting as it is when the session is made.

Throws:

- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): The value is not a trace setting.

Tracing costs nothing while the setting is off: a script with no `trace` that can turn tracing on is compiled with no tracing at all while this is [`ScriptTrace.Off`](scripttrace.md), and one with such a `trace` runs untraced code until tracing is on. With another setting every script can trace. A script compiled before a change is compiled again on its next run.

### TraceOutput

```csharp
public TextWriter? TraceOutput { get; set; }
```

Where trace lines go: the clauses a script's `trace`, or [`Trace`](reqqengine.md#trace), shows as they run ([language design §7](../design/language-design.md#7-control-flow), *Tracing*). `null`, the default, is [`Output`](reqqengine.md#output), so trace lines and what the script says come in the order they happened.

### TracePauses

```csharp
public bool TracePauses { get; set; }
```

Whether a script's run starts pausing after each clause it shows, as if its first clause were `trace ?results`, with [`Trace`](reqqengine.md#trace) the setting ([language design §7](../design/language-design.md#7-control-flow), *Tracing*, interactive tracing). `false` unless set. A [`ReqqSession`](reqqsession.md) starts with it as it is when the session is made.

At each pause the run reads lines from [`Input`](reqqengine.md#input): an empty one runs on to the next pause, and any other runs there as the code of an `interpret` that lists every variable in reach, which it may read and assign; an error in it is written to the trace output, and the run pauses again. At the end of the input the run goes on without pausing. With [`Trace`](reqqengine.md#trace) at [`ScriptTrace.Off`](scripttrace.md), the run starts at [`ScriptTrace.All`](scripttrace.md).

The script is compiled ready to pause, its variables in cells a typed line can reach, and so compiled again on its next run after a change. A run with no [`Input`](reqqengine.md#input) is [RQ1015](../diagnostics/RQ1015.md), thrown before the script starts; one where [`AllowInterpret`](reqqengine.md#allowinterpret) is off does not compile ([RQ0178](../diagnostics/RQ0178.md)), as each typed line is an `interpret`.

### Warned

```csharp
public Action<IReadOnlyList<ScriptDiagnostic>>? Warned { get; set; }
```

Given the compiler's warnings and hints about a script, before the script runs; not called for one without any, or for one that has errors, which does not run. `null`, the default, for none: [`Diagnostics`](runresult.md#diagnostics) has them once the script has run, but a script that throws gives no result, and one that runs for an hour gives it an hour later.

Called for a session's entries too ([`ReqqSession`](reqqsession.md)), and not for the code of an `interpret`. It runs on the thread the script runs on, so with [`RunAsync`](reqqengine.md#runasync) not on the caller's. An exception it throws ends the run, which has not started.

## Methods

### Address

```csharp
public void Address(string name, Action<FormattableString, string?, CancellationToken> handler)
```

Registers the `address` environment `name`, whose commands give no value and may have an input, as [`Address`](reqqengine.md#address)'s may.

- `name`: The environment's name, as a script writes it after `address`: a Reqq name.
- `handler`: What runs a command, with its input, null when it has none, and the token that stops the run.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `name` or `handler` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `name` is not a name a script can write.

```csharp
public void Address(string name, Action<FormattableString, CancellationToken> handler)
```

Registers the `address` environment `name`, whose commands give no value and whose handler also gets the token that stops the run, as [`Address`](reqqengine.md#address)'s does.

- `name`: The environment's name, as a script writes it after `address`: a Reqq name.
- `handler`: What runs a command, with the token that stops the run.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `name` or `handler` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `name` is not a name a script can write.

```csharp
public void Address(string name, Action<FormattableString> handler)
```

Registers the `address` environment `name`, whose commands give no value ([language design §8](../design/language-design.md#8-host-commands-address)): a script's `address name "…"` calls `handler`, and using it as a value does not compile. Otherwise as [`Address`](reqqengine.md#address).

- `name`: The environment's name, as a script writes it after `address`: a Reqq name.
- `handler`: What runs a command.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `name` or `handler` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `name` is not a name a script can write.

```csharp
public void Address<TResult>(string name, Func<FormattableString, string?, CancellationToken, TResult?> handler)
```

Registers the `address` environment `name`, whose handler also gets the text a command gives it with `with input` ([language design §8](../design/language-design.md#8-host-commands-address)), such as what a program reads from its standard input, and the token that stops the run. Only an environment registered so takes an input: for any other, `with input` does not compile ([RQ0209](../diagnostics/RQ0209.md)). Otherwise as [`Address`](reqqengine.md#address).

- `TResult`: The type of a command's value, as the script sees it, or a task of it.

- `name`: The environment's name, as a script writes it after `address`: a Reqq name.
- `handler`: What runs a command, with its input and the token that stops the run.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `name` or `handler` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): As for [`Address`](reqqengine.md#address).

The input is `null` for a command without one, and never for a command with one: a null string is `""`. A string comes as the script has it; a sequence comes as a line for each value, each ended by `\n`, on every platform, with the values written as `say` writes them.

```csharp
public void Address<TResult>(string name, Func<FormattableString, CancellationToken, TResult?> handler)
```

Registers the `address` environment `name`, whose handler also gets the token that stops the run ([language design §8](../design/language-design.md#8-host-commands-address)): the host's token for the run, or, in a lambda kept past its run, the token of the scope [`CancelKeptCalls`](reqqengine.md#cancelkeptcalls) made for the call. So a cancelled run stops the query or process a command started, not only the script's wait for it. An `exit` on another thread that ends the script while it waits does not cancel it. Otherwise as [`Address`](reqqengine.md#address).

- `TResult`: The type of a command's value, as the script sees it, or a task of it.

- `name`: The environment's name, as a script writes it after `address`: a Reqq name.
- `handler`: What runs a command, with the token that stops the run.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `name` or `handler` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): As for [`Address`](reqqengine.md#address).

```csharp
public void Address<TResult>(string name, Func<FormattableString, TResult?> handler)
```

Registers the `address` environment `name` ([language design §8](../design/language-design.md#8-host-commands-address)), in place of one of that name: a script's `address name "…"` calls `handler` with the command, and its value is what the handler returns, a `TResult`.

- `TResult`: The type of a command's value, as the script sees it, or a task of it.

- `name`: The environment's name, as a script writes it after `address`: a Reqq name.
- `handler`: What runs a command.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `name` or `handler` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `name` is not a name a script can write, or `TResult` is a value type with a `GetAwaiter` that is not public or whose awaiter is not (a [`ValueTask`](https://learn.microsoft.com/dotnet/api/system.threading.tasks.valuetask-1) of a type that is not public), which a script could not wait for.

A command is a string literal or an interpolated string. The handler gets it as a [`FormattableString`](https://learn.microsoft.com/dotnet/api/system.formattablestring): an interpolated string's values are its arguments, not text, so a handler can pass them on as parameters (EF Core's `ExecuteSql` and `FromSql` take a [`FormattableString`](https://learn.microsoft.com/dotnet/api/system.formattablestring) for that). A literal command has no arguments. The format keeps each hole's alignment and format; formatting the arguments, and in which culture, is the handler's choice.

A command fails when the handler throws: the exception reaches the script as any .NET exception does, with the command's place, and a `catch` may handle it. The handler runs on the script's thread. A script that names an environment not registered does not compile; one compiled before a registration is compiled again on its next run.

A `TResult` the script may not use (not granted with [`Allow`](reqqengine.md#allow), or not public) is seen as its nearest granted base class, [`Object`](https://learn.microsoft.com/dotnet/api/system.object) at the last, as a `dynamic` value is: the script can pass the value on, not use its members.

A `TResult` that a script's `await` takes ([`Task`](https://learn.microsoft.com/dotnet/api/system.threading.tasks.task-1), [`ValueTask`](https://learn.microsoft.com/dotnet/api/system.threading.tasks.valuetask-1), [`Task`](https://learn.microsoft.com/dotnet/api/system.threading.tasks.task), [`ValueTask`](https://learn.microsoft.com/dotnet/api/system.threading.tasks.valuetask), or any type with a `GetAwaiter`, its own or a granted extension method's) is waited for: a command is done when its clause ends, and its value is the task's result, nothing for a task that has none. The wait is an `await`'s: cancelling the run ends it, and a run with [`ScriptThreads`](reqqengine.md#scriptthreads) off cannot wait for a task that is not done yet. The overload whose handler takes a [`CancellationToken`](https://learn.microsoft.com/dotnet/api/system.threading.cancellationtoken) lets a cancelled run stop the work the command started too.

So granting an extension `GetAwaiter` (an "await a [`TimeSpan`](https://learn.microsoft.com/dotnet/api/system.timespan)" helper, say) makes every command whose result it takes wait, as `await` would, and give what the awaiter gives. What the grants are when a script is bound decides it, not this registration.

### Allow

```csharp
public void Allow(params ReadOnlySpan<Type> types)
```

Grants scripts the use of `types`, on top of the safe core every script has ([.NET interop §1](../design/dotnet-interop.md#1-decided)): their members become usable, and each is in scope by its simple name, as if by a C# global using, as well as by its qualified name.

- `types`: The types to grant.

Throws:

- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): A type is null, a constructed generic type, an array, a pointer or a by-ref type: grant a generic type by its definition and an array by its element type.

The safe core is C#'s keyword types, [`Math`](https://learn.microsoft.com/dotnet/api/system.math), [`MathF`](https://learn.microsoft.com/dotnet/api/system.mathf), [`Convert`](https://learn.microsoft.com/dotnet/api/system.convert), [`BitConverter`](https://learn.microsoft.com/dotnet/api/system.bitconverter), [`StringBuilder`](https://learn.microsoft.com/dotnet/api/system.text.stringbuilder), [`Encoding`](https://learn.microsoft.com/dotnet/api/system.text.encoding), [`Rune`](https://learn.microsoft.com/dotnet/api/system.text.rune), [`StringComparer`](https://learn.microsoft.com/dotnet/api/system.stringcomparer), the generic collections, [`Enumerable`](https://learn.microsoft.com/dotnet/api/system.linq.enumerable), [`Array`](https://learn.microsoft.com/dotnet/api/system.array), value tuples, the date and time types, [`Guid`](https://learn.microsoft.com/dotnet/api/system.guid) and [`Regex`](https://learn.microsoft.com/dotnet/api/system.text.regularexpressions.regex), with the enums and interfaces they use. Nothing in it reaches outside the script: no file system, processes, network, environment, reflection or threads.

A generic type is granted by its definition, `typeof(List<>)`; the types nested in a granted type come with it. A value of a type that is not granted can be held and passed on, but its members cannot be used. A script compiled before a grant is compiled again on its next run.

### AllowAssembly

```csharp
public void AllowAssembly(Assembly assembly)
```

Grants scripts every public type of `assembly` ([.NET interop §1](../design/dotnet-interop.md#1-decided), *Granting an assembly*), as if each had been passed to [`Allow`](reqqengine.md#allow): for a library of the host's own, written for scripts. Each namespace those types are in counts as granted for a script's `use`, as [`AllowNamespace`](reqqengine.md#allownamespace) with the assembly would.

- `assembly`: The assembly whose public types to grant.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `assembly` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `assembly` ships with .NET, is dynamic (made with [`AssemblyBuilder`](https://learn.microsoft.com/dotnet/api/system.reflection.emit.assemblybuilder)), or has no public type.

The types nested in a granted type come with it, and a generic type is granted by its definition. An assembly's types are fixed once it is loaded, so a script binds the same whenever it compiles. A type taken away with [`Deny`](reqqengine.md#deny), before or after, stays denied. A script compiled before the grant is compiled again on its next run.

An assembly that ships with .NET is refused: the core library alone holds [`File`](https://learn.microsoft.com/dotnet/api/system.io.file), [`Environment`](https://learn.microsoft.com/dotnet/api/system.environment), threads and reflection, which the safe core keeps out. Grant such types by type or by namespace instead, where what a script gets is visible in the call. The check is the assembly's strong-name key (the runtime's two), a guard against an accident, not an attack.

### AllowEverything

```csharp
public void AllowEverything()
```

Switches the sandbox off ([.NET interop §1](../design/dotnet-interop.md#1-decided), *Granting everything*): scripts may use every public .NET type, files, programs, reflection and native code included, so a script can do whatever this process can. For scripts as trusted as the host's own code, and no others.

It answers only what would be a missing grant, as if each had been given when it was asked for, so a script that runs with exact grants means the same with this. A simple name with no granted type is one of .NET's own, the core library's first; another library's type needs its full name, or a `use`. Here a `use` does what granting what it names would: it settles which of two types a name means, and brings the extension methods of a static class.

A type is found in the loaded assemblies and in those the process was started with. A type taken away with [`Deny`](reqqengine.md#deny), before or after, stays denied, but that stops nobody here: reflection reaches it. It registers no `address` environment, and leaves [`AllowInterpret`](reqqengine.md#allowinterpret) and [`RegexTimeout`](reqqengine.md#regextimeout) as they are. It cannot be taken back: make another engine. A check with `grantUses` ([`Check`](reqqengine.md#check)) does not look in a collectible assembly, a plug-in's say, but for the script's own libraries.

### AllowNamespace

```csharp
public void AllowNamespace(string ns, Assembly? assembly = null)
```

Grants scripts the public types of namespace `ns` as they are now ([.NET interop §1](../design/dotnet-interop.md#1-decided), *Granting a namespace*): as if each had been passed to [`Allow`](reqqengine.md#allow), found in `assembly`, or in every loaded assembly when it is `null`. A script's `use` of the namespace needs this grant.

- `ns`: The namespace, as `System.IO`.
- `assembly`: The assembly to look in; `null` for every loaded one.

Throws:

- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `ns` is empty, or no public type is in it where the grant looks: a misspelt name, or an assembly not loaded yet.

Exactly that namespace: `System.IO` grants none of `System.IO.Compression`. A snapshot, so a script binds the same whenever it compiles: a type in an assembly loaded after the call is not granted. Name the assembly of types that may not be loaded yet, or that are in a collectible load context, which the search without one passes over.

Without an assembly, it reads the public types of every loaded assembly, a few milliseconds. A type taken away with [`Deny`](reqqengine.md#deny), before or after, stays denied.

### Build

```csharp
public BuildResult Build(string source, string path, string name, bool debug = false, IEnumerable<ScriptLibrary>? references = null)
```

Compiles `source`, with its modules, into a program that .NET starts without the script and without this engine (docs/design/compiler.md), and does not run it. [`WriteTo`](buildresult.md#writeto) writes its files.

- `source`: The script.
- `path`: The script's file name, for the diagnostics, the program's run-time errors and to find its modules; empty for none.
- `name`: The program's name, which its files start with: `main` for `main.dll`.
- `debug`: Whether the program is to run in a debugger: .NET then runs its code as it was compiled, slower, so the debugger can stop at each clause and show each variable. Without it the program has its debug information too, but a debugger may pass over its code as not the user's own.
- `references`: Libraries that the script has without a `requires library`, as what a project references: a `use` brings their types into scope, and the program gets a copy of each. Where one needs another of them, it gets that one, and not a copy that lies beside it.

Returns: The diagnostics, and the program when there is no error among them.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source`, `path` or `name` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `name` can't be a file's name, or one of the `references` is no library, but a [`Refuse`](scriptlibrary.md#refuse).

The program has no sandbox: what the script may use is decided now, by the engine's grants, and nothing asks when it runs. It has the `address` environments `shell` and `capture` of the `reqq` command where the engine has those, and no others: a script that uses another one of the host's, or a name it exposed ([`Expose`](reqqengine.md#expose)), can't be built ([RQ0227](../diagnostics/RQ0227.md)).

The code of its `interpret`s has what the engine grants the script, with the same two environments. It may require modules and libraries when the engine has a resolver for them, but the program can't have that one: it reads files, relative to its own folder, and with an engine that does not allow everything ([`AllowEverything`](reqqengine.md#alloweverything)), only modules in that folder and the libraries that the script requires itself.

The program runs on the .NET this process runs on, or a later patch of it. The rest is as for [`Check`](reqqengine.md#check).

### CancelKeptCalls

```csharp
public static KeptCallScope CancelKeptCalls(CancellationToken cancellationToken)
```

Lets `cancellationToken` stop the calls this flow of control makes, until the scope is disposed, of lambdas whose scripts' runs have ended ([language design §7](../design/language-design.md#7-control-flow), *Cancellation*): a lambda a script handed its host, which the host keeps and calls later. Such a lambda stops at its next check once the token is cancelled, a loop pass, call or `jump`, or at an `await`, with [`ReqqCanceledException`](reqqcanceledexception.md) carrying the token, which no `catch` of the lambda catches.

The token is held for the flow of control (an [`AsyncLocal`](https://learn.microsoft.com/dotnet/api/system.threading.asynclocal-1)): the calls made on this thread, or after an `await` of the method that made the scope, and the `async` calls those start, until [`Dispose`](keptcallscope.md#dispose), which puts back the token of the scope outside it, if any. A host holds a script's lambda as a plain delegate, which has no place for a token per call.

A lambda whose run is still going is stopped by that run's token, not this one, and a [`ReqqSession`](reqqsession.md)'s lambdas, while an entry of the session runs, by that entry's. A run that is going never reads the scope, so it costs nothing until its lambdas outlive it.

```csharp
using (ReqqEngine.CancelKeptCalls(frame.Token))
    handler(frame);
```

### Check

```csharp
public RunResult Check(string source, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
```

Compiles `source` as [`Run`](reqqengine.md#run) does, and does not run it: for an editor, or a build that checks its scripts. The errors and warnings are those [`Run`](reqqengine.md#run) would give, and [`Ran`](runresult.md#ran) is false.

- `source`: The script.
- `path`: The script's file name, for the diagnostics and to find its modules; empty for none.
- `grantUses`: Whether a `use` counts as a grant of what it names.
- `references`: Libraries that the script has without a `requires library`, as for [`Build`](reqqengine.md#build).

Returns: The diagnostics, and what the script needs that was not granted.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): One of the `references` is no library, but a [`Refuse`](scriptlibrary.md#refuse).

Nothing of the script runs, but its modules are asked for ([`Modules`](reqqengine.md#modules)), and the assemblies it names types of may be loaded. [`Warned`](reqqengine.md#warned) is not called: the warnings are in the result. What was checked is not kept for a later [`Run`](reqqengine.md#run), so an editor may check at every change.

With `grantUses`, a script's `use` grants what it asks for, for this check alone: who writes a script sees its real errors, and what it uses without saying so, before anyone grants anything. What the host denied ([`Deny`](reqqengine.md#deny)) stays denied. The engine's own grants do not change.

### Classify

```csharp
public IReadOnlyList<ScriptTextSpan> Classify(string source, RunResult& check, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
```

What each piece of `source` is, for an editor to color it, and what [`Check`](reqqengine.md#check) would give, as both take compiling it once.

- `source`: The script.
- `check`: The diagnostics, and what the script needs that was not granted.
- `path`: The script's file name, for the diagnostics and to find its modules; empty for none.
- `grantUses`: Whether a `use` counts as a grant of what it names.
- `references`: Libraries that the script has without a `requires library`, as for [`Build`](reqqengine.md#build).

Returns: The pieces of `source`, in order; blanks and punctuation are left out.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): One of the `references` is no library, but a [`Refuse`](scriptlibrary.md#refuse).

It tells more apart than [`Classify`](reqqsession.md#classify), which only parses: a constant, a procedure, a type, a namespace and a member each have a [`ScriptTextKind`](scripttextkind.md) of their own wherever they are named. A script with errors has its pieces too. The text of its modules is not among them.

### Complete

```csharp
public ScriptCompletions Complete(string source, int caret, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
```

What the word before `caret` in `source`, a script, may be completed with, for an editor's completion list ([language design §13](../design/language-design.md#13-repl), *Editors*). [`Complete`](reqqsession.md#complete) does the same for an entry of a session.

- `source`: The script.
- `caret`: Where the caret is, in UTF-16 characters from the start of `source`.
- `path`: The script's file name, to find its modules; empty for none.
- `grantUses`: Whether a `use` counts as a grant of what it names, as for [`Check`](reqqengine.md#check). A `use` is then offered every type there is.
- `references`: Libraries that the script has without a `requires library`, as for [`Build`](reqqengine.md#build).

Returns: The word before the caret, which may be empty, and what may replace it.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): `caret` is not in `source`.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): One of the `references` is no library, but a [`Refuse`](scriptlibrary.md#refuse).

After a dot, the members of what is left of it, extension methods included. Where a type must stand, after an `as` or an `of`, types and namespaces. In an `expose`, the script's variables. Elsewhere, the variables that have a value or a type by then, with the parameters and what the procedure exposes, the constants, the procedures, the keywords, and the types and namespaces the script may use. Nothing where a new name is written, such as a procedure's or a parameter's, nor in a string, a comment or a number.

The whole script is compiled for it, as [`Check`](reqqengine.md#check) does, with a name in the word's place, and nothing runs. It may have errors elsewhere. A `dynamic` value has no members to offer, as they are known only when the script runs.

### Deny

```csharp
public void Deny(params ReadOnlySpan<Type> types)
```

Takes `types` away from scripts ([.NET interop §1](../design/dotnet-interop.md#1-decided), *Taking a type away*): a denied type is never granted, whatever grants it ([`Allow`](reqqengine.md#allow), [`AllowNamespace`](reqqengine.md#allownamespace) or the safe core), before or after.

- `types`: The types to take away, a generic type as its definition.

Throws:

- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): A type is null, one of C#'s keyword types (`int`, `string`, `object`, …), which every script has, or a constructed generic type, an array, a pointer or a by-ref type.

A denied type is then a type that is not granted: a value of it can be held and passed on, but its members cannot be used, and a `dynamic` value of it is seen as its nearest granted base class. The types nested in it go with it. It is not listed in [`MissingGrants`](runresult.md#missinggrants). Types only: to keep a type without one of its members, grant a wrapper of your own. A script compiled before a denial is compiled again on its next run.

### Describe

```csharp
public ScriptWord? Describe(string source, int position, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
```

What the word at `position` in `source`, a script, means, and where it is declared, for an editor that shows it under the mouse and goes there ([language design §13](../design/language-design.md#13-repl), *Editors*).

- `source`: The script.
- `position`: A place in the word, or right after it, in UTF-16 characters from the start of `source`.
- `path`: The script's file name, to find its modules; empty for none.
- `grantUses`: Whether a `use` counts as a grant of what it names, as for [`Check`](reqqengine.md#check).
- `references`: Libraries that the script has without a `requires library`, as for [`Build`](reqqengine.md#build).

Returns: What the word means; `null` for a keyword, for text that is no word, and for a name that means nothing there.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): `position` is not in `source`.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): One of the `references` is no library, but a [`Refuse`](scriptlibrary.md#refuse).

The whole script is compiled for it, as [`Check`](reqqengine.md#check) does, and nothing runs. It may have errors. A member of a `dynamic` value is found only when the script runs, so little is said of one.

### DescribeCall

```csharp
public ScriptCall? DescribeCall(string source, int position, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null)
```

What the call around `position` in `source`, a script, takes, and which of its arguments is there, for an editor that helps with them as they are typed ([language design §13](../design/language-design.md#13-repl), *Editors*).

- `source`: The script.
- `position`: Where the caret is, in UTF-16 characters from the start of `source`.
- `path`: The script's file name, to find its modules; empty for none.
- `grantUses`: Whether a `use` counts as a grant of what it names, as for [`Check`](reqqengine.md#check).
- `references`: Libraries that the script has without a `requires library`, as for [`Build`](reqqengine.md#build).

Returns: What may be called there; `null` outside a call, for a cast such as `int(x)`, and for what is found only when the script runs, as a member of a `dynamic` value is.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): `position` is not in `source`.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): One of the `references` is no library, but a [`Refuse`](scriptlibrary.md#refuse).

The call is the innermost one whose brackets the place is in, of a procedure, a method, a constructor or a delegate, or a `call` without brackets. It may lack its closing bracket and its arguments, and there may be errors elsewhere.

The whole script is compiled for it, as [`Check`](reqqengine.md#check) does, and nothing runs.

### Expose

```csharp
public void Expose<T>(string name, T? value)
```

Exposes `value` to scripts as `name` ([language design §12](../design/language-design.md#12-embedding)), in place of what was exposed by that name: a script reads it as it reads a variable, in its top level, its procedures (without `expose`), its lambdas, its modules and the code it interprets, and cannot assign it.

- `T`: The type scripts see the value as.

- `name`: The name scripts read it by: a Reqq name.
- `value`: The value, null too.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `name` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `name` is not a name a script can write.

Exposing is not a grant. The name has the type `T`, and a script uses its members only when `T` is granted ([`Allow`](reqqengine.md#allow)): so a host may grant an interface and expose an object that implements it, and scripts cannot make more objects of the type or reach its static members. Until then a script can hold the value and pass it on, and a use of a member is an error that lists the type in [`MissingGrants`](runresult.md#missinggrants). A `T` that is not public is seen as its nearest public granted base class, [`Object`](https://learn.microsoft.com/dotnet/api/system.object) at the last.

A script that declares the name, as a variable, a parameter or a constant, does not compile ([RQ0104](../diagnostics/RQ0104.md)), nor does one that assigns it ([RQ0202](../diagnostics/RQ0202.md)). A run uses what was exposed when it started; a script compiled before this call is compiled again on its next run, so a value that changes from run to run, as a request's, belongs in a getter ([`ExposeProperty`](reqqengine.md#exposeproperty)), not in an `Expose` before each run. A value of a struct is copied when the script reads it, as a read-only variable's is.

### ExposeProperty

```csharp
public void ExposeProperty<T>(string name, Func<T?> get, Action<T?>? set = null)
```

Exposes a property to scripts as `name` ([language design §12](../design/language-design.md#12-embedding)), in place of what was exposed by that name: a script's read of it calls `get`, and its assignment calls `set`, or does not compile without one ([RQ0202](../diagnostics/RQ0202.md)). Otherwise as [`Expose`](reqqengine.md#expose).

- `T`: The type scripts see the property as.

- `name`: The name scripts use it by: a Reqq name.
- `get`: What a read calls.
- `set`: What an assignment calls; null for a property scripts only read.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `name` or `get` is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `name` is not a name a script can write, or `set` is given for a `T` that is not public, which no script could name a value of.

Each read calls the getter again, so a property may change between two reads, or give each thread or request a value of its own, which the getter finds. A script assigns it with `=`, a compound assignment (which calls the getter, then the setter), a deconstruction or a `parse` template; not as a loop's variable, nor by `ref` or `out`, as a property is not a variable. Both run on the script's thread, and an exception either throws reaches the script as any .NET exception does, at the place of the clause that read or assigned. A getter that returns a task gives the task: it is not waited for, as an `address` handler's is.

### FindReferences

```csharp
public ScriptReferences? FindReferences(string source, int position, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null, IEnumerable<ScriptFile>? others = null)
```

Every place that names what the word at `position` in `source`, a script, names: the same variable, constant, procedure, parameter or label, not another one that is called the same ([language design §13](../design/language-design.md#13-repl), *Editors*).

- `source`: The script.
- `position`: A place in the word, or right after it, in UTF-16 characters from the start of `source`.
- `path`: The script's file name, to find its modules; empty for none.
- `grantUses`: Whether a `use` counts as a grant of what it names, as for [`Check`](reqqengine.md#check).
- `references`: Libraries that the script has without a `requires library`, as for [`Build`](reqqengine.md#build).
- `others`: Other scripts to look in, its modules among them; null for none. They are read only for a name that they can use, and compiled only when they load its file.

Returns: The places; `null` for what no script declares, such as a type, a member or a name the host exposes, and for text that is no name.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): `position` is not in `source`.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): One of the `references` is no library, but a [`Refuse`](scriptlibrary.md#refuse).

The places are in the script and in the modules it loads, and with `others` in each of those that loads the file that declares the name. The text an `interpret` runs is not looked at, as it is not known before it does.

The whole script is compiled for it, once, as [`Check`](reqqengine.md#check) does, and nothing runs. It may have errors, and a clause that has one may lack a place.

### Outline

```csharp
public IReadOnlyList<ScriptOutlineItem> Outline(string source, string path = "")
```

The procedures and the constants that `source`, a script, declares, for an editor's outline of it ([language design §13](../design/language-design.md#13-repl), *Editors*).

- `source`: The script.
- `path`: The script's file name, for the places; empty for none.

Returns: Those at the top level, in the order they are written, each with those in it.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.

The script is only parsed, so this is fast, and one with errors has an outline too. What its modules declare is not in it.

### Rename

```csharp
public ScriptRename Rename(string source, int position, string? newName, string path = "", bool grantUses = false, IEnumerable<ScriptLibrary>? references = null, IEnumerable<ScriptFile>? others = null)
```

Gives what the word at `position` in `source`, a script, names another name, wherever the script names it ([`FindReferences`](reqqengine.md#findreferences); [language design §13](../design/language-design.md#13-repl), *Editors*), or says why it can't.

- `source`: The script.
- `position`: A place in the word, or right after it, in UTF-16 characters from the start of `source`.
- `newName`: The new name; `null` to ask only whether the word can be renamed, before somebody types one.
- `path`: The script's file name, to find its modules; empty for none.
- `grantUses`: Whether a `use` counts as a grant of what it names, as for [`Check`](reqqengine.md#check).
- `references`: Libraries that the script has without a `requires library`, as for [`Build`](reqqengine.md#build).
- `others`: Every other file that may be changed, or may use what is: the script's modules, and the scripts that require them or this one. Null, the default, when they are not known. They are read only for a name that they can use.

Returns: The changes, or the reason there are none ([`Refusal`](scriptrename.md#refusal)).

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): `position` is not in `source`.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): One of the `references` is no library, but a [`Refuse`](scriptlibrary.md#refuse).

The script it makes is compiled and compared with the one it was. Where a word would mean something else, or there would be an error that was not there, nothing is changed. The script may have errors already, but a clause that can't be read for one keeps the old name.

What other files may name, a procedure or a constant of a module, or a parameter of such a procedure, is renamed only with `others`, in all of them: every script that loads a file that changes is compared as the script itself is. It stays when a module that has it is not among them. So does a variable that an `interpret` gives its code, as that is text. An element of a tuple that has its name from a variable keeps it: `(total, 2)` becomes `(total: sum, 2)`.

Nothing runs, and no file is written: the changes are the answer.

### Run

```csharp
public RunResult Run(string source, string path = "", IReadOnlyList<string>? arguments = null, CancellationToken cancellationToken = default)
```

Compiles and runs `source`. A script with compile-time errors does not run: the result has its diagnostics. A run-time error is thrown to the caller as it is (language design §7): a [`ReqqException`](reqqexception.md) for Reqq's own errors, or the .NET exception C# would have thrown. Either says where it happened: [`ScriptPlace.Of`](scriptplace.md#of).

- `source`: The script.
- `path`: The script's file name, for diagnostics and run-time errors; empty for none.
- `arguments`: The script's arguments, which `parse arg` reads ([language design §7](../design/language-design.md#7-control-flow), *Parsing text*): joined with single blanks for one template, or one per template when the templates are separated by commas. They are copied when the run starts; null is none, and a null argument reads as `""`.
- `cancellationToken`: Stops the run ([language design §7](../design/language-design.md#7-control-flow), *Cancellation*): the script stops at its next loop pass, `jump`, procedure or lambda call, `interpret` or `exit`, and throws [`ReqqCanceledException`](reqqcanceledexception.md) with the place it had got to; a token already cancelled stops it before it starts. No `catch` of the script catches it, and its `finally` blocks run. A .NET call the script is waiting in, such as `Thread.Sleep`, is not interrupted: the run stops once it returns.

Returns: The diagnostics, and the value the script passed to `exit`.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): [`Tier`](reqqengine.md#tier) is not an execution tier.
- [`PlatformNotSupportedException`](https://learn.microsoft.com/dotnet/api/system.platformnotsupportedexception): [`Tier`](reqqengine.md#tier) is [`ExecutionTier.Compiled`](executiontier.md) and the process cannot run generated code (Native AOT).
- [`ReqqCanceledException`](reqqcanceledexception.md): `cancellationToken` stopped the run ([RQ1010](../diagnostics/RQ1010.md)).

The script runs on a script thread with a 16 MB stack, and this method waits for it: both tiers then reach [`MaxCallDepth`](reqqexception.md#maxcalldepth) nested calls whatever thread the host calls from, and the next call is [RQ1003](../diagnostics/RQ1003.md) on both ([language design §7](../design/language-design.md#7-control-flow)). The run has the caller's cultures and execution context (so its [`AsyncLocal`](https://learn.microsoft.com/dotnet/api/system.threading.asynclocal-1) values), and its thread is a background thread: a script still running does not keep the process alive by itself. Script threads are reused from run to run, by every engine in the process, and one idle for 30 seconds ends; a run that finds none idle starts one, so runs from several threads at once never wait for one another.

In a browser or under WASI, where a thread may not be available, or with [`ScriptThreads`](reqqengine.md#scriptthreads) false, the script runs on the caller's thread instead, and a deep recursion may end with [`InsufficientExecutionStackException`](https://learn.microsoft.com/dotnet/api/system.insufficientexecutionstackexception) before it reaches [RQ1003](../diagnostics/RQ1003.md).

The same holds for a lambda of the script that .NET or the host calls on a thread of its own: it runs on that thread's stack, and the calls it makes there count from 0, apart from the run's ([.NET interop §2](../design/dotnet-interop.md#2-how-it-works), *Lambdas and delegates*). On a small stack a deep recursion in it may end with [`InsufficientExecutionStackException`](https://learn.microsoft.com/dotnet/api/system.insufficientexecutionstackexception) before it reaches [RQ1003](../diagnostics/RQ1003.md); a thread with a large stack reaches [RQ1003](../diagnostics/RQ1003.md), on both tiers alike.

A script's `await` blocks its thread until the task is done ([.NET interop §2](../design/dotnet-interop.md#2-how-it-works), *Awaiting*). A script thread has no [`SynchronizationContext`](https://learn.microsoft.com/dotnet/api/system.threading.synchronizationcontext), so the tasks the script starts, or the host methods it calls start, continue on the thread pool. A task that needs the thread calling this method, such as one started on a UI thread that posts its continuation back to it, never finishes while this method waits for the script: call it from a thread no awaited task needs, or await [`RunAsync`](reqqengine.md#runasync) instead, which leaves the thread free. A run cancelled while its `await` waits stops there, without waiting for the task. In a browser or under WASI, or with [`ScriptThreads`](reqqengine.md#scriptthreads) false, where the script runs on the caller's thread, a task that is not done yet cannot be waited for: its `await` is [RQ1017](../diagnostics/RQ1017.md).

The engine keeps the last 16 programs it compiled, by source and path, so a script run again is not parsed, bound or (once it runs on the IL tier) compiled to IL again.

### RunAsync

```csharp
public Task<RunResult> RunAsync(string source, string path = "", IReadOnlyList<string>? arguments = null, CancellationToken cancellationToken = default)
```

Compiles and runs `source` as [`Run`](reqqengine.md#run) does, without blocking the calling thread: the task completes when the script has run ([language design §12](../design/language-design.md#12-embedding)). What [`Run`](reqqengine.md#run) would throw, the task holds instead, the script's own exceptions with their places ([`ScriptPlace.Of`](scriptplace.md#of)).

- `source`: The script.
- `path`: The script's file name, for diagnostics and run-time errors; empty for none.
- `arguments`: The script's arguments, as for [`Run`](reqqengine.md#run); copied when this method is called.
- `cancellationToken`: Stops the run, as for [`Run`](reqqengine.md#run).

Returns: The diagnostics, and the value the script passed to `exit`.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `source` or `path` is null.

The script runs on a script thread, as for [`Run`](reqqengine.md#run), and the engine's properties are read when this method is called. Its own `await` still blocks its script thread ([.NET interop §2](../design/dotnet-interop.md#2-how-it-works), *Awaiting*): this method frees the host's thread, not the script's. So a host on a UI thread can await it there, and a task the script awaits that needs the UI thread is not kept waiting for it, as it is while [`Run`](reqqengine.md#run) blocks that thread. What awaits the task goes on where it chose to, never on the script thread.

A run that `cancellationToken` stops gives a cancelled task, as a C# `async` method does: awaiting it throws the run's [`ReqqCanceledException`](reqqcanceledexception.md), with its place. So does any other [`OperationCanceledException`](https://learn.microsoft.com/dotnet/api/system.operationcanceledexception) the script lets out, such as that of a task it awaited that was cancelled.

In a browser or under WASI, or with [`ScriptThreads`](reqqengine.md#scriptthreads) false, the script runs on the caller's thread, as [`Run`](reqqengine.md#run) runs it there, and the task is complete when this method returns.
