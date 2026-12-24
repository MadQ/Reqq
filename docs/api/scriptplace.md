# ScriptPlace

```csharp
public sealed class ScriptPlace
```

Where in a script a run-time error happened ([language design §7](../design/language-design.md#7-control-flow), run-time errors): for a [`ReqqException`](reqqexception.md) and for a .NET exception alike, so a host shows both the same way.

An error keeps the first place it was given. A script that catches an error and raises it again elsewhere raises it with the place where it first happened, and an exception object a host throws into two runs keeps the place the first run gave it.

## Properties

### Column

```csharp
public int Column { get; }
```

The column the statement starts at, from 1, in UTF-16 characters, as editors count.

### Line

```csharp
public int Line { get; }
```

The line of the statement that was running, from 1.

### Path

```csharp
public string Path { get; }
```

The path the script was run with; empty when it had none. In a REPL entry ([`ReqqSession`](reqqsession.md)), `<procedure q>` for a place in a procedure an earlier entry defined, with its line counted in it.

## Methods

### Of

```csharp
public static ScriptPlace? Of(Exception error)
```

Where `error` happened in a script: the statement that raised it or, for an exception thrown in .NET code, the statement that called that code. Null when it did not come out of a script.

### ToString

```csharp
public override string ToString()
```

The form compilers use, which editors and build logs link to the place: `hello.reqq(3,5)`.
