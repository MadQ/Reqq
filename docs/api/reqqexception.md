# ReqqException

```csharp
public sealed class ReqqException : Exception
```

One of Reqq's own run-time errors, with an ID like a diagnostic's ([RQ1000](../diagnostics/RQ1000.md) and up) and the place in the script ([language design §7](../design/language-design.md#7-control-flow), run-time errors). What C# would throw a .NET exception for stays that .NET exception.

## Fields

### MaxCallDepth

```csharp
public const int MaxCallDepth = 1000
```

How many procedure calls a script may nest ([language design §7](../design/language-design.md#7-control-flow)). The same on every tier, so a deep recursion ends the same way on each: each run has a stack large enough for both to reach it.

## Properties

### Code

```csharp
public int Code { get; }
```

Its number: 1000 for [RQ1000](../diagnostics/RQ1000.md).

### Column

```csharp
public int Column { get; }
```

The column it happened at, from 1; 0 while not known.

### Description

```csharp
public string Description { get; }
```

What went wrong, without the ID and the place that [`Message`](reqqexception.md#message) adds: for a host that shows them its own way.

### Id

```csharp
public string Id { get; }
```

Its ID: `RQ1000`.

### Line

```csharp
public int Line { get; }
```

The line it happened on, from 1; 0 while not known.

### Message

```csharp
public override string Message { get; }
```

The message with the ID and, once known, the place: `RQ1000 (3,1): …`.

### MissingGrants

```csharp
public IReadOnlyList<Type> MissingGrants { get; }
```

The .NET types the failed code needs that its host did not grant, in source order, each once: for [RQ1009](../diagnostics/RQ1009.md), the code an `interpret` gave, whose missing grants are found only when it runs ([language design §9](../design/language-design.md#9-interpret)). A generic type is its definition, as a host grants it. Empty for every other error.

### MissingNamespaces

```csharp
public IReadOnlyList<string> MissingNamespaces { get; }
```

The namespaces the failed code's `use` asks for that its host did not grant as namespaces, in source order, each once: for [RQ1009](../diagnostics/RQ1009.md), as [`MissingGrants`](reqqexception.md#missinggrants). Empty for every other error.

### SourcePath

```csharp
public string? SourcePath { get; }
```

The script it happened in, when it has a path.
