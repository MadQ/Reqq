# ScriptPackages

```csharp
public sealed class ScriptPackages
```

What a [`PackageResolver`](packageresolver.md) found: the packages of one script, or why some are not loaded.

## Constructors

### ScriptPackages

```csharp
public ScriptPackages(params IEnumerable<PackageProblem> problems)
```

The answer that nothing is loaded, for these reasons.

- `problems`: Why: one for each package that has a reason of its own, and at least one.

```csharp
public ScriptPackages(IEnumerable<PackageFiles> packages, Func<string, Assembly>? load = null)
```

The packages a script requires, and those they need.

- `packages`: All of them, those needed too. The script may name the types of those it requires.
- `load`: Loads the library at a full path, into a load context of the host's, say. Null, the default, loads them into one of their own, apart from the host's libraries, so that a script can have another version of one that the host has; only there are the [`NativeFiles`](packagefiles.md#nativefiles) found without the host's help. What .NET has itself in the same version or a newer one is never loaded from a package.

## Properties

### Packages

```csharp
public IReadOnlyList<PackageFiles> Packages { get; }
```

The packages; none when there are [`Problems`](scriptpackages.md#problems).

### Problems

```csharp
public IReadOnlyList<PackageProblem> Problems { get; }
```

Why packages are not loaded; none when all are.
