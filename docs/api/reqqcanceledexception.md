# ReqqCanceledException

```csharp
public sealed class ReqqCanceledException : OperationCanceledException
```

The end of a run its host cancelled with a [`CancellationToken`](https://learn.microsoft.com/dotnet/api/system.threading.cancellationtoken), [RQ1010](../diagnostics/RQ1010.md) ([language design §7](../design/language-design.md#7-control-flow), *Cancellation*), with the place the run had got to when it stopped.

An [`OperationCanceledException`](https://learn.microsoft.com/dotnet/api/system.operationcanceledexception) with the host's token, as .NET code expects of a cancelled call: `catch (OperationCanceledException) when (token.IsCancellationRequested)` takes it. Not a [`ReqqException`](reqqexception.md), which a script's `catch` can catch: no `catch` of the run it stops catches this one, of any type, so a script cannot keep its host from stopping it. It unwinds as `exit` does, through every `finally`. A nested run's, which a host method let out into the script that called it, is an exception that script may catch.

## Properties

### Code

```csharp
public int Code { get; }
```

Its number: 1010.

### Column

```csharp
public int Column { get; }
```

The column it stopped at, from 1; 0 while not known.

### Description

```csharp
public string Description { get; }
```

What happened, without the ID and the place that [`Message`](reqqcanceledexception.md#message) adds.

### Id

```csharp
public string Id { get; }
```

Its ID: `RQ1010`.

### Line

```csharp
public int Line { get; }
```

The line it stopped on, from 1; 0 while not known.

### Message

```csharp
public override string Message { get; }
```

The message with the ID and, once known, the place: `RQ1010 (3,1): …`.

### SourcePath

```csharp
public string? SourcePath { get; }
```

The script it stopped in, when it has a path.
