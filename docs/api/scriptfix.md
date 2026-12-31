# ScriptFix

```csharp
public sealed class ScriptFix
```

A change to a script that takes away what a diagnostic is about ([`Fixes`](scriptdiagnostic.md#fixes)), such as `default` in place of `otherwise`. An editor shows it as a quick fix. Nothing makes the change but the host.

## Properties

### Edits

```csharp
public IReadOnlyList<ScriptEdit> Edits { get; }
```

The changes, all in the file the diagnostic is in, in the order of its text. Each has its place as it is before any of them.

### Title

```csharp
public string Title { get; }
```

What it does, in a few words for a menu: `Change 'otherwise' to 'default'`.
