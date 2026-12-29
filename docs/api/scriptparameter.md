# ScriptParameter

```csharp
public sealed class ScriptParameter
```

A parameter of a [`ScriptSignature`](scriptsignature.md), and where it is in its text.

## Properties

### Length

```csharp
public int Length { get; }
```

How long it is there, with its type and its default value.

### Name

```csharp
public string Name { get; }
```

Its name, which a named argument uses.

### Start

```csharp
public int Start { get; }
```

Where it starts in [`Text`](scriptsignature.md#text), in UTF-16 characters.
