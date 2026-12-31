# ScriptDiagnostic

```csharp
public sealed class ScriptDiagnostic
```

A problem the compiler found in a script, with its place ([language design §12](../design/language-design.md#12-embedding)): what a host shows its user, without knowing how the compiler keeps spans.

A class with read-only properties rather than a record: nothing about it is for a host to copy, change or take apart.

## Properties

### Column

```csharp
public int Column { get; }
```

The column it starts at, from 1, in UTF-16 characters, as editors count.

### EndColumn

```csharp
public int EndColumn { get; }
```

The column after its last character, from 1, in UTF-16 characters. The same place as its start for one that is about a place and no text there, such as something missing.

### EndLine

```csharp
public int EndLine { get; }
```

The line it ends on, from 1: [`Line`](scriptdiagnostic.md#line) for most.

### Fixes

```csharp
public IReadOnlyList<ScriptFix> Fixes { get; }
```

The changes that would take it away, the one to pick first being first; none when only the writer knows what was meant. After the ones for its text comes, for a warning, one that turns it off at its place with `#warn off`. They are looked for when asked for, and for nothing else.

### Id

```csharp
public string Id { get; }
```

Its ID, such as `RQ0101`; each has a page in `docs/diagnostics/`.

### Line

```csharp
public int Line { get; }
```

The line it starts on, from 1.

### Message

```csharp
public string Message { get; }
```

What is wrong, in a sentence or two.

### Path

```csharp
public string Path { get; }
```

The path the script was run with; empty when it had none. In a REPL entry ([`ReqqSession`](reqqsession.md)), `<procedure q>` for a place in a procedure an earlier entry defined, with its line counted in it.

### Severity

```csharp
public ScriptSeverity Severity { get; }
```

Whether it is an error, which stops the script from running, or a warning.

## Methods

### HelpLink

```csharp
public static string HelpLink(string id)
```

The address of the page about an ID, such as `RQ0101`, for an editor or a console that can show a link.

- `id`: The ID, a diagnostic's or a run-time error's ([`Id`](reqqexception.md#id)).

Throws:

- [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception): `id` is null.

### ToString

```csharp
public override string ToString()
```

The form compilers use, which editors and build logs link to the place: `hello.reqq(3,5): error RQ0101: …`.
