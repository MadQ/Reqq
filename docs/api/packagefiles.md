# PackageFiles

```csharp
public sealed class PackageFiles
```

The files of one package.

## Constructors

### PackageFiles

```csharp
public PackageFiles(string id, string version, IEnumerable<string> libraries)
```

The package `id`, with the libraries in it that are for this .NET.

- `id`: The package's name.
- `version`: Its version.
- `libraries`: The full paths of its libraries: DLLs of .NET code, each called as its library is. A package may have none, and only need others.

## Properties

### Id

```csharp
public string Id { get; }
```

The package's name.

### Libraries

```csharp
public IReadOnlyList<string> Libraries { get; }
```

The full paths of its libraries.

### Version

```csharp
public string Version { get; }
```

Its version.
