# ScriptEdit

```csharp
public sealed class ScriptEdit
```

A piece of a script to put another text in place of ([`ScriptRename`](scriptrename.md), [`ScriptFix`](scriptfix.md)).

## Properties

### NewText

```csharp
public string NewText { get; }
```

What goes there.

### Place

```csharp
public ScriptRange Place { get; }
```

The piece, by the lines and columns before any change.
