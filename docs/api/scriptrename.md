# ScriptRename

```csharp
public sealed class ScriptRename
```

What gives a name of a script another one, or why nothing does ([`Rename`](reqqengine.md#rename)).

## Properties

### Edits

```csharp
public IReadOnlyList<ScriptEdit> Edits { get; }
```

The changes, all in the script, in the order of its text. None when there is a [`Refusal`](scriptrename.md#refusal), or the name is the one it has.

### Place

```csharp
public ScriptRange? Place { get; }
```

Where the word is that was pointed at; `null` where there is no name.

### Refusal

```csharp
public string? Refusal { get; }
```

Why the name can't be changed, or not to this one, in a sentence to show; `null` when it can.

### Text

```csharp
public string Text { get; }
```

The script with the changes made; as it was when there are none.
