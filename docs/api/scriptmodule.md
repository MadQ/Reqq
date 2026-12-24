# ScriptModule

```csharp
public sealed class ScriptModule
```

A module a [`ModuleResolver`](moduleresolver.md) found.

## Constructors

### ScriptModule

```csharp
public ScriptModule(string path, string source)
```

A module a [`ModuleResolver`](moduleresolver.md) found.

- `path`: Where the module is: its diagnostics and run-time errors name it, and it is loaded once per path, the script's own included, so a module that requires the script back loads nothing more when it names it as the script's path does. Not empty: that is a script's with no path.
- `source`: The module's text.

## Properties

### Path

```csharp
public string Path { get; }
```

Where the module is: its diagnostics and run-time errors name it, and it is loaded once per path.

### Refused

```csharp
public string? Refused { get; }
```

Why the module is not loaded, for one of [`Refuse`](scriptmodule.md#refuse); null for a module.

### Source

```csharp
public string Source { get; }
```

The module's text.

## Methods

### Refuse

```csharp
public static ScriptModule Refuse(string reason)
```

The answer that a script may not load the module it names: the error [RQ0051](../diagnostics/RQ0051.md), whose message ends in `reason`. Give the same reason whether the module exists or not, or the script learns which it is.

- `reason`: Why, as the end of a sentence, without a period: `it is outside the script's folder`.
