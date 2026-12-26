# PackageFiles

```csharp
public sealed class PackageFiles
```

The files of one package.

## Constructors

### PackageFiles

```csharp
public PackageFiles(string id, string version, IEnumerable<string> libraries, IEnumerable<string>? nativeFiles = null)
```

The package `id`, with the libraries in it that are for this .NET.

- `id`: The package's name.
- `version`: Its version.
- `libraries`: The full paths of its libraries: DLLs of .NET code, each called as its library is. A package may have none, and only need others.
- `nativeFiles`: The full paths of its files of native code for this system, by whose names its libraries call them. Null, the default, for none.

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

### NativeFiles

```csharp
public IReadOnlyList<string> NativeFiles { get; }
```

The full paths of its files of native code.

### Version

```csharp
public string Version { get; }
```

Its version.
