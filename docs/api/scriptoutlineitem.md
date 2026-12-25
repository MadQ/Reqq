# ScriptOutlineItem

```csharp
public sealed class ScriptOutlineItem
```

A procedure or a constant in the outline of a script ([`Outline`](reqqengine.md#outline)).

## Properties

### Detail

```csharp
public string Detail { get; }
```

The first line of it: `procedure add(a as int, b as int) as int`.

### Items

```csharp
public IReadOnlyList<ScriptOutlineItem> Items { get; }
```

The procedures and constants in it, in the order they are written.

### Kind

```csharp
public ScriptTextKind Kind { get; }
```

[`ScriptTextKind.Procedure`](scripttextkind.md) or [`ScriptTextKind.Constant`](scripttextkind.md).

### Name

```csharp
public string Name { get; }
```

Its name.

### NamePlace

```csharp
public ScriptRange NamePlace { get; }
```

Where its name is.

### Place

```csharp
public ScriptRange Place { get; }
```

Where the whole of it is, a procedure with its `end`.
