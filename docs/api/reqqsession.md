# ReqqSession

```csharp
public sealed class ReqqSession
```

A REPL session ([language design §13](../design/language-design.md#13-repl)): entries, each a piece of Reqq, run one after another and share the variables and procedures they define.

A variable an entry assigns at its top level is the session's: the entries after it read and assign it. One assigned without a declaration has the type of its value, and a later entry may give it a value of another type (an `object` says nothing about what it is, so that one is `dynamic`); one declared with a type (`n as int = 1`) keeps that type, and a later entry may declare it again with another. A procedure an entry defines can be called by the entries after it, and an entry that defines it again replaces it. A compile-time error in such a procedure, or a run-time error in it, is placed in it: `<procedure q>(2,5)`.

`#abutment`, `#checked` and `#culture`, first in an entry, set the mode for that entry and the ones after it, until another entry sets it again; `#warn` does too, from its line on. A procedure keeps the `#abutment`, `#checked` and `#warn` settings it was defined under; the culture is the run's, so it formats in the culture of the entry that calls it.

An entry that is an expression, or a call that has a value, says the value, as `say` would. An entry with compile-time errors does not run and changes nothing. A run-time error is thrown to the caller, as [`Run`](reqqengine.md#run) throws it, and what the entry assigned before it stays. `exit` ends the session ([`Ended`](reqqsession.md#ended)), with its value in the result; `return` at the top level ends only the entry.

Entries run on [`ExecutionTier.Interpreter`](executiontier.md), whatever the engine's [`Tier`](reqqengine.md#tier), with the engine's output, culture, grants and `address` environments as they are when each entry starts, on a script thread as [`Run`](reqqengine.md#run) runs a script. Once an entry has run `#culture`, the entries after it write in that culture rather than [`Culture`](reqqengine.md#culture), until another entry's `#culture` names another. A session runs one entry at a time: starting another while one runs, from another thread or by not awaiting [`RunAsync`](reqqsession.md#runasync), is [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception).

## Constructors

### ReqqSession

```csharp
public ReqqSession(ReqqEngine engine)
```

Starts a session that runs its entries with `engine`'s settings.

- `engine`: The engine whose output, culture, grants and environments the entries have.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `engine` is null.

## Properties

### Ended

```csharp
public bool Ended { get; }
```

Whether an entry ran `exit`, which ends the session: it runs no more entries.

### Folder

```csharp
public string Folder { get; set; }
```

The folder the `requires` of the entries that follow count from, and those of the code they `interpret`, for a REPL whose user can go to another: a full path. Empty, the default, for the one the engine's resolvers were made for.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): The value is null.
- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): The value is neither empty nor a full path.

An entry has no file, so a [`ModuleResolver`](moduleresolver.md) and a [`LibraryResolver`](libraryresolver.md) are given an empty `requiredBy` for it. With a folder set they are given that, with a separator at its end, which those of [`ModuleResolvers`](moduleresolvers.md) and [`LibraryResolvers`](libraryresolvers.md) take as a file in it. A module that an entry required before is asked for again from the folder that entry had. The packages are the engine's to find, wherever this is, and a script that [`RunScript`](reqqsession.md#runscript) runs has its path: give a full one.

## Methods

### Classify

```csharp
public IReadOnlyList<ScriptTextSpan> Classify(string text)
```

The pieces of `text` and what each is, in order, for a REPL to color the entry as it is typed ([language design §13](../design/language-design.md#13-repl)): keywords, names, types, numbers, strings, comments, directives and operators. Blanks and punctuation are left out.

- `text`: The lines of the entry so far.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `text` is null.

From the parser, as the entry would be read now: a word is a [`ScriptTextKind.Keyword`](scripttextkind.md) only where the parser reads it as one, as Reqq's keywords are not reserved, and a name is a [`ScriptTextKind.Type`](scripttextkind.md) only in a type's place. The text need not be a whole entry, nor one without errors. Nothing is bound or run, so it is cheap enough for every key.

### Complete

```csharp
public ScriptCompletions Complete(string text, int caret)
```

What the word before `caret` in `text` may be completed with, for a REPL's completion list ([language design §13](../design/language-design.md#13-repl)).

- `text`: The lines of the entry so far.
- `caret`: Where the caret is, in UTF-16 characters from the start of `text`.

Returns: The word before the caret, which may be empty, and what may replace it.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `text` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): `caret` is not in `text`.

After a dot, the members of what is left of it. A value's are those of its type, found by binding the entry with the session's variables, constants and procedures: `xs.Where(.` offers those of an item of `xs`. For a `dynamic` variable of the session, those of the type of the value it holds now. A type's are its static members and the types nested in it, a namespace's the namespaces and types in it. A generic type with its type arguments, `(Comparer of int).`, has its static members, and without them, `Dictionary.`, the types nested in it, as those take their type arguments last. Where a type must stand, after an `as`, an `of` or a `use`, only types and namespaces are offered. Elsewhere, the session's variables, constants and procedures, then the keywords, then the types and namespaces the script may use; `default` is among them only where it fits, after a value. Where a `select` or a `change` goes on, `when`, `default` and `end`.

Only what a script may use: the members of a type the host did not grant are not offered ([RQ0133](../diagnostics/RQ0133.md)), nor indexers, operators, constructors and events. A variable the entry itself assigns is not offered yet, as the entry has not run; its members are after its dot, when the entry gives it a type. Nothing runs, but the entry is bound for a dot, and for a word that can be a procedure's, so call it when the user asks for completion, not for every key.

Binding the left side of a dot asks the engine's [`Modules`](reqqengine.md#modules) for the session's modules, as an entry does ([language design §7](../design/language-design.md#7-control-flow), *Modules*): an exception the resolver throws is thrown to the caller. For a word it is not: what is offered is known without it. The engine's [`Libraries`](reqqengine.md#libraries) is not asked: a library's types are known once the entry that requires it has run.

It may be called while an entry runs ([`RunAsync`](reqqsession.md#runasync)): it offers what the entries before it kept, and the entry, if it ends meanwhile, keeps what it defined once the completions are made. So a resolver that completing a dot calls delays the end of a running entry until it returns: keep it quick, or cached.

### DescribeCall

```csharp
public ScriptCall? DescribeCall(string text, int caret)
```

What the call around `caret` in `text` takes, and which of its arguments is there, for a REPL that helps with them as they are typed ([language design §13](../design/language-design.md#13-repl)): [`DescribeCall`](reqqengine.md#describecall), with the session's variables, constants and procedures.

- `text`: The lines of the entry so far. It may lack its closing brackets and its `end`.
- `caret`: Where the caret is, in UTF-16 characters from the start of `text`.

Returns: What may be called there; `null` outside a call, for a cast such as `int(x)`, and for a member of a `dynamic` value.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `text` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): `caret` is not in `text`.

Nothing runs, but the entry is bound, which asks the engine's [`Modules`](reqqengine.md#modules) for the session's modules, as [`Complete`](reqqsession.md#complete) does after a dot. It may be called while an entry runs, as that may.

### Groups

```csharp
public IReadOnlyList<ScriptTextGroup> Groups(string text)
```

The groups of `text`'s conditions that nothing but the rule that `and` binds tighter than `or` shows, in order, for a REPL to mark as the entry is typed ([language design §13](../design/language-design.md#13-repl)): each `and` that is a side of an `or` without brackets. `a is >= 2 and < 10 or > 22 and < 30` has two, `a and b` and `(a and b) or c` none.

- `text`: The lines of the entry so far.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `text` is null.

From the parser alone, as [`Classify`](reqqsession.md#classify). A group inside another comes after it.

### IsComplete

```csharp
public bool IsComplete(string text)
```

Whether `text` is a whole entry, rather than one that ends inside something that goes on to another line: an open block (`do`, `select`, `try`, `procedure`, a block lambda), an open bracket, a `/*` comment, a raw string, or a `then` or `else` with nothing after it. A REPL reads another line while the entry is not whole. An entry with an error that more lines cannot fix is whole: running it reports the error.

- `text`: The lines of the entry so far.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `text` is null.

### Run

```csharp
public RunResult Run(string entry, CancellationToken cancellationToken = default)
```

Compiles and runs `entry` in the session. With compile-time errors it does not run, and the result has its diagnostics, placed in the entry. A run-time error is thrown to the caller as [`Run`](reqqengine.md#run) throws it.

- `entry`: The entry: one or more clauses, as a script's.
- `cancellationToken`: Stops the entry as [`Run`](reqqengine.md#run)'s token stops a script, a lambda an earlier entry made included when this entry calls it. What it assigned and defined before it stopped is kept, as after a run-time error, and the session goes on.

Returns: The diagnostics, and the value of `exit` when the entry ran it.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `entry` is null.
- [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception): The session has ended ([`Ended`](reqqsession.md#ended)), or an entry is still running.
- [`ReqqCanceledException`](reqqcanceledexception.md): `cancellationToken` stopped the entry ([RQ1010](../diagnostics/RQ1010.md)).

### RunAsync

```csharp
public Task<RunResult> RunAsync(string entry, CancellationToken cancellationToken = default)
```

Compiles and runs `entry` as [`Run`](reqqsession.md#run) does, without blocking the calling thread, as [`RunAsync`](reqqengine.md#runasync) runs a script: the task completes when the entry has run, and holds what [`Run`](reqqsession.md#run) would throw. The entry is bound before this method returns, with the engine's properties as they are then.

- `entry`: The entry: one or more clauses, as a script's.
- `cancellationToken`: Stops the entry, as for [`Run`](reqqsession.md#run).

Returns: The diagnostics, and the value of `exit` when the entry ran it.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `entry` is null.
- [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception): The session has ended ([`Ended`](reqqsession.md#ended)), or an entry is still running.

Await it before the next entry: a session runs one entry at a time, and starting another while one runs is [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception). A cancelled entry gives a cancelled task, whose [`ReqqCanceledException`](reqqcanceledexception.md) awaiting it throws.

### RunScript

```csharp
public RunResult RunScript(string text, string path, CancellationToken cancellationToken = default)
```

Compiles and runs the script `text` in the session, as a REPL's `#load` does: as an entry, so that its variables and procedures are the session's afterwards. Otherwise it is a script: an expression alone is an error ([RQ0022](../diagnostics/RQ0022.md)) rather than an echo, its places name `path`, its directives are its own and do not change the session's, and its `exit` ends the script, not the session.

- `text`: The script's text.
- `path`: The script's path, for its places.
- `cancellationToken`: Stops the script as [`Run`](reqqsession.md#run)'s token stops an entry.

Returns: The diagnostics, and the value of the script's `exit` when it ran one.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `text` or `path` is null.
- [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception): The session has ended ([`Ended`](reqqsession.md#ended)), or an entry is still running.
- [`ReqqCanceledException`](reqqcanceledexception.md): `cancellationToken` stopped the script ([RQ1010](../diagnostics/RQ1010.md)).

### RunScriptAsync

```csharp
public Task<RunResult> RunScriptAsync(string text, string path, CancellationToken cancellationToken = default)
```

Compiles and runs the script `text` in the session as [`RunScript`](reqqsession.md#runscript) does, without blocking the calling thread, as [`RunAsync`](reqqsession.md#runasync) runs an entry.

- `text`: The script's text.
- `path`: The script's path, for its places.
- `cancellationToken`: Stops the script, as for [`RunScript`](reqqsession.md#runscript).

Returns: The diagnostics, and the value of the script's `exit` when it ran one.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `text` or `path` is null.
- [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception): The session has ended ([`Ended`](reqqsession.md#ended)), or an entry is still running.

### WordStart

```csharp
public static int WordStart(string text, int caret)
```

Where the word that ends at `caret` starts: the start of the run of letters, digits and `_` before it, or `caret` itself when there is none. The word [`Complete`](reqqsession.md#complete) replaces, worked out without parsing or binding, for an editor that asks for it at every key.

- `text`: The lines of the entry so far.
- `caret`: Where the caret is, in UTF-16 characters from the start of `text`.

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `text` is null.
- [`ArgumentOutOfRangeException`](https://learn.microsoft.com/dotnet/api/system.argumentoutofrangeexception): `caret` is not in `text`.
