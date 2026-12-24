# RunResult

```csharp
public sealed class RunResult
```

What [`Run`](reqqengine.md#run) made of a script.

## Properties

### Diagnostics

```csharp
public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; }
```

Every diagnostic the compiler reported, in source order, each with its place.

### ExitValue

```csharp
public object? ExitValue { get; }
```

The value the script passed to `exit` (or a top-level `return`); `null` for none.

### MissingGrants

```csharp
public IReadOnlyList<Type> MissingGrants { get; }
```

The .NET types the script needs that the engine did not grant ([`Allow`](reqqengine.md#allow)), in source order, each once: the ones a `use` asks for ([RQ0177](../diagnostics/RQ0177.md)) and the ones it uses without one ([RQ0133](../diagnostics/RQ0133.md)). Each is what [`Allow`](reqqengine.md#allow) takes, a generic type as its definition, so a host can show them or grant them and run the script again. It is what this compile found: the members of a value whose type is not granted are not looked at, so a type reached only through one (`File.OpenText(f).ReadLine()` needs `StreamReader` once `File` is granted) is listed by the next run. Empty when the compile found nothing missing.

### MissingNamespaces

```csharp
public IReadOnlyList<string> MissingNamespaces { get; }
```

The namespaces a `use` asks for ([RQ0177](../diagnostics/RQ0177.md)) that the engine did not grant as namespaces ([`AllowNamespace`](reqqengine.md#allownamespace)), in source order, each once: what that method takes. A namespace whose types were granted one by one is listed too, as the script asked for the whole namespace. Empty when nothing is missing.

### Ran

```csharp
public bool Ran { get; }
```

Whether the script ran: `false` when it had compile-time errors.
