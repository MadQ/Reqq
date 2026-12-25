# ScriptWord

```csharp
public sealed class ScriptWord
```

What a word of a script means ([`Describe`](reqqengine.md#describe)).

## Properties

### Definition

```csharp
public ScriptRange? Definition { get; }
```

The name where the script, or a module of it, declares it. For a variable, that is the first place that gives it a value. `null` for what no script declares: a type, a namespace, a member, or a name the host exposes.

### Detail

```csharp
public string Detail { get; }
```

What it means, in one line, as Reqq would write it: `total as int`, the first line of a procedure or a constant, `string.ToUpper() as string (+1 overload)`, `class System.Text.StringBuilder`.

### Place

```csharp
public ScriptRange Place { get; }
```

Where the word is.
