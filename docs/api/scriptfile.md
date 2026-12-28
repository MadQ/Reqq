# ScriptFile

```csharp
public sealed class ScriptFile
```

A script or a module beside the one an editor asks about, which may name what that one declares ([`FindReferences`](reqqengine.md#findreferences), [`Rename`](reqqengine.md#rename)).

## Constructors

### ScriptFile

```csharp
public ScriptFile(string path, string source)
```

A script or a module beside the one an editor asks about, which may name what that one declares ([`FindReferences`](reqqengine.md#findreferences), [`Rename`](reqqengine.md#rename)).

- `path`: Where it is, as the engine's [`Modules`](reqqengine.md#modules) spells it. Not empty.
- `source`: Its text, which counts where another script requires it too, whatever [`Modules`](reqqengine.md#modules) gives.

## Properties

### Path

```csharp
public string Path { get; }
```

Where it is.

### References

```csharp
public IEnumerable<ScriptLibrary>? References { get; init; }
```

Libraries that it has without a `requires library`, as for [`Build`](reqqengine.md#build); null for none.

They are asked for each time the script is compiled, right before that, and only then. So a host whose [`Libraries`](reqqengine.md#libraries) or [`Packages`](reqqengine.md#packages) answers differently for each script hears here which one is next.

### Source

```csharp
public string Source { get; }
```

Its text.
