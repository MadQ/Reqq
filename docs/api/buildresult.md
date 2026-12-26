# BuildResult

```csharp
public sealed class BuildResult
```

What [`Build`](reqqengine.md#build) made of a script: a program, or the errors why not.

## Properties

### Built

```csharp
public bool Built { get; }
```

Whether there is a program: `false` when the script has errors.

### Diagnostics

```csharp
public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; }
```

Every diagnostic the compiler reported, each with its place.

## Methods

### WriteTo

```csharp
public string WriteTo(string folder)
```

Writes the program's files to `folder`, over those of an earlier build: the program, its `.pdb`, by which a debugger finds the script's lines and variables, and its `.runtimeconfig.json`, the libraries of Reqq's that it needs (two; four when it does something with a `dynamic` value; and seven, all that runs a script, when it has an `interpret` or a `trace ?`), and the script's own libraries, with what they need beside them. `dotnet main.dll` then runs it.

- `folder`: The folder, which is made if it is missing.

Returns: The full path of the program.

Throws:

- [`ArgumentException`](https://learn.microsoft.com/dotnet/api/system.argumentexception): `folder` is null or empty, or no path.
- [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception): There is no program ([`Built`](buildresult.md#built)), or Reqq's own libraries have no files to copy, as in a host published as a single file.
- [`IOException`](https://learn.microsoft.com/dotnet/api/system.io.ioexception): A file can't be read or written.
- [`UnauthorizedAccessException`](https://learn.microsoft.com/dotnet/api/system.unauthorizedaccessexception): A file may not be read or written.
