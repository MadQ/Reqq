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

The changes: those in the script, then those in each other file, whose path their [`Place`](scriptedit.md#place) has, each in the order of its text. None when there is a [`Refusal`](scriptrename.md#refusal), or the name is the one it has.

### Files

```csharp
public IReadOnlyList<ScriptFile> Files { get; }
```

The other files that change, a module or a script that requires one, with the changes made. Nothing writes them.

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
