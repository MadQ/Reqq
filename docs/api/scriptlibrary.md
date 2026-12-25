# ScriptLibrary

```csharp
public sealed class ScriptLibrary
```

A .NET library a [`LibraryResolver`](libraryresolver.md) found.

## Constructors

### ScriptLibrary

```csharp
public ScriptLibrary(Assembly assembly)
```

The library in `assembly`, whose public types a script may name in a `use`.

- `assembly`: The assembly, which may be one the host has loaded already.

## Properties

### Assembly

```csharp
public Assembly? Assembly { get; }
```

The library's assembly; null for one of [`Refuse`](scriptlibrary.md#refuse).

### File

```csharp
public string? File { get; init; }
```

The library's file, for [`Build`](reqqengine.md#build), which copies it: only where [`Assembly`](scriptlibrary.md#assembly) does not know it, as one loaded from its bytes doesn't.

### Refused

```csharp
public string? Refused { get; }
```

Why the library is not loaded, for one of [`Refuse`](scriptlibrary.md#refuse); null for a library.

## Methods

### Refuse

```csharp
public static ScriptLibrary Refuse(string reason)
```

The answer that a script may not load the library it names: the error [RQ0055](../diagnostics/RQ0055.md), whose message ends in `reason`.

- `reason`: Why, as the end of a sentence, without a period: `it was not allowed`.
