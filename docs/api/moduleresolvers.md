# ModuleResolvers

```csharp
public static class ModuleResolvers
```

Ready-made [`ModuleResolver`](moduleresolver.md)s.

## Methods

### Files

```csharp
public static ModuleResolver Files(string? directory = null, bool shares = false)
```

A resolver that reads modules from disk: a name is a file's path, relative to the directory of the file that requires it, and a relative path of that file is relative to `directory` (the current directory, unless given). A file that does not exist, or that cannot be read, is no module.

A module's path is its full path, spelled as the resolver first found the file: on Windows and macOS, whose file names ignore case, `Lib/Text.reqq` is then the same module as `lib/text.reqq`, and the script, which the engine asks for by its own path (see [`ModuleResolver`](moduleresolver.md)), is the same file as a module that names it.

It keeps each module's text while the file's time and length stay the same, so a script run again from the engine's cache, which asks for every module again, costs a look at each file rather than a read.

It reads any file the process can, but one on a network share only for a file on that share, unless `shares` is true: opening a file there tells another computer who the user is. For a host whose scripts are not its user's own, [`FilesWithin`](moduleresolvers.md#fileswithin) reads one folder. The `reqq` command uses this one, and that for the code of an `interpret` ([`InterpretModules`](reqqengine.md#interpretmodules)).

### FilesWithin

```csharp
public static ModuleResolver FilesWithin(string folder, string? directory = null)
```

A resolver as [`Files`](moduleresolvers.md#files) gives, that refuses ([RQ0051](../diagnostics/RQ0051.md)) every file outside `folder` and the folders in it, whether there is one or not.

It goes by the paths as they are written, with `..` worked out: a link inside the folder that leads out of it is followed.
