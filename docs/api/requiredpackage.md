# RequiredPackage

```csharp
public sealed class RequiredPackage
```

A NuGet package that a script requires.

## Properties

### Id

```csharp
public string Id { get; }
```

The package's name, as the script has it. NuGet does not tell capitals apart.

### RequiredBy

```csharp
public string RequiredBy { get; }
```

The path of the file that requires it, as for a [`LibraryResolver`](libraryresolver.md); of several, the first.

### Version

```csharp
public string Version { get; }
```

Its version: one version, never a range, written as [`NormalVersion`](requiredpackage.md#normalversion) does.

## Methods

### NormalVersion

```csharp
public static string NormalVersion(string version)
```

`version` as NuGet writes it, so that two texts for one version are the same: `2.1` and `2.1.0.0` are both `2.1.0`.

- `version`: A package's version.
