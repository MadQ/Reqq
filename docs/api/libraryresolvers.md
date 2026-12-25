# LibraryResolvers

```csharp
public static class LibraryResolvers
```

Ready-made [`LibraryResolver`](libraryresolver.md)s.

## Methods

### Files

```csharp
public static LibraryResolver Files(string? directory = null, bool shares = false, Func<string, string?>? refuse = null, Func<string, Assembly>? load = null)
```

A resolver that loads libraries from disk: a name is a file's path, relative to the directory of the file that requires it, and a relative path of that file is relative to `directory` (the current directory, unless given).

- `directory`: What a script's relative path counts from.
- `shares`: Whether a file on a network share may be loaded for a file that is not on that share.
- `refuse`: Asked for the full path of each library there is, before it is loaded and again each time the script runs: why the script may not load it, as [`Refuse`](scriptlibrary.md#refuse) takes it, or null when it may. Null, the default, allows every one.
- `load`: Loads the library at a full path, into a load context of the host's, say. It is asked each time the script runs, and a script is compiled again when it gives another assembly than before. Null, the default, for [`Assembly.LoadFrom`](https://learn.microsoft.com/dotnet/api/system.reflection.assembly.loadfrom).

A library's code is not in the sandbox. It can do whatever the process can, so a script that may load one of its choice may do so too: use this for scripts you trust, or decide with `refuse`.

The library, and those beside it that it needs, load as [`Assembly.LoadFrom`](https://learn.microsoft.com/dotnet/api/system.reflection.assembly.loadfrom) loads them: for as long as the process lives. A file that changes after that is not loaded again, unless `load` does so.
