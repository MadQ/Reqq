# ScriptSignature

```csharp
public sealed class ScriptSignature
```

A procedure, a method or a constructor that a call may be of ([`ScriptCall`](scriptcall.md)).

## Properties

### Current

```csharp
public int? Current { get; }
```

The index in [`Parameters`](scriptsignature.md#parameters) of the one that the argument at the place is for; `null` when it has none for it.

### Parameters

```csharp
public IReadOnlyList<ScriptParameter> Parameters { get; }
```

Its parameters, in order, without the one an extension method gets from the left of the dot.

### Text

```csharp
public string Text { get; }
```

It in one line, as Reqq would write it: `Substring(startIndex as int, length as int) as string`.
